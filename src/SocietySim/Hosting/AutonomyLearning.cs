namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    // Index only practicing sources who are physically present. Never promote a rumor by repetition.
    private readonly Dictionary<(string, string), SortedSet<string>> teachers = new();

    private void IndexTeacher(Mind mind, bool add)
    {
        if (!mind.Profile.Share || mind.Step is { ActionId: null }) return;
        foreach (var skill in mind.Techniques)
        {
            if (skill.VerifiedAt == null) continue;
            var key = (mind.Place, skill.ResourceId);
            if (!teachers.TryGetValue(key, out var group))
            {
                if (!add) continue;
                teachers.Add(key, group = new(StringComparer.Ordinal));
            }
            if (add) group.Add(mind.Profile.ActorId);
            else group.Remove(mind.Profile.ActorId);
        }
    }

    private static Mind Learn(Mind mind, Technique skill) => mind with
    {
        Techniques = [.. mind.Techniques.Where(t => t.ResourceId != skill.ResourceId), skill]
    };

    private Mind Listen(Mind mind, ActorIdentities directory, PersonalMemory? memory)
    {
        if (!mind.Profile.Share) return mind;
        string id = mind.Profile.ActorId;
        foreach (string resource in laws.Keys)
        {
            if (!teachers.TryGetValue((mind.Place, resource), out var group) || group.Count == 0) continue;
            var own = mind.Techniques.FirstOrDefault(t => t.ResourceId == resource);
            if (own?.Setting != null) continue;
            string teacher = group.Min!;
            var source = minds[teacher].Techniques.First(t => t.ResourceId == resource);
            mind = Learn(mind, new(resource, own?.Low ?? 1, own?.High ?? 100, own?.Tests ?? 0,
                source.Setting, source.Source, teacher, tick));
            if (memory != null && directory.Allows(id, "witness"))
                memory.ObservePersonalOutcome($"lesson/{Hash(new { id, resource, teacher })}", tick,
                    $"I heard from {teacher} that setting {source.Setting} worked for {resource}.",
                    id, mind.Place, resource, "lesson");
        }
        return mind;
    }

    private int? TrialSetting(Mind mind, string resource)
    {
        if (!laws.ContainsKey(resource)) return null;
        var skill = mind.Techniques.FirstOrDefault(t => t.ResourceId == resource);
        return skill?.Setting ?? ((skill?.Low ?? 1) + (skill?.High ?? 100)) / 2;
    }

    // Only the executor sees material resistance. The learner receives one directional measurement.
    private int Measure(string resource, int setting)
    {
        var law = laws[resource];
        int output = setting * law.Leverage - law.Resistance;
        return output < 0 ? -1 : output < law.Leverage ? 0 : 1;
    }

    private Mind RecordTrial(Mind mind, string resource, int setting, int result, ActorIdentities directory,
        PersonalMemory? memory, string token)
    {
        string id = mind.Profile.ActorId;
        var skill = mind.Techniques.FirstOrDefault(t => t.ResourceId == resource) ?? new(resource, 1, 100, 0);
        if (skill.VerifiedAt != null) return mind;
        skill = skill with { Tests = skill.Tests + 1 };
        if (result < 0) return Learn(mind, skill with { Low = setting + 1 });
        if (result > 0) return Learn(mind, skill with { High = setting - 1 });
        if (memory != null && directory.Allows(id, "witness"))
            memory.ObservePersonalOutcome($"discovery/{token}", tick,
                $"I tested {resource}. Setting {setting} worked.", id, mind.Place, resource, "discovery");
        return Learn(mind, skill with { Setting = setting, VerifiedAt = tick, Source = skill.Source ?? id });
    }

    private static Mind Remember(Mind mind, string actionId, int version, string targetId, bool useful)
    {
        var prior = mind.Experience.FirstOrDefault(e => e.ActionId == actionId && e.Version == version &&
            e.TargetId == targetId) ?? new(actionId, version, targetId, 0, 0);
        int wins = prior.Wins, losses = prior.Losses;
        if (wins + losses >= 64) { wins /= 2; losses /= 2; }
        if (useful) wins++; else losses++;
        // Bounded recent experience, indexed by verb revision and target, private to this actor.
        return mind with { Experience = [.. mind.Experience.Where(e => e != prior).TakeLast(31),
            prior with { Wins = wins, Losses = losses }] };
    }

    private LifeEvent Finish(Mind mind, bool success, ActorIdentities directory, PersonalMemory? memory, HostResult? receipt)
    {
        var step = mind.Step!;
        string id = mind.Profile.ActorId;
        string kind;
        if (step.Work!=null)
        {
            kind=SettleWork(mind,step,receipt??throw new ArgumentException("Host evidence required."),directory);
            WakeDueAssetHoldersForOrder(step.Work.OrderId);
        }
        else if (step.Asset != null)
            kind=SettleAsset(mind,step,receipt??throw new ArgumentException("Host evidence required."),directory);
        else if (step.ActionId == null)
        {
            bool open = OpenFor(id, mind.Place, step.Destination) &&
                brokenAt.GetValueOrDefault((mind.Place,step.Destination))<=(step.MapRevision??0);
            if (receipt != null && success) Require(open, "Passage closed. Refuse the crossing.");
            success &= open;
            LearnTrip(mind,step,success,receipt);
            bool transientRejection = !success && receipt?.Disposition == "transient";
            var activeSelfMaint = step.Purpose == "discretionary" &&
                mind.Discretionary?.Active is { Kind: "selfMaintenance", ActionId: not null, TargetId: not null } sm ? sm : null;
            if (success)
            {
                string fromPlace = mind.Place;
                mind = mind with { Place = step.Destination, Shelter = mind.Shelter?.Status == "sheltered" ? null : mind.Shelter };
                MoveBorrowedAssets(id, step.Destination);
                if (fromPlace != step.Destination)
                    PlacementDelta?.Invoke(tick, id, fromPlace, step.Destination, "arrived");
            }
            else if (step.Purpose == "discretionary" && mind.Discretionary is { Active: { } missedAct } ds)
            {
                string prefKind = missedAct.Kind == "socialVisit" ? "peer"
                    : missedAct.Kind == "gathering" ? "site" : "action";
                string prefKey = missedAct.PeerActorId ?? missedAct.ActionId ?? missedAct.TargetSiteId;
                var nextDisc = transientRejection ? ds : RecordPreference(ds, prefKind, prefKey, win: false, tick);
                mind = mind with
                {
                    Discretionary = nextDisc with
                    {
                        Active = null,
                        LastDiscretionaryTick = tick
                    }
                };
                DiscretionaryDelta?.Invoke(tick, "discretionaryMissed", id, mind.Place, missedAct.Kind, prefKey, missedAct.Score);
            }
            if (!success && receipt?.Disposition != null && step.Work == null && step.Asset == null)
            {
                string? supAction = step.NextAction ?? activeSelfMaint?.ActionId;
                string? supTarget = step.TargetId ?? activeSelfMaint?.TargetId;
                if (supAction != null && supTarget != null &&
                    actions.TryGetValue(supAction, out var nextRule) && targets.ContainsKey(supTarget))
                {
                    mind = RecordActionSuppression(mind, nextRule.ActionId, nextRule.Version, supTarget,
                        receipt.Disposition, receipt.RetryAfterTicks, receipt.ReasonCode);
                }
            }
            kind = success ? "arrived" : "blocked";
        }
        else
        {
            var actor = actors[id];
            var intent = actor.Last!.Intent!;
            var rule = actions[intent.ActionId];
            var identity = directory.Resolve(new(ActorId: id));
            if (success && rule.AgreementOnly==true)
            {
                if (step.RightProposalId != null)
                {
                    bool rightValid = step.RightId != null &&
                        IsLinkedRightExecutionValid(id, step.RightProposalId, step.RightId, intent.ActionId, intent.Version,
                            intent.TargetId, actor.Last.Tick, tick, mind.Place, identity);
                    if (!rightValid)
                    {
                        Require(receipt == null, "Entitlement is no longer active. Reconcile the result.");
                        success = false;
                    }
                }
                else
                {
                    bool dutyValid = mind.Goals?.Any(g => g.Rule.ProposalId != null && Matches(g.Rule, rule.ActionId, intent.TargetId) &&
                        Fits(g, actor.Last.Tick, tick, identity)) == true;
                    if (!dutyValid)
                    {
                        Require(receipt == null, "Outside the authorized window. Reconcile the result.");
                        success = false;
                    }
                }
            }
            if (detachedAt.GetValueOrDefault(intent.TargetId)>(step.MapRevision??0))
            {
                Require(receipt==null || !success,"Target was detached. Reconcile the physical outcome.");
                success=false;
            }
            if (RegionOperationBlocked?.Invoke(id, mind.Place) == true)
            {
                Require(receipt == null || !success, "Regional control blocks this operation. Reconcile the physical outcome.");
                success = false;
            }
            if (receipt == null && success)
            {
                if (rule.RequiredTag != null && !identity!.Tags.Contains(rule.RequiredTag))
                    success = false;
                else
                {
                    var activeRule = Remaining(rule, intent.Offset);
                    if (activeRule.Effects.Any(e => e.Delta < 0 &&
                        Level(actor.Levels.First(l => l.NeedId == e.NeedId), tick) + e.Delta < 0))
                        success = false;
                }
            }
            // What they feel now can change with the outcome.
            var noticed = Noticed(mind);
            int result = success && step.Setting is int setting ? Measure(rule.ResourceId, setting) : 0;
            string? miss = result == 0 ? null :
                $"I tested {rule.ResourceId} at setting {step.Setting}. The result was too {(result < 0 ? "low" : "high")}.";
            bool GoalActiveForIntent(GoalState g) =>
                g.IssuedTurn < mind.Turns &&
                Matches(g.Rule, intent.ActionId, intent.TargetId) &&
                (Fits(g, actor.Last.Tick, tick, identity) || !success && BeganInWindow(g, actor.Last.Tick, identity));

            string? matchedGoalFam;
            if (step.RightProposalId != null)
            {
                matchedGoalFam = FindRightSpec(step.RightProposalId, step.RightId!)?.Family;
            }
            else
            {
                GoalState? winningGoal = mind.Goals != null && mind.Choice?.Reason == "commitment" && mind.Choice.GoalId is string chosenGoalId
                    ? mind.Goals.FirstOrDefault(g => g.Rule.GoalId == chosenGoalId && GoalActiveForIntent(g))
                    : null;
                matchedGoalFam = winningGoal != null
                    ? winningGoal.Rule.Family
                    : mind.Goals?.Where(g => g.Rule.Family != null && GoalActiveForIntent(g))
                        .OrderBy(g => g.Rule.GoalId, StringComparer.Ordinal)
                        .Select(g => g.Rule.Family)
                        .FirstOrDefault();
            }
            bool transientRejection = !success && receipt?.Disposition == "transient";
            // The step is finished, but what it teaches waits for reportActionOutcome.
            bool deferred = receipt?.OutcomePending == true, worked = success && result == 0;
            Settle(new(id, intent.IntentId, tick, success) { ClampNeedUnderflow = receipt?.ClampNeedUnderflow },
                directory, memory, miss, matchedGoalFam,
                recordAvoid: receipt?.Disposition == null,
                recordFamilyOutcome: !transientRejection && !deferred);
            if (intent.Offset!=null) mind=mind with { Progress=Transition(id,mind.Progress!,success?"finished":"paused") };
            if (success && result==0)
            {
                if (step.RightProposalId != null) RecordRightUse(step.RightProposalId, step.RightId!);
                else mind = Credit(mind, intent, actor.Last.Tick, identity);
            }
            if (deferred)
                mind = Defer(mind, new(step.Token, intent.ActionId, intent.Version, intent.TargetId, tick, matchedGoalFam ?? rule.Family) { Noticed = noticed });
            else if (!transientRejection)
                mind = NoteOutcome(Remember(mind, intent.ActionId, intent.Version, intent.TargetId, worked), intent.ActionId, worked, noticed);
            // Even if the result comes later, they have done it. If they hear that it failed, it doesn't count any more.
            mind = NoteTrial(mind, intent.ActionId, intent.TargetId, worked);
            LetOthersSee(id, mind.Place, intent.ActionId, intent.TargetId, worked, deferred || transientRejection ? null : noticed);
            if (!success && receipt?.Disposition != null)
                mind = RecordActionSuppression(mind, intent.ActionId, intent.Version, intent.TargetId,
                    receipt.Disposition, receipt.RetryAfterTicks, receipt.ReasonCode);
            if (success && step.Setting is int trial)
                mind = RecordTrial(mind, rule.ResourceId, trial, result, directory, memory, step.Token);
            if (mind.Discretionary is { Active: { Kind: "selfMaintenance" } smAct } dsm)
            {
                bool win = success && result == 0;
                var nextDisc = transientRejection ? dsm : RecordPreference(dsm, "action", smAct.ActionId!, win, tick);
                mind = mind with
                {
                    Discretionary = nextDisc with
                    {
                        Active = null,
                        LastDiscretionaryTick = tick
                    }
                };
                DiscretionaryDelta?.Invoke(tick, win ? "discretionaryCompleted" : "discretionaryMissed",
                    id, mind.Place, "selfMaintenance", smAct.ActionId, smAct.Score);
            }
            kind = !success ? "declined" : result < 0 ? "tooLow" : result > 0 ? "tooHigh" : "completed";
        }
        var outcome = new LifeEvent(id, tick, kind, mind.Place, step);
        if (mind.Waiting) waiting--;
        // Arrival is observable now. A future autonomous turn must replan against fresh stock.
        mind = Look(mind);
        Schedule(mind with { Step = null, Waiting = false, Due = tick, Priority = Urgency(mind.Profile, tick),
            LastResult = outcome, LastReceipt = receipt }, directory);
        return outcome;
    }
}
