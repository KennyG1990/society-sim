#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>For tests that fill a list themselves: the overview must agree with what the engine does.</summary>
internal static class LimitProbe
{
    internal static LimitUse Row(EngineSession game, string limit) => game.ReadLimits().Limits.Single(x => x.Limit == limit);

    /// <summary>The overview promises exactly this many more places.</summary>
    internal static void Room(EngineSession game, string limit, long free, string? owner = null)
    {
        var row = Row(game, limit);
        if (row.Allowed - row.Used != free || owner != null && row.OwnerId != owner)
            throw new Exception($"Expected {free} free places in '{limit}'{(owner == null ? "" : $" of {owner}")}, got {row}.");
    }

    internal static string Full(string limit, long allowed, string? owner = null, string? setting = null, int below = 0) =>
        $"The limit '{limit}'{(owner == null ? "" : $" of {owner}")} is reached: {allowed}." +
        (setting == null ? "" : $" Set compaction.{setting} below {below} to go on.");
}

/// <summary>The engine tells how full each limit is, and a refused call names the same limit (#480).</summary>
internal static class LimitsContract
{
    internal static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    /// <summary>A world and its clock. Reopening replaces the session.</summary>
    private sealed class Play(EngineSession game)
    {
        internal EngineSession Game = game;
        internal long Now;
        internal int Map;

        internal void Advance()
        {
            Now++;
            Game.AdvanceAutonomy(new(Now, 512, Game.ReadAutonomy(new()).Batch + 1));
        }

        internal bool Place(string kind, string site, string? other = null) => Game.ReviseHabitat(new(++Map, kind, site, other));
    }

    /// <param name="Add">Takes one more place. Returns false if nothing happened.</param>
    /// <param name="End">Ends one of the first three entries, so that the engine can drop it from the next tick on.</param>
    /// <param name="Next">Moves the clock of the module to the next tick.</param>
    private sealed record Scene(string Limit, int Allowed, string Modules, Action<Play> Setup, Func<Play, int, bool> Add)
    {
        internal string? Owner { get; init; }
        internal string? OwnerId { get; init; }
        internal string? Part { get; init; }
        internal string? Setting { get; init; }
        internal Action<Play, int>? End { get; init; }
        internal Action<Play>? Next { get; init; }
        /// <summary>What the setting is while the world fills up. Then only live entries count.</summary>
        internal int? Retain { get; init; }
        internal bool SessionOnly { get; init; }
        public override string ToString() => Limit + (Retain == null ? "" : " with its setting on");
    }

    internal static HostManifest Manifest(string modules, string? encoding = null, string? setting = null, int retain = 0)
    {
        string[] enable = modules.Split(' ');
        var provides = new List<string> { "actorIds" };
        if (enable.Contains("behavior")) provides.AddRange(["opportunities", "actionOutcomes"]);
        if (enable.Contains("memory")) provides.Add("witnesses");
        if (enable.Contains("economy")) provides.AddRange(["accountIds", "openingBalances"]);
        int? On(string name) => setting == name ? retain : null;
        return new(1, "limits", [.. provides], enable)
        {
            CheckpointEncoding = encoding,
            Compaction = encoding != "br2" ? null : new CompactionPolicy(8, 8, 8)
            {
                RetainHabitatChanges = On("retainHabitatChanges"), RetainNeedDeltas = On("retainNeedDeltas"), RetainSettledOrders = On("retainSettledOrders"),
                RetainSettledHazards = On("retainSettledHazards"), RetainSustainedEvents = On("retainSustainedEvents")
            }
        };
    }

    private const string Behavior = "identity behavior";

    private static void Person(Play p, string id, string site = "home")
    {
        Guest(p, id);
        p.Game.EnrollActor(new(id, site, 10));
    }

    private static void Guest(Play p, string id)
    {
        p.Game.BindActor(new(id, id, "worker", Capabilities: ["witness"]));
        p.Game.AddNeed(new(id, "food", 90));
    }

    private static void Village(Play p) => Village(p, "ada", "bob");

    private static void Village(Play p, params string[] people)
    {
        var g = p.Game;
        g.DefineNeed(new("food", 100, 0));
        g.DefineResource(new("bread", 1_000_000));
        g.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
        g.SupplyTarget(new("oven", "bread", 1_000_000, 1));
        g.SetupAutonomy(new([new("home", ["far"], ["oven"]), new("far", ["home"], [])], Execution: "host", Retention: 100_000));
        foreach (string who in people) Person(p, who);
    }

    private static void Workshop(Play p, params Operation[] steps)
    {
        Village(p, "ada");
        p.Game.DefineProcedure(new("job", 1, steps) { PassiveTransitions = [new("dry", "raw", "dried"), new("wet", "dried", "raw")] });
        Employ(p, "ada");
    }

    private static void Employ(Play p, string who) => p.Game.ReportFacility(new(who, "home", "boss", 1, 0, true, true, []));

    /// <summary>Everyone holds one order at a time, so the first few belong to someone and the others to nobody yet.</summary>
    private static bool Order(Play p, int i)
    {
        if (i > 2) return p.Game.PostShortageOrder(new($"ask{i}", $"o{i}", $"item-o{i}", 1, "raw", "job", 1, "done", "home", "boss", 100_000));
        Hire(p, $"o{i}");
        return true;
    }

    private static void Hire(Play p, string order)
    {
        Person(p, $"for-{order}");
        Employ(p, $"for-{order}");
        Require(p.Game.OpenOrder(new(order, $"for-{order}", $"item-{order}", 1, "raw", "job", 1, "done", "home", "boss", 100_000, Source: "boss")), "Setup: the order.");
    }

    /// <summary>Goods that lie somewhere change by themselves, and the host reports each change.</summary>
    private static bool Weather(Play p, string order, int i)
    {
        return p.Game.ReportPassiveChange(new(order, $"seen{i}", "boss", 0, "home", 1, $"item-{order}", 1, i % 2 == 0 ? "raw" : "dried", i % 2 == 0 ? "dried" : "raw"));
    }

    private static void Store(Play p, string order)
    {
        Hire(p, order);
        Require(p.Game.DepositOrder(new(order, $"for-{order}", $"item-{order}", 1, "raw", "home", "boss", 0, 1, 0, 90_000, 1)), "Setup: the deposit.");
    }

    private static PendingStep? Working(Play p) => p.Game.ReadAutonomy(new("for-long")).Actor is { Waiting: false, Step: { Purpose: "operate" } step } && step.DueTick > p.Now ? step : null;

    private static void UntilWorking(Play p)
    {
        for (int guard = 0; Working(p) == null; guard++)
        {
            Require(guard < 8, $"Setup: nobody works. {p.Game.ReadAutonomy(new("for-long")).Actor}");
            p.Advance();
        }
    }

    /// <summary>Someone breaks off their work and goes on later.</summary>
    private static bool BreakOff(Play p, int i)
    {
        var g = p.Game;
        var done = g.CheckpointOperation(new("for-long", "long", "item-long", "boss", 0, g.ResolveActor(new(ActorId: "for-long"))!.Revision, Working(p)!.Token, $"break{i}",
            p.Now, "home", "boss", "job", 1, "carve", i + 1, 5_000, "half", "a break"));
        Require(g.ContinueOperation(new("for-long", "long", "boss", 0, $"break{i}", "resume", p.Now)), "Setup: the work must go on.");
        UntilWorking(p);
        return done.Kind == "checkpointed";
    }

    private const int Sleepers = 64;

    private static void Naps(Play p)
    {
        Village(p);
        p.Game.DefineNeed(new("rest", 100, 0));
        p.Game.DefineSustainedActivity(new("nap", 1, "home", 1, 9_000, 10_000, [new("rest", 1)], CheckInterval: 10_000));
        for (int i = 0; i < Sleepers; i++)
        {
            Guest(p, $"p{i}");
            p.Game.AddNeed(new($"p{i}", "rest", 10));
            p.Game.EnrollActor(new($"p{i}", "home", 75));
        }
        p.Advance();
    }

    /// <summary>Everyone reports once a tick that they're still at it.</summary>
    private static bool NextNap(Play p, int i)
    {
        string who = $"p{i % Sleepers}";
        int since = i / Sleepers;
        string nap = p.Game.SustainedActivityStatus(new(who)).Active.Single().OccurrenceId;
        bool said = p.Game.ReportSustainedActivity(new("limits", $"e{i}", who, nap, "nap", since == 0 ? "entered" : "occupied", p.Now, Elapsed: since)) != null;
        if (i % Sleepers == Sleepers - 1) p.Advance();
        return said;
    }

    private static Trade Sell(string kind, string id, string who, string? reference = null) => new(id, kind, who, 0, reference, Site: "s0", Good: "wheat", Units: 5);

    private static void Market(Play p)
    {
        foreach (string who in new[] { "ann", "ben" })
        {
            p.Game.BindActor(new(who, who, "trader", Capabilities: ["paidWork"]));
            p.Game.OpenAccount(new(who, "coin", 1_000_000));
        }
        for (int i = 0; i < 70; i++)
        {
            p.Game.Trade(Sell("stock", $"wheat{i}", "ann"));
            p.Game.Trade(Sell("stock", $"mill{i}", "ann") with { Good = "mill", Units = 1 });
        }
    }

    private static void Troop(Play p)
    {
        foreach (string who in new[] { "boss", "aide" }) p.Game.BindActor(new(who, who, "unit"));
        p.Game.DefineCommandGroup(new("hq", 0, "hq", "boss", Members: [new("aide")]));
    }

    private static void Tick(Play p, Action<string, long> advance)
    {
        p.Now++;
        advance($"tick{p.Now}", p.Now);
    }

    private static readonly Action<Play> Nothing = _ => { };
    private static readonly Action<Play> Command = p => Tick(p, (e, t) => p.Game.DeliverCommandOrders(new(e, t))), Diplomacy = p => Tick(p, (e, t) => p.Game.AdvanceDiplomacy(new(e, t))),
        Queues = p => Tick(p, (e, t) => p.Game.AdvanceQueues(new(e, t))), Sensors = p => Tick(p, (e, t) => p.Game.AdvanceSensors(new(e, t))),
        Supply = p => Tick(p, (e, t) => p.Game.AdvanceSupply(new(e, t))), Time = p => p.Advance();

    /// <summary>These end by themselves after tick 1.</summary>
    private static long Short(int i) => i < 3 ? 1 : 1_000;

    private static readonly Scene[] Scenes =
    [
        new("traitDefinitions", 256, "identity", Nothing, (p, i) => p.Game.DefineTrait(new($"t{i}")).Applied) { End = (p, i) => p.Game.RemoveTrait(new($"t{i}")) },
        new("traitCategories", 64, "identity", Nothing, (p, i) => p.Game.DefineTrait(new($"t{i}", $"c{i}")).Applied) { End = (p, i) => p.Game.RemoveTrait(new($"t{i}")) },
        new("traitExclusions", 2_048, "identity", p => { for (int i = 0; i < 66; i++) p.Game.DefineTrait(new($"t{i}")); }, (p, i) =>
        {
            int a = 0, r = i;
            while (r >= 65 - a) { r -= 65 - a; a++; }
            return p.Game.DefineTraitExclusion(new($"t{a}", $"t{a + 1 + r}")).Applied;
        }),
        new("actorTraits", 16, "identity", p => { p.Game.BindActor(new("bob", "bob", "worker")); for (int i = 0; i < 24; i++) p.Game.DefineTrait(new($"t{i}")); },
            (p, i) => p.Game.SetTraits(new("bob", [.. p.Game.TraitStatus(new("bob")).Actors[0].TraitIds, $"t{i}"])).Applied)
            { Owner = "actor", OwnerId = "bob", End = (p, i) => p.Game.SetTraits(new("bob", p.Game.TraitStatus(new("bob")).Actors[0].TraitIds.Where(t => t != $"t{i}").ToArray())) },

        new("needDefinitions", 1_024, Behavior, Village, (p, i) => p.Game.DefineNeed(new($"n{i}", 100, 0))),
        new("resourceDefinitions", 1_024, Behavior, Village, (p, i) => p.Game.DefineResource(new($"r{i}", 100))),
        new("actionDefinitions", 1_024, Behavior, Village, (p, i) => p.Game.DefineAction(new($"a{i}", 1, "bread", 1, 1, [new("food", 60)])).Applied),
        new("needs", 32, Behavior, p => { Village(p); for (int i = 0; i < 40; i++) p.Game.DefineNeed(new($"n{i}", 100, 0)); },
            (p, i) => p.Game.AddNeed(new("bob", $"n{i}", 90))) { Owner = "actor", OwnerId = "bob" },
        new("needDeltas", 65_536, Behavior, Village, (p, i) => p.Game.ReportNeedDelta(new("limits", $"d{i}", "ada", "food", i % 2 == 0 ? -1 : 1, 0, "host", "test")))
            { Setting = "retainNeedDeltas" },
        new("actors", 100_000, Behavior, p => { Village(p); for (int i = 0; i < 100_010; i++) Guest(p, $"p{i}"); }, (p, i) => p.Game.EnrollActor(new($"p{i}", "home", 10))),

        new("sites", 2_048, Behavior, Village, (p, i) => p.Place("add", $"s{i}")) { End = (p, i) => p.Place("retire", $"s{i}") },
        new("exits", 64, Behavior, p => { Village(p); for (int i = 0; i < 80; i++) p.Place("add", $"s{i}"); },
            (p, i) => p.Place("connect", "home", $"s{i}")) { Owner = "site", OwnerId = "home", End = (p, i) => p.Place(i == 0 ? "retire" : "disconnect", i == 0 ? "s0" : "home", i == 0 ? null : $"s{i}") },
        new("attachedTargets", 256, Behavior, p => { Village(p); for (int i = 0; i < 270; i++) p.Game.SupplyTarget(new($"t{i}", "bread", 5, 1)); },
            (p, i) => p.Place("attach", "home", $"t{i}")) { Owner = "site", OwnerId = "home", End = (p, i) => p.Place("detach", "home", $"t{i}") },
        new("siteTags", 16, Behavior, Village, (p, i) => p.Place("tag", "far", $"tag{i}")) { Owner = "site", OwnerId = "far", End = (p, i) => p.Place("untag", "far", $"tag{i}") },
        new("siteAttributes", 32, Behavior, Village, (p, i) => p.Game.ReviseHabitat(new(++p.Map, "measure", "far", $"a{i}") { Value = i }))
            { Owner = "site", OwnerId = "far", End = (p, i) => p.Place("unmeasure", "far", $"a{i}") },
        new("groupPlans", 1_024, Behavior, Village, (p, i) => p.Game.SetGroupPlan(new($"group{i}", 1, "home", []))),
        new("groupProjects", 64, Behavior, p => { Village(p); p.Game.SetGroupPlan(new("north", 1, "home", [new("food", "meals", 1)])); },
            (p, i) => p.Game.OfferProject(new("north", $"project{i}", 1, ["food"]))) { Owner = "group", OwnerId = "north" },
        new("rubrics", 256, Behavior, Village, (p, i) => p.Game.DefineRubric(new($"r{i}", 1))),
        new("likings", 64, Behavior, p => { Village(p); p.Game.SetCharacter(new("bob", 1) { Likings = new() { ["k0"] = 5 } }); }, (p, i) => p.Game.ReportHome(new("bob", i + 1, p.Now, null, [$"k{i + 1}"])))
            { Owner = "actor", OwnerId = "bob" },
        new("habitatChanges", 65_536, Behavior, Village, (p, i) => p.Place(i % 2 == 0 ? "tag" : "untag", "home", "busy")) { Setting = "retainHabitatChanges" },

        new("procedures", 256, Behavior, Village, (p, i) => p.Game.DefineProcedure(new("job", i + 1, [new("make", "raw", "done", 1)]))),
        new("facilityReports", 8_192, Behavior, p => { Village(p, "ada", "bob", "cid", "dee", "eve"); for (int i = 0; i < 2_000; i++) p.Place("add", $"s{i}"); },
            (p, i) => p.Game.ReportFacility(new(new[] { "ada", "bob", "cid", "dee", "eve" }[i / 2_000], $"s{i % 2_000}", "boss", 1, 0, true, true, []))),
        new("orders", 4_096, Behavior, p => Workshop(p, new Operation("make", "raw", "done", 1)), Order) { Setting = "retainSettledOrders" },
        new("orders", 4_096, Behavior, p => Workshop(p, new Operation("make", "raw", "done", 1)), Order)
            { Setting = "retainSettledOrders", Retain = 0, End = (p, i) => p.Game.ReturnOrder(new($"o{i}", $"for-o{i}", "boss", 0, "home", $"item-o{i}", 1, "raw")) },
        new("passiveChanges", 8_192, Behavior, p => { Workshop(p, new Operation("make", "raw", "done", 1)); for (int i = 0; i < 129; i++) Store(p, $"o{i:D3}"); },
            (p, i) => Weather(p, $"o{i / 64:D3}", i)) { Setting = "retainSettledOrders" },
        new("depositPassiveChanges", 64, Behavior, p => { Workshop(p, new Operation("make", "raw", "done", 1)); Store(p, "o001"); Store(p, "o000"); },
            (p, i) => Weather(p, "o000", i)) { Owner = "order", OwnerId = "o000" },
        new("operationCheckpoints", 64, Behavior, p => { Workshop(p, new Operation("carve", "raw", "done", 9_000) { Resumable = true }); Hire(p, "long"); UntilWorking(p); }, BreakOff)
            { Owner = "order", OwnerId = "long" },
        new("capacityReports", 4_096, Behavior, Village, (p, i) => p.Game.ReportCapacity(new("home", $"bench{i}", "boss", 1, 0, 1, true, "custody"))),

        new("agreements", 4_096, Behavior, p => { Village(p); p.Game.DefineAction(new("shift", 1, "bread", 1, 1, [new("food", 5)]) { AgreementOnly = true }); },
            (p, i) => p.Game.SubmitOffer(new($"offer{i}", 1, "ada", "bob", "office", Math.Max(p.Now, Short(i)), [new("t", "shift", 1, "oven", 2_000, 2_010)]))) { End = (_, _) => { }, Next = Time },
        new("entitlements", 4_096, Behavior, Village,
            (p, i) => p.Game.ReportEntitlement(new("limits", $"right{i}", "office", 1, p.Now, Math.Max(p.Now, Short(i)), true, SiteId: "home"))) { End = (_, _) => { }, Next = Time },
        new("commitments", 32, Behavior, p => { Village(p); p.Game.SupplyTarget(new("shut", "bread", 5, 1)); },
            (p, i) => p.Game.SetCommitment(new("bob", $"goal{i}", "bob", 1, "eat", p.Now, Math.Max(p.Now, Short(i)), 50, "shut")))
            { Owner = "actor", OwnerId = "bob", End = (_, _) => { }, Next = Time },
        new("helpConcerns", 16, Behavior, Village,
            (p, i) => p.Game.SetHelpConcern(new("ada", $"worry{i}", 1, 0, 1_000, 1, "assist", [new("bob", "assist", true)], NeedId: "food", Below: 30))) { Owner = "actor", OwnerId = "ada" },
        new("hazards", 256, Behavior, Village, (p, i) => p.Game.ReportHazard(new($"storm{i}", "site", 50, "storm", p.Now, null, 1, "tower", ["far"], Active: true))) { Setting = "retainSettledHazards" },
        new("hazards", 256, Behavior, Village, (p, i) => p.Game.ReportHazard(new($"storm{i}", "site", 50, "storm", p.Now, null, 1, "tower", ["far"], Active: true)))
            { Setting = "retainSettledHazards", Retain = 0, End = (p, i) => p.Game.ReportHazard(new($"storm{i}", "site", 0, "storm", p.Now, null, 2, "tower", ["far"], Active: false)) },
        new("sustainedActivities", 256, Behavior, Village, (p, i) => p.Game.DefineSustainedActivity(new("rest", i + 1, "home", 1, 1, 10, [new("food", 5)]))),
        new("heldAssets", 16, Behavior, p => { Village(p); p.Game.BindActor(new("hub", "hub", "institution")); },
            (p, i) => p.Game.BorrowAsset(new($"tool{i}", "tool", "hub", "ada", "bob", "lab", $"lend{i}", 0, "home", "good", 90_000, [new("home")], ["ada"]))) { Owner = "actor", OwnerId = "bob" },
        new("trackedAssets", 4_096, Behavior, p => { Village(p); p.Game.BindActor(new("hub", "hub", "institution")); for (int i = 0; i < 257; i++) Person(p, $"p{i}"); },
            (p, i) => p.Game.BorrowAsset(new($"tool{i}", "tool", "hub", "ada", $"p{i / 16}", "lab", $"lend{i}", p.Now, "home", "good", 90_000, [new("home")], ["ada"])))
            { End = (p, i) => { foreach (string state in new[] { "missing", "recovered" }) Require(p.Game.ReportAssetState(new($"tool{i}", $"{state}{i}", "lab", p.Now, "home", state == "missing" ? state : "good", state, 1, PossessionConfirmed: state != "missing", RecipientId: state == "recovered" ? "ada" : null)), "Setup: the item must come back."); }, Next = Time },
        new("sustainedEvents", 32_768, Behavior, Naps, NextNap) { Setting = "retainSustainedEvents" },
        new("inclinations", 8_192, Behavior, p => { Village(p); for (int i = 0; i < 130; i++) p.Game.BindActor(new($"p{i}", $"p{i}", "worker")); },
            (p, i) => p.Game.SetInclination(new($"p{i / 64}", $"f{i % 64}", 1, 1, 0, "host"))),
        new("inclinationFamilies", 64, Behavior, Village, (p, i) => p.Game.SetInclination(new("bob", $"f{i}", 1, 1, 0, "host"))) { Owner = "actor", OwnerId = "bob" },
        new("experiencedFamilies", 64, Behavior, Village, (p, i) => p.Game.RecordFamilyExperience(new($"e{i}", "ada", $"f{i}", 0, true, "witness"))) { Owner = "actor", OwnerId = "ada" },
        new("externalObservations", 65_536, Behavior, p => { Village(p); p.Game.BindActor(new("guest", "guest", "visitor")); p.Game.DefineAction(new("shift", 1, "bread", 1, 1, [new("food", 5)]) { AgreementOnly = true }); },
            (p, i) =>
            {
                long until = Math.Max(p.Now, Short(i));
                return p.Game.PermitOffer(new("limits", new($"visit{i}", 1, "ada", "guest", "office", until, [new("t", "shift", 1, "oven", p.Now, until + 1)]) { IdentityRevision = 1 },
                    1, p.Now, Math.Min(until, p.Now + 2), true));
            }) { End = (_, _) => { }, Next = Time },

        new("studyReadings", 4_096, Behavior + " deliberation", Village, (p, i) =>
        {
            int input = i == 0 ? 0 : p.Game.ReadStudy(new("levers")).NextInput;
            return p.Game.Measure(new($"m{i}", "levers", i == 3 ? "bob" : "ada", input, 2 * input + 1));
        }) { Owner = "study", OwnerId = "levers" },
        new("relationRules", 100, Behavior + " social", Village, (p, i) =>
        {
            bool set = p.Game.SetRelationRules(new(i + 1) { Fade = 5 });
            p.Advance();
            return set;
        }),
        new("moodCauses", 256, Behavior + " affect", Village, (p, i) => p.Game.DefineMoodCause(new($"c{i}", 10, 50))),
        new("activeMoodCauses", 64, Behavior + " affect", p => { Village(p); p.Game.SetMoodPolicy(new(0)); for (int i = 0; i < 70; i++) p.Game.DefineMoodCause(new($"c{i}", 1, 5_000)); },
            (p, i) => p.Game.RecordMoodCause(new($"e{i}", 0, "bob", $"c{i}"))) { Owner = "actor", OwnerId = "bob" },
        new("skillRustPolicies", 1_024, Behavior + " skills", Village, (p, i) => p.Game.SetSkillRustPolicy(new($"rust{i}", 0))),
        new("skillTalentUpdates", 256, Behavior + " skills", p => { Village(p); p.Game.SetSkillTalent(new("other", 0, "ada", "baking", 12_000, "born")); },
            (p, i) => p.Game.SetSkillTalent(new($"gift{i}", 0, "ada", "smithing", 10_000 + i, "born"))) { Owner = "actor", OwnerId = "ada", Part = "smithing" },

        new("supplyPolicies", 64, "identity economy commerce", Market, (p, i) => p.Game.Trade(Sell("supplyPolicy", $"policy{i}", "ann", $"wheat{i}") with { Site = null, Good = null, Price = 9, UnitCost = 2 }))
            { End = (p, i) => p.Game.Trade(new($"stop{i}", "retirePolicy", "ann", 0, $"policy{i}")) },
        new("procurementMandates", 64, "identity economy commerce", Market, (p, i) => p.Game.Trade(new($"plan{i}", "procure", "ben", 0, Site: "s1", Good: "wheat", Units: 2, Price: 5, Wage: 2, Due: 9_999)))
            { End = (p, i) => p.Game.Trade(new($"stop{i}", "stopProcurement", "ben", 0, $"plan{i}")) },
        new("freightBids", 256, "identity economy commerce", Market,
            (p, i) => p.Game.Trade(new Trade($"haul{i}", "freightBid", "ben", 0, Site: "s0", Good: "wheat", Units: 9, Wage: 1, Due: 9_999) { Destination = "s1", Transit = 1 }))
            { End = (p, i) => p.Game.Trade(new($"stop{i}", "withdrawBid", "ben", 0, $"haul{i}")) },
        new("workApplications", 256, "identity economy commerce", Market, (p, i) => p.Game.Trade(new($"apply{i}", "applyWork", "ben", 0, Site: "s0", Good: $"good{i}", Units: 5, Wage: 1, Due: 9_999)))
            { End = (p, i) => p.Game.Trade(new($"stop{i}", "withdrawWork", "ben", 0, $"apply{i}")) },
        new("workshops", 64, "identity economy commerce", Market,
            (p, i) => p.Game.Trade(new Trade($"shop{i}", "workshop", "ann", 0, $"wheat{i}", Site: "s0", Good: "bread", Units: 40, Price: 9, Wage: 2, Due: 9_999, Tool: $"mill{i}") { UnitCost = 1 }))
            { End = (p, i) => p.Game.Trade(new($"stop{i}", "shutWorkshop", "ann", 0, $"shop{i}")) },

        new("commandGroups", 4_096, "identity command", Troop, (p, i) => p.Game.DefineCommandGroup(new($"def{i}", p.Now, $"g{i}", "boss", "hq")))
            { End = (p, i) => p.Game.ManageCommandGroup(new($"end{i}", p.Now, $"g{i}", "dissolve", "boss")), Next = Command },
        new("commandGroupMembers", 1_024, "identity command", p => { Troop(p); for (int i = 0; i < 1_030; i++) p.Game.BindActor(new($"p{i}", $"p{i}", "unit")); },
            (p, i) => { p.Game.ManageCommandGroup(new($"add{i}", 0, "hq", "addMember", "boss", $"p{i}")); return true; })
            { Owner = "group", OwnerId = "hq", End = (p, i) => p.Game.ManageCommandGroup(new($"drop{i}", 0, "hq", "removeMember", "boss", $"p{i}")) },
        new("commandDelegations", 8_192, "identity command", Troop, (p, i) => p.Game.SetCommandDelegation(new($"give{i}", p.Now, $"d{i}", "hq", "boss", "aide", 1, ["orders"])))
            { End = (p, i) => p.Game.SetCommandDelegation(new($"end{i}", p.Now, $"d{i}", "hq", "boss", "aide", 2, ["orders"], Active: false)), Next = Command },
        new("standingDirectives", 4_096, "identity command", Troop, (p, i) => p.Game.SetStandingDirective(new($"set{i}", p.Now, $"s{i}", "hq", "boss", 1, "hold")))
            { End = (p, i) => p.Game.SetStandingDirective(new($"end{i}", p.Now, $"s{i}", "hq", "boss", 2, "hold", Active: false)), Next = Command },
        new("commandOrders", 16_384, "identity command", Troop, (p, i) => { p.Game.IssueCommandOrder(new($"order{i}", p.Now, $"o{i}", "hq", "boss", "advance", ExpiresAt: i < 3 ? 1 : 90_000)); return true; })
            { End = (_, _) => { }, Next = p => { Command(p); Command(p); } },
        new("treaties", 2_048, "identity diplomacy", Nothing, (p, i) => p.Game.DefineDiplomaticTreaty(new($"sign{i}", p.Now, $"pact{i}", "establish", "allied", [$"a{i}", $"b{i}"])))
            { End = (p, i) => p.Game.DefineDiplomaticTreaty(new($"end{i}", p.Now, $"pact{i}", "terminate")), Next = Diplomacy },
        new("postureRules", 2_048, "identity diplomacy", Nothing, (p, i) => p.Game.DefinePostureRule(new($"rule{i}", p.Now, $"r{i}", "global")))
            { End = (p, i) => p.Game.DefinePostureRule(new($"end{i}", p.Now, $"r{i}", "global", Active: false)), Next = Diplomacy },

        new("capabilities", 512, "identity queues", Nothing, (p, i) => p.Game.DefineCapability(new($"def{i}", 0, $"cap{i}"))),
        new("capabilityGrants", 4_096, "identity queues", p =>
            {
                // Ten items in the queue will unlock something, so ten places are taken before the first grant.
                p.Game.DefineCapability(new("know", 0, "know"));
                for (int i = 0; i < 4_110; i++) p.Game.BindActor(new($"p{i}", $"p{i}", "unit"));
                p.Game.DefineFacility(new("lab", 0, "lab", "lab", Paused: true));
                for (int i = 0; i < 10; i++)
                {
                    p.Game.DefineCapability(new($"def{i}", 0, $"cap{i}"));
                    p.Game.DefineQueueRecipe(new($"recipe{i}", 0, $"learn{i}", "lab", 10, GrantsCapabilityId: $"cap{i}", GrantsScope: "global"));
                    p.Game.EnqueueFacilityItem(new($"item{i}", 0, $"item{i}", "lab", $"learn{i}"));
                }
                Require(LimitProbe.Row(p.Game, "capabilityGrants").Used == 10, "Work that will unlock something has its place already.");
            }, (p, i) => p.Game.SetCapabilityGrant(new($"give{i}", p.Now, $"g{i}", "actor", $"p{i}", "know")))
            { End = (p, i) => p.Game.SetCapabilityGrant(new($"end{i}", p.Now, $"g{i}", "actor", $"p{i}", "know", false)) },
        // With nothing in the queue, a grant that ended keeps its place for the rest of the tick.
        new("capabilityGrants", 4_096, "identity queues supply", p =>
            {
                p.Game.DefineCapability(new("know", 0, "know"));
                for (int i = 0; i < 4_110; i++) p.Game.BindActor(new($"p{i}", $"p{i}", "unit"));
            }, (p, i) => p.Game.SetCapabilityGrant(new($"give{i}", p.Now, $"g{i}", "actor", $"p{i}", "know")))
            { End = (p, i) => p.Game.SetCapabilityGrant(new($"end{i}", p.Now, $"g{i}", "actor", $"p{i}", "know", false)), Next = Queues },
        new("facilities", 1_024, "identity queues", Nothing, (p, i) => p.Game.DefineFacility(new($"def{i}", p.Now, $"f{i}", "mill")))
            { End = (p, i) => p.Game.DefineFacility(new($"end{i}", p.Now, $"f{i}", "mill", Enabled: false)), Next = Queues },
        new("facilityRates", 256, "identity queues", Nothing, (p, i) => p.Game.SetFacilityRate(new($"set{i}", p.Now, $"m{i}", "global")))
            { End = (p, i) => p.Game.SetFacilityRate(new($"end{i}", p.Now, $"m{i}", "global", Active: false)), Next = Queues },
        new("queueRecipes", 1_024, "identity queues", Nothing, (p, i) => p.Game.DefineQueueRecipe(new($"def{i}", p.Now, $"r{i}", "mill", 1)))
            { End = (p, i) => p.Game.DefineQueueRecipe(new($"end{i}", p.Now, $"r{i}", "mill", 1, Active: false)), Next = Queues },
        new("queueItems", 8_192, "identity queues", p =>
            {
                p.Game.DefineQueueRecipe(new("def", 0, "grind", "mill", 1));
                for (int i = 0; i < 33; i++) p.Game.DefineFacility(new($"def{i}", 0, $"f{i}", "mill", MaxQueueDepth: 256, Paused: true));
            }, (p, i) => p.Game.EnqueueFacilityItem(new($"put{i}", p.Now, $"i{i}", $"f{i % 33}", "grind")))
            { End = (p, i) => p.Game.ManageQueueItem(new($"end{i}", p.Now, $"i{i}", "cancel")), Next = Queues },

        new("regions", 512, "identity regions", Nothing, (p, i) => p.Game.DefineRegion(new($"def{i}", 0, $"r{i}"))),
        new("regionEdges", 2_048, "identity regions", p => { for (int i = 0; i < 64; i++) p.Game.DefineRegion(new($"def{i}", 0, $"r{i}")); },
            (p, i) => p.Game.DefineRegionEdge(new($"edge{i}", 0, $"e{i}", $"r{i % 64}", $"r{(i % 64 + 1 + i / 64) % 64}"))),
        new("regionSites", 128, "identity regions", p => { p.Game.DefineRegion(new("def", 0, "north")); p.Game.DefineRegion(new("def2", 0, "a-south")); },
            (p, i) => p.Game.BindRegionSite(new($"bind{i}", 0, "north", $"s{i}", "bind"))) { Owner = "region", OwnerId = "north", End = (p, i) => p.Game.BindRegionSite(new($"end{i}", 0, "north", $"s{i}", "unbind")) },
        new("regionAffiliations", 256, "identity regions", p => p.Game.DefineRegion(new("def", 0, "north")),
            (p, i) => p.Game.ReportRegionPresence(new($"come{i}", 0, "north", $"clan{i}", 1))) { End = (p, i) => p.Game.ReportRegionPresence(new($"go{i}", 0, "north", $"clan{i}", 0)) },
        new("sensorPolicies", 256, "identity sensors", Nothing, (p, i) => p.Game.SetSensorPolicy(new($"set{i}", 0, $"clan{i}", StaleAfterTicks: 5)))
            { End = (p, i) => p.Game.SetSensorPolicy(new($"end{i}", 0, $"clan{i}", ClearAffiliationOverride: true)) },
        new("sensorTracks", 8_192, "identity sensors", p => p.Game.SetSensorPolicy(new("brief", 0, "brief", StaleAfterTicks: 1, LostAfterTicks: 2)),
            (p, i) => p.Game.ReportSensorDetection(new($"see{i}", p.Now, $"t{i}", i < 3 ? "brief" : "clan", "contact", 90, SiteId: "hill"))) { End = (_, _) => { }, Next = Sensors },
        new("sensorPolicyChanges", 128, "identity sensors", p => { foreach (string t in new[] { "b", "a" }) p.Game.ReportSensorDetection(new($"see-{t}", 0, t, "clan", "contact", 90, SiteId: "hill")); },
            (p, i) => p.Game.SetSensorPolicy(new($"set{i}", ++p.Now, "clan", StaleAfterTicks: 5_000 + i % 2, LostAfterTicks: 9_000, ConfidenceDecayPerTick: 0))) { Owner = "track", OwnerId = "a" },
        new("supplyNodes", 1_024, "identity supply", Nothing, (p, i) => p.Game.DefineSupplyNode(new($"def{i}", p.Now, $"n{i}", "depot", "ore", 5)))
            { End = (p, i) => p.Game.DefineSupplyNode(new($"end{i}", p.Now, $"n{i}", "depot", "ore", 5, Enabled: false)), Next = Supply },
        new("supplyEdges", 4_096, "identity supply", p => { for (int i = 0; i < 80; i++) p.Game.DefineSupplyNode(new($"def{i}", 0, $"n{i}", "depot", "ore", 5)); },
            (p, i) => p.Game.DefineSupplyEdge(new($"edge{i}", p.Now, $"e{i}", $"n{i % 80}", $"n{(i % 80 + 1 + i / 80) % 80}", "ore", 5)))
            { End = (p, i) => p.Game.DefineSupplyEdge(new($"end{i}", p.Now, $"e{i}", $"n{i}", $"n{i + 1}", "ore", 5, Open: false)), Next = Supply },
        new("supplyConsumers", 4_096, "identity supply", p => p.Game.DefineSupplyNode(new("def", 0, "n", "depot", "ore", 5)),
            (p, i) => p.Game.RegisterSupplyConsumer(new($"join{i}", p.Now, $"c{i}", "n", "ore", 1, 10)))
            { End = (p, i) => p.Game.RegisterSupplyConsumer(new($"end{i}", p.Now, $"c{i}", "n", "ore", 1, 10, Active: false)), Next = Supply },
        new("supplyRegimes", 256, "identity supply", Nothing, (p, i) => p.Game.SetSupplyRegime(new($"set{i}", p.Now, $"r{i}", "global")))
            { End = (p, i) => p.Game.SetSupplyRegime(new($"end{i}", p.Now, $"r{i}", "global", Active: false)), Next = Supply },

        new("turnAudiences", 256, "identity memory retrieval", p => { for (int i = 0; i < 270; i++) p.Game.RegisterActor($"p{i}"); },
            (p, i) => p.Game.ReplaceTurnContext(new(p.Game.TurnContextStatus(new("p0", $"p{i + 1}")).SessionId, "p0", $"p{i + 1}", 1, 7, [new("now", "Resting", "eye")]))) { SessionOnly = true }
    ];

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        Parallel.Invoke(() => CheckOrder(root), () => CheckSizes(root), () => CheckNobody(root), () => CheckCounts(root), () => CheckScenes(root));
        Console.WriteLine($"PASS: Limits (#480) {Scenes.Select(s => s.Limit).Distinct().Count()} limits show nearly full before and after a save, and the refused call names the same one.");
    }

    private static void CheckScenes(string root)
    {
        var wrong = new List<string>();
        Parallel.ForEach(Scenes, new ParallelOptions { MaxDegreeOfParallelism = 4 }, scene =>
        {
            try { Fill(root, scene); }
            catch (Exception ex) { lock (wrong) wrong.Add($"{scene}: {ex.Message}"); }
        });
        Require(wrong.Count == 0, $"{wrong.Count} wrong. " + string.Join(" | ", wrong));
    }

    internal static string Text(object value) => JsonSerializer.Serialize(value, EngineSession.Json);

    /// <summary>Everything a save says, without the number that goes up with each br2 save.</summary>
    private static string State(EngineSession game, string path)
    {
        game.ExportCheckpoint(path);
        var save = SaveEdits.Read(path);
        File.Delete(path);
        save.Remove("epoch");
        return save.ToJsonString();
    }

    private static void Fill(string root, Scene scene)
    {
        // The long lists take a while, so each of them uses one format.
        foreach (string? encoding in scene.Retain != null ? new[] { "br2" } : scene.Allowed > 8_000 ? [new[] { null, "br1", "br2" }[Array.IndexOf(Scenes, scene) % 3]] : new[] { null, "br2" })
        {
            string name = $"{scene.Limit}-{encoding ?? "plain"}{(scene.Retain == null ? "" : "-on")}", slot = Path.Combine(root, name + ".sim");
            var manifest = Manifest(scene.Modules, encoding, scene.Retain == null ? null : scene.Setting, scene.Retain ?? 0);
            var play = new Play(EngineSession.Connect(manifest, slot));
            try { Fill(scene, name, slot, manifest, play); }
            catch (Exception ex) when (!ex.Message.StartsWith(name, StringComparison.Ordinal)) { throw new Exception($"{name}: {ex.GetType().Name} {ex.Message}", ex); }
            finally { play.Game.Dispose(); }
            File.Delete(slot);
        }
    }

    private static void Fill(Scene scene, string name, string slot, HostManifest manifest, Play play)
    {
        int next = 0;
        LimitUse Row() => LimitProbe.Row(play.Game, scene.Limit);
        // Sizes belong to the last save. They have their own test.
        string All() => Text(play.Game.ReadLimits().Limits.Where(x => !x.Limit.EndsWith("Bytes", StringComparison.Ordinal)));
        void Add() => Require(scene.Add(play, next++), $"{name}: place {next} was not taken.");
        void Shows(long used, string when)
        {
            var row = Row();
            bool known = used > 0 || scene.Owner == null;
            var expected = new LimitUse(scene.Limit, used, scene.Allowed)
            {
                Owner = scene.Owner, OwnerId = known ? scene.OwnerId : row.OwnerId, OwnerPart = known ? scene.Part : row.OwnerPart,
                Setting = scene.Setting, SettingOn = scene.Setting == null ? null : scene.Retain != null
            };
            Require(row == expected, $"{name}, {when}: expected {expected}, got {row}.");
        }
        string full = LimitProbe.Full(scene.Limit, scene.Allowed, scene.Owner == null ? null : $"{scene.Owner} '{scene.OwnerId}'{(scene.Part == null ? "" : $" ('{scene.Part}')")}",
            scene.Retain == null ? scene.Setting : null, scene.Setting == "retainSettledOrders" ? 4_096 : scene.Allowed);
        // The refused call names the limit and the number, and changes nothing.
        void Refused(string when)
        {
            string before = State(play.Game, slot + ".a"), rows = All(), answer = "";
            int map = play.Map;
            long now = play.Now;
            try { scene.Add(play, next); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { answer = ex.Message; }
            (play.Map, play.Now) = (map, now);
            Require(answer == full, $"{name}, {when}: expected '{full}', got '{answer}'.");
            Require(State(play.Game, slot + ".a") == before, $"{name}, {when}: the refused call changed something.");
            Require(All() == rows, $"{name}, {when}: the refused call changed the overview.");
        }
        void Reopen(HostManifest with)
        {
            play.Game.Save();
            play.Game.Dispose();
            play.Game = EngineSession.Connect(with, slot);
        }

        scene.Setup(play);
        long start = Row().Used;
        Require(start < scene.Allowed / 2, $"{name}: nothing to fill, {Row()}.");
        Add();
        // Until then another owner may be the fullest one.
        for (; next < scene.Allowed - 1 - start; Add()) { }
        long used = scene.Owner == null ? start + next : Row().Used;
        for (; used < scene.Allowed - 1; used++) Add();
        Shows(scene.Allowed - 1, "nearly full");

        // Reading changes nothing, and a save keeps it all.
        string state = State(play.Game, slot + ".a"), rows = All();
        Require(All() == rows && State(play.Game, slot + ".a") == state, $"{name}: reading the limits changed something.");
        if (!scene.SessionOnly)
        {
            Reopen(manifest);
            Shows(scene.Allowed - 1, "nearly full after reopening");
            Require(All() == rows, $"{name}: reopening changed the overview.\n{rows}\n{All()}");
        }
        Add();
        Shows(scene.Allowed, "full");
        Refused("full");
        if (scene.SessionOnly)
        {
            Reopen(manifest);
            Shows(0, "in a new session");
            return;
        }
        Reopen(manifest);
        Shows(scene.Allowed, "full after reopening");
        Refused("full after reopening");

        if (scene.End != null)
        {
            for (int i = 0; i < 3; i++) scene.End(play, i);
            // Some lists keep an entry for the rest of the tick in which it ended.
            Shows(scene.Next == null ? scene.Allowed - 3 : scene.Allowed, "three ended");
            if (scene.Next != null)
            {
                Refused("three ended in this tick");
                scene.Next(play);
                if (Row().Used == scene.Allowed) scene.Next(play);
            }
            Shows(scene.Allowed - 3, "three ended earlier");
            for (int i = 0; i < 3; i++) Add();
            Shows(scene.Allowed, "three more");
            Refused("three more");
        }
        // The message says how to go on. Then it has to work.
        if (scene.Setting == null || scene.Retain != null) return;
        Reopen(Manifest(scene.Modules, "br2", scene.Setting));
        // Nothing here is settled except the map changes, which stand in the map itself.
        Require(Row() is { SettingOn: true } on && on.Allowed >= scene.Allowed && (scene.Limit != "habitatChanges" || on.Used == 0), $"{name}: the setting is on, got {Row()}.");
        if (scene.Limit is "habitatChanges" or "needDeltas") for (int i = 0; i < 1_000; i++) Add();
    }

    /// <summary>All limits of the modules that are on, always in this order.</summary>
    private static void CheckOrder(string root)
    {
        const string all = "identity memory retrieval economy behavior deliberation affect skills social commerce command diplomacy queues regions sensors supply";
        string slot = Path.Combine(root, "order.sim");
        string[] expected = [.. Scenes.Select(s => $"{s.Limit} {s.Allowed} {s.Owner} {s.Setting}").Distinct(),
            "releasedCapacities 8192  "];
        static string Line(LimitUse x) => $"{x.Limit} {x.Allowed} {x.Owner} {x.Setting}";
        string rows;
        using (var game = EngineSession.Connect(Manifest(all, "br1"), slot))
        {
            var read = game.ReadLimits().Limits;
            Require(read.Select(Line).Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)),
                "Every limit needs a scene that fills it (releasedCapacities has its own in ReusableCapacity): " + string.Join(", ", read.Select(Line).Except(expected).Concat(expected.Except(read.Select(Line)))));
            Require(read.All(x => x.Used == 0 && x.OwnerId == null && x.OwnerPart == null), "An empty world uses nothing.");
            game.Save();
            rows = Text(game.ReadLimits());
            Require(game.ReadLimits().Limits.Skip(read.Length).Select(x => $"{x.Limit} {x.Allowed}").SequenceEqual(["saveBytes 134217728", "unpackedSaveBytes 268435456"]), $"Sizes come last: {rows}");
        }
        using (var game = EngineSession.Connect(Manifest(all, "br1"), slot)) Require(Text(game.ReadLimits()) == rows, "A reopened world must show the same.");
        // A module that is off shows nothing, also when its records are kept.
        using (var game = EngineSession.Connect(Manifest("identity command"), Path.Combine(root, "few.sim")))
            Require(string.Join(' ', game.ReadLimits().Limits.Select(x => x.Limit)) == "traitDefinitions traitCategories traitExclusions actorTraits commandGroups commandGroupMembers commandDelegations standingDirectives commandOrders", $"Only identity and command are on: {Text(game.ReadLimits())}");
        using (var game = EngineSession.Connect(Manifest("memory"), Path.Combine(root, "none.sim"))) Require(game.ReadLimits().Limits.Length == 0, "Nothing here has a limit.");
        var closed = EngineSession.Connect(Manifest("identity"), Path.Combine(root, "closed.sim"));
        closed.Dispose();
        try { closed.ReadLimits(); throw new Exception("A closed session can't be read."); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>What counts and what doesn't, where the scenes that fill a list can't tell.</summary>
    private static void CheckCounts(string root)
    {
        void In(string modules, string name, Action<Play> scene, string? setting = null, int retain = 0)
        {
            var play = new Play(EngineSession.Connect(Manifest(modules, setting == null ? null : "br2", setting, retain), Path.Combine(root, $"counts-{name}.sim")));
            try { scene(play); }
            finally { play.Game.Dispose(); }
        }
        void Uses(Play p, string limit, long used, string when, string? owner = null)
        {
            var row = LimitProbe.Row(p.Game, limit);
            Require(row.Used == used && (owner == null || row.OwnerId == owner), $"{when}: expected {used} of '{limit}', got {row}.");
        }

        In(Behavior, "inclination", p =>
        {
            Village(p);
            for (int i = 1; i <= 5; i++) p.Game.SetInclination(new("bob", "tea", i, i, 0, "host"));
            Uses(p, "inclinations", 1, "Only the latest revision stays");
        });
        In(Behavior, "deposit", p =>
        {
            Workshop(p, new Operation("make", "raw", "done", 1));
            Store(p, "o1");
            for (int i = 0; i < 2; i++) Weather(p, "o1", i);
            Uses(p, "depositPassiveChanges", 2, "Two changes", "o1");
            Require(p.Game.ReportPickup(new("o1", "for-o1", "item-o1", 1, "raw", "home", "boss", 0, 1, 1, 0, 1, "ready")), "Setup: it's ready.");
            for (int i = 0; p.Game.OrderStatus(new("o1")).Holder == null; i++)
            {
                Require(i < 8, $"Setup: nobody takes it. {p.Game.OrderStatus(new("o1"))}");
                p.Advance();
                if (p.Game.ReadAutonomy(new("for-o1")).Actor is { Waiting: true, Step: { Work: { } work } step })
                    p.Game.RespondAutonomy(new("for-o1", step.Token, true) { Work = new(work.OrderId, work.SubjectId, work.Quantity, work.Output, "home", work.Source) });
            }
            Uses(p, "depositPassiveChanges", 0, "Nothing lies around");
            Require(p.Game.DepositOrder(new("o1", "for-o1", "item-o1", 1, "raw", "home", "boss", 0, 2, p.Now, 90_000, 1)), "Setup: put down again.");
            Uses(p, "depositPassiveChanges", 0, "Put down again, and nothing has happened to it since");
            Uses(p, "passiveChanges", 2, "The world keeps both");
        });
        In(Behavior + " affect", "mood", p =>
        {
            Village(p);
            p.Game.SetMoodPolicy(new(0));
            p.Game.DefineMoodCause(new("song", 1, 2));
            p.Game.DefineMoodCause(new("feast", 1, 50));
            foreach (string cause in new[] { "song", "feast" }) p.Game.RecordMoodCause(new(cause, 0, "bob", cause));
            Uses(p, "activeMoodCauses", 2, "Both", "bob");
            // Each module goes by the latest tick it has heard of.
            for (int i = 0; i < 3; i++) p.Advance();
            Uses(p, "activeMoodCauses", 2, "Nothing new yet", "bob");
            p.Game.RecordMoodCause(new("late", 3, "ada", "feast"));
            Uses(p, "activeMoodCauses", 1, "The song is over", "ada");
        });
        In(Behavior + " skills", "talent", p =>
        {
            Village(p);
            foreach (string who in new[] { "bob", "ada" }) p.Game.SetSkillTalent(new(who, 0, who, "baking", 12_000, "born"));
            Uses(p, "skillTalentUpdates", 1, "The first by ID", "ada");
        });
        In("identity economy commerce", "mandate", p =>
        {
            Market(p);
            p.Game.Trade(new("plan", "procure", "ben", 0, Site: "s1", Good: "wheat", Units: 2, Price: 5, Wage: 2, Due: 1));
            p.Game.Trade(new("look", "source", "ben", 2, "plan"));
            Uses(p, "procurementMandates", 1, "Expired, but not stopped");
            p.Game.Trade(new("stop", "stopProcurement", "ben", 2, "plan"));
            Uses(p, "procurementMandates", 0, "Stopped");
        });
        In("identity sensors", "track", p =>
        {
            for (int i = 0; i < 3; i++) p.Game.ReportSensorDetection(new($"see{i}", 0, $"t{i}", "clan", "contact", 90, SiteId: "hill"));
            p.Game.ReportSensorDetection(new("later", 5, "t9", "other", "contact", 90, SiteId: "hill"));
            Uses(p, "sensorTracks", 4, "All are known");
            p.Game.SetSensorPolicy(new("brief", 5, "clan", StaleAfterTicks: 1, LostAfterTicks: 2));
            Uses(p, "sensorTracks", 1, "Three are lost");
        });
        // Everyone who is still at it keeps two reports: when it began, and the latest.
        foreach (int retain in new[] { 2, 100 })
            In(Behavior, $"nap{retain}", p =>
            {
                Naps(p);
                for (int i = 0; i < 5 * Sleepers; i++) NextNap(p, i);
                Uses(p, "sustainedEvents", 2 * Sleepers, "All are at it");
                string nap = p.Game.SustainedActivityStatus(new("p0")).Active.Single().OccurrenceId;
                p.Game.ReportSustainedActivity(new("limits", "up", "p0", nap, "nap", "released", p.Now, Elapsed: 5));
                Uses(p, "sustainedEvents", 2 * (Sleepers - 1) + Math.Min(retain, 6), "One of them has six reports and is up");
            }, "retainSustainedEvents", retain);
    }

    /// <summary>The size of the last save, or of the file that was opened.</summary>
    private static void CheckSizes(string root)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string slot = Path.Combine(root, $"sizes-{encoding ?? "plain"}.sim"), copy = slot + ".copy";
            var manifest = Manifest("memory", encoding);
            void Sizes(EngineSession game, string file, string when)
            {
                long stored = new FileInfo(file).Length - 50, unpacked = SaveEdits.Read(file).ToJsonString(EngineSession.Json).Length;
                var expected = new List<LimitUse> { new("saveBytes", stored, 134_217_728) };
                if (encoding != null) expected.Add(new("unpackedSaveBytes", unpacked, 268_435_456));
                Require(game.ReadLimits().Limits.SequenceEqual(expected), $"{encoding ?? "plain"}, {when}: expected {string.Join(' ', expected)}, got {string.Join(' ', game.ReadLimits().Limits.AsEnumerable())}.");
            }
            using (var game = EngineSession.Connect(manifest, slot))
            {
                Require(game.ReadLimits().Limits.Length == 0, "Nobody knows the size before the first save.");
                game.RegisterActor("ann");
                for (int i = 0; i < 50; i++) game.Observe(new($"seen{i}", i, $"A bell sounded {i} times.", ["ann"]));
                game.Save();
                Sizes(game, slot, "saved");
                for (int i = 50; i < 90; i++) game.Observe(new($"seen{i}", i, $"A bell sounded {i} times.", ["ann"]));
                Sizes(game, slot, "not saved again");
                string ticket = game.BeginSave();
                while (game.SaveStatus(ticket).State == "writing") System.Threading.Thread.Sleep(1);
                Sizes(game, slot, "saved in the background");
                game.Observe(new("last", 99, "Silence.", ["ann"]));
                File.WriteAllBytes(copy, game.ExportCheckpointBytes());
                Sizes(game, copy, "exported");
            }
            using (var game = EngineSession.Connect(manifest, slot)) Sizes(game, slot, "opened");
        }
    }

    /// <summary>Of several equally full owners it's always the first by ID, whatever came first.</summary>
    private static void CheckNobody(string root)
    {
        string slot = Path.Combine(root, "nobody.sim");
        var game = EngineSession.Connect(Manifest(Behavior), slot);
        var play = new Play(game);
        Village(play, "zoe", "eve", "bob");
        Require(LimitProbe.Row(game, "needs") is { Used: 1, OwnerId: "bob" } && LimitProbe.Row(game, "exits") is { Used: 1, OwnerId: "far" } &&
            LimitProbe.Row(game, "commitments") is { Used: 0, OwnerId: "bob" }, $"The first by ID: {Text(game.ReadLimits())}");
        game.DefineNeed(new("fun", 100, 0));
        game.AddNeed(new("eve", "fun", 90));
        Require(LimitProbe.Row(game, "needs") is { Used: 2, OwnerId: "eve" }, "The fullest one.");
        // A retired place no longer counts, and neither does the road to it.
        play.Place("add", "a-new");
        play.Place("connect", "a-new", "far");
        play.Place("connect", "a-new", "home");
        Require(LimitProbe.Row(game, "exits") is { Used: 2, OwnerId: "a-new" } && LimitProbe.Row(game, "sites").Used == 3, "Three places in a ring.");
        play.Place("retire", "a-new");
        Require(LimitProbe.Row(game, "exits") is { Used: 1, OwnerId: "far" } && LimitProbe.Row(game, "sites").Used == 2, $"Two are left: {Text(game.ReadLimits())}");
        // What is gone can come back, also as the very first thing after opening.
        play.Place("detach", "home", "oven");
        play.Place("disconnect", "home", "far");
        foreach (var (kind, other, limit) in new[] { ("attach", "oven", "attachedTargets"), ("connect", "far", "exits") })
        {
            game.Save();
            game.Dispose();
            play.Game = game = EngineSession.Connect(Manifest(Behavior), slot);
            Require(play.Place(kind, "home", other) && LimitProbe.Row(game, limit).Used == 1, $"{other} must come back: {LimitProbe.Row(game, limit)}");
        }
        game.Dispose();
    }
}

/// <summary>A save that is too large counts as full, and only the limit that refused it does. It makes the limits smaller for every world, so nothing else may run.</summary>
[RunsAlone]
internal static class SaveSizeLimitsContract
{
    internal static void Check(string root)
    {
        // The real ones are 128 and 256 MiB.
        foreach (string name in new[] { "SaveLimit", "UnpackedSaveLimit" })
        {
            var limit = typeof(EngineSession).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var allowed = limit.GetType().GetProperty("Allowed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            int real = (int)allowed.GetValue(limit)!;
            string row = name == "SaveLimit" ? "saveBytes" : "unpackedSaveBytes", slot = Path.Combine(root, $"large-{row}.sim");
            using var game = EngineSession.Connect(LimitsContract.Manifest("memory", "br1"), slot);
            game.RegisterActor("ann");
            var random = new Random(1);
            for (int i = 0; i < 300; i++) game.Observe(new($"seen{i}", i, Convert.ToHexString(BitConverter.GetBytes(random.NextInt64())), ["ann"]));
            game.Save();
            var before = game.ReadLimits().Limits;
            try
            {
                allowed.SetValue(limit, 3_000);
                string answer = "";
                try { game.Save(); }
                catch (InvalidDataException ex) { answer = ex.Message; }
                LimitsContract.Require(answer.StartsWith($"The limit '{row}' is reached: ", StringComparison.Ordinal), $"{row}: the save must be refused, got '{answer}'.");
                LimitsContract.Require(game.ReadLimits().Limits.All(x => x.Limit == row ? x.Used == 3_000 && x.Allowed == 3_000 : before.Contains(x)), $"{row}: only this one is full: {LimitsContract.Text(game.ReadLimits())}");
            }
            finally { allowed.SetValue(limit, real); }
            game.Save();
            LimitsContract.Require(game.ReadLimits().Limits.SequenceEqual(before), $"{row}: a save that fits counts again.");
        }
        Console.WriteLine("PASS: SaveSizeLimits (#480) a save that is too large is refused and counts as full until one fits again.");
    }
}
