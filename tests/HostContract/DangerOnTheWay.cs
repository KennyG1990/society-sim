#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>
/// Danger on the way counts like danger at the destination. Whoever sets off goes through with it, and whoever doesn't
/// find it worth that stays where they are. Nobody goes in and straight back out (#458).
/// </summary>
internal static partial class DangerOnTheWayContract
{
    private const string Me = "w0";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    /// <summary>
    /// "a-b:3" is a road of three ticks both ways, "a>b:3" only leads there. Every place x has a sign (see-x) and a desk (desk-x), the pantries
    /// also have bread. <paramref name="more"/> says what else is where: "toy-attic" is a toy in the attic.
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

        internal Land(string slot, string roads, string pantries = "attic", string start = "home", int food = 100, int decay = 0, string execution = "sim", string? encoding = null, string more = "", int retention = 5_000, bool forgetsStorms = false)
        {
            (this.slot, host) = (slot, execution == "host");
            manifest = new(1, "danger", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"])
            { Judgment = "exact",
                CheckpointEncoding = forgetsStorms ? "br2" : encoding, Compaction = forgetsStorms ? new CompactionPolicy(8, 8, 8) { RetainSettledHazards = 0 } : null
            };
            var ways = roads.Split(' ').SelectMany(road =>
            {
                string[] parts = road.Split(':', '-', '>');
                var there = (From: parts[0], To: parts[1], Ticks: int.Parse(parts[2]));
                return road.Contains('>') ? new[] { there } : [there, (there.To, there.From, there.Ticks)];
            }).ToArray();
            string[] places = [.. ways.SelectMany(w => new[] { w.From, w.To }).Distinct().Order(StringComparer.Ordinal)];
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, decay));
            foreach (string need in new[] { "pay", "rest", "faith", "joy" }) Game.DefineNeed(new(need, 100, 0));
            foreach (string need in new[] { "coin", "tea" }) Game.DefineNeed(new(need, 10, 0));
            foreach (string resource in new[] { "sign", "shift", "bread", "altar", "toy", "stall", "counter", "leaf", "sofa" }) Game.DefineResource(new(resource, 100_000));
            Game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
            Game.DefineAction(new("work", 1, "shift", 1, 2, [new("pay", 1)]));
            Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            Game.DefineAction(new("pray", 1, "altar", 1, 1, [new("faith", 60)]));
            Game.DefineAction(new("play", 1, "toy", 1, 1, [new("joy", 60)]));
            Game.DefineAction(new("brew", 1, "leaf", 1, 1, [new("tea", 10)]));
            // Earning only pays off for whoever wants to buy something. Nobody can buy anything before they have earned.
            Game.DefineAction(new("earn", 1, "stall", 1, 1, [new("coin", 4)], Cost: 100));
            Game.DefineAction(new("buy", 1, "counter", 1, 1, [new("coin", -6), new("food", 60)]));
            string[] stocked = pantries.Split(' ', StringSplitOptions.RemoveEmptyEntries), others = more.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (string place in places)
            {
                Game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
                Game.SupplyTarget(new("desk-" + place, "shift", 90_000, 1));
                if (stocked.Contains(place)) Game.SupplyTarget(new("bread-" + place, "bread", 90_000, 1));
            }
            foreach (string target in others) Game.SupplyTarget(new(target, target.Split('-')[0], 90_000, 1));
            Game.SetupAutonomy(new([.. places.Select(p => new Site(p, [.. ways.Where(w => w.From == p).Select(w => w.To)],
                ["see-" + p, "desk-" + p, .. stocked.Contains(p) ? new[] { "bread-" + p } : [], .. others.Where(t => t.EndsWith("-" + p))]))], Execution: execution, Retention: retention));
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
        internal int Level(string need) => Game.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!.Single(l => l.NeedId == need).Level;
        internal string? First => Log.FirstOrDefault(e => e.ActorId == Me && e.Kind == "arrived")?.SiteId;
        internal string Ticket => Game.ShortageStatus(new(Status: null)).Tickets.SingleOrDefault()?.Status ?? "gone";
        internal long? Done(string id) => Mind.Goals!.Single(g => g.Rule.GoalId == id).Fulfilled;

        /// <summary>The game doesn't let them walk straight to this place from the dangerous one.</summary>
        internal string? Refuse;

        internal void Damaged(string reason, Action<JsonNode> edit)
        {
            Game.Save();
            SaveEdits.Refuse(manifest, slot, reason, save => edit(save["behavior"]!["autonomy"]!["minds"]!.AsArray().Single(m => (string)m!["profile"]!["actorId"]! == Me)!));
        }

        /// <summary>Opens a copy of their save as an older version could have written it.</summary>
        internal void Older(Action<JsonNode> edit, Action<EngineSession> use)
        {
            Game.Save();
            SaveEdits.Open(manifest, slot, save => edit(save["behavior"]!["autonomy"]!["minds"]!.AsArray().Single(m => (string)m!["profile"]!["actorId"]! == Me)!), use);
        }

        /// <summary>They keep working on orders until the scene says otherwise.</summary>
        internal bool HoldWork;

        /// <summary>Whatever they do at this place, it fails.</summary>
        internal string? Broken;

        internal void To(long tick, bool reopen = false, bool jump = false)
        {
            while (Now < tick)
            {
                if (!Once(jump ? tick : Math.Min(tick, Now + 1))) return;
                if (reopen) Reopen();
            }
        }

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, slot);
        }

        /// <summary>Everything until this tick, which can be the current one. False if they're holding their work.</summary>
        internal bool Once(long until)
        {
            bool caughtUp;
            do
            {
                var now = Game.AdvanceAutonomy(new(until, 512, Game.ReadAutonomy(new()).Batch + 1));
                Log.AddRange(now.Events);
                caughtUp = now.CaughtUp;
                if (!host || Mind is not { Waiting: true, Step: { } step } m) continue;
                if (HoldWork && step.Work != null && step.Destination == m.Place) return false;
                if (m.Place == Broken && step.Destination == Broken) { Game.RespondAutonomy(new(Me, step.Token, false)); continue; }
                if (m.Place == Danger && step.Destination == Refuse) { Game.RespondAutonomy(new(Me, step.Token, false)); Change("disconnect", Danger, Refuse); continue; }
                Game.RespondAutonomy(new(Me, step.Token, true) { Work = step.Work is not { } work ? null : new(work.OrderId, work.SubjectId, work.Quantity, work.Output, m.Place, "guild"),
                    Asset = step.Asset == null ? null : new("kit", Me, "keeper", "attic", "good", "guild", 1, PossessionConfirmed: true) });
                if (step.Destination != m.Place) Log.Add(new(Me, Now, "arrived", step.Destination));
            } while (!caughtUp);
            return true;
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
                for (int i = 0; i < 600 && Done(id) == null; i++) To(Now + 1);
                Require(Mind.Sightings.Any(s => s.SiteId == place), $"Setup: they never saw {place}. {this}");
            }
            for (int i = 0; i < 300 && Mind is not { Place: "home", Step: null }; i++) To(Now + 1);
            Require(Mind is { Place: "home", Step: null }, $"Setup: they didn't come home. {this}");
            Log.Clear();
            return this;
        }

        /// <summary>They are busy at a place that isn't home, so they haven't decided what comes next.</summary>
        internal void Errand(string place)
        {
            Commit("errand", 50, place, ticks: 20);
            for (int i = 0; i < 20 && !Did("act", place); i++) To(Now + 1);
            Require(Mind is { Step.ActionId: "work" } && Mind.Place == place, $"Setup: at {place}. {this}");
            Log.Clear();
        }

        internal void Report(int severity, long ticks, bool global = false)
        {
            (From, Until) = (Now, Now + ticks);
            Require(Game.ReportHazard(global ? new("storm", "global", severity, "storm", Now, Until, 1, "sky")
                : new("fire", "site", severity, "fire", Now, Until, 1, "watch", [Danger])), "Setup: danger.");
        }

        /// <summary>Danger at other places as well, for as long as the first one.</summary>
        internal void Also(int severity, params string[] places) =>
            Require(Game.ReportHazard(new("mud", "site", severity, "mud", Now, Until, 1, "watch", places)), "Setup: more danger.");

        internal void Lose(string need, int amount) =>
            Require(Game.ReportNeedDelta(new("danger", $"less-{need}-{Now}", Me, need, -amount, Now, "host", "less")), $"Setup: less {need}.");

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
        ("goal", true, w => Goal(w, 80), w => w.Did("act", "attic")),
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
        Require(w.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", w.Now, w.Mind.Place, "good", w.Now + 1, [new AssetReturnSite("attic")], ["keeper"], Importance: 50)), "Setup: loan.");
    }

    /// <summary>They want more joy than they need.</summary>
    private static void Goal(Land w, int joy)
    {
        w.Game.AddNeed(new(Me, "joy", joy));
        Goal(w);
    }

    private static void Goal(Land w)
    {
        Require(w.Game.SetAmbition(new(Me, "joy", 1, w.Now + 4_000) { Rivals = [new("pay", w.Now + 4_000)] }), "Setup: a goal.");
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
                    using var land = new Land(Path.Combine(root, $"{name}-{severity}-{global}.sim".Replace(' ', '-')), Row, execution: By(name), more: "toy-attic");
                    if (known) land.Learn("hall", "attic"); else land.Learn("hall");
                    if (global) foreach (string roof in new[] { "home", "attic" }) land.Change("shelter", roof);
                    if (global) land.Learn("hall", "attic");
                    land.Report(severity, 60, global);
                    give(land);
                    land.To(land.Until - 1);
                    bool went = reached(land);
                    Require(land.TurnedBack("home") == null, $"{at}: {land.TurnedBack("home")}. {land}");
                    Require(land.Entered == 0 == !went, $"{at}: they go in and get there, or stay. {land}");
                    // Whoever wouldn't go leaves it to somebody else.
                    Require(name != "ticket" || land.Ticket == "open" == !went, $"{at}: the ticket is {land.Ticket}. {land}");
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
                using var land = new Land(Path.Combine(root, $"around-{name}-{severity}.sim"), Row + " home-lane:3 lane-attic:4", execution: By(name), more: "toy-attic");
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
            land.Report(10, 60);
            land.Also(two ? 4 : 6, "bog", "moor");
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
        // Going home for no good reason isn't worth any danger. They do it once it's over.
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
    }

    private static void Edge(string root)
    {
        // It has to be worth more than the danger, less the way. 47 less food than they could have is worth 2,209 and the way costs 9. Looking for
        // something to eat is worth 2,401 with 49 less, and the way costs 2. Having no tea left makes them bolder, but not blind.
        foreach (var (name, roads, food, tea, severity, goes) in new[]
        {
            ("meal", "home-hall:1 hall-attic:8", 53, false, 10, true), ("meal", "home-hall:1 hall-attic:8", 53, false, 11, false),
            ("looking", Row, 51, false, 11, true), ("looking", Row, 51, false, 12, false),
            ("no tea", Row, 51, true, 11, true), ("no tea", Row, 51, true, 12, false),
        })
        {
            using var land = new Land(Path.Combine(root, $"edge-{name}-{severity}.sim"), roads);
            if (name == "meal") land.Learn("hall", "attic"); else land.Learn("hall");
            land.Report(severity, 60);
            land.Lose("food", 100 - food);
            if (tea) land.Game.AddNeed(new(Me, "tea", 0));
            land.To(land.Until - 1);
            Require(land.Did("act", "attic") == goes && land.Entered == 0 == !goes, $"{name}, severity {severity}: {land}");
        }
    }

    private static void Inside(string root)
    {
        // They are in the hall when it starts there. If the attic isn't worth staying for, they leave by the nearest way, even though the attic is safe.
        foreach (string name in new[] { "meal", "looking", "nothing left" })
            foreach (bool goes in new[] { true, false })
            {
                using var land = new Land(Path.Combine(root, $"inside-{name}-{goes}.sim".Replace(' ', '-')), "home-hall:1 hall-attic:4");
                if (name == "meal") land.Learn("hall", "attic"); else land.Learn("hall");
                land.Errand("hall");
                land.Lose("food", name == "nothing left" ? 100 : 60);
                // Food is worth 3,600, or 10,000 when there is none left. That's as much as the danger, but the way costs something too.
                land.Report((name == "nothing left" ? 50 : 18) - (goes ? 1 : 0), 40);
                land.To(land.Until - 1);
                Require(land.First == (goes ? "attic" : "home") && land.Did("act", "attic") == goes && land.Entered == 0, $"{name}, worth it {goes}: {land}");
            }
    }

    private static void TwoSteps(string root)
    {
        // They have to earn something before they can buy a meal. That's worth a bit less than 3,500 altogether.
        const string shops = "stall-shop counter-attic";
        foreach (var (name, roads, more, seen, danger, also, severity, first) in new[]
        {
            // On the way to the stall, and on the way from there to the meal. They don't start what they won't finish.
            ("there", "home-hall:1 hall-shop:1 shop-attic:1", shops, "hall shop attic", 17, "", 0, "hall"),
            ("there", "home-hall:1 hall-shop:1 shop-attic:1", shops, "hall shop attic", 18, "", 0, null),
            ("then", "home-shop:1 shop-hall:1 hall-attic:1", shops, "shop hall attic", 17, "", 0, "shop"),
            ("then", "home-shop:1 shop-hall:1 hall-attic:1", shops, "shop hall attic", 18, "", 0, null),
            // The second way starts at the stall, not where they are now. From here the attic would be through the hall.
            ("from there", "home-hall:1 hall-attic:1 home-bog:1 bog-shop:1 shop-moor:1 moor-attic:1", shops, "hall attic bog shop moor", 18, "bog moor", 10, "bog"),
            // The nearer stall isn't worth it, but the other one is.
            ("other stall", "home-hall:1 hall-shop:1 shop>attic:1 home-lane:3 lane-far:3 far-attic:1", shops + " stall-far", "hall shop lane far attic", 18, "", 0, "lane"),
        })
        {
            using var land = new Land(Path.Combine(root, $"two-steps-{name}-{danger}.sim".Replace(' ', '-')), roads, "", more: more);
            land.Learn(seen.Split(' '));
            land.Report(danger, 60);
            if (also != "") land.Also(severity, also.Split(' '));
            land.Game.AddNeed(new(Me, "coin", 5));
            land.Lose("food", 60);
            land.To(land.Until - 1);
            Require(land.First == first && land.Did("act", "attic") == (first != null) && land.Log.Any(e => e.Kind == "act") == (first != null), $"{name}, severity {danger}: {land}");
            land.To(land.Until + 20);
            Require(land.Did("act", "attic"), $"{name}, severity {danger}, when it's over: {land}");
        }
    }

    private static void Elsewhere(string root)
    {
        // They know where there's food, but not how to get there safely. So they look for other food before they do something small.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"elsewhere-{severity}.sim"), Row + " home-barn:1", more: "altar-home");
            land.Learn("hall", "attic");
            land.Report(severity, 60);
            land.Lose("food", 60);
            land.Game.AddNeed(new(Me, "faith", 74));
            land.To(land.Until - 1);
            Require(land.First == (severity == 1 ? "hall" : "barn") && land.Did("act", "attic") == (severity == 1), $"Elsewhere, severity {severity}: {land}");
            Require(land.Did("act", "home"), $"Elsewhere, severity {severity}: they pray, too. {land}");
            Require(severity == 1 || land.Log.FindIndex(e => e.Kind == "arrived" && e.SiteId == "barn") < land.Log.FindIndex(e => e.Kind == "act"), $"Elsewhere: first the barn. {land}");
        }
    }

    private static void Later(string root)
    {
        // A job that isn't worth the danger keeps them from nothing. The chapel is too far away to be back in time.
        foreach (bool lead in new[] { false, true })
            foreach (int severity in new[] { 1, 100 })
            {
                using var land = new Land(Path.Combine(root, $"later-{lead}-{severity}.sim"), Row + " home-chapel:15", more: "altar-chapel");
                if (lead) land.Learn("hall", "chapel"); else land.Learn("hall", "attic", "chapel");
                land.Report(severity, 60);
                land.Commit("job", 50, "attic", lead, ticks: 5, wait: 20);
                land.Game.AddNeed(new(Me, "faith", 74));
                land.To(land.From + 30);
                Require(land.First == (severity == 1 ? "hall" : "chapel") && land.Done("job") != null == (severity == 1), $"Later, told {lead}, severity {severity}: {land}");
            }
        // The job is worth the danger, so it comes before the chapel. If they have to start it at once, they set off early and go on through the hall.
        // With the lane there is a safe way as well, but it takes too long.
        foreach (string lane in new[] { "", " home-lane:10 lane-attic:10" })
            foreach (int ticks in new[] { 2, 3, 5 })
            {
                using var land = new Land(Path.Combine(root, $"later-early-{lane.Length}-{ticks}.sim"), Row + " home-chapel:6" + lane, more: "altar-chapel");
                land.Learn(["hall", "attic", "chapel", .. lane == "" ? Array.Empty<string>() : ["lane"]]);
                land.Report(1, 60);
                land.Commit("job", 50, "attic", ticks: ticks, wait: 10);
                land.Game.AddNeed(new(Me, "faith", 74));
                land.To(land.Until - 1);
                Require(land.Done("job") != null && land.First == "hall" && land.TurnedBack("home") == null && land.Did("act", "chapel"), $"The job first, {ticks} ticks,{lane}: {land}");
            }
        // They set off through the hall to be on time. There they start thinking about a goal again, but that's no reason to turn back.
        // An order they can't work on now is no reason either.
        foreach (string hands in new[] { "empty", "thinking", "order" })
        {
            using var land = new Land(Path.Combine(root, $"later-{hands}.sim"), Row, more: "toy-home", execution: "host");
            land.Learn("hall", "attic");
            if (hands == "order")
            {
                land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
                land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "mending", 1, "whole", "attic", "guild", land.Now + 4_000, Importance: 50));
                land.Errand("hall");
            }
            land.Report(1, 60);
            if (hands == "thinking")
            {
                land.Game.AddNeed(new(Me, "joy", 80));
                land.Game.AddNeed(new(Me, "tea", 9));
                Require(land.Game.SetAmbition(new(Me, "tea", 1, land.Now + 4_000, Depth: 3, Budget: 3) { Rivals = [new("joy", land.Now + 4_000)] }), "Setup: a goal.");
            }
            land.Commit("job", 50, "attic", ticks: hands == "order" ? 10 : 2, wait: hands == "order" ? 2 : 10);
            land.To(land.Until - 1);
            Require(land.Done("job") != null && land.TurnedBack("home") == null && land.First == (hands == "order" ? "attic" : "hall"), $"The job, hands {hands}: {land}");
        }
        // From the yard they get to the job safely and in time. If they went home first, they would have to hurry through the hall.
        using (var land = new Land(Path.Combine(root, "later-home.sim"), Row + " home-yard:1 yard-attic:4"))
        {
            land.Learn("hall", "attic", "yard");
            land.Errand("yard");
            land.Report(1, 40);
            land.Commit("job", 50, "attic", ticks: 2, wait: 7);
            land.To(land.Until - 1);
            Require(land.Done("job") != null && land.Entered == 0 && land.First == "attic", $"Not home first: {land}");
        }
        // They were told about a job and don't know the attic. There's no time for the safe way.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"later-lead-{severity}.sim"), Row + " home-lane:5 lane-attic:5");
            land.Learn("hall", "lane");
            land.Report(severity, 60);
            land.Commit("job", 50, "attic", lead: true, ticks: 8);
            land.To(land.Until - 1);
            Require(land.Done("job") != null == (severity == 1) && land.Entered == (severity == 1 ? land.Log.Count(e => e.Kind == "arrived" && e.SiteId == "hall") : 0), $"Told, severity {severity}: {land}");
        }
        // The rest of the way gets shorter while they walk. In danger they go on and wait there. Without danger they wait where they are, because
        // there's no quick way back home.
        // If it's called off, a later job is no reason to go on now.
        foreach (string what in new[] { "shortcut", "shortcut, safe", "called off" })
        {
            using var land = new Land(Path.Combine(root, $"later-{what.Replace(' ', '-')}.sim"), what == "shortcut, safe" ? "home>hall:3 hall-attic:20 attic>home:12" : "home-hall:3 hall-attic:20");
            land.Learn("hall", "attic");
            if (what != "shortcut, safe") land.Report(5, 200);
            long opens = land.Now + 30;
            land.Commit("job", 50, "attic", ticks: 2, wait: 30);
            if (what == "called off") land.Commit("other", 50, "attic", ticks: 2, wait: 100);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way to the job, {what}. {land}");
            if (what == "called off") Require(land.Game.SetCommitment(land.Mind.Goals!.Single(g => g.Rule.GoalId == "job").Rule with { Revision = 2, Active = false }), "Setup: called off.");
            else land.Change("connect", "hall", "attic", 4);
            for (int i = 0; i < 30 && land.Log.Count(e => e.Kind == "arrived") < 2; i++) land.To(land.Now + 1);
            Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["hall", what == "called off" ? "home" : "attic"]) &&
                (what == "called off" || land.Log.Last(e => e.Kind == "arrived").Tick < opens == (what == "shortcut")), $"A job, {what}, opens at {opens}: {land}");
            land.To(land.Now + 110);
            Require(land.Done(what == "called off" ? "other" : "job") != null, $"A job, {what}, in the end: {land}");
        }
    }

    private static void Goals(string root)
    {
        // They want joy badly, but the toy isn't worth the fire. That doesn't keep them from eating at the barn.
        using (var land = new Land(Path.Combine(root, "goal-meal.sim"), Row + " home-barn:1", "barn", more: "toy-attic"))
        {
            land.Learn("hall", "attic", "barn");
            land.Report(100, 60);
            land.Lose("food", 60);
            Goal(land, 0);
            land.To(land.Until - 1);
            Require(land.Did("act", "barn") && land.Entered == 0, $"A goal and a meal: {land}");
            land.To(land.Until + 20);
            Require(land.Did("act", "attic"), $"A goal and a meal, when it's over: {land}");
        }
        // The goal takes two steps, and the danger is on the way to the second one.
        foreach (int severity in new[] { 2, 4 })
        {
            using var land = new Land(Path.Combine(root, $"goal-steps-{severity}.sim"), "home-shop:1 shop-hall:1 hall-attic:1", "", more: "stall-shop counter-attic");
            land.Learn("shop", "hall", "attic");
            land.Report(severity, 60);
            land.Game.AddNeed(new(Me, "coin", 5));
            land.Lose("food", 20);
            Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 4_000) { Rivals = [new("pay", land.Now + 4_000)] }), "Setup: a goal.");
            land.To(land.Until - 1);
            Require(land.Did("act", "shop") == (severity == 2) && land.Did("act", "attic") == (severity == 2), $"A goal in two steps, severity {severity}: {land} {System.Text.Json.JsonSerializer.Serialize(land.Mind.Search)} food {land.Level("food")} coin {land.Level("coin")}");
            land.To(land.Until + 20);
            Require(land.Did("act", "attic"), $"A goal in two steps, severity {severity}, when it's over: {land}");
        }
        // They are in the hall when it starts there. The toy isn't worth staying for, so they leave by the nearest way.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"goal-inside-{severity}.sim"), "home-hall:1 hall-attic:4", more: "toy-attic");
            land.Learn("hall", "attic");
            land.Game.AddNeed(new(Me, "joy", 80));
            land.Errand("hall");
            Goal(land);
            land.Report(severity, 40);
            land.To(land.Until - 1);
            Require(land.First == (severity == 1 ? "attic" : "home") && land.Did("act", "attic") == (severity == 1), $"A goal, and danger where they are, severity {severity}: {land}");
        }
        // It's dangerous everywhere, so they stay in the hall and think. When it gets better there, they start again with the best idea.
        foreach (int budget in new[] { 1, 5, 7, 8, 9 })
        {
            using var land = new Land(Path.Combine(root, $"goal-better-{budget}.sim"), "home-hall:1 hall-attic:4", more: "toy-attic");
            land.Learn("hall", "attic");
            land.Game.AddNeed(new(Me, "joy", 80));
            land.Errand("hall");
            land.Report(100, 60);
            land.Also(100, "home");
            Require(land.Game.ReportHazard(new("dust", "site", 1, "dust", land.Now, land.Until, 1, "watch", ["attic"])), "Setup: danger in the attic.");
            Require(land.Game.SetAmbition(new(Me, "joy", 1, land.Now + 4_000, Depth: 3, Budget: budget, Suggestion: "play") { Rivals = [new("pay", land.Now + 4_000)] }), "Setup: a goal.");
            land.To(land.Now + 5);
            Require(land.Mind.Place == "hall" && land.First == null, $"Setup: they stay in the hall. {land}");
            Require(land.Game.ReportHazard(new("fire", "site", 1, "fire", land.Now, land.Until, 2, "watch", ["hall"])), "Setup: less danger.");
            long better = land.Now;
            land.To(land.Now + 6);
            Require(land.First == "attic" && land.Log.First(e => e.Kind == "arrived").Tick == better + 4, $"Better with budget {budget}, at {better}: {land}");
        }
        // They won't get to the toy before they have nothing left to eat. The nearer meal isn't worth the fire even then.
        using (var land = new Land(Path.Combine(root, "goal-hungry.sim"), Row + " home-yard:12", decay: 1, more: "toy-yard"))
        {
            land.Learn("hall", "attic", "yard");
            land.Report(100, 60);
            land.Lose("food", land.Level("food") - 10);
            Goal(land, 0);
            land.To(land.Until - 1);
            Require(land.Did("act", "yard") && land.Entered == 0, $"A goal while they get hungry: {land}");
        }
        // Someone who learns the roads usually plans with the fastest way. In danger that isn't the one they take.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"goal-roads-{severity}.sim"), Row + " home-lane:3 lane-attic:4", more: "toy-attic");
            land.Learn("hall", "attic", "lane");
            Require(land.Game.SetRouteLearning(new(Me, 1, "roads")), "Setup: roads.");
            land.Report(severity, 60);
            Goal(land, 80);
            land.To(land.Until - 1);
            Require(land.Did("act", "attic") && land.Did("arrived", "lane") && land.Entered == 0, $"A goal the safe way, severity {severity}: {land}");
        }
        // They think it over a bit at a time. When the danger ends, they start again with the best idea.
        foreach (int ticks in new[] { 4, 9, 10, 11, 12 })
        {
            using var land = new Land(Path.Combine(root, $"goal-again-{ticks}.sim"), Row, more: "toy-attic");
            land.Learn("hall", "attic");
            land.Report(100, ticks);
            land.Game.AddNeed(new(Me, "joy", 80));
            Require(land.Game.SetAmbition(new(Me, "joy", 1, land.Now + 4_000, Depth: 3, Budget: 1, Suggestion: "play") { Rivals = [new("pay", land.Now + 4_000)] }), "Setup: a goal.");
            land.To(land.Until + 2);
            Require(land.First == "hall" && land.Entered == 0 && land.Log.First(e => e.Kind == "arrived").Tick == land.Until + 1, $"Again after {ticks}: {land}");
        }
    }

    /// <summary>A goal with a small budget: at every stop they start thinking again and don't finish at once.</summary>
    private static void Slowly(string root)
    {
        static void Think(Land w, int budget, string need = "joy", bool rivals = true, int importance = 2) =>
            Require(w.Game.SetAmbition(new(Me, need, 1, w.Now + 4_000, importance, Depth: 3, Budget: budget) { Rivals = rivals ? [new("pay", w.Now + 4_000)] : null }), "Setup: a goal.");

        foreach (int budget in new[] { 1, 2, 3, 4, 6, 9 })
        {
            using (var land = new Land(Path.Combine(root, $"slow-{budget}.sim"), Row, more: "toy-attic"))
            {
                land.Learn("hall", "attic");
                land.Report(1, 200);
                land.Game.AddNeed(new(Me, "joy", 80));
                Think(land, budget);
                land.To(land.Until - 1);
                Require(land.Did("act", "attic") && land.Entered == 1 && land.TurnedBack("home") == null, $"Slowly, budget {budget}: {land}");
            }
            // What they went in for takes a second step. The first one alone wouldn't be worth the way.
            using (var land = new Land(Path.Combine(root, $"slow-pair-{budget}.sim"), Row, "", more: "stall-attic counter-attic"))
            {
                land.Learn("hall", "attic");
                land.Report(2, 200);
                land.Game.AddNeed(new(Me, "coin", 5));
                land.Lose("food", 20);
                Think(land, budget, "food");
                land.To(land.Until - 1);
                Require(land.Log.Count(e => e.Kind == "act" && e.SiteId == "attic") > 1 && land.Entered == 1 && land.TurnedBack("home") == null, $"Slowly in two steps, budget {budget}: {land}");
            }
        }
        // Without rivals a goal only counts while they want something, and they never think on where they left off. On the way they get two more
        // things to think about, so they don't get to the toy any more.
        foreach (int budget in new[] { 9, 10 })
        {
            using var land = new Land(Path.Combine(root, $"slow-alone-{budget}.sim"), "home-hall:3 hall-attic:4", "", more: "toy-attic altar-hall leaf-hall");
            land.Learn("hall", "attic");
            land.Report(3, 100);
            land.Game.AddNeed(new(Me, "joy", 80));
            land.Game.AddNeed(new(Me, "faith", 100));
            land.Game.AddNeed(new(Me, "tea", 10));
            land.Lose("food", 60);
            Think(land, budget, rivals: false, importance: 5);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way, budget {budget}. {land} {land.Mind.Search}");
            land.Lose("faith", 1);
            land.Lose("tea", 1);
            land.To(land.Until - 1);
            Require(land.Did("act", "attic") && land.TurnedBack("home") == null, $"Slowly without rivals, budget {budget}: {land}");
        }
        // They look for something they know no place for: a meal, or a job. In danger they don't stop to think about their goal either.
        foreach (int budget in new[] { 1, 3 })
            foreach (string what in new[] { "meal", "job" })
            {
                using var land = new Land(Path.Combine(root, $"slow-{what}-{budget}.sim"), Row);
                land.Learn("hall");
                land.Report(5, 200);
                land.Game.AddNeed(new(Me, "joy", 80));
                Think(land, budget);
                if (what == "meal") land.Lose("food", 60);
                else land.Commit("job", 50, "attic");
                land.To(land.Until - 1);
                Require((what == "meal" ? land.Did("act", "attic") : land.Done("job") != null) && land.TurnedBack("home") == null, $"Slowly, looking for a {what}, budget {budget}: {land}");
            }
        // The road ahead is closed when they get there, but there's another one.
        using (var land = new Land(Path.Combine(root, "slow-closed.sim"), "home-hall:1 hall-lane:4 hall-attic:3 lane-attic:4", execution: "host", more: "toy-attic"))
        {
            land.Learn("hall", "lane", "attic");
            land.Report(1, 100);
            land.Game.AddNeed(new(Me, "joy", 80));
            Think(land, 1);
            land.Refuse = "attic";
            land.To(land.Until - 1);
            Require(land.Did("arrived", "lane") && land.Did("act", "attic") && land.TurnedBack("home") == null, $"Slowly, and the road is closed: {land}");
        }
        // They set off for the toy in the attic, and when they get to the hall there's one right there.
        using (var land = new Land(Path.Combine(root, "slow-luck.sim"), "home-hall:3 hall-attic:4", "", more: "toy-attic toy-hall"))
        {
            land.Game.ReconcileTarget(new("danger", "toy-hall", 0, 1, land.Now, "host", "none left"));
            land.Learn("hall", "attic");
            land.Report(3, 100);
            land.Game.AddNeed(new(Me, "joy", 80));
            land.Lose("food", 60);
            Think(land, 8, rivals: false, importance: 5);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way to the toy. {land}");
            land.Game.ReconcileTarget(new("danger", "toy-hall", 50, 2, land.Now, "host", "a new one"));
            land.To(land.Until - 1);
            Require(land.Did("act", "hall") && !land.Did("arrived", "attic"), $"Slowly, and a nearer toy turns up: {land}");
        }
        // Without danger they still stop at every place to think it over.
        using (var land = new Land(Path.Combine(root, "slow-safe.sim"), Row, more: "toy-attic"))
        {
            land.Learn("hall", "attic");
            land.Game.AddNeed(new(Me, "joy", 80));
            Think(land, 1);
            for (int i = 0; i < 60 && !land.Did("act", "attic"); i++) land.To(land.Now + 1);
            Require(land.Did("act", "attic") && land.Log.First(e => e.Kind == "arrived" && e.SiteId == "attic").Tick > land.Log.First(e => e.Kind == "arrived" && e.SiteId == "hall").Tick + 1, $"Slowly without danger: {land}");
        }
        // It gets worse while they are on the way there. Then it isn't worth it any more, even if they haven't thought it over.
        using (var land = new Land(Path.Combine(root, "slow-worse.sim"), "home-hall:3 hall-attic:6", more: "toy-attic"))
        {
            land.Learn("hall", "attic");
            land.Report(1, 100);
            land.Game.AddNeed(new(Me, "joy", 80));
            Think(land, 1);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way. {land}");
            Require(land.Game.ReportHazard(new("fire", "site", 100, "fire", land.Now, land.Until, 2, "watch", ["hall"])), "Setup: worse.");
            land.To(land.Until - 1);
            Require(!land.Did("arrived", "attic") && land.Entered == 1 && land.Mind.Place == "home", $"Slowly, and it gets worse: {land}");
        }
        // Things change while they are on the way there. If they get hungry, the bread at home comes first, but only if that's worth more. If they had
        // the time to think it over and it isn't worth it any more, they don't go on either.
        foreach (var (what, budget, onward) in new[] { ("starving", 1, false), ("peckish", 1, true), ("cured", 40, false) })
        {
            using var land = new Land(Path.Combine(root, $"slow-{what}.sim"), "home-hall:3 hall-attic:6", "home", more: "toy-attic");
            land.Learn("hall", "attic");
            land.Report(1, 100);
            land.Game.AddNeed(new(Me, "joy", 80));
            Think(land, budget, importance: 5);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way, {what}. {land}");
            if (what == "cured") Require(land.Game.ReportNeedDelta(new("danger", "cured", Me, "joy", 18, land.Now, "host", "a gift")), "Setup: cured.");
            else land.Lose("food", what == "starving" ? 80 : 30);
            for (int i = 0; i < 30 && land.Log.Count(e => e.Kind == "arrived") < 2; i++) land.To(land.Now + 1);
            Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["hall", onward ? "attic" : "home"]), $"Slowly, {what}: {land}");
        }
        // There are two toys. They go on to the one they set off for and play with it, even if the other one is safer by now and it could do with a clean.
        using (var land = new Land(Path.Combine(root, "slow-which.sim"), "home-hall:1 hall-lane:1 lane-attic:1 lane-cellar:2", more: "toy-attic toy-cellar"))
        {
            land.Game.DefineAction(new("clean", 1, "toy", 1, 1, [new("faith", 1)]));
            land.Learn("hall", "lane", "attic", "cellar");
            land.Report(1, 200);
            land.Game.AddNeed(new(Me, "joy", 80));
            land.Game.AddNeed(new(Me, "faith", 100));
            Think(land, 1);
            for (int i = 0; i < 100 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            land.Also(1, "lane", "attic");
            land.Lose("faith", 1);
            for (int i = 0; i < 100 && land.Level("joy") < 100; i++) land.To(land.Now + 1);
            Require(land.Log.Where(e => e.Kind is "arrived" or "completed").Select(e => e.SiteId).SequenceEqual(["hall", "lane", "attic", "attic"]) && land.Level("joy") == 100, $"Slowly, which toy: {land} {land.Level("joy")}");
        }
        // An appointment at home comes in while they are on the way there. They turn back if it's worth more and there's no time for both, to the
        // tick: they'd be back at the 19th, and can still start 2 ticks into the appointment. Only what they've run out of comes before it.
        foreach (var (what, importance, wait, need, onward) in new[] { ("no time for both", 50, 10, "joy", false), ("one tick too little", 50, 16, "joy", false), ("just enough time", 50, 17, "joy", true),
            ("plenty of time", 50, 40, "joy", true), ("less important", 5, 10, "joy", true), ("no coin left", 50, 10, "coin", true) })
        {
            using var land = new Land(Path.Combine(root, $"slow-asked-{wait}-{importance}-{need}.sim"), "home-hall:3 hall-attic:6", more: "toy-attic stall-attic");
            land.Learn("hall", "attic");
            land.Report(1, 100);
            land.Game.AddNeed(new(Me, need, need == "joy" ? 80 : 0));
            Think(land, 1, need, importance: need == "joy" ? 5 : 10);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way, {what}. {land}");
            land.Commit("asked", importance, "home", ticks: 4, wait: wait);
            land.To(land.Until - 1);
            Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).First(p => p != "hall") == (onward ? "attic" : "home") && land.Did("act", "attic") &&
                (onward && what != "plenty of time" || land.Done("asked") != null), $"Slowly, and an appointment comes in, {what}: {land}");
        }
        // They set off for a job, which is called off on the way. What they are still thinking about has nothing to do with that desk.
        using (var land = new Land(Path.Combine(root, "slow-job.sim"), "home-hall:3 hall-attic:6 home-yard:2", more: "toy-yard"))
        {
            land.Learn("hall", "attic", "yard");
            land.Report(1, 100);
            land.Commit("job", 100, "attic");
            land.Game.AddNeed(new(Me, "joy", 80));
            Think(land, 40);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall", NextAction: "work" }, $"Setup: on the way to the job. {land}");
            Require(land.Game.SetAmbition(new(Me, "joy", 2, land.Now + 4_000, Depth: 3, Budget: 1) { Rivals = [new("pay", land.Now + 4_000)] }), "Setup: slower.");
            Require(land.Game.SetCommitment(land.Mind.Goals!.Single(g => g.Rule.GoalId == "job").Rule with { Revision = 2, Active = false }), "Setup: called off.");
            land.To(land.Until - 1);
            Require(!land.Did("arrived", "attic") && land.Entered == 1 && land.Did("act", "yard"), $"Slowly, and the job is called off: {land}");
        }
    }

    private static void Orders(string root)
    {
        // Two pieces of work, one at the shop and one at the mill. There is a short and dangerous way to both, and a long and safe one.
        // They only hurry where they have to, unless that isn't enough.
        foreach (var (name, final, ticks, first, second) in new[]
        {
            ("no hurry", "pressed", 60, "lane", "path"), ("hurry to the mill", "pressed", 16, "lane", "gate"), ("hurry all the way", "pressed", 10, "hall", "gate"), ("hurry on the first leg for the second", "pressed", 11, "hall", "gate"),
            ("deliver", "sewn", 60, "lane", "path"), ("hurry to deliver", "sewn", 14, "lane", "gate"), ("hurry to deliver all the way", "sewn", 8, "hall", "gate"), ("hurry on the first leg to deliver", "sewn", 9, "hall", "gate"),
        })
            foreach (bool endpoints in new[] { false, true })
            {
                using var land = new Land(Path.Combine(root, $"order-{name}-{endpoints}.sim".Replace(' ', '-')),
                    "home-hall:1 hall-shop:1 home-lane:3 lane-shop:3 shop-gate:1 gate-mill:1 shop-path:10 path-mill:10", execution: "host");
                land.Learn("hall", "shop", "lane", "gate", "mill", "path");
                land.Game.DefineProcedure(new("coats", 1, final == "sewn" ? [new("sew", "torn", "sewn", 2, "needle")] : [new("sew", "torn", "sewn", 2, "needle"), new("press", "sewn", "pressed", 2, "iron")]));
                land.Game.ReportFacility(new(Me, "shop", "guild", 1, land.Now, true, true, ["needle"]));
                land.Game.ReportFacility(new(Me, "mill", "guild", 1, land.Now, true, true, ["iron"]));
                land.Report(1, 200);
                land.Also(1, "gate");
                land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "coats", 1, final, "mill", "guild", land.Now + ticks, Importance: 50) { Endpoints = endpoints ? [new("mill")] : null });
                land.To(land.From + ticks);
                string[] way = [.. land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId!)];
                Require(land.Did("deliver", "mill") && way.Take(4).SequenceEqual([first, "shop", second, "mill"]), $"{name}, endpoints {endpoints}: {land}");
            }
        // What they have to pick up is in the attic. The safe way there takes too long.
        foreach (var (severity, ticks, way) in new[] { (1, 60, "lane"), (1, 8, "hall"), (100, 8, null) })
        {
            using var land = new Land(Path.Combine(root, $"pickup-{severity}-{ticks}.sim"), Row + " home-lane:5 lane-attic:5", execution: "host");
            land.Learn("hall", "attic", "lane");
            LeftInTheAttic(land, "attic", ticks + 1);
            for (int i = 0; i < 3 && land.Ticket != "claimed"; i++) land.To(land.Now + 1);
            Require(land.Ticket == "claimed" && land.First == null, $"Setup: they took the ticket. {land}");
            land.Report(severity, 40);
            land.Game.ReportPickup(new("coat-order", Me, "coat", 1, "torn", "attic", "guild", land.Game.OrderStatus(new("coat-order")).Assignment, 1, 1, land.Now, 1, "ready"));
            land.To(land.Until - 1);
            Require(land.First == way && land.Did("deliver", "attic") == (way != null), $"Pick up, severity {severity}, {ticks} ticks: {land} {land.Ticket} {land.Mind.Choice} {System.Text.Json.JsonSerializer.Serialize(land.Game.OrderStatus(new("coat-order")))}");
        }
    }

    private static void Tickets(string root)
    {
        // Nobody takes a ticket that isn't worth the danger, whether or not they know the way there. It stays open for somebody else.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"ticket-far-{severity}.sim"), Row, execution: "host");
            land.Danger = "attic";
            land.Report(severity, 60);
            Ticket(land);
            land.To(land.From + 1);
            Require(land.Mind.Sightings.Length == 1 && land.Ticket == (severity == 1 ? "claimed" : "open"), $"A ticket for a place they never saw, severity {severity}: {land.Ticket}");
        }
        // Somebody left the coat in the attic. It has to go to the desk at home, which is safe.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"ticket-pickup-{severity}.sim"), Row, execution: "host");
            land.Learn("hall", "attic");
            LeftInTheAttic(land, "home", 4_000);
            land.Report(severity, 60);
            land.To(land.From + 1);
            Require(land.Ticket == (severity == 1 ? "claimed" : "open"), $"A coat in the attic, severity {severity}: {land.Ticket} {land}");
        }
        // They are having a quiet moment at home. Only a ticket they would take is a reason to stop.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"ticket-quiet-{severity}.sim"), Row, execution: "host", more: "sofa-home");
            land.Learn("hall", "attic");
            land.Game.DefineAction(new("rest", 1, "sofa", 4, 4, [new("joy", 12)]) { Discretionary = true, Divisible = true });
            land.Game.AddNeed(new(Me, "joy", 90));
            Require(land.Game.SetDiscretionaryPolicy(new(Me, 1, new(Enabled: true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100))), "Setup: quiet moments.");
            land.Report(severity, 60);
            land.Game.AdvanceAutonomy(new(land.Now + 1, 512, land.Game.ReadAutonomy(new()).Batch + 1));
            Require(land.Mind.Step?.ActionId == "rest", $"Setup: a quiet moment. {land.Mind.Step} {land.Mind.Choice}");
            Ticket(land);
            var status = land.Game.DiscretionaryStatus(new(Me)).Actors.Single();
            Require(status.HostInterruptSuggested == (severity == 1), $"A quiet moment, severity {severity}: {status.PreemptReason}");
        }
    }

    /// <summary>A keeper takes a ticket for a torn coat, leaves the coat in the attic and goes for good.</summary>
    private static void LeftInTheAttic(Land w, string destination, int ticks) => LeftBehind(w, "attic", destination, ticks);

    private static void LeftBehind(Land w, string place, string destination, int ticks, Operation[]? work = null, bool told = true, int importance = 50)
    {
        w.Game.BindActor(new("keeper", "keeper", "person"));
        w.Game.AddNeed(new("keeper", "pay", 100));
        w.Game.EnrollActor(new("keeper", place));
        w.Game.DefineProcedure(new("mending", 1, work ?? [new("sew", "torn", "whole", 2)]));
        w.Game.ReportFacility(new("keeper", place, "guild", 1, w.Now, true, true, []));
        if (told) foreach (string desk in new[] { "attic", "home", place }.Distinct()) w.Game.ReportFacility(new(Me, desk, "guild", 1, w.Now, true, true, []));
        Require(w.Game.PostShortageOrder(new("ticket", "coat-order", "coat", 1, "torn", "mending", 1, "whole", destination, "guild", w.Now + ticks, Importance: importance)) &&
            w.Game.ClaimShortageOrder(new("ticket", "keeper", "guild", 1, w.Now)), "Setup: the keeper takes it.");
        w.Game.DepositOrder(new("coat-order", "keeper", "coat", 1, "torn", place, "guild", w.Game.OrderStatus(new("coat-order")).Assignment, 1, w.Now, w.Now + 1, 1));
        Require(w.Game.ReleaseShortageOrder(new("ticket", "keeper", "guild", 2, w.Now, "left", SiteId: place, DepositRevision: 1)) && w.Ticket == "open", "Setup: the keeper leaves it.");
        Require(w.Game.RetireActor(new("danger", "gone", "keeper", 1, 0, w.Now, "retired")), "Setup: the keeper goes.");
    }

    private static void Naps(string root)
    {
        // Tired at home, with an order for the attic. If the order isn't worth the danger, it's no reason to stay awake or to get up.
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"nap-order-{severity}.sim"), Row, execution: "host");
            land.Learn("hall", "attic");
            Home(land);
            land.Report(severity, 60);
            Order(land, "torn");
            land.To(land.From + 1);
            Require(Asleep(land) == (severity == 100) && land.First == (severity == 100 ? null : "hall"), $"Tired with an order, severity {severity}: {land}");
        }
        foreach (int severity in new[] { 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"up-order-{severity}.sim"), Row, execution: "host");
            land.Learn("hall", "attic");
            Home(land);
            land.To(land.Now + 1);
            var nap = land.Game.SustainedActivityStatus(new(Me)).Active.Single();
            land.Game.ReportSustainedActivity(new("danger", "in", Me, nap.OccurrenceId, "nap", "entered", land.Now));
            land.Report(severity, 60);
            Order(land, "torn");
            land.To(land.Now + 2);
            var report = land.Game.ReportSustainedActivity(new("danger", "on", Me, nap.OccurrenceId, "nap", "occupied", land.Now, Elapsed: 2));
            Require((report.Decision, report.Reason) == (severity == 1 ? ("endEarly", "order") : ("continue", "continuing")), $"Asleep with an order, severity {severity}: {report.Decision} {report.Reason}");
        }
        // They want the toy in the attic even more than the job at the yard, but it isn't worth the fire. So they get up for the job.
        foreach (bool goal in new[] { false, true })
        {
            using var land = new Land(Path.Combine(root, $"up-goal-{goal}.sim"), Row + " home-yard:1", more: "toy-attic");
            land.Learn("hall", "attic", "yard");
            Home(land);
            land.Report(100, 60);
            if (goal) Goal(land, 0);
            for (int i = 0; i < 20 && !Asleep(land); i++) land.To(land.Now + 1);
            var nap = land.Game.SustainedActivityStatus(new(Me)).Active.Single();
            land.Game.ReportSustainedActivity(new("danger", "in", Me, nap.OccurrenceId, "nap", "entered", land.Now));
            land.Commit("job", 50, "yard", ticks: 10);
            land.To(land.Now + 2);
            var report = land.Game.ReportSustainedActivity(new("danger", "on", Me, nap.OccurrenceId, "nap", "occupied", land.Now, Elapsed: 2));
            Require((report.Decision, report.Reason) == ("endEarly", "obligation"), $"Asleep, with a goal {goal}: {report.Decision} {report.Reason}");
        }

        // They are tired and go through the hall for a nap in the attic. They also have a job at a place they don't know. From the hall it would be
        // safe to look for it in the barn, but that's no reason to give up the nap halfway.
        foreach (int severity in new[] { 30, 100 })
        {
            using var land = new Land(Path.Combine(root, $"nap-behind-{severity}.sim"), Row + " hall-barn:1");
            land.Learn("hall", "attic");
            land.Game.DefineSustainedActivity(new("nap", 1, "attic", 1, 1, 60, [new("rest", 1)], Importance: 50));
            land.Report(severity, 60);
            land.Game.AddNeed(new(Me, "rest", 10));
            land.Commit("ghost", 50, null, ticks: 50);
            land.To(land.From + 20);
            Require(land.Entered == (severity == 30 ? 1 : 0) && land.TurnedBack("home") == null && Asleep(land) == (severity == 30), $"A nap behind the danger, severity {severity}: {land}");
        }

        static bool Asleep(Land w) => w.Game.SustainedActivityStatus(new(Me)).Active.Length > 0;
        static void Home(Land w)
        {
            w.Game.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 60, [new("rest", 1)], Importance: 40));
            w.Game.AddNeed(new(Me, "rest", 40));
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
            // They may look at a place in danger that they've never seen, and leave again if there's nothing.
            bool look = false;
            var seen = new HashSet<string> { land.Mind.Profile.Home };
            foreach (var e in land.Log.Where(e => e.Kind != "idle"))
            {
                if (e.Kind != "arrived") { if (e.Kind is "act" or "completed") before = ""; continue; }
                Require(!danger.ContainsKey(at) || e.SiteId != before || e.Tick <= from || look, $"Seed {seed}: in and out of {at} at {e.Tick}, {string.Join(" ", danger)}, bread at {pantries}, {string.Join(" ", roads)}: {land}");
                (before, at, look) = (at, e.SiteId!, seen.Add(e.SiteId!) && e.Step?.Purpose == "explore");
                if (danger.ContainsKey(at) && e.Tick > from) System.Threading.Interlocked.Increment(ref passed);
            }
            if (land.Mind.Step == null && land.Level("food") == 0) System.Threading.Interlocked.Increment(ref stayed);
        });
        Require(passed > 300 && stayed > 3, $"Setup: {passed} times in danger, {stayed} stayed out for good.");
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

    /// <summary>They think a bit at a time and have set off for the toy in the attic. In the hall, on the way there, they think of something else first.</summary>
    private static void SmallerFirst(string root)
    {
        // Praying at home isn't worth as much as the toy, but they come across it sooner. A budget of 5 is just enough to think of it, and at 9 they get to the toy.
        foreach (bool rivals in new[] { true, false })
            foreach (int budget in new[] { 4, 5, 6, 7, 8, 9, 40 })
                foreach (var (what, far, joy, faith, onward) in new[] { ("a big toy", 6, 40, 24, true), ("a small toy", 6, 84, 24, false), ("a small toy not so far away", 4, 84, rivals ? 15 : 21, false) })
                {
                    using var land = new Land(Path.Combine(root, $"smaller-{rivals}-{budget}-{joy}-{far}.sim"), $"home-hall:3 hall-attic:{far}", "", more: "toy-attic altar-home");
                    land.Learn("hall", "attic");
                    land.Report(1, 100);
                    land.Game.AddNeed(new(Me, "faith", 100));
                    land.Game.AddNeed(new(Me, "joy", joy));
                    // Without rivals a goal only counts while they want something. There's no food anywhere.
                    if (!rivals) land.Lose("food", 60);
                    Require(land.Game.SetAmbition(new(Me, "joy", 1, land.Now + 4_000, Depth: 3, Budget: 40) { Rivals = rivals ? [new("faith", land.Now + 4_000)] : null }), "Setup: a goal.");
                    for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
                    Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way to the toy, {what}, budget {budget}, rivals {rivals}. {land} {land.Mind.Search}");
                    Require(land.Game.SetAmbition(new(Me, "joy", 2, land.Now + 4_000, Depth: 3, Budget: budget) { Rivals = rivals ? [new("faith", land.Now + 4_000)] : null }), "Setup: slower.");
                    land.Lose("faith", faith);
                    for (int i = 0; i < 30 && land.First == null; i++) land.To(land.Now + 1);
                    for (int i = 0; i < 30 && land.Log.Count(e => e.Kind == "arrived") < 2; i++) land.To(land.Now + 1);
                    Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["hall", onward ? "attic" : "home"]), $"Something smaller first, {what}, budget {budget}, rivals {rivals}: {land}");
                }
        // They want to play above all, so they went for the toy. At the first glance back in the hall, praying at home is worth more. Only a longer look shows that it isn't.
        Land ToTheToy(string name, string roads, string more, int budget, Action<Land>? before = null, int joy = 40, int play = 5, int pray = 2, int severity = 1)
        {
            var land = new Land(Path.Combine(root, $"smaller-{name}-{budget}.sim"), roads, "", more: more);
            land.Learn([.. roads.Split(' ').SelectMany(r => r.Split(':', '-').Take(2)).Distinct().Where(p => p != "home")]);
            if (severity > 0) land.Report(severity, 600);
            before?.Invoke(land);
            land.Game.AddNeed(new(Me, "faith", 100));
            land.Game.AddNeed(new(Me, "joy", joy));
            Require(land.Game.SetAmbition(new(Me, "joy", 1, land.Now + 4_000, play, Depth: 3, Budget: 200) { Rivals = [new("faith", land.Now + 4_000, pray)] }), "Setup: a goal.");
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way to the toy, {name}, budget {budget}. {land} {land.Mind.Search}");
            Require(land.Game.SetAmbition(new(Me, "joy", 2, land.Now + 4_000, play, Depth: 3, Budget: budget) { Rivals = [new("faith", land.Now + 4_000, pray)] }), "Setup: slower.");
            return land;
        }
        void Then(Land land, string place, string what)
        {
            for (int i = 0; i < 400 && land.Log.Count(e => e.Kind == "arrived") < 2; i++) land.To(land.Now + 1);
            Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["hall", place]), $"{what}: {land}");
        }
        foreach (int budget in Enumerable.Range(1, 70).Append(200))
        {
            using (var land = ToTheToy("glance", "home-hall:3 hall-attic:4", "toy-attic altar-home", budget))
            {
                land.Lose("faith", 61);
                for (int i = 0; i < 30 && land.First == null; i++) land.To(land.Now + 1);
                // They have only thought of praying so far, but it isn't what they're doing.
                if (budget is 5 or 6) Require(land.Mind.Search is { Depth: 0, Objective: null, Cursor: > 0, Reason: "budget" }, $"Not thought through yet, budget {budget}: {land.Mind.Search}");
                Then(land, "attic", $"Praying looks better at first, budget {budget}");
            }
            // There's a toy in the den as well, but not worth that much danger. And one can only look at the toy in the attic, for a lot of money. They think of both sooner.
            using (var land = ToTheToy("den", "home-hall:3 hall-den:2 hall-attic:4", "toy-attic toy-den altar-home", budget, w => w.Also(100, "den")))
            {
                land.Lose("faith", 61);
                Then(land, "attic", $"A toy in the den, budget {budget}");
            }
            using (var land = ToTheToy("admire", "home-hall:3 hall-attic:4", "toy-attic altar-home", budget, w => w.Game.DefineAction(new("admire", 1, "toy", 1, 1, [new("joy", 1)], Cost: 50_000))))
            {
                land.Lose("faith", 61);
                Then(land, "attic", $"Only looking at the toy, budget {budget}");
            }
            // Playing once isn't worth as much as praying, but they came to play twice.
            using (var land = ToTheToy("twice", "home-hall:4 hall-attic:8", "toy-attic altar-home", budget, joy: 1, pray: 3))
            {
                land.Lose("faith", 90);
                Then(land, "attic", $"Playing twice, budget {budget}");
            }
            // The attic has caught fire since.
            using (var land = ToTheToy("fire", "home-hall:3 hall-attic:4", "toy-attic altar-home", budget))
            {
                land.Lose("faith", 61);
                land.Also(100, "attic");
                Then(land, "home", $"The attic is on fire, budget {budget}");
            }
        }
        // Without danger there's time to change one's mind, as always.
        using (var land = ToTheToy("safe", "home-hall:3 hall-attic:4", "toy-attic altar-home", 5, severity: 0))
        {
            land.Lose("faith", 61);
            Then(land, "home", "Nothing is dangerous");
        }
        // Praying is worth exactly as much for every tick it takes. That's no reason to turn back.
        foreach (int budget in Enumerable.Range(1, 12))
        {
            using (var land = ToTheToy("same", "home-hall:144 hall-attic:144", "toy-attic altar-home", budget, play: 2, pray: 1))
            {
                land.Lose("faith", 84);
                Then(land, "attic", $"Something as good first, budget {budget}");
            }
            // 2 * 13² - 28 for playing when they left, 18² - 14 for praying now. Both take 15 ticks.
            using (var land = ToTheToy("equal", "home-hall:14 hall-loft:14", "toy-loft altar-home", budget, joy: 87, play: 2, pray: 1))
            {
                land.Lose("faith", 18);
                Then(land, "loft", $"Something just as good first, budget {budget}");
            }
        }
        // They went to the toy in the den first, but it's broken. Now they want the one in the attic, although they still think of the broken one sooner.
        foreach (int budget in Enumerable.Range(1, 40))
        {
            using var land = new Land(Path.Combine(root, $"smaller-broken-{budget}.sim"), "home-hall:1 hall-den:1 hall-attic:3", "", execution: "host", more: "toy-den toy-attic altar-home");
            land.Learn("hall", "den", "attic");
            land.Broken = "den";
            land.Report(1, 600);
            land.Game.AddNeed(new(Me, "faith", 100));
            land.Game.AddNeed(new(Me, "joy", 40));
            SetAmbition(1, 200);
            for (int i = 0; i < 60 && !(land.Did("arrived", "den") && land.Mind.Place == "hall"); i++) land.To(land.Now + 1);
            Require(land.Mind is { Place: "hall", Step: null }, $"Setup: on the way to the other toy, budget {budget}. {land} {land.Mind.Search}");
            SetAmbition(2, budget);
            land.Lose("faith", 40);
            int before = land.Log.Count;
            for (int i = 0; i < 30 && !land.Log.Skip(before).Any(e => e.Kind == "arrived"); i++) land.To(land.Now + 1);
            Require(land.Log.Skip(before).First(e => e.Kind == "arrived").SiteId == "attic", $"The broken toy, budget {budget}: {land}");
            void SetAmbition(int revision, int most) => Require(land.Game.SetAmbition(new(Me, "joy", revision, land.Now + 4_000, Depth: 3, Budget: most) { Rivals = [new("faith", land.Now + 4_000)] }), "Setup: a goal.");
        }
        // There's more to do in the hall than they can think about. The toy isn't among it any more, but they still came for it.
        string[] desks = [.. Enumerable.Range(1, 16).Select(i => $"shift-{i}-hall")];
        foreach (int budget in new[] { 4, 16, 40 })
        {
            void Shifts(Land w, int revision, int units) { foreach (string desk in desks) w.Game.ReconcileTarget(new("danger", desk, units, revision, w.Now, "host", "shifts")); }
            using var land = ToTheToy("much", "home-hall:3 hall-attic:4", "toy-attic altar-home " + string.Join(" ", desks), budget, w => { Shifts(w, 1, 0); w.Learn("hall"); });
            Shifts(land, 2, 50);
            land.Lose("faith", 61);
            Then(land, "attic", $"A lot to do in the hall, budget {budget}");
        }
        // By the time they get to the hall they don't want the toy any more. With enough budget, they have time to think about every plan that begins with it, but not about everything
        // there is. If there's an altar farther on, there are more plans that begin with the toy, and some that come after those. If playing or praying is suggested to them, the plans that begin
        // with that come first.
        foreach (var (altar, tip, enough) in new[] { (false, null, 27), (true, null, 57), (true, "play", 43), (true, "pray", 71) }) foreach (int budget in new[] { 4, enough - 7, enough - 1, enough, enough + 1, enough + 8, enough + 40 })
        {
            using var land = new Land(Path.Combine(root, $"smaller-over-{altar}-{tip}-{budget}.sim"), "home-hall:3 hall-attic:6 attic-barn:1 barn-cellar:1 cellar-shed:1", "", more: altar ? "toy-attic altar-barn" : "toy-attic");
            land.Learn("hall", "attic", "barn", "cellar", "shed");
            land.Report(1, 100);
            land.Game.AddNeed(new(Me, "joy", 80)); if (altar) land.Game.AddNeed(new(Me, "faith", 90));
            Require(land.Game.SetAmbition(new(Me, "joy", 1, land.Now + 4_000, 5, Depth: 3, Budget: 200) { Rivals = [new("pay", land.Now + 4_000)] }), "Setup: a goal.");
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way to the toy. {land}");
            Require(land.Game.SetAmbition(new(Me, "joy", 2, land.Now + 4_000, 5, Depth: 3, Budget: budget, Suggestion: tip) { Rivals = [new("pay", land.Now + 4_000)] }), "Setup: slower.");
            Require(land.Game.ReportNeedDelta(new("danger", "cured", Me, "joy", 18, land.Now, "host", "a gift")), "Setup: cured.");
            for (int i = 0; i < 30 && land.Log.Count(e => e.Kind == "arrived") < 2; i++) land.To(land.Now + 1);
            Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["hall", budget < enough ? "attic" : "home"]), $"The toy isn't worth it any more, altar {altar}, tip {tip}, budget {budget}: {land}");
        }
    }

    /// <summary>What comes after the first step of an order counts as well: they don't start what they won't finish.</summary>
    private static void WorkFartherOn(string root)
    {
        static void Coat(Land w, bool press, string to, bool endpoints, params (string Place, string Tool)[] desks)
        {
            w.Game.DefineProcedure(new("coats", 1, press ? [new("sew", "torn", "sewn", 2, "needle"), new("press", "sewn", "pressed", 2, "iron")] : [new("sew", "torn", "sewn", 2, "needle")]));
            foreach (var desk in desks.GroupBy(d => d.Place)) w.Game.ReportFacility(new(Me, desk.Key, "guild", 1, w.Now, true, true, [.. desk.Select(d => d.Tool).Where(t => t != "")]));
            w.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "coats", 1, press ? "pressed" : "sewn", to, "guild", w.Now + 4_000, Importance: 50) { Endpoints = endpoints ? [new(to)] : null });
        }

        foreach (var (name, roads, press, to, desks, danger, severity, way) in new (string, string, bool, string, (string, string)[], string, int, string?)[]
        {
            // The nearer workshop is on fire, the other one isn't.
            ("near shop", "home-shop:1 home-barn:4", false, "home", [("shop", "needle"), ("barn", "needle"), ("home", "")], "shop", 100, "barn"),
            ("near shop, worth it", "home-shop:1 home-barn:4", false, "home", [("shop", "needle"), ("barn", "needle"), ("home", "")], "shop", 1, "shop"),
            // They get to the first desk safely, but not from there to the next one, or to where it has to go.
            ("then the mill", "home-shop:1 shop-hall:1 hall-mill:1", true, "mill", [("shop", "needle"), ("mill", "iron")], "hall", 100, null),
            ("then the mill, worth it", "home-shop:1 shop-hall:1 hall-mill:1", true, "mill", [("shop", "needle"), ("mill", "iron")], "hall", 24, "shop hall mill"),
            ("then the depot", "home-shop:1 shop-hall:1 hall-depot:1", false, "depot", [("shop", "needle"), ("depot", "")], "hall", 100, null),
            ("then the depot, worth it", "home-shop:1 shop-hall:1 hall-depot:1", false, "depot", [("shop", "needle"), ("depot", "")], "hall", 24, "shop hall depot"),
            // From the barn, which is farther away, there is a safe way on.
            ("then from the barn", "home-shop:1 shop>hall:1 hall-mill:1 home-barn:4 barn-mill:4", true, "mill", [("shop", "needle"), ("barn", "needle"), ("mill", "iron")], "hall", 100, "barn mill"),
            ("then to the depot from the barn", "home-shop:1 shop>hall:1 hall-depot:1 home-barn:4 barn-depot:4", false, "depot", [("shop", "needle"), ("barn", "needle"), ("depot", "")], "hall", 100, "barn depot"),
        })
            foreach (bool endpoints in new[] { false, true })
            {
                using var land = new Land(Path.Combine(root, $"work-{name}-{endpoints}.sim".Replace(' ', '-').Replace(",", "")), roads, "", execution: "host") { Danger = danger };
                land.Learn([.. roads.Split(' ').SelectMany(r => r.Split(':', '-', '>').Take(2)).Distinct().Where(p => p != "home")]);
                land.Report(severity, 60);
                Coat(land, press, to, endpoints, desks);
                land.To(land.Until - 1);
                string went = string.Join(" ", land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).Take(way?.Split(' ').Length ?? 9));
                Require(went == (way ?? "") && land.Did("deliver", to) == (way != null) && land.Log.Any(e => e.Kind == "operate") == (way != null), $"{name}, endpoints {endpoints}: {land}");
                land.To(land.Until + 30);
                Require(land.Did("deliver", to), $"{name}, endpoints {endpoints}, when it's over: {land}");
            }

        // Pressing is somebody else's job. They can still sew where it's safe.
        using (var land = new Land(Path.Combine(root, "work-other-barn.sim"), "home-shop:1 home-barn:4", "", execution: "host") { Danger = "shop" })
        {
            land.Learn("shop", "barn");
            land.Report(100, 60);
            land.Game.DefineProcedure(new("coats", 1, [new("sew", "torn", "sewn", 2, "needle"), new("press", "sewn", "pressed", 2, "iron", Capability: "presser")]));
            foreach (string shop in new[] { "shop", "barn" }) land.Game.ReportFacility(new(Me, shop, "guild", 1, land.Now, true, true, ["needle"]));
            land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "coats", 1, "pressed", "barn", "guild", land.Now + 4_000, Importance: 50));
            land.To(land.Until - 1);
            Require(land.Did("operate", "barn") && land.Entered == 0, $"Somebody else presses it, the nearer shop is on fire: {land}");
        }

        // Pressing is somebody else's job. So the fire on the way to the mill is no reason not to sew.
        using (var land = new Land(Path.Combine(root, "work-other.sim"), "home-shop:1 shop-hall:1 hall-mill:1", "", execution: "host"))
        {
            land.Learn("shop", "hall", "mill");
            land.Report(100, 60);
            land.Game.DefineProcedure(new("coats", 1, [new("sew", "torn", "sewn", 2, "needle"), new("press", "sewn", "pressed", 2, "iron", Capability: "presser")]));
            land.Game.ReportFacility(new(Me, "shop", "guild", 1, land.Now, true, true, ["needle"]));
            land.Game.ReportFacility(new(Me, "mill", "guild", 1, land.Now, true, true, ["iron"]));
            land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "coats", 1, "pressed", "mill", "guild", land.Now + 4_000, Importance: 50));
            land.To(land.Until - 1);
            Require(land.Did("operate", "shop") && land.Entered == 0, $"Somebody else presses it: {land}");
        }

        // A torn coat lies in the yard, which is safe, or a whole one at home. It has to go to the attic, and the hall is on the way there. If it isn't worth the
        // danger, they leave it where it is.
        // From home there can be a safe way that they couldn't take any more once they are in the yard.
        foreach (var (condition, place, roads) in new[] { ("torn", "yard", "home-yard:1 home-hall:1 hall-attic:1"), ("whole", "home", "home-yard:1 home-hall:1 hall-attic:1"), ("torn", "yard", "home>yard:1 yard-hall:1 hall-attic:1 home-attic:5") })
            foreach (int severity in new[] { 1, 100 })
            {
                using var land = new Land(Path.Combine(root, $"work-pickup-{condition}-{severity}-{roads.Length}.sim"), roads, "", execution: "host");
                land.Learn("yard", "hall", "attic");
                if (condition == "torn")
                {
                    LeftBehind(land, "yard", "attic", 4_000);
                    for (int i = 0; i < 3 && land.Ticket != "claimed"; i++) land.To(land.Now + 1);
                    Require(land.Ticket == "claimed" && land.First == null, $"Setup: they took the ticket. {land}");
                }
                else
                {
                    land.Game.ReportFacility(new(Me, "home", "guild", 1, land.Now, true, true, []));
                    Order(land, "whole");
                    land.Game.DepositOrder(new("coat-order", Me, "coat", 1, "whole", "home", "guild", land.Game.OrderStatus(new("coat-order")).Assignment, 1, land.Now, land.Now + 1, 1));
                    land.To(land.Now + 1);
                }
                land.Report(severity, 40);
                land.Game.ReportPickup(new("coat-order", Me, "coat", 1, condition, place, "guild", land.Game.OrderStatus(new("coat-order")).Assignment, 1, 1, land.Now, 1, "ready"));
                land.To(land.Until - 1);
                Require(land.Did("deliver", "attic") == (severity == 1) && land.Did("collect", place) == (severity == 1) && land.Did("arrived", "yard") == (severity == 1 && place == "yard"), $"Pick up a {condition} coat, severity {severity}: {land}");
                land.To(land.Until + 30);
                Require(land.Did("deliver", "attic"), $"Pick up a {condition} coat, severity {severity}, when it's over: {land}");
            }

        // The safe way takes longer. They only pick it up if they can still be on time that way.
        int tried = 0;
        foreach (int ticks in Enumerable.Range(14, 16))
        {
            using var land = new Land(Path.Combine(root, $"work-pickup-by-{ticks}.sim"), "home-yard:5 yard-hall:1 hall-attic:1 yard-attic:10", "", execution: "host");
            land.Learn("yard", "hall", "attic");
            land.Report(100, 60);
            LeftBehind(land, "yard", "attic", ticks);
            Require(land.Game.ClaimShortageOrder(new("ticket", Me, "guild", 3, land.Now)), "Setup: they take the ticket.");
            land.To(land.Now + 1);
            land.Game.ReportPickup(new("coat-order", Me, "coat", 1, "torn", "yard", "guild", land.Game.OrderStatus(new("coat-order")).Assignment, 1, 1, land.Now, 1, "ready"));
            land.To(land.Until - 1);
            bool started = land.Did("arrived", "yard");
            if (started) tried++;
            Require(land.Entered == 0 && started == land.Did("deliver", "attic"), $"Pick it up with {ticks} ticks left: {land}");
        }
        Require(tried is > 3 and < 13, $"Setup: {tried} times there was time for it.");
        // Nobody there has a needle, or there are too many ways to do it. They pick it up all the same, as they do without a fire somewhere else.
        foreach (string why in new[] { "needle", "many", "odd" })
            foreach (int severity in new[] { 0, 100 })
            {
                string[] stands = why == "needle" ? [] : [.. Enumerable.Range(1, 20).Select(i => $"stand{i}")];
                using var land = new Land(Path.Combine(root, $"work-pickup-{why}-{severity}.sim"), "home-yard:1 home-attic:1 home-barn:1" + string.Concat(stands.Select(s => $" home-{s}:1")), "", execution: "host") { Danger = "barn" };
                land.Learn("yard", "attic", "barn");
                LeftBehind(land, "yard", "attic", 4_000, why switch
                {
                    "needle" => [new("sew", "torn", "whole", 2, "needle")],
                    "many" => [.. Enumerable.Range(0, 7).Select(i => new Operation($"step{i}", i == 0 ? "torn" : $"part{i}", i == 6 ? "whole" : $"part{i + 1}", 2))],
                    _ => [.. Enumerable.Range(0, 32).Select(i => new Operation($"way{i}", i % 2 == 0 ? "torn" : "half", i % 2 == 0 ? "half" : "whole", 2, i == 0 ? null : "needle"))]
                });
                foreach (string stand in stands) land.Game.ReportFacility(new(Me, stand, "guild", 1, land.Now, true, true, []));
                Require(land.Game.ClaimShortageOrder(new("ticket", Me, "guild", 3, land.Now)), "Setup: they take the ticket.");
                land.To(land.Now + 1);
                land.Game.ReportPickup(new("coat-order", Me, "coat", 1, "torn", "yard", "guild", land.Game.OrderStatus(new("coat-order")).Assignment, 1, 1, land.Now, 1, "ready"));
                if (severity > 0) land.Report(severity, 60);
                land.To(land.Now + 6);
                Require(land.Did("collect", "yard"), $"Pick it up anyway, {why}, severity {severity}: {land}");
            }

        // The workshop is on fire, but it's delivered at home. Nobody takes that ticket either, and it's no reason to end a quiet moment.
        foreach (int severity in new[] { 1, 100 })
            foreach (bool quiet in new[] { false, true })
            {
                using var land = new Land(Path.Combine(root, $"work-ticket-{severity}-{quiet}.sim"), Row, "", execution: "host", more: "sofa-home") { Danger = "attic" };
                land.Learn("hall", "attic");
                if (quiet)
                {
                    land.Game.DefineAction(new("rest", 1, "sofa", 4, 4, [new("joy", 12)]) { Discretionary = true, Divisible = true });
                    land.Game.AddNeed(new(Me, "joy", 90));
                    Require(land.Game.SetDiscretionaryPolicy(new(Me, 1, new(Enabled: true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100))), "Setup: quiet moments.");
                }
                land.Report(severity, 60);
                if (quiet) land.Game.AdvanceAutonomy(new(land.Now + 1, 512, land.Game.ReadAutonomy(new()).Batch + 1));
                land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2, "needle")]));
                land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, ["needle"]));
                land.Game.ReportFacility(new(Me, "home", "guild", 1, land.Now, true, true, []));
                Require(land.Game.PostShortageOrder(new("ticket", "coat-order", "coat", 1, "torn", "mending", 1, "whole", "home", "guild", land.Now + 4_000, Importance: 50)), "Setup: ticket.");
                if (quiet) Require(land.Game.DiscretionaryStatus(new(Me)).Actors.Single().HostInterruptSuggested == (severity == 1), $"A ticket for a workshop on fire, severity {severity}, in a quiet moment. {land}");
                else
                {
                    land.To(land.From + 2);
                    Require(land.Ticket == (severity == 1 ? "claimed" : "open"), $"A ticket for a workshop on fire, severity {severity}: {land.Ticket} {land}");
                }
            }
    }

    /// <summary>A job they can do at any desk. The nearest desk isn't worth the danger, but there's another one.</summary>
    private static void TwoDesks(string root)
    {
        // The chapel is too far away to be back in time for the job, which is worth more. With both desks in danger there's no job to be back for.
        foreach (var (what, severity, both, waits) in new[] { ("safe", 0, false, true), ("the near one", 100, false, true), ("both", 100, true, false) })
            foreach (string lane in new[] { "4", "8" })
            {
                using var land = new Land(Path.Combine(root, $"desks-{what.Replace(' ', '-')}-{lane}.sim"), $"home-bog:2 home-lane:{lane} home-chapel:15", "", more: "altar-chapel") { Danger = "bog" };
                land.Learn("bog", "lane", "chapel");
                if (severity > 0) land.Report(severity, 60);
                if (both) land.Also(severity, "lane");
                foreach (string near in new[] { "home", "chapel" }) land.Game.ReconcileTarget(new("danger", "desk-" + near, 0, 1, land.Now, "host", "closed"));
                land.To(land.Now + 1);
                Require(land.Game.SetCommitment(new(Me, "job", "guild", 1, "work", land.Now + 20, land.Now + 25, 50)), "Setup: a job at any desk.");
                long opens = land.Now + 20;
                land.Game.AddNeed(new(Me, "faith", 74));
                land.To(opens + 5);
                Require(land.Did("arrived", "chapel") == !waits && land.Done("job") != null == waits, $"Two desks, {what} in danger, lane {lane}: {land}");
            }
    }

    /// <summary>They are where it's dangerous before they have to be there.</summary>
    private static void Early(string root)
    {
        // The rest of the way gets shorter while they walk, so they are at a dangerous desk too early. They wait in the shed if they are back in time from there.
        foreach (var (shed, wait) in new[] { (1, "shed"), (3, "shed"), (7, "shed"), (8, "attic"), (30, "attic") })
            foreach (string execution in new[] { "sim", "host" })
            {
                using var land = new Land(Path.Combine(root, $"early-{shed}-{execution}.sim"), $"home-hall:3 hall-attic:20 attic-shed:{shed}", "", execution: execution);
                land.Learn("hall", "attic", "shed");
                land.Report(5, 200);
                land.Also(5, "attic");
                long opens = land.Now + 23;
                land.Commit("job", 50, "attic", ticks: 2, wait: 23);
                for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
                Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way to the job. {land}");
                land.Change("connect", "hall", "attic", 6);
                land.To(opens - 1);
                Require(land.Did("arrived", "attic") && land.Log.First(e => e.Kind == "arrived" && e.SiteId == "attic").Tick == opens - 14, $"Setup: early, opens at {opens}. {land}");
                Require(land.Did("arrived", "shed") == (wait == "shed"), $"Early, the shed is {shed} away: they wait in the {wait}. {land}");
                land.To(opens + 3);
                Require(land.Done("job") != null, $"Early, the shed is {shed} away: they do the job. {land}");
            }
        // They are in the hall when it starts there, and have to be in the attic soon. They only go home first if there's time for that.
        foreach (var (wait, first) in new[] { (5, "attic"), (12, "attic"), (13, "home") })
        {
            using var land = new Land(Path.Combine(root, $"early-hall-{wait}.sim"), "home-hall:6 hall-attic:7");
            land.Learn("hall", "attic");
            land.Errand("hall");
            land.Report(1, 60);
            land.Commit("job", 50, "attic", ticks: 2, wait: land.Mind.Due - land.Now + 6 + wait);
            land.To(land.Until - 1);
            Require(land.First == first && land.Done("job") != null, $"In the hall, the job starts {6 + wait} ticks after they've finished: {land}");
        }
    }

    /// <summary>It's dangerous at home and in the attic, where they have to be later. The only safe place is too far away for that.</summary>
    private static void NowhereNear(string root)
    {
        // They may not even know what's there, have an order that isn't worth the danger, or want to pray, which has to wait as well.
        foreach (var (known, order, faith) in new[] { (true, false, false), (false, false, false), (true, true, false), (false, true, false), (true, false, true), (true, true, true) })
            foreach (int far in new[] { 3, 15 })
            {
                using var land = new Land(Path.Combine(root, $"nowhere-{known}-{order}-{faith}-{far}.sim"), $"home-attic:3 home-chapel:{far}", "", more: "altar-chapel", execution: "host") { Danger = "home" };
                land.Learn(known ? ["attic", "chapel"] : ["attic"]);
                land.Report(5, 60);
                land.Also(5, "attic");
                long opens = land.Now + 10;
                // There are just the two ticks it takes.
                land.Commit("job", 50, "attic", ticks: 2, wait: 10);
                if (faith) land.Game.AddNeed(new(Me, "faith", 50));
                if (order)
                {
                    land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
                    land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, []));
                    land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "mending", 1, "whole", "attic", "guild", land.Now + 4_000, Importance: 3));
                }
                land.To(opens + 12);
                string? first = land.Log.FirstOrDefault(e => e.Kind == "arrived")?.SiteId;
                Require(land.Done("job") != null && (far == 3 || first == "attic"), $"Nowhere near, known {known}, order {order}, faith {faith}, {far} away: {land}");
                if (far == 3) Require(first == "chapel", $"There's time for shelter, known {known}, order {order}, faith {faith}: {land}");
            }
        // It's dangerous everywhere, and they don't know any roof. They look for one, but not so far away that they'd miss the job.
        foreach (int far in new[] { 3, 15 })
        {
            using var land = new Land(Path.Combine(root, $"nowhere-global-{far}.sim"), $"home-attic:4 home-chapel:{far}", "", execution: "host");
            land.Learn("attic", "chapel");
            land.Report(5, 60, true);
            long opens = land.Now + 12;
            land.Commit("job", 50, "attic", ticks: 10, wait: 12);
            land.To(opens + 12);
            Require(land.Done("job") != null && land.Did("arrived", "chapel") == (far == 3), $"No roof anywhere, chapel {far} away: {land}");
        }
    }

    /// <summary>They have to be somewhere later, and the short way back there isn't worth the danger.</summary>
    private static void WayBack(string root)
    {
        // The chapel is 3 away. From there it's 2 to the attic through the bog, or 5 the way they came. The job is worth more than praying. Praying is
        // worth 676, so they'd go back through a small danger for it (200) but not through a bigger one (800), even though the job is worth that.
        foreach (var (severity, wait, chapel) in new[] { (0, 5, false), (0, 6, true), (1, 5, false), (1, 6, true), (1, 8, true), (4, 8, false), (4, 9, true), (100, 8, false), (100, 9, true) })
            foreach (bool lead in new[] { false, true })
            {
                using var land = new Land(Path.Combine(root, $"back-{severity}-{wait}-{lead}.sim"), "home-attic:2 home-chapel:3 chapel-bog:1 bog-attic:1", "", more: "altar-chapel") { Danger = "bog" };
                land.Learn("attic", "chapel", "bog");
                if (severity > 0) land.Report(severity, 60);
                long opens = land.Now + wait;
                land.Commit("job", 50, "attic", lead, ticks: 2, wait: wait);
                land.Game.AddNeed(new(Me, "faith", 74));
                land.To(opens + 2);
                Require(land.Done("job") != null && land.Did("act", "chapel") == chapel, $"The way back, severity {severity}, opens in {wait}, told {lead}: {land}");
            }
        // Once they are in the chapel there's no safe way back at all. Then it doesn't matter how much time there is.
        foreach (var (roads, bog, mud, chapel) in new[] { ("home-attic:2 home>chapel:3 chapel-bog:1 bog-attic:1", 1, 0, true), ("home-attic:2 home>chapel:3 chapel-bog:1 bog-attic:1", 100, 0, false),
            ("home-attic:2 home>chapel:3 chapel-mud:1 mud-bog:1 bog-attic:1", 1, 1, true), ("home-attic:2 home>chapel:3 chapel-mud:1 mud-bog:1 bog-attic:1", 100, 1, false), ("home-attic:2 home>chapel:3 chapel-mud:1 mud-bog:1 bog-attic:1", 1, 100, false) })
        {
            using var land = new Land(Path.Combine(root, $"back-never-{roads.Length}-{bog}-{mud}.sim"), roads, "", more: "altar-chapel") { Danger = "bog" };
            land.Learn(mud > 0 ? ["attic", "bog", "mud", "chapel"] : ["attic", "bog", "chapel"]);
            land.Report(bog, 100);
            if (mud > 0) land.Also(mud, "mud");
            long opens = land.Now + 40;
            land.Commit("job", 50, "attic", ticks: 5, wait: 40);
            land.Game.AddNeed(new(Me, "faith", 74));
            land.To(opens + 4);
            Require(land.Done("job") != null && land.Did("act", "chapel") == chapel, $"No way back, bog {bog}, mud {mud}: {land}");
        }
        // Two ways back that are as good, but one of them has a place that isn't worth it. Praying is worth more than the others.
        foreach (string where in new[] { "a1", "a2", "b1", "b2" })
        {
            string worse = where[..1], better = worse == "a" ? "b" : "a";
            using var land = new Land(Path.Combine(root, $"back-as-good-{where}.sim"), "home-attic:2 home>chapel:3 chapel-a1:1 a1-a2:1 a2-attic:1 chapel-b1:1 b1-b2:1 b2-attic:1", "", more: "altar-chapel") { Danger = where };
            land.Learn("attic", "a1", "a2", "b1", "b2", "chapel");
            land.Report(4, 100);
            land.Also(2, better + "1", better + "2");
            long opens = land.Now + 40;
            land.Commit("job", 50, "attic", ticks: 5, wait: 40);
            land.Game.AddNeed(new(Me, "faith", 74));
            land.To(opens + 4);
            Require(land.Done("job") != null && land.Did("act", "chapel") && land.Did("arrived", better + "2") && land.Entered == 0, $"As good, but {where} is worse: {land}");
        }
        // Two ways back that are as good, with the same danger at worst. One is short and leads through it twice, the other is 200 ticks longer. If there's no time for
        // the long one, they take the short one.
        foreach (string twice in new[] { "a", "b" })
        {
            string once = twice == "a" ? "b" : "a";
            using var land = new Land(Path.Combine(root, $"back-longer-{twice}.sim"), $"home-attic:2 home>chapel:3 chapel-{twice}1:1 {twice}1-{twice}2:1 {twice}2-attic:1 chapel-{once}1:201 {once}1-{once}2:1 {once}2-attic:1", "", more: "altar-chapel") { Danger = twice + "1" };
            land.Learn("attic", "a1", "a2", "b1", "b2", "chapel");
            land.Report(1, 1_000);
            land.Also(1, twice + "2", once + "1");
            foreach (long wait in new[] { 100, 400 })
            {
                long opens = land.Now + wait;
                land.Commit($"job-{wait}", 50, "attic", ticks: 5, wait: wait);
                if (wait == 100) land.Game.AddNeed(new(Me, "faith", 74));
                else land.Lose("faith", 26);
                land.Log.Clear();
                land.To(opens + 4);
                Require(land.Done($"job-{wait}") != null && land.Did("act", "chapel"), $"A short and a long way back, twice through {twice}, {wait} ticks: {land}");
                if (wait == 100) land.To(opens + 60);
            }
        }
        // They've never been to the shop where they have an order. Returning the way they came plus sewing takes 3 + 2 + 3 + 2 = 10 ticks (#696).
        foreach (var (wait, first) in new[] { (7, "attic"), (8, "attic"), (9, "attic"), (10, "shop") })
        {
            using var land = new Land(Path.Combine(root, $"back-new-{wait}.sim"), "home-attic:2 home-shop:3", "", execution: "host");
            land.Learn("attic");
            long opens = land.Now + wait;
            land.Commit("job", 80, "attic", lead: true, ticks: 2, wait: wait);
            land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            land.Game.ReportFacility(new(Me, "shop", "guild", 1, land.Now, true, true, []));
            land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "mending", 1, "whole", "shop", "guild", land.Now + 4_000, Importance: 50));
            land.To(opens + 60);
            Require(land.First == first && land.Done("job") != null && land.Did("deliver", "shop"), $"An order in a new place first, opens in {wait}: {land}");
        }
        // They have an order for the shop (sew takes 2) and were told about a job in the attic that's worth more. They only go to the shop first when travel plus sewing fits before departure (#696).
        foreach (var (severity, wait, first) in new[] { (0, 6, "attic"), (0, 7, "shop"), (100, 9, "attic"), (100, 10, "shop") })
        {
            using var land = new Land(Path.Combine(root, $"back-order-{severity}-{wait}.sim"), "home-attic:2 home-shop:3 shop-bog:1 bog-attic:1", "", execution: "host") { Danger = "bog" };
            land.Learn("attic", "shop", "bog");
            if (severity > 0) land.Report(severity, 60);
            long opens = land.Now + wait;
            land.Commit("job", 80, "attic", lead: true, ticks: 2, wait: wait);
            land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            land.Game.ReportFacility(new(Me, "shop", "guild", 1, land.Now, true, true, []));
            land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "mending", 1, "whole", "shop", "guild", land.Now + 4_000, Importance: 50));
            land.To(opens + 60);
            Require(land.First == first && land.Done("job") != null && land.Did("deliver", "shop"), $"An order first, severity {severity}, opens in {wait}: {land}");
        }
    }

    /// <summary>What they set off for isn't what it was. Then having come so far is no reason to go on, however little they think about it.</summary>
    private static void NotAnyMore(string root)
    {
        foreach (int budget in new[] { 1, 2, 3, 4, 6, 9, 14, 30, 200 })
        {
            Land OnTheWay(string what, string roads, string more, Action<Land> want, int deadline = 4_000, string rival = "pay", int decay = 0)
            {
                var land = new Land(Path.Combine(root, $"not-{what}-{budget}.sim"), roads, "", more: more, decay: decay);
                land.Learn([.. roads.Split(' ').SelectMany(r => r.Split(':', '-').Take(2)).Distinct().Where(p => p != "home")]);
                land.Report(1, 600);
                want(land);
                long until = land.Now + deadline;
                void Goal(int revision, int most) => Require(land.Game.SetAmbition(new(Me, "joy", revision, until, 5, Depth: 3, Budget: most) { Rivals = [new(rival, until)] }), "Setup: a goal.");
                Goal(1, 200);
                for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
                Require(land.Mind.Step is { Destination: "hall", ActionId: null }, $"Setup: on the way, {what}, budget {budget}. {land} {land.Mind.Search}");
                Goal(2, budget);
                return land;
            }
            string[] Went(Land land, int places)
            {
                for (int i = 0; i < 300 && land.Log.Count(e => e.Kind == "arrived") < places; i++) land.To(land.Now + 1);
                return [.. land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId!)];
            }

            // They have too little money by the time they get to the hall, or to the attic, where they wanted to buy something.
            foreach (string spent in new[] { "hall", "attic" })
                using (var land = OnTheWay("money-" + spent, "home-hall:3 hall-attic:4", "sofa-attic", w =>
                {
                    w.Also(1, "attic");
                    w.Game.DefineAction(new("rent", 1, "sofa", 1, 1, [new("coin", -6), new("joy", 60)]));
                    w.Game.AddNeed(new(Me, "coin", 10));
                    w.Game.AddNeed(new(Me, "joy", 40));
                }))
                {
                    if (spent == "attic") for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "attic" }; i++) land.To(land.Now + 1);
                    land.Lose("coin", 5);
                    string[] places = spent == "attic" ? ["hall", "attic", "hall"] : ["hall", "home"];
                    Require(Went(land, places.Length).SequenceEqual(places) && !land.Did("act", "attic"), $"Not enough money in the {spent}, budget {budget}: {land}");
                }
            // The road got longer. It's 3 ticks to the hall, and playing takes one.
            foreach (int road in new[] { 26, 27, 40 })
                using (var land = OnTheWay($"late-{road}", "home-hall:3 hall-attic:4", "toy-attic", w => w.Game.AddNeed(new(Me, "joy", 78)), deadline: 30))
                {
                    land.Change("connect", "hall", "attic", road);
                    Require(Went(land, 2).SequenceEqual(["hall", road == 26 ? "attic" : "home"]), $"{road} ticks to the toy, budget {budget}: {land}");
                }
            // They get hungrier on the way. In the hall there's still enough strength for a dance, but not when they get to the attic.
            foreach (int left in new[] { 5, 4 })
                using (var land = OnTheWay($"weak-{left}", "home-hall:3 hall-attic:4", "sofa-attic", w =>
                {
                    w.Game.DefineAction(new("dance", 1, "sofa", 1, 1, [new("food", -20), new("joy", 60)]));
                    w.Game.AddNeed(new(Me, "joy", 40));
                }, decay: 1))
                {
                    // It takes 7 more ticks until they've danced, and 20 strength.
                    land.Lose("food", land.Level("food") - 22 - left);
                    Require(Went(land, 2).SequenceEqual(["hall", left == 5 ? "attic" : "home"]), $"Strength for {left} ticks more, budget {budget}: {land}");
                }
            // They have all the joy there is by now, and only a little faith is missing.
            using (var land = OnTheWay("happy", "home-hall:3 hall-attic:4", "toy-attic", w =>
            {
                w.Game.AddNeed(new(Me, "joy", 40));
                w.Game.AddNeed(new(Me, "faith", 99));
            }, rival: "faith"))
            {
                Require(land.Game.ReportNeedDelta(new("danger", "cured", Me, "joy", 60, land.Now, "host", "a gift")), "Setup: cured.");
                Require(Went(land, 2).SequenceEqual(["hall", "home"]), $"No toy needed any more, budget {budget}: {land}");
            }
        }
        // They have an order that takes more strength than they have. The nap in the attic is worth little, much less than the toys they were thinking of when they last thought about
        // their goal. In the hall they feel like playing again, and there's a toy at home.
        foreach (int budget in new[] { 1, 2, 3, 4, 6, 9, 14, 30, 200 })
        {
            using var land = new Land(Path.Combine(root, $"not-nap-{budget}.sim"), "home-hall:3 hall-attic:4", "", execution: "host", more: "sofa-attic toy-home");
            land.Learn("hall", "attic");
            land.Game.DefineAction(new("nap", 1, "sofa", 1, 1, [new("rest", 10)]));
            land.Game.AddNeed(new(Me, "joy", 40));
            void Goal(int revision, int most) => Require(land.Game.SetAmbition(new(Me, "joy", revision, land.Now + 4_000, 5, Depth: 3, Budget: most)), "Setup: a goal.");
            Goal(1, 200);
            for (int i = 0; i < 40 && land.Level("joy") < 100; i++) land.To(land.Now + 1);
            Require(land.Level("joy") == 100 && land.Mind.Search is { }, $"Setup: they played. {land} {land.Mind.Search}");
            land.Report(1, 600);
            land.Game.AddNeed(new(Me, "rest", 78));
            land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2, Effects: [new("rest", -80)])]));
            land.Game.ReportFacility(new(Me, "home", "guild", 1, land.Now, true, true, []));
            land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "mending", 1, "whole", "home", "guild", land.Now + 4_000, Importance: 50));
            land.Log.Clear();
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall", NextAction: "nap", Worth: null }, $"Setup: on the way to the nap, but not for their goal. {land} {land.Mind.Choice}");
            Goal(2, budget);
            land.Lose("joy", 30);
            for (int i = 0; i < 40 && land.Log.Count(e => e.Kind == "arrived") < 2; i++) land.To(land.Now + 1);
            Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["hall", "home"]), $"A toy at home or the nap, budget {budget}: {land}");
        }
        // There's more to do in the hall than they can think about, but they do get through all of that. So they know that the toy isn't worth it any more.
        string[] desks = [.. Enumerable.Range(1, 16).Select(i => $"shift-{i}-hall")];
        foreach (var (joy, budget, then) in new[] { (18, 200, "home"), (18, 4, "attic"), (0, 200, "attic") })
        {
            void Shifts(Land w, int revision, int units) { foreach (string desk in desks) w.Game.ReconcileTarget(new("danger", desk, units, revision, w.Now, "host", "shifts")); }
            using var land = new Land(Path.Combine(root, $"not-much-{joy}-{budget}.sim"), "home-hall:3 hall-attic:4", "", more: "toy-attic " + string.Join(" ", desks));
            Shifts(land, 1, 0);
            land.Learn("hall", "attic");
            land.Report(1, 600);
            land.Game.AddNeed(new(Me, "joy", 80));
            long until = land.Now + 4_000;
            void Goal(int revision, int most) => Require(land.Game.SetAmbition(new(Me, "joy", revision, until, 5, Depth: 3, Budget: most) { Rivals = [new("pay", until)] }), "Setup: a goal.");
            Goal(1, 200);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall" }, $"Setup: on the way to the toy. {land}");
            Goal(2, budget);
            Shifts(land, 2, 50);
            if (joy > 0) Require(land.Game.ReportNeedDelta(new("danger", "cured", Me, "joy", joy, land.Now, "host", "a gift")), "Setup: cured.");
            for (int i = 0; i < 40 && land.Log.Count(e => e.Kind == "arrived") < 2; i++) land.To(land.Now + 1);
            Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["hall", then]), $"A lot to do in the hall, {joy} more joy, budget {budget}: {land}");
        }
    }

    /// <summary>Somebody left an order behind. What comes after picking it up counts, too.</summary>
    private static void LeftUnfinished(string root)
    {
        foreach (int severity in new[] { 1, 100 })
        {
            // The coat is in the yard, which is safe, but the only needle is in the barn. Or they'd have to get from the yard to the attic, and only the way from home is safe.
            foreach (var (what, roads, danger, to) in new[] { ("coat", "home-yard:1 home-barn:1 home-attic:1", "yard", "home"), ("barn", "home-yard:1 home-barn:1 home-attic:1", "barn", "home"), ("way", "home>yard:1 yard-hall:1 hall-attic:1 home-attic:5", "hall", "attic") })
                foreach (bool told in new[] { true, false })
                {
                    // Whoever hasn't heard from the workshops can't know that they'd have to go to the barn.
                    if (!told && what == "barn") continue;
                    using var land = new Land(Path.Combine(root, $"left-{what}-{severity}-{told}.sim"), roads, "", execution: "host") { Danger = danger };
                    land.Learn(what == "way" ? ["yard", "hall", "attic"] : ["yard", "barn", "attic"]);
                    land.Report(severity, 60);
                    LeftBehind(land, "yard", to, 4_000, what == "barn" ? [new("sew", "torn", "whole", 2, "needle")] : null, told);
                    if (what == "barn") land.Game.ReportFacility(new(Me, "barn", "guild", 1, land.Now, true, true, ["needle"]));
                    land.To(land.From + 2);
                    Require(land.Ticket == (severity == 1 ? "claimed" : "open"), $"A coat in the yard, danger in the {danger}, severity {severity}, told {told}: {land.Ticket} {land}");
                }

            // Two shops have a needle, and somebody else has to press it later. One of them is in danger, so they take the other one.
            using (var land = new Land(Path.Combine(root, $"left-shops-{severity}.sim"), "home-yard:1 yard-shop:1 yard-barn:3 home-attic:1", "", execution: "host") { Danger = "shop" })
            {
                land.Learn("yard", "shop", "barn", "attic");
                LeftBehind(land, "yard", "home", 4_000, [new("sew", "torn", "sewn", 2, "needle"), new("press", "sewn", "whole", 2, "iron", Capability: "presser")]);
                foreach (string shop in new[] { "shop", "barn" }) land.Game.ReportFacility(new(Me, shop, "guild", 1, land.Now, true, true, ["needle"]));
                Require(land.Game.ClaimShortageOrder(new("ticket", Me, "guild", 3, land.Now)), "Setup: they take the ticket.");
                land.To(land.Now + 1);
                land.Report(severity, 60);
                land.Game.ReportPickup(new("coat-order", Me, "coat", 1, "torn", "yard", "guild", land.Game.OrderStatus(new("coat-order")).Assignment, 1, 1, land.Now, 1, "ready"));
                land.To(land.Until - 1);
                Require(land.Did("operate", severity == 1 ? "shop" : "barn"), $"One shop in danger, severity {severity}: {land}");
            }

            // The coat is dry now, but only for a while. The shop is near, and the barn is far away. If they'd be too late there, it's better to leave the coat where it is.
            foreach (int dry in new[] { 11, 12 })
            {
                using var land = new Land(Path.Combine(root, $"left-dry-{severity}-{dry}.sim"), "home-shop:1 home-barn:8", "", execution: "host") { Danger = "shop" };
                land.Learn("shop", "barn");
                land.Game.DefineProcedure(new("mending", 1, [new("sew", "dry", "whole", 2, "needle")]) { PassiveTransitions = [new("wait", "wet", "dry")] });
                foreach (string desk in new[] { "home", "shop", "barn" }) land.Game.ReportFacility(new(Me, desk, "guild", 1, land.Now, true, true, desk == "home" ? [] : ["needle"]));
                land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "wet", "mending", 1, "whole", "home", "guild", land.Now + 4_000, Importance: 50));
                land.Game.DepositOrder(new("coat-order", Me, "coat", 1, "wet", "home", "guild", 0, 1, land.Now, land.Now + 1, 1));
                land.To(land.Now + 1);
                land.Report(severity, 60);
                // They get it in one tick, go for 8 and sew for 2.
                Require(land.Game.ReportPassiveChange(new("coat-order", "it-dried", "guild", land.Now, "home", 1, "coat", 1, "wet", "dry", ExpiresAt: land.Now + dry)), "Setup: it's dry.");
                land.Game.ReportPickup(new("coat-order", Me, "coat", 1, "dry", "home", "guild", 0, 1, 1, land.Now, 1, "ready"));
                land.Log.Clear();
                land.To(land.Until - 1);
                Require(land.Did("collect", "home") == (severity == 1 || dry == 12) && land.Did("operate", severity == 1 ? "shop" : "barn") == (severity == 1 || dry == 12),
                    $"Dry for {dry} ticks, severity {severity}: {land}");
            }

            // The coat is half done and at home. It can only be finished in the barn. Then there's just enough time for the rest of the work, but not for all of it.
            long needed = 4_000;
            foreach (bool tight in new[] { false, true })
            {
                using var land = new Land(Path.Combine(root, $"left-half-{severity}-{tight}.sim"), "home-barn:1", "", execution: "host") { Danger = "barn" };
                long opened = land.Learn("barn").Now;
                land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 5, "needle") { Resumable = true }]));
                land.Game.ReportFacility(new(Me, "barn", "guild", 1, land.Now, true, true, ["needle"]));
                land.Game.ReportFacility(new(Me, "home", "guild", 1, land.Now, true, true, []));
                land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "mending", 1, "whole", "home", "guild", opened + needed, Importance: 50));
                land.HoldWork = true;
                land.To(land.Now + 8);
                Require(land.Mind.Step is { Purpose: "operate" } sewing && land.Mind.Waiting, $"Setup: sewing in the barn. {land} {land.Mind.Step}");
                Require(land.Game.CheckpointOperation(new(Me, "coat-order", "coat", "guild", 0, land.Game.ResolveActor(new(ActorId: Me))!.Revision, land.Mind.Step!.Token, "half", land.Now, "barn", "guild", "mending", 1, "sew", 40, 3, "halfSewn", "a break")) != null, "Setup: half done.");
                land.HoldWork = false;
                land.Commit("rest", 60, "home", ticks: 60);
                for (int i = 0; i < 40 && land.Done("rest") == null; i++) land.To(land.Now + 1);
                Require(land.Mind is { Place: "home", Step: null }, $"Setup: back home. {land}");
                Require(land.Game.ContinueOperation(new(Me, "coat-order", "guild", 0, "half", "resume", land.Now)), "Setup: to be finished.");
                land.Game.DepositOrder(new("coat-order", Me, "coat", 1, "halfSewn", "home", "guild", 0, 1, land.Now, land.Now, 1));
                land.Report(severity, 60);
                land.Game.ReportPickup(new("coat-order", Me, "coat", 1, "halfSewn", "home", "guild", 0, 1, 1, land.Now, 1, "ready"));
                land.Log.Clear();
                // Picking it up takes one tick, as do the way there, the way back and handing it in. That leaves three for the work.
                needed = land.Now - opened + 7;
                land.To(land.Until - 1);
                Require(land.Did("collect", "home") == (severity == 1) && land.Did("deliver", "home") == (severity == 1), $"Half done, severity {severity}, tight {tight}: {land}");
                land.To(land.Until + 30);
                Require(land.Did("deliver", "home") == (severity == 1 || !tight), $"Half done, severity {severity}, tight {tight}, when it's over: {land}");
            }
        }
    }

    /// <summary>What the trip was worth to them is saved. In a damaged save it can't be just anything.</summary>
    private static void Saved(string root)
    {
        // It's only for a goal of their own. Otherwise saves stay as they were.
        foreach (string reason in new[] { "meal", "job" })
        {
            using var plain = new Land(Path.Combine(root, $"plain-{reason}.sim"), Row);
            plain.Learn("hall", "attic");
            plain.Report(1, 60);
            Reasons.Single(r => r.Name == reason).Give(plain);
            for (int i = 0; i < 10 && plain.Mind.Step == null; i++) plain.To(plain.Now + 1);
            Require(plain.Mind.Step is { NextAction: not null, Worth: null }, $"Without a goal, {reason}: {plain.Mind.Step}");
        }
        foreach (string? encoding in new[] { null, "br2" })
        {
            using var land = new Land(Path.Combine(root, $"saved-{encoding}.sim"), "home-hall:3 hall-attic:4", "", encoding: encoding, more: "toy-attic altar-home");
            land.Learn("hall", "attic");
            land.Report(1, 600);
            land.Game.AddNeed(new(Me, "faith", 100));
            land.Game.AddNeed(new(Me, "joy", 40));
            long until = land.Now + 4_000;
            void Goal(int revision, int budget) => Require(land.Game.SetAmbition(new(Me, "joy", revision, until, 5, Depth: 3, Budget: budget) { Rivals = [new("faith", until, 2)] }), "Setup: a goal.");
            Goal(1, 200);
            for (int i = 0; i < 40 && land.Mind.Step is not { Destination: "hall" }; i++) land.To(land.Now + 1);
            Require(land.Mind.Step is { Destination: "hall", NextAction: "play", Worth: > 0 }, $"What the trip is worth: {land.Mind.Step}");
            Goal(2, 5);
            land.Lose("faith", 61);
            land.Damaged("Invalid worth of a trip.", mind => mind["step"]!["worth"] = 0);
            land.Damaged("Invalid saved trip.", mind => mind["step"]!["worth"] = 1);
            land.To(land.Now + 40, reopen: true);
            Require(land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).Take(2).SequenceEqual(["hall", "attic"]), $"Saved on the way, {encoding}: {land}");
            // The last thing they did was playing, or the way home after that.
            foreach (var (what, edit) in new (string, Action<JsonNode>)[]
            {
                ("nothing", s => s["worth"] = 0), ("less than nothing", s => s["worth"] = -1), ("an action", s => { s["worth"] = 1; s["actionId"] = "play"; }), ("another reason", s => { s["worth"] = 1; s["purpose"] = "return"; }),
                ("no target", s => { s["worth"] = 1; s.AsObject().Remove("targetId"); }), ("nothing to do there", s => { s["worth"] = 1; s.AsObject().Remove("nextAction"); })
            })
                land.Damaged("Invalid worth of a trip.", mind =>
                {
                    var step = mind["lastResult"]!["step"]!;
                    foreach (var (key, value) in new[] { ("purpose", "seek"), ("targetId", "toy-attic"), ("nextAction", "play") }) step[key] = value;
                    step.AsObject().Remove("actionId");
                    edit(step);
                });
        }
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("every reason", EveryReason), ("on the way to a roof", OnTheWayToARoof), ("only fires", OnlyFires), ("around", Around), ("too slow", TooSlow), ("no reason", NoReason), ("edge", Edge), ("inside", Inside), ("two steps", TwoSteps), ("elsewhere", Elsewhere), ("later", Later), ("goals", Goals), ("slowly", Slowly), ("orders", Orders), ("tickets", Tickets), ("naps", Naps), ("in the middle", InTheMiddle), ("hungrier", Hungrier), ("random maps", RandomMaps), ("same", Same),
        ("smaller first", SmallerFirst), ("work farther on", WorkFartherOn), ("two desks", TwoDesks), ("early", Early), ("nowhere near", NowhereNear), ("way back", WayBack),
        ("any weather", AnyWeather), ("whatever they go for", WhateverTheyGoFor), ("between two roofs", BetweenTwoRoofs), ("not for everything", NotForEverything), ("not for good", NotForGood), ("few long calms", FewLongCalms), ("knows the pattern", KnowsThePattern), ("turns around", TurnsAround), ("not into the fire", NotIntoTheFire), ("a goal behind the roof", AGoalBehindTheRoof), ("woken in time", WokenInTime), ("only once forgotten", OnlyOnceForgotten), ("still not the rain", StillNotTheRain), ("never promised", NeverPromised), ("cooks for a goal", CooksForAGoal), ("works out", WorksOut), ("never the same", NeverTheSame), ("earns and buys", EarnsAndBuys), ("only the last place", OnlyTheLastPlace), ("waits for an order", WaitsForAnOrder), ("not the rain", NotTheRain), ("cooks first", CooksFirst), ("roof at the end", RoofAtTheEnd), ("one after the other", OneAfterTheOther), ("never seen", NeverSeen), ("only there", OnlyThere), ("lies down", LiesDown), ("when they go", WhenTheyGo), ("many trips", ManyTrips), ("stays in bed", StaysInBed), ("well under a roof", WellUnderARoof), ("with a goal", WithAGoal), ("weaker for good", WeakerForGood), ("under the roof", UnderTheRoof), ("no roof any more", NoRoofAnyMore), ("two storms", TwoStorms), ("not the storm", NotTheStorm), ("dies in a storm", DiesInAStorm), ("never left", NeverLeft),
        ("work past the fire", WorkPastTheFire),
        ("not any more", NotAnyMore), ("left unfinished", LeftUnfinished), ("saved", Saved),
        ("worst place", WorstPlace), ("only the fast", OnlyTheFast), ("other choices", OtherChoices), ("rights", Rights), ("any map", AnyMap), ("which other", WhichOther), ("roof in time", RoofInTime), ("still in time", StillInTime), ("leads and rights", LeadsAndRights), ("goal ways", GoalWays), ("order ways", OrderWays), ("without danger", WithoutDanger),
        ("called off", CalledOff), ("before a job opens", BeforeAJobOpens), ("from afar", FromAfar), ("nothing new", NothingNew), ("another end", AnotherEnd), ("back again", BackAgain), ("home again", HomeAgain), ("getting up", GettingUp), ("changing storm", ChangingStorm), ("another storm", AnotherStorm), ("any map in a storm", AnyMapInAStorm), ("long storm", LongStorm), ("any map in a long storm", AnyMapInALongStorm), ("where they looked", WhereTheyLooked), ("when a storm pauses", WhenAStormPauses), ("broken storm saves", BrokenStormSaves), ("storm and fire", StormAndFire),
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
