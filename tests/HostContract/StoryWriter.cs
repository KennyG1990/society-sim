#nullable enable
using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Makes up a world from a number, and then what happens in it. Some steps are written out here. The rest is made up for any command there is,
/// from the names and types of what it takes. So a new command turns up in the stories without anyone adding it.
/// </summary>
internal sealed partial class StoryWriter
{
    private static readonly JsonNamingPolicy Camel = JsonNamingPolicy.CamelCase;
    // These don't take one record, or the method isn't called like the command.
    private static readonly Dictionary<string, Type?> Others = new(StringComparer.Ordinal)
    {
        ["socialStatus"] = typeof(SocialQuery), ["socialVeracity"] = typeof(VeracityQuery), ["socialTellable"] = typeof(SocialTellableQuery),
        ["declareAction"] = typeof(CoalitionActionRequest), ["cooperationStatus"] = typeof(MindQuery), ["institutionStatus"] = typeof(CivicQuery),
        ["studyStatus"] = typeof(Inquiry), ["behaviorStatus"] = typeof(BehaviorQuery), ["helpIntent"] = typeof(HelpQuery), ["autonomyStatus"] = typeof(MindQuery),
        ["autonomyStatuses"] = typeof(AutonomyBatchQuery), ["behaviorStatuses"] = typeof(BehaviorBatchQuery), ["executionStatus"] = typeof(MindQuery),
        ["resolveActor"] = typeof(ActorLookup), ["registerActor"] = typeof(OnlyActor), ["recall"] = typeof(OnlyActor), ["recallSummaries"] = typeof(OnlyActor),
        ["balance"] = typeof(OnlyAccount), ["reviewReport"] = typeof(OnlyReport), ["contextStatus"] = typeof(OnlyTicket),
        ["tradeStatus"] = null, ["behaviorDefinitions"] = null, ["workdayStatus"] = null, ["sessionStats"] = null, ["limitStatus"] = null, ["deltaFeedStatus"] = null, ["endDeltaFeed"] = null
    };
    private sealed record OnlyActor(string ActorId);
    private sealed record OnlyAccount(string AccountId);
    private sealed record OnlyReport(string ReportId);
    private sealed record OnlyTicket(string Ticket);

    private static readonly Dictionary<string, MethodInfo> Methods = typeof(EngineSession).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(m => m.GetParameters() is [{ ParameterType: { IsClass: true } type }, ..] && type != typeof(string)).GroupBy(m => Camel.ConvertName(m.Name)).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    /// <summary>What a command takes, or null if it takes nothing.</summary>
    internal static bool Knows(string op) => Others.ContainsKey(op) || Methods.ContainsKey(op);
    internal static Type? Takes(string op) => Others.TryGetValue(op, out var other) ? other : Methods.TryGetValue(op, out var method) ? method.GetParameters()[0].ParameterType : null;

    internal HostManifest Manifest { get; }
    internal string[] Ops { get; }
    internal string[] People => people;
    private readonly Random dice;
    private readonly int length;
    private readonly string[] people, places, needs, goods, actions, busy;
    // The names of everything the world has taken so far, by kind, to refer to it later.
    private readonly Dictionary<string, List<string>> used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> revisions = new(StringComparer.Ordinal);
    private readonly HashSet<string> names = new(StringComparer.Ordinal);
    private readonly string execution;
    private int roads;
    // In every third story, some people have to find out what things do for them. Their dice are their own, so the rest of the story stays the same.
    private readonly Random? strange;

    internal StoryWriter(int seed, int length = 120, string? encoding = null, string[]? modules = null, string? execution = null, string? with = null)
    {
        dice = new(seed);
        strange = seed % 3 == 0 ? new(seed ^ 770) : null;
        this.length = length;
        this.execution = execution ?? One(["sim", "sim", "host", "host", "mixed"]);
        modules ??= Modules(with);
        encoding ??= dice.Next(3) switch { 0 => null, 1 => "br1", _ => "br2" };
        string world = Name("world");
        var specs = ModuleCatalog.Describe();
        Manifest = new(1, world, Provides(modules), modules)
        {
            CheckpointEncoding = encoding,
            Compaction = encoding == "br2" ? Policy(modules) : null,
            // In every second one they weigh everything alike.
            Judgment = seed % 2 == 0 ? null : "exact"
        };
        Ops = [.. specs.Where(s => modules.Contains(s.Id)).SelectMany(s => s.Operations).Where(o => Others.ContainsKey(o) || Methods.ContainsKey(o)).Order(StringComparer.Ordinal)];
        // Most of a story is about one or two modules. If it were about all of them, nobody would ever get around to sending a caravan along a road they built.
        var about = specs.Where(s => modules.Contains(s.Id)).SelectMany(s => Enumerable.Repeat(s, s.Id is "identity" or "behavior" ? 1 : 3)).ToArray();
        busy = [.. Enumerable.Range(0, dice.Next(1, 3)).SelectMany(_ => One(about).Operations).Where(Ops.Contains).Distinct().Order(StringComparer.Ordinal)];
        string[] Several(string kind, int least, int most) => [.. Enumerable.Range(0, dice.Next(least, most + 1)).Select(_ => Name(kind))];
        people = Several("person", 2, 5);
        places = Several("place", 2, 7);
        needs = Several("need", 1, 3);
        goods = Several("good", 1, 3);
        actions = Several("action", 2, 5);
        Scenes();
    }

    /// <summary>What the game has to look after itself, because none of these modules does.</summary>
    internal static string[] Provides(string[] modules)
    {
        var here = ModuleCatalog.Describe().Where(s => modules.Contains(s.Id)).ToArray();
        return [.. here.SelectMany(s => s.Requires).Distinct().Where(r => !here.Any(s => s.Owns.Contains(r)))];
    }

    // A few modules, with everything they build on.
    private string[] Modules(string? with)
    {
        var specs = ModuleCatalog.Describe().ToDictionary(s => s.Id, StringComparer.Ordinal);
        var chosen = new HashSet<string>(StringComparer.Ordinal) { "identity" };
        if (dice.Next(6) > 0) chosen.Add("behavior");
        if (with is { Length: > 0 }) chosen.UnionWith([with, "behavior"]);
        for (int i = dice.Next(1, 5); i > 0; i--) chosen.Add(specs.Keys.Order(StringComparer.Ordinal).ElementAt(dice.Next(specs.Count)));
        // Caravans and crews can do without goods, but with them more can go wrong.
        if ((chosen.Contains("network") || chosen.Contains("skills")) && Often(70)) chosen.UnionWith(["economy", "commerce"]);
        for (int before = 0; before != chosen.Count;)
        {
            before = chosen.Count;
            foreach (string id in chosen.ToArray()) chosen.UnionWith(specs[id].RequiresModules ?? []);
        }
        return [.. chosen.Order(StringComparer.Ordinal)];
    }

    private CompactionPolicy Policy(string[] modules) => (dice.Next(2) == 0 ? new CompactionPolicy(100_000) : new(dice.Next(0, 40))) with { RetainTrades = modules.Contains("commerce") && dice.Next(2) == 0 ? dice.Next(0, 30) : null };

    /// <summary>A new name whose order says nothing.</summary>
    private string Name(string kind)
    {
        while (true)
        {
            string name = kind + "-";
            for (int i = 0; i < 3; i++) name += "bdfgklmnprstvz"[dice.Next(14)] + "" + "aeiou"[dice.Next(5)];
            if (names.Add(name)) return name;
        }
    }

    private T One<T>(IReadOnlyList<T> from) => from[dice.Next(from.Count)];
    private bool Often(int percent) => dice.Next(100) < percent;

    internal IEnumerable<Step> Tell(StoryGame game)
    {
        foreach (var step in Start())
        {
            yield return step;
            if (game.Last?.Worked == true) Learn(step.Data, step.Op);
        }
        for (int i = 0; i < length; i++)
        {
            Step? step;
            int kind = dice.Next(100);
            // Time goes on if it does in the story, even if this is the world without it (#727).
            bool lives = Manifest.Enable.Contains("behavior");
            now = lives ? null : clock += dice.Next(0, 3);
            if (lives && kind < 25) step = Step.Of("advanceAutonomy", new { until = "@now+" + (Often(70) ? 1 : dice.Next(2, 25)), budget = Often(90) ? 512 : dice.Next(1, 5), batch = "@batch", sessionId = execution == "mixed" ? "@session" : null });
            else if (game.Lives && execution != "sim" && kind < 45 && people.FirstOrDefault(p => Waits(game, p)) is { } who) step = execution == "host" ? Step.Of("respondAutonomy", new { actorId = who, token = "@token", success = Often(85), work = Work(MindOf(game, who)) })
                    : Step.Of("respondExecution", new { sessionId = "@session", actorId = who, revision = MindOf(game, who)?.Owner?.Revision ?? 0, token = "@token", success = Often(85), work = Work(MindOf(game, who)) });
            else step = kind < 75 && scenes.Length > 0 ? Scene(game) : null;
            step ??= Wild(One(busy.Length > 0 && Often(80) ? busy : Ops));
            if (Often(12)) step = Broken(step);
            yield return step;
            if (game.Last?.Worked == true) Learn(step.Data, step.Op);
        }
    }

    private bool Waits(StoryGame game, string who) => MindOf(game, who)?.Waiting == true;

    // What the game saw them do for an order.
    private static WorkProof? Work(Mind? mind) => mind?.Step?.Work is { } work ? new(work.OrderId, work.SubjectId, work.Quantity, work.Output, mind.Place, "guild") : null;

    private IEnumerable<Step> Start()
    {
        foreach (string who in people) yield return Step.Of("bindActor", new ActorBinding("host-" + who, who, "person", Affiliations: Often(50) ? [One(["north", "south"])] : null, Capabilities: ["witness", "paidWork", "shopMeals"]));
        if (Manifest.Enable.Contains("memory")) foreach (string who in people) yield return Step.Of("registerActor", new OnlyActor(who));
        if (Manifest.Enable.Contains("economy"))
            foreach (string who in people) yield return Step.Of("openAccount", new OpeningBalance(who, "coin", dice.Next(0, 500)));
        if (!Manifest.Enable.Contains("behavior"))
        {
            now = clock;
            foreach (var step in Founding()) yield return step;
            yield break;
        }
        // In some worlds many needs are equally urgent, and then something else has to decide.
        bool alike = Often(40);
        foreach (string need in needs) yield return Step.Of("defineNeed", new NeedRule(need, One([10, 100]), dice.Next(0, 4), alike ? 1 : dice.Next(1, 3)));
        foreach (string good in goods) yield return Step.Of("defineResource", new ResourceRule(good, 1_000) { Looks = strange?.Next(3) switch { 0 => ["red", "round"], 1 => ["red"], _ => null } });
        foreach (string action in actions)
        {
            // Some things people only do because they've agreed on it.
            bool agreed = Often(25);
            string good = One(goods);
            (agreed ? duties : works).Add((action, good));
            yield return Step.Of("defineAction", new ActionRule(action, 1, good, dice.Next(1, 4), dice.Next(1, 4), Does(One(needs), dice.Next(1, 60)), Cost: dice.Next(0, 3)) { AgreementOnly = agreed ? true : null });
            NeedEffect[] Does(string need, int gives) => (agreed ? null : strange?.Next(6)) switch { 0 => [], 1 => [new(need, -gives)], _ => [new(need, gives)] };
        }
        var ways = places.ToDictionary(p => p, _ => new HashSet<string>(StringComparer.Ordinal));
        for (int i = 1; i < places.Length; i++) Join(places[i], places[dice.Next(i)]);
        for (int i = dice.Next(3); i > 0; i--) Join(One(places), One(places));
        void Join(string a, string b)
        {
            if (a == b) return;
            ways[a].Add(b);
            if (Often(95)) ways[b].Add(a);
        }
        var targets = places.ToDictionary(p => p, _ => Enumerable.Range(0, dice.Next(0, 3)).Select(_ => Name("target")).ToArray());
        foreach (string target in targets.Values.SelectMany(t => t))
        {
            wares.Add((target, One(goods)));
            yield return Step.Of("supplyTarget", new Supply(target, wares[^1].Good, dice.Next(1, 200), 1));
        }
        yield return Step.Of("setupAutonomy", new Habitat([.. places.Order(StringComparer.Ordinal).Select(p => new Site(p, [.. ways[p].Order(StringComparer.Ordinal)], targets[p]) { Sheltered = Often(20) ? true : null })],
            Execution: execution, Retention: One([5, 20, 100])));
        foreach (string a in places)
            foreach (string b in ways[a].Order(StringComparer.Ordinal).Where(_ => Often(40)))
                yield return Step.Of("reviseHabitat", new HabitatChange(++roads, "connect", a, b, dice.Next(1, 6)));
        foreach (string who in people)
        {
            foreach (string need in needs.Where(_ => Often(90))) yield return Step.Of("addNeed", new InitialNeed(who, need, alike ? One([0, 5, 100]) : dice.Next(0, 101)));
            // Whoever has free time gets by with less, otherwise there's always something more urgent.
            var free = Often(50) ? new DiscretionaryPolicy(true, dice.Next(1, 9), dice.Next(1, 9), AllowExplore: Often(30)) { CompanyWeight = Often(70) ? dice.Next(0, 201) : null } : null;
            yield return Step.Of("enrollActor", new Enrollment(who, One(places), free == null ? dice.Next(30, 101) : dice.Next(1, 40), dice.Next(0, 101), Often(50)) { Discretionary = free, Learns = strange?.Next(2) == 0 ? true : null });
            if (strange?.Next(3) == 0) yield return Step.Of("setInclination", new InclinationUpdate(who, "red", strange.Next(-100, 101), 1, 0, "game"));
        }
        foreach (var step in Founding()) yield return step;
    }

    private void Learn(JsonNode? node, string where)
    {
        if (node is JsonArray list) foreach (var item in list) Learn(item, where);
        if (node is not JsonObject row) return;
        foreach (var (field, value) in row)
        {
            if (value is not JsonValue v) { Learn(value, where + "." + field); continue; }
            if (v.TryGetValue(out string? text) && names.Contains(text))
            {
                string kind = text[..text.IndexOf('-')];
                if (!used.TryGetValue(kind, out var known)) used[kind] = known = [];
                if (!known.Contains(text)) known.Add(text);
            }
            else if (field.EndsWith("evision", StringComparison.Ordinal) && v.TryGetValue(out long number)) revisions[About(row, where)] = number;
        }
    }

    // What a revision counts: everything named beside it, except for the event that brings it.
    private static string About(JsonObject row, string where) => where + "|" + string.Join('|', row.Where(p => p.Key != "eventId" && p.Value is JsonValue v && v.GetValueKind() == JsonValueKind.String &&
        (p.Key.EndsWith("Id", StringComparison.Ordinal) || Ends(p.Key, "actor") || Ends(p.Key, "site"))).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (string)p.Value!));

    private long Next(JsonObject row, string where) => revisions.GetValueOrDefault(About(row, where)) + 1;

    // How much of what a command doesn't need is in it anyway.
    private int extras;

    /// <summary>A step for a command in which some fields have a certain value.</summary>
    private Step With(string op, object values)
    {
        var step = Wild(op);
        foreach (var p in values.GetType().GetProperties()) step.Data[p.Name] = JsonSerializer.SerializeToNode(p.GetValue(values), EngineSession.Json);
        return step;
    }

    /// <summary>A step for any command, with values that fit the names of its fields.</summary>
    private Step Wild(string op)
    {
        var type = Takes(op);
        extras = One([0, 10, 40, 80]);
        var row = type == null ? [] : Row(type, op);
        // What a place has of something is a count with a name of its own, and not a person.
        if (op == "reviseHabitat" && (string?)row["kind"] is "measure" or "unmeasure") (row["other"], row["value"]) = (One(Words["attribute"]), (string?)row["kind"] == "measure" ? dice.Next(0, 13) : null);
        // What one place is to another only goes with "relate". A rubric asks for it by the same few names.
        if (op == "reviseHabitat" && (string?)row["kind"] == "relate") (row["siteId"], row["other"], row["relation"], row["value"]) = (One(places), One(places), One(Words["relation"]), One([0, 1, 300, 1_000]));
        else if (op == "reviseHabitat") row.Remove("relation");
        return new(op, row);
    }

    // Without behavior there's no clock in the world, so the game has its own.
    private long clock;
    private long? now;

    private JsonNode When(int later) => now is { } tick ? tick + later : later == 0 ? "@now" : "@now" + later.ToString("+0;-0", System.Globalization.CultureInfo.InvariantCulture);

    private static readonly NullabilityInfoContext Nulls = new();

    private JsonObject Row(Type type, string where)
    {
        var row = new JsonObject();
        var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var given = constructor.GetParameters();
        foreach (var p in given)
            if (!p.HasDefaultValue || Often(extras)) Put(p.Name!, p.ParameterType, p.HasDefaultValue);
        foreach (var p in type.GetProperties().Where(p => p.CanWrite && p.SetMethod!.IsPublic && given.All(g => !g.Name!.Equals(p.Name, StringComparison.OrdinalIgnoreCase))))
            if (Attribute.IsDefined(p, typeof(System.Runtime.CompilerServices.RequiredMemberAttribute)) || Often(extras / 3)) Put(p.Name, p.PropertyType, true);
        foreach (string revision in row.Select(p => p.Key).Where(k => k is "revision" or "expectedRevision").ToArray())
            if (where != "reviseHabitat" && Often(85)) row[revision] = Next(row, where) - (revision == "revision" ? 0 : 1);
        return row;

        void Put(string name, Type of, bool optional)
        {
            name = Camel.ConvertName(name);
            if (Value(name, Nullable.GetUnderlyingType(of) ?? of, where) is { } value) row[name] = value;
            else if (!optional) row[name] = null;
        }
    }

    private JsonNode? Value(string field, Type type, string where)
    {
        if (type == typeof(string)) return Text(field, where);
        if (type == typeof(bool)) return Often(field is "success" or "active" or "open" or "available" ? 85 : 50);
        if (type == typeof(long) || type == typeof(int)) return Number(field, where);
        if (type == typeof(decimal)) return dice.Next(0, 100);
        if (type.IsEnum || type == typeof(object) || type == typeof(JsonElement)) return null;
        if (type.IsArray)
        {
            var list = new JsonArray();
            for (int i = dice.Next(Often(80) ? 1 : 0, 4); i > 0; i--)
            {
                var value = Value(Singular(field), type.GetElementType()!, where);
                if (type.GetElementType() != typeof(string) || !list.Any(v => v!.ToJsonString() == value!.ToJsonString())) list.Add(value);
            }
            return list;
        }
        if (type.IsAssignableTo(typeof(IDictionary)))
        {
            var map = new JsonObject();
            var of = type.GetGenericArguments();
            for (int i = dice.Next(0, 3); i > 0; i--) map[(string)Text(field, where)!] = Value(field, of[1], where);
            return map;
        }
        return Row(type, where + "." + field);
    }

    private static string Singular(string field) => field.EndsWith("ies", StringComparison.Ordinal) ? field[..^3] + "y" : field.EndsWith('s') ? field[..^1] : field;
}
