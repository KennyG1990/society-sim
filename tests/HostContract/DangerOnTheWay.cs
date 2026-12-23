#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>
/// Danger on the way counts like danger at the destination. Whoever sets off goes through with it, and whoever doesn't
/// find it worth that stays where they are. Nobody goes in and straight back out (#458).
/// </summary>
internal static class DangerOnTheWayContract
{
    private const string Me = "w0";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    /// <summary>
    /// "a-b:3" is a road of three ticks both ways. Every place x has a sign (see-x) and a desk (desk-x), the pantries also have bread.
    /// Needs don't fall by themselves unless <paramref name="decay"/> says so, so what a trip is worth stays the same.
    /// </summary>
    private sealed class Land : IDisposable
    {
        internal EngineSession Game { get; private set; }
        internal readonly List<LifeEvent> Log = [];
        internal string Danger = "hall";
        internal long From = long.MaxValue, Until = long.MaxValue;
        private readonly HostManifest manifest;
        private readonly string slot;
        private readonly bool host;

        internal Land(string slot, string roads, string pantries = "attic", string start = "home", int food = 100, int decay = 0, string execution = "sim", string? encoding = null)
        {
            (this.slot, host) = (slot, execution == "host");
            manifest = new(1, "danger", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };
            var ways = roads.Split(' ').SelectMany(road =>
            {
                string[] parts = road.Split(':', '-');
                return new[] { (From: parts[0], To: parts[1], Ticks: int.Parse(parts[2])), (From: parts[1], To: parts[0], Ticks: int.Parse(parts[2])) };
            }).ToArray();
            string[] places = [.. ways.Select(w => w.From).Distinct().Order(StringComparer.Ordinal)];
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, decay));
            foreach (string need in new[] { "pay", "rest", "faith" }) Game.DefineNeed(new(need, 100, 0));
            foreach (string resource in new[] { "sign", "shift", "bread", "altar" }) Game.DefineResource(new(resource, 100_000));
            Game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
            Game.DefineAction(new("work", 1, "shift", 1, 2, [new("pay", 1)]));
            Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            Game.DefineAction(new("pray", 1, "altar", 1, 1, [new("faith", 60)]));
            string[] stocked = pantries.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (string place in places)
            {
                Game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
                Game.SupplyTarget(new("desk-" + place, "shift", 90_000, 1));
                if (stocked.Contains(place)) Game.SupplyTarget(new("bread-" + place, "bread", 90_000, 1));
            }
            Game.SetupAutonomy(new([.. places.Select(p => new Site(p, [.. ways.Where(w => w.From == p).Select(w => w.To)],
                ["see-" + p, "desk-" + p, .. stocked.Contains(p) ? new[] { "bread-" + p } : []]))], Execution: execution, Retention: 5_000));
            foreach (var (from, to, ticks) in ways.Where(w => w.Ticks > 1)) Change("connect", from, to, ticks);
            Game.BindActor(new(Me, Me, "person"));
            Game.AddNeed(new(Me, "pay", 100));
            Game.AddNeed(new(Me, "food", food));
            Game.EnrollActor(new(Me, start) { });
        }

        private int revision;
        internal void Change(string kind, string site, string? other = null, int ticks = 1) =>
            Require(Game.ReviseHabitat(other == null ? new(++revision, kind, site) : new(++revision, kind, site, other, ticks)), $"Setup: {kind} {site}.");

        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Mind => Game.ReadAutonomy(new(Me)).Actor!;
        internal bool Did(string kind, string place) => Log.Any(e => e.ActorId == Me && e.Kind == kind && e.SiteId == place);
        internal long? Done(string id) => Mind.Goals!.Single(g => g.Rule.GoalId == id).Fulfilled;

        internal void To(long tick, bool reopen = false, bool jump = false)
        {
            while (Now < tick)
            {
                bool caughtUp;
                do
                {
                    var now = Game.AdvanceAutonomy(new(jump ? tick : Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1));
                    Log.AddRange(now.Events);
                    caughtUp = now.CaughtUp;
                    if (!host || Mind is not { Waiting: true, Step: { } step } m) continue;
                    Game.RespondAutonomy(new(Me, step.Token, true) { Work = step.Work == null ? null : new("coat-order", "coat", 1, "whole", "attic", "guild"),
                        Asset = step.Asset == null ? null : new("kit", Me, "keeper", "attic", "good", "guild", 1, PossessionConfirmed: true) });
                    if (step.Destination != m.Place) Log.Add(new(Me, Now, "arrived", step.Destination));
                } while (!caughtUp);
                if (!reopen) continue;
                Game.Save();
                Game.Dispose();
                Game = EngineSession.Connect(manifest, slot);
            }
        }

        internal void Commit(string id, int importance, string? place, bool lead = false, string action = "work", int ticks = 5_000, long wait = 0)
        {
            string target = place == null ? "ghost" : (action == "look" ? "see-" : "desk-") + place;
            Require(Game.SetCommitment(new(Me, id, "guild", 1, action, Now + wait, Now + wait + ticks, importance, target)), $"Setup: {id}.");
            if (lead) Require(Game.ReportDirection(new(Me, id, 1, 1, Now, Now + wait + ticks + 1_000, place!, target, "guild", "observed")), $"Setup: the way to {id}.");
        }

        /// <summary>Sends them to each of these places, so that they remember it, and waits until they are back home.</summary>
        internal Land Learn(params string[] places)
        {
            foreach (string place in places)
            {
                string id = $"see-{place}-{Now}";
                Commit(id, 100, place, lead: true, action: "look");
                for (int i = 0; i < 300 && Done(id) == null; i++) To(Now + 1);
                Require(Mind.Sightings.Any(s => s.SiteId == place), $"Setup: they never saw {place}. {this}");
            }
            for (int i = 0; i < 300 && Mind is not { Place: "home", Step: null }; i++) To(Now + 1);
            Require(Mind is { Place: "home", Step: null }, $"Setup: they didn't come home. {this}");
            Log.Clear();
            return this;
        }

        internal void Report(int severity, long ticks, bool global = false, string? place = null, string id = "fire")
        {
            Danger = place ?? Danger;
            (From, Until) = (Now, Now + ticks);
            Require(Game.ReportHazard(global ? new(id, "global", severity, "storm", Now, Until, 1, "sky")
                : new(id, "site", severity, "fire", Now, Until, 1, "watch", [Danger])), "Setup: danger.");
        }

        /// <summary>Ticks at which they were at the dangerous place while it was dangerous.</summary>
        internal int Entered => Log.Count(e => e.ActorId == Me && e.Kind == "arrived" && e.SiteId == Danger && e.Tick > From && e.Tick < Until);

        /// <summary>They went into the danger and came straight back out where they came from.</summary>
        internal string? TurnedBack(string start)
        {
            string at = start, before = "";
            foreach (var e in Log.Where(e => e.ActorId == Me))
            {
                if (e.Kind != "arrived") { if (e.Step == null && e.Kind != "idle" && e.SiteId == at && at == Danger) before = ""; continue; }
                if (at == Danger && e.SiteId == before && e.Tick > From + 1 && e.Tick <= Until) return $"back at {e.SiteId} at {e.Tick}";
                (before, at) = (at, e.SiteId!);
            }
            return null;
        }

        public override string ToString() => string.Join(" ", Log.Where(e => e.Kind is not ("idle" or "awaiting") && e.ActorId == Me).Take(60).Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}{(e.Step == null ? "" : ">" + e.Step.Destination)}"));
        public void Dispose() => Game.Dispose();
    }

    private const string Row = "home-hall:1 hall-attic:1";

    /// <summary>Reasons to go to the attic. The hall is on the only way. Each says what they do there.</summary>
    private static readonly (string Name, bool Known, Action<Land> Give, Func<Land, bool> Reached)[] Reasons =
    [
        ("meal", true, w => w.Game.ReportNeedDelta(new("danger", "hungry", Me, "food", -60, w.Now, "host", "hungry")), w => w.Did("act", "attic")),
        ("looking for a meal", false, w => w.Game.ReportNeedDelta(new("danger", "hungry", Me, "food", -60, w.Now, "host", "hungry")), w => w.Did("act", "attic")),
        ("job", true, w => w.Commit("job", 50, "attic"), w => w.Done("job") != null),
        ("lead", false, w => w.Commit("job", 50, "attic", lead: true), w => w.Done("job") != null),
        ("looking for work", false, w => w.Commit("job", 50, "attic"), w => w.Done("job") != null),
        ("order", true, w => Order(w, "torn"), w => w.Did("operate", "attic")),
        ("delivery", true, w => Order(w, "whole"), w => w.Did("deliver", "attic")),
        ("ticket", true, Ticket, w => w.Did("operate", "attic")),
        ("loan", true, Loan, w => w.Did("returnAsset", "attic")),
        ("nap", true, Nap, w => w.Mind.Place == "attic" && w.Game.SustainedActivityStatus(new(Me)).Active.Length > 0),
    ];

    // Only people run by the game have goods in hand.
    private static string By(string name) => name is "order" or "delivery" or "ticket" or "loan" ? "host" : "sim";

    private static void Order(Land w, string condition)
    {
        w.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
        w.Game.ReportFacility(new(Me, "attic", "guild", 1, w.Now, true, true, []));
        w.Game.OpenOrder(new("coat-order", Me, "coat", 1, condition, "mending", 1, "whole", "attic", "guild", w.Now + 4_000, Importance: 50));
    }

    private static void Ticket(Land w)
    {
        w.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
        w.Game.ReportFacility(new(Me, "attic", "guild", 1, w.Now, true, true, []));
        Require(w.Game.PostShortageOrder(new("ticket", "coat-order", "coat", 1, "torn", "mending", 1, "whole", "attic", "guild", w.Now + 4_000, Importance: 50)), "Setup: ticket.");
    }

    private static void Loan(Land w)
    {
        w.Game.BindActor(new("house", "house", "institution"));
        w.Game.BindActor(new("keeper", "keeper", "person"));
        w.Game.AddNeed(new("keeper", "pay", 100));
        w.Game.EnrollActor(new("keeper", "attic"));
        w.Game.ReportFacility(new(Me, "attic", "guild", 1, w.Now, true, true, []));
        Require(w.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", w.Now, "home", "good", w.Now + 1, [new AssetReturnSite("attic")], ["keeper"], Importance: 50)), "Setup: loan.");
    }

    private static void Nap(Land w)
    {
        w.Game.DefineSustainedActivity(new("nap", 1, "attic", 1, 1, 60, [new("rest", 1)], Importance: 50));
        w.Game.AddNeed(new(Me, "rest", 40));
    }

    /// <summary>With each reason, at each severity: straight through or not at all. When it's over, everybody goes.</summary>
    private static void EveryReason(string root)
    {
        foreach (var (name, known, give, reached) in Reasons)
            foreach (bool global in known ? new[] { false, true } : [false])
            {
                bool? before = null;
                int worth = 0;
                foreach (int severity in new[] { 1, 10, 17, 18, 24, 25, 26, 40, 100 })
                {
                    string at = $"{name}, severity {severity}, everywhere {global}";
                    using var land = new Land(Path.Combine(root, $"{name}-{severity}-{global}.sim".Replace(' ', '-')), Row, execution: By(name));
                    if (known) land.Learn("hall", "attic"); else land.Learn("hall");
                    if (global) foreach (string roof in new[] { "home", "attic" }) land.Change("shelter", roof);
                    if (global) land.Learn("hall", "attic");
                    land.Report(severity, 60, global);
                    give(land);
                    land.To(land.Until - 1);
                    bool went = reached(land);
                    Require(land.TurnedBack("home") == null, $"{at}: {land.TurnedBack("home")}. {land}");
                    Require(land.Entered == 0 == !went, $"{at}: they go in and get there, or stay. {land}");
                    Require(before != false || !went, $"{at}: it wasn't worth less danger. {land}");
                    Require(severity != 1 || went, $"{at}: it's worth that. {land}");
                    Require(severity != 100 || !went, $"{at}: it isn't worth that. {land}");
                    if (went) worth = severity;
                    before = went;
                    land.To(land.Until + 20);
                    Require(reached(land), $"{at}: they must go when it's over. {land}");
                }
                // A meal raises food from 40 to 100, so it's worth 60 times 60, less the way. Severity counts 200 times.
                Require(!name.Contains("meal") || worth == 17, $"{name}: they go up to severity {worth}.");
            }
    }

    private static void Around(string root)
    {
        // A longer way that they know to be safe is better than any danger, whatever takes them there.
        foreach (var (name, _, give, reached) in Reasons.Where(r => r.Known))
            foreach (int severity in new[] { 1, 100 })
            {
                using var land = new Land(Path.Combine(root, $"around-{name}-{severity}.sim"), Row + " home-lane:3 lane-attic:4", execution: By(name));
                land.Learn("hall", "attic", "lane");
                land.Report(severity, 60);
                give(land);
                land.To(land.Until - 1);
                Require(reached(land) && land.Entered == 0 && land.Did("arrived", "lane"), $"{name}, severity {severity}: they take the safe way. {land}");
            }
        // The danger counts at every place they pass. One bad place is better than two half as bad, and they stay on the way they chose.
        foreach (bool two in new[] { false, true })
        {
            using var land = new Land(Path.Combine(root, $"two-{two}.sim"), "home-hall:1 hall-attic:1 home-bog:1 bog-moor:1 moor-attic:1");
            land.Learn("hall", "attic", "bog", "moor");
            Require(land.Game.ReportHazard(new("mud", "site", two ? 4 : 6, "mud", land.Now, land.Now + 60, 1, "watch", ["bog", "moor"])), "Setup: mud.");
            land.Report(10, 60);
            Reasons[0].Give(land);
            land.To(land.Until - 1);
            Require(land.Did("act", "attic") && land.Did("arrived", two ? "moor" : "hall") && !land.Did("arrived", two ? "hall" : "bog"), $"Twice {(two ? 4 : 6)} or once 10: {land}");
        }
    }

    private static void TooSlow(string root)
    {
        // The safe way takes too long for this job. Then the short one counts, if the job is worth it.
        foreach (var (severity, goes) in new[] { (1, true), (100, false) })
            foreach (bool lead in new[] { false, true })
            {
                using var land = new Land(Path.Combine(root, $"slow-{severity}-{lead}.sim"), Row + " home-lane:5 lane-attic:5");
                land.Learn("hall", "attic", "lane");
                land.Report(severity, 60);
                land.Commit("job", 50, "attic", lead, ticks: 8);
                land.To(land.Until - 1);
                Require(land.Done("job") != null == goes && land.Entered == (goes ? land.Log.Count(e => e.Kind == "arrived" && e.SiteId == "hall") : 0) &&
                    (goes || !land.Did("arrived", "hall")) && land.TurnedBack("home") == null, $"Severity {severity}, told {lead}: {land}");
                Require(!goes || land.Log.First(e => e.Kind == "arrived").SiteId == "hall", $"Severity {severity}, told {lead}: through the hall. {land}");
            }
    }

    private static void NoReason(string root)
    {
        // Going home and looking around for no good reason aren't worth any danger. They do both once it's over.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"home-{severity}.sim"), Row);
            land.Learn("hall", "attic");
            Reasons[0].Give(land);
            for (int i = 0; i < 20 && !land.Did("act", "attic"); i++) land.To(land.Now + 1);
            Require(land.Mind.Place == "attic", $"Setup: they eat. {land}");
            land.Log.Clear();
            land.Report(severity, 40);
            land.To(land.Until - 1);
            Require(land.Mind.Place == "attic" && land.Entered == 0, $"Home, severity {severity}: {land}");
            land.To(land.Until + 10);
            Require(land.Mind.Place == "home", $"Home, severity {severity}, when it's over: {land}");
        }
        foreach (int severity in new[] { 1, 100 })
        {
            // What they know isn't enough: a meal that costs more than it's worth.
            using var land = new Land(Path.Combine(root, $"faith-{severity}.sim"), Row + " hall-cave:1");
            land.Learn("hall");
            land.Game.DefineAction(new("chant", 1, "altar", 1, 1, [new("faith", 1)]) { });
            land.Game.AddNeed(new(Me, "faith", 74));
            land.Report(severity, 40);
            land.To(land.Until - 1);
            Require(land.TurnedBack("home") == null && (severity == 1 || land.Entered == 0), $"Looking around, severity {severity}: {land}");
        }
    }

    private static void InTheMiddle(string root)
    {
        // It starts while they are in there. If the trip isn't worth it, they leave by the nearest way and stay out. If it is, they go on.
        foreach (bool known in new[] { true, false })
            foreach (var (severity, goes) in new[] { (1, true), (17, true), (18, false), (100, false) })
            {
                using var land = new Land(Path.Combine(root, $"middle-{severity}-{known}.sim"), Row);
                if (known) land.Learn("hall", "attic"); else land.Learn("hall");
                Reasons[0].Give(land);
                for (int i = 0; i < 20 && !land.Did("arrived", "hall"); i++) land.To(land.Now + 1);
                Require(land.Mind.Place == "hall", $"Setup: they are on their way. {land}");
                land.Log.Clear();
                land.Report(severity, 40);
                land.To(land.Until - 1);
                Require(land.Did("act", "attic") == (goes || land.Did("arrived", "attic")) && land.Entered == 0, $"Severity {severity}, knows it {known}: {land}");
                Require(goes || land.Log.Count(e => e.Kind == "arrived") == 1, $"Severity {severity}, knows it {known}: out once. {land}");
            }
    }

    private static void Hungrier(string root)
    {
        // Food falls by one per tick. They wait until it's worth the danger, go through once for each meal and look in four rooms without turning around.
        foreach (int severity in new[] { 1, 10, 40, 49 })
        {
            using var land = new Land(Path.Combine(root, $"rooms-{severity}.sim"), "home-hall:1 hall-a:1 hall-b:1 hall-c:1 hall-d:1", "d", food: 70, decay: 1);
            land.To(3);
            land.Report(severity, 10_000);
            land.To(300);
            Require(land.Log.Count(e => e.Kind == "act") >= 8 && land.TurnedBack("home") == null && land.Entered <= 8, $"Four rooms, severity {severity}: {land.Entered} times, {land}");
        }
        // No need is worth that much. They stay out.
        using var worst = new Land(Path.Combine(root, "rooms-100.sim"), "home-hall:1 hall-a:1 hall-b:1 hall-c:1 hall-d:1", "d", food: 70, decay: 1);
        worst.To(3);
        worst.Report(100, 10_000);
        worst.To(300);
        Require(worst.Entered <= 1 && worst.TurnedBack("home") == null, $"Four rooms, severity 100: {worst.Entered} times, {worst}");
    }

    private static void RandomMaps(string root)
    {
        // Any map with any dangers, some of it known. Only one need, so nothing else can make them change their mind on the way.
        int passed = 0, stayed = 0;
        Parallel.For(0, 300, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var random = new Random(seed);
            string[] places = ["home", .. "abcdefgh"[..random.Next(4, 9)].Select(c => c.ToString())];
            var roads = new Dictionary<(int, int), int>();
            for (int i = 1; i < places.Length; i++) roads[(random.Next(i), i)] = random.Next(1, 4);
            for (int i = random.Next(4); i > 0; i--)
            {
                int a = random.Next(places.Length), b = random.Next(places.Length);
                if (a < b) roads.TryAdd((a, b), random.Next(1, 4));
            }
            string pantries = string.Join(" ", places.Skip(1).Where(_ => random.Next(3) == 0).DefaultIfEmpty(places[^1]));
            using var land = new Land(Path.Combine(root, $"random-{seed}.sim"), string.Join(" ", roads.Select(r => $"{places[r.Key.Item1]}-{places[r.Key.Item2]}:{r.Value}")), pantries, food: random.Next(30, 100), decay: 1);
            land.To(random.Next(1, 40));
            // They can be in the middle of a road or an action, so only what they set off for afterwards counts.
            var danger = new Dictionary<string, int>();
            foreach (string place in places.Where(_ => random.Next(3) == 0).DefaultIfEmpty(places[1]))
                Require(land.Game.ReportHazard(new("d-" + place, "site", danger[place] = random.Next(1, 55), "fire", land.Now, null, 1, "watch", [place])), "Setup: danger.");
            long from = land.Now + 8;
            land.To(land.Now + 200);
            string before = "", at = "";
            foreach (var e in land.Log.Where(e => e.Kind != "idle"))
            {
                if (e.Kind != "arrived") { if (e.Kind is "act" or "completed") before = ""; continue; }
                Require(!danger.ContainsKey(at) || e.SiteId != before || e.Tick <= from, $"Seed {seed}: in and out of {at} at {e.Tick}, {string.Join(" ", danger)}, bread at {pantries}, {string.Join(" ", roads)}: {land}");
                (before, at) = (at, e.SiteId!);
                if (danger.ContainsKey(at) && e.Tick > from) System.Threading.Interlocked.Increment(ref passed);
            }
            if (land.Mind.Step == null && land.Game.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!.Single(l => l.NeedId == "food").Level == 0) System.Threading.Interlocked.Increment(ref stayed);
        });
        Require(passed > 300 && stayed > 5, $"Setup: {passed} times in danger, {stayed} stayed out for good.");
    }

    private static void Same(string root)
    {
        // One call for everything or one per tick, saved and opened after every tick, run by the engine or the game: the same trip.
        foreach (string execution in new[] { "sim", "host" })
        {
            string Trip(string how, string? encoding = null)
            {
                using var land = new Land(Path.Combine(root, $"same-{execution}-{how}.sim"), "home-hall:1 hall-a:1 hall-b:1 hall-c:1 home-lane:2 lane-c:3", "c", food: 60, decay: 1, execution: execution, encoding: encoding);
                land.To(3);
                land.Report(20, 100);
                land.To(160, reopen: how is "plain" or "br2", jump: how == "jump" && execution == "sim");
                Require(land.TurnedBack("home") == null && land.Did("arrived", "c"), $"{execution}, {how}: {land}");
                return land.ToString();
            }
            string usual = Trip("steps");
            foreach (var (how, encoding) in new[] { ("jump", null), ("plain", null), ("br2", "br2") })
            {
                string trip = Trip(how, encoding);
                Require(trip == usual, $"{execution}, {how}: {trip}\n{usual}");
            }
        }
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("every reason", EveryReason), ("around", Around), ("too slow", TooSlow), ("no reason", NoReason), ("in the middle", InTheMiddle), ("hungrier", Hungrier), ("random maps", RandomMaps), ("same", Same)
    ];

    public static void Check(string directory)
    {
        Parallel.ForEach(Sections, new ParallelOptions { MaxDegreeOfParallelism = 4 }, section =>
        {
            string root = Path.Combine(directory, "danger-" + section.Name.Replace(' ', '-'));
            Directory.CreateDirectory(root);
            section.Run(root);
        });
        Console.WriteLine("PASS: #458 danger on the way counts");
    }
}
