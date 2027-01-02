namespace SocietySim.Hosting;

// Two promises, and both can be kept now. The bigger one comes first, or the nearer one if they're worth the same. But if there's only time for both the other way round, they do it that way.
internal sealed partial class Behavior
{
    private (Appointment What, Option How)? OtherFirst((Appointment What, Option How) best, long need, Mind mind, Participant actor, ActorIdentity? identity, Option[] options, Dictionary<string, Sighting> known, List<Route>? routes, Func<List<Appointment>>? later, Promises? promised, bool hazardActive, long hereHazardScore)
    {
        var goals = mind.Goals!;
        string id = mind.Profile.ActorId;
        // Whoever holds an order or something borrowed has to be somewhere else in time.
        if (goals.Length < 2 || carrying.ContainsKey(id) || assets.Values.Any(a => a.Status == "borrowed" && a.HolderId == id)) return null;
        // If they're tired and the bed is more important to them than the other one, they'd go to bed instead, and miss both.
        int bed = OrderedLatestSustainedRules().Where(r => r.EffectsPerInterval.Any(e => e.Delta > 0 && actor.Levels.Any(l => l.NeedId == e.NeedId && Level(l, tick) * 100 < needs[l.NeedId].Capacity * Bothers(mind.Profile, l.NeedId)))).Select(r => r.Importance).DefaultIfEmpty().Max();
        long End(Appointment what) => Math.Max(what.Start, tick + what.Route.Distance) + actions[what.Rule.ActionId].Duration;
        IEnumerable<(Appointment What, Option How)> Now(GoalState g) => options.SelectMany(o => Chances(mind, actor, identity, known, routes, o, g, hazardActive, hereHazardScore).Select(now => (now, o with { Route = now.Route })));
        // When they'd begin the second one if they do the first one now.
        long After(Appointment first, Appointment second) => Between(first.Route.Place, second, known, second.Value).Select(way => End(first) + way).FirstOrDefault(MaxTick);
        List<Appointment>? all = null;
        List<Appointment> All() => all ??= [.. goals.SelectMany(Now).Select(x => x.What), .. later?.Invoke() ?? []];
        // What they'd have done by doing it: this one, and every other one that asks for the same.
        string[] Same(Option how, long at) => [.. goals.Where(g => Matches(g.Rule, how.Rule.ActionId, how.Target.TargetId) && Fits(g, at, at + how.Rule.Duration, identity)).Select(g => g.Rule.GoalId)];
        string[] Kept(Appointment first, IEnumerable<Appointment> then) => [.. GetsDone(mind.Profile.Home, then, first.Route.Place, End(first), known).Select(x => x.What.Rule.GoalId)];
        foreach (var other in goals.Where(g => g.Rule.Importance >= bed && g.Rule.GoalId != best.What.Rule.GoalId).SelectMany(Now)
            .Where(x => x.What.Value > need).OrderByDescending(x => x.What.Value))
        {
            var c = other.What.Rule;
            long begins = After(other.What, best.What), finish = begins + best.How.Rule.Duration;
            // If it can wait, there's no reason to. And if it's due again by then, the big one would never have its turn.
            if (begins > best.What.Latest || c.Period > 0 && Window(c, tick) + c.Period <= begins || All().Any(a => a.Rule.GoalId == c.GoalId && a.Start <= tick && After(best.What, a) <= a.Latest)) continue;
            if (!MayBegin(other.What, promised, known)) continue;
            // Afterwards the big one has to be worth it still, with the strength that they have by then.
            if (ApplyNeedEffects(actor.Levels, other.How.Rule.Effects, End(other.What)) is not { } left || Score(actor with { Levels = left }, best.How.Rule, begins, (int)(begins - End(other.What)), best.What.Rule.Family) + best.What.Rule.Importance * 100L - best.What.Rule.EstimatedCost <= need) continue;
            string[] first = [.. Same(other.How, tick + other.What.Route.Distance), .. Same(best.How, begins)], big = Same(best.How, tick + best.What.Route.Distance);
            var rest = All().Where(a => a.Rule.GoalId != c.GoalId && a.Rule.GoalId != best.What.Rule.GoalId).ToArray();
            string[] with = [.. first, .. Kept(other.What, rest.Where(a => !first.Contains(a.Rule.GoalId)).Append(best.What))], without = [.. big, .. Kept(best.What, rest.Where(a => !big.Contains(a.Rule.GoalId)))];
            if (without.Except(with, StringComparer.Ordinal).Sum(lost => rest.Where(a => a.Rule.GoalId == lost).Max(a => a.Value)) >= other.What.Value) continue;
            // What they'd miss for it has to be worth less than it. And there has to be strength for all of it, and enough on the shelf.
            var rules = rest.Where(a => with.Contains(a.Rule.GoalId, StringComparer.Ordinal) && !first.Contains(a.Rule.GoalId, StringComparer.Ordinal)).DistinctBy(a => a.Rule.GoalId).Select(a => (a.Rule.TargetId, Rule: actions[a.Rule.ActionId])).Append((best.How.Target.TargetId, best.How.Rule)).ToArray();
            long Costs(ActionRule rule, string need) => rule.Effects.Where(e => e.NeedId == need && e.Delta < 0).Sum(e => (long)-e.Delta);
            var shelf = other.How.Target;
            if (actor.Levels.Any(l => Costs(other.How.Rule, l.NeedId) + Costs(best.How.Rule, l.NeedId) > 0 && Level(l, finish) < Costs(other.How.Rule, l.NeedId) + rules.Sum(r => Costs(r.Rule, l.NeedId))) ||
                shelf.Available < other.How.Rule.Units + rules.Where(r => (r.TargetId == null || r.TargetId == shelf.TargetId) && r.Rule.ResourceId == shelf.ResourceId).Sum(r => (long)r.Rule.Units)) continue;
            return other;
        }
        return null;
    }
}
