#nullable enable
using SocietySim.Hosting;

/// <summary>After the story nothing changes any more, and the world goes on for a while. What people do then shows whether they get anywhere.</summary>
internal abstract class AfterTheStory : StoryRule
{
    protected const int Ticks = 600;
    private HostManifest? manifest;
    private readonly HashSet<string> people = new(StringComparer.Ordinal);

    internal override void Begin(HostManifest manifest) => this.manifest = manifest;

    // Also those who are waiting for the game when the story ends, and won't do anything before it answers.
    internal override void After(Step step, Answer answer, StoryGame game)
    {
        if (step.Op == "enrollActor" && answer.Worked) people.Add((string)System.Text.Json.Nodes.JsonNode.Parse(answer.Line)!["data"]!["actorId"]!);
    }

    internal override void End(StoryGame game)
    {
        if (!game.Lives || StoryGame.Peek(() => game.Session.ReadAutonomy(new())) is null) return;
        using var later = EngineSession.OpenFromBytes(manifest!, game.Save());
        string? session = later.ReadAutonomy(new()) is { } start && StoryGame.Peek(() => later.ReadExecution(new())) is { } hands && Mixed(later, start) ? hands.SessionId : null;
        // Danger can keep people from anything, and it often lasts for good. So all of it is over now.
        foreach (var danger in StoryGame.Peek(() => later.HazardStatus(new(ActiveOnly: true)))?.Hazards ?? [])
            // After the highest revision there's no other one.
            if (danger.Revision == long.MaxValue) Safe = false;
            // Its place may be gone by now, so the end doesn't name one.
            else later.ReportHazard(new(danger.ConditionId, "global", danger.Severity, danger.Kind, later.ReadAutonomy(new()).Tick, danger.Revision + 1, danger.Source, null, Active: false));
        long last = -1;
        int stands = 0;
        for (int i = 0; i < Ticks; i++)
        {
            var now = later.ReadAutonomy(new());
            // As long as somebody waits for the game, time may stand still.
            stands = now.Tick > last ? 0 : stands + 1;
            last = now.Tick;
            Require(stands < 20 || people.Any(who => later.ReadAutonomy(new(who)).Actor?.Waiting == true), "time stands still after the story", () => $"at tick {now.Tick}");
            AdvanceResult done;
            try { done = later.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1) { SessionId = session }); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { throw new BrokenRule(Name, "time stands still after the story", e.Message); }
            foreach (var e in done.Events) { people.Add(e.ActorId); Note(later, e); }
            // Whom the game plays itself only goes on if the game says so. Everything works out.
            foreach (string who in people)
                if (later.ReadAutonomy(new(who)).Actor is { Waiting: true, Step: { } step } mind && Answered(later, session, mind, step) is { } answered) Note(later, answered);
            Tick(later, people, i);
        }
    }

    // In a mixed world every call names the session.
    private static bool Mixed(EngineSession later, AutonomyView now)
    {
        try { later.AdvanceAutonomy(new(now.Tick, 1, now.Batch + 1)); return false; }
        catch (ArgumentException e) { return e.Message.Contains("session", StringComparison.Ordinal); }
        catch (InvalidOperationException e) { return e.Message.Contains("session", StringComparison.Ordinal); }
    }

    private static LifeEvent? Answered(EngineSession later, string? session, Mind mind, PendingStep step)
    {
        string who = mind.Profile.ActorId;
        var work = step.Work is { } w ? new WorkProof(w.OrderId, w.SubjectId, w.Quantity, w.Output, mind.Place, "guild") : null;
        LifeEvent? Say(bool worked) => StoryGame.Peek(() => session == null ? later.RespondAutonomy(new(who, step.Token, worked) { Work = worked ? work : null })
            : later.RespondExecution(new(session, who, mind.Owner?.Revision ?? 0, step.Token, worked) { Work = worked ? work : null }));
        // It can no longer work if the place is gone, for example. Then the game says so. Bringing back something borrowed takes a receipt, which nobody writes here, so that stays open.
        return Say(true) ?? (step.Purpose != "returnAsset" && step.DueTick <= later.ReadAutonomy(new()).Tick ? Say(false) : null);
    }

    /// <summary>No danger is left.</summary>
    protected bool Safe { get; private set; } = true;
    protected virtual void Note(EngineSession later, LifeEvent e) { }
    protected virtual void Tick(EngineSession later, IReadOnlyCollection<string> people, int passed) { }
}

/// <summary>
/// Whoever walks between the same places all the time, always on the way to something and never doing it, has turned back each time. Nobody does that for good.
/// </summary>
internal sealed class NobodyWalksInCircles : AfterTheStory
{
    internal override string Name => "nobody walks to and fro for good";
    private const int Turns = 14;
    private readonly Dictionary<string, List<LifeEvent>> walks = new(StringComparer.Ordinal);

    protected override void Note(EngineSession later, LifeEvent e)
    {
        if (!walks.TryGetValue(e.ActorId, out var walk)) walks[e.ActorId] = walk = [];
        if (e.Kind is "idle" or "awaiting") return;
        // Setting off for something and getting to the next place. Anything else they do is a reason to walk again.
        if (e is not { Kind: "seek" or "arrived", Step: { Purpose: "seek", ActionId: null } }) { walk.Clear(); return; }
        if (e.Kind == "seek") walk.Add(e);
        if (walk.Count < Turns) return;
        string[] places = [.. walk.Select(w => w.Step!.Destination).Distinct(StringComparer.Ordinal)];
        Require(places.Length > 3, "somebody does", () => $"{e.ActorId} from tick {walk[0].Tick} on: {string.Join(" ", walk.Select(w => $"{w.SiteId}>{w.Step!.Destination}"))}");
        walk.RemoveAt(0);
    }
}

/// <summary>
/// Nobody has nothing left of a need for a long time, and does nothing at all about anything, while something that helps is within reach. They needn't know of it, but then they
/// have to find it. What keeps running out doesn't count: others live from it as well, and somebody comes too late. This keeps its own plain map.
/// </summary>
internal sealed class NobodyStarvesBesideFood : AfterTheStory
{
    internal override string Name => "nobody starves beside food";
    private const int Long = 300;
    private readonly Dictionary<string, HashSet<string>> ways = new(StringComparer.Ordinal), targets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActionRule> actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> acted = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Who, string Need), int> empty = [];
    private readonly HashSet<(string From, string To)> closed = [];
    // What they have to find out how to use first.
    private readonly HashSet<string> tried = new(StringComparer.Ordinal);
    // They've left with a caravan. They stay left out when it has arrived.
    private readonly HashSet<string> onTheRoad = new(StringComparer.Ordinal);
    // How much there was to take from each target, tick by tick.
    private readonly Dictionary<string, int[]> left = new(StringComparer.Ordinal);
    // This map doesn't have borders.
    private bool borders;
    /// <summary>In how many stories somebody had nothing left of something for long, and what they do could be judged.</summary>
    internal static int Judged;
    private bool judged;

    internal override void Begin(HostManifest manifest)
    {
        base.Begin(manifest);
        borders = manifest.Enable.Contains("regions");
    }

    internal override void After(Step step, Answer answer, StoryGame game)
    {
        base.After(step, answer, game);
        if (!answer.Accepted || !answer.Worked) return;
        var data = System.Text.Json.Nodes.JsonNode.Parse(answer.Line)!["data"]!;
        if (step.Op == "dispatchCaravan")
            onTheRoad.UnionWith(new[] { data["leaderId"] }.Concat(data["escortIds"] as System.Text.Json.Nodes.JsonArray ?? []).Concat(data["migrantIds"] as System.Text.Json.Nodes.JsonArray ?? []).Select(who => (string)who!));
        if (step.Op == "setPassage")
        {
            var road = ((string)data["from"]!, (string)data["to"]!);
            if ((bool)data["open"]!) closed.Remove(road); else closed.Add(road);
        }
        if (step.Op == "defineAction") actions[(string)data["actionId"]!] = System.Text.Json.JsonSerializer.Deserialize<ActionRule>(data, EngineSession.Json)!;
        if (step.Op == "setupAutonomy") tried.UnionWith((data["trials"] as System.Text.Json.Nodes.JsonArray ?? []).Select(l => (string)l!["resourceId"]!));
        if (step.Op == "setupAutonomy")
            foreach (var site in data["sites"]!.AsArray())
            {
                string id = (string)site!["siteId"]!;
                ways[id] = [.. site["neighbors"]!.AsArray().Select(n => (string)n!)];
                targets[id] = [.. site["targets"]!.AsArray().Select(t => (string)t!)];
            }
        if (step.Op != "reviseHabitat") return;
        string at = (string)data["siteId"]!, other = (string?)data["other"] ?? "";
        switch ((string)data["kind"]!)
        {
            case "add": ways[at] = []; targets[at] = []; break;
            case "retire": ways.Remove(at); targets.Remove(at); break;
            case "connect": ways[at].Add(other); break;
            case "disconnect": ways[at].Remove(other); break;
            case "attach": targets[at].Add(other); break;
            case "detach": targets[at].Remove(other); break;
        }
    }

    protected override void Note(EngineSession later, LifeEvent e)
    {
        if (e.Kind is not ("idle" or "awaiting" or "arrived" or "seek" or "explore" or "return")) acted[e.ActorId] = 0;
    }

    protected override void Tick(EngineSession later, IReadOnlyCollection<string> people, int passed)
    {
        if (borders || !Safe) return;
        foreach (string target in targets.Values.SelectMany(t => t).Distinct(StringComparer.Ordinal))
        {
            if (!left.TryGetValue(target, out var was)) left[target] = was = new int[Ticks];
            was[passed] = StoryGame.Peek(() => later.ReadBehavior(new(TargetId: target)))?.Stock is { } stock ? stock.Units - stock.Reserved : 0;
        }
        foreach (string who in people)
        {
            acted[who] = acted.GetValueOrDefault(who) + 1;
            foreach (var level in later.ReadBehavior(new(who)).Levels ?? [])
                empty[(who, level.NeedId)] = level.Level == 0 ? empty.GetValueOrDefault((who, level.NeedId)) + 1 : 0;
            if (acted[who] < Long || empty.Where(n => n.Key.Who == who && n.Value >= Long).Select(n => n.Key.Need).ToArray() is not { Length: > 0 } lacks) continue;
            var mind = later.ReadAutonomy(new(who)).Actor!;
            if (mind.RetiredAt != null) continue;
            // Whoever has an order, a loan or a caravan has other rules, and whoever is asleep waits for the game to wake them.
            if (Busy(later, mind)) continue;
            if (!judged)
            {
                judged = true;
                Interlocked.Increment(ref Judged);
            }
            string[] levels = [.. later.ReadBehavior(new(who)).Levels!.Select(l => l.NeedId)];
            var within = new HashSet<string>(StringComparer.Ordinal) { mind.Place };
            for (var open = new Queue<string>(within); open.TryDequeue(out string? here);)
                foreach (string next in ways.GetValueOrDefault(here) ?? []) if (ways.ContainsKey(next) && !closed.Contains((here, next)) && within.Add(next)) open.Enqueue(next);
            foreach (string place in within)
                foreach (string target in targets.GetValueOrDefault(place) ?? [])
                    if (StoryGame.Peek(() => later.ReadBehavior(new(TargetId: target)))?.Stock is { } stock)
                        foreach (var rule in actions.Values)
                            Require(rule.ResourceId != stock.ResourceId || rule.Units > left[target].AsSpan(Math.Max(0, passed + 1 - Long)..(passed + 1)).ToArray().Min() || rule.AgreementOnly == true || rule.Discretionary == true || rule.RequiredTag != null || tried.Contains(rule.ResourceId) ||
                                !rule.Effects.Any(e => e.Delta > 0 && lacks.Contains(e.NeedId)) || rule.Effects.Any(e => e.Delta < 0 || !levels.Contains(e.NeedId)),
                                "somebody does", () => $"{who} at {mind.Place} could do {rule.ActionId} with {target} at {place}. {System.Text.Json.JsonSerializer.Serialize(mind, EngineSession.Json)}");
        }
    }

    // Shifts and lessons only take the tick they happen in, so after the story nobody has other work except on the road.
    private bool Busy(EngineSession later, Mind mind) => mind.Step?.Work != null || mind.WaitsAt != null || onTheRoad.Contains(mind.Profile.ActorId) ||
        mind.Choice?.Reason is "order" or "returnAsset" or "awaitDeparture" || mind.Choice?.Reason.StartsWith("blocked", StringComparison.Ordinal) == true ||
        StoryGame.Peek(() => later.SustainedActivityStatus(new(mind.Profile.ActorId)))?.Active.Length > 0;
}
