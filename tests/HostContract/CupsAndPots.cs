#nullable enable
using SocietySim.Hosting;

/// <summary>Whoever needs a cup before they can drink, and when they still go for one (#568, #612).</summary>
internal static class CupsAndPotsContract
{
    private const string Who = "ann";

    public static void Check(string directory)
    {
        BehindTheCamp();
        NotWithThisCup();
        ThroughTheGorge();
        TwoThingsAtOnce();
        Console.WriteLine("PASS: #612 they fetch a cup if they need one for a drink that's worth it, and otherwise drink");
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private sealed class Kitchen : IDisposable
    {
        internal EngineSession Game { get; }
        private readonly List<string> log = [];
        internal int Drinks { get; private set; }
        internal int Cups { get; private set; }
        internal int Cold { get; private set; }
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Ann => Game.ReadAutonomy(new(Who)).Actor!;

        /// <summary>Things are shelves or pots, such as "camp=shelf,pot-a". Roads are "a-b" or "a-b:3".</summary>
        internal Kitchen(string roads, string things, int warmth, int cup, int decay, int cupLasts = 50, int uses = 30, int warms = 20, int cold = 0, int weight = 10, int most = 100, int fetchTime = 1, int retention = 100_000, bool hands = false)
        {
            Game = EngineSession.Connect(new(1, "kitchen", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
            Game.DefineNeed(new("warmth", 100, cold, weight)); Game.DefineNeed(new("cup", most, decay));
            if (hands) Game.DefineNeed(new("hands", 100, 0));
            foreach (string goods in new[] { "tea", "shelf" }) Game.DefineResource(new(goods, 1_000_000));
            Game.DefineAction(new("drink", 1, "tea", 1, 1, [new("warmth", warms), new("cup", -uses), .. hands ? new NeedEffect[] { new("hands", -30) } : []])); Game.DefineAction(new("fetch", 1, "shelf", 1, fetchTime, [new("cup", cupLasts)]));
            var ways = roads.Split(' ').Select(r => r.Split('-', ':')).SelectMany(p => { int t = p.Length > 2 ? int.Parse(p[2]) : 1; return new[] { (From: p[0], To: p[1], Ticks: t), (From: p[1], To: p[0], Ticks: t) }; }).ToArray();
            var at = things.Split(' ').Select(t => t.Split('=')).ToDictionary(t => t[0], t => t[1].Split(','));
            foreach (string thing in at.Values.SelectMany(t => t)) Game.SupplyTarget(new(thing, thing.StartsWith("shelf") ? "shelf" : "tea", 900_000, 1));
            Game.SetupAutonomy(new([.. ways.Select(w => w.From).Distinct().Order(StringComparer.Ordinal).Select(p => new Site(p, [.. ways.Where(w => w.From == p).Select(w => w.To)], at.GetValueOrDefault(p) ?? []))], Execution: "host", Retention: retention));
            int revision = 0;
            foreach (var w in ways.Where(w => w.Ticks > 1)) Game.ReviseHabitat(new(++revision, "connect", w.From, w.To, w.Ticks));
            Game.BindActor(new(Who, Who, "person"));
            Game.AddNeed(new(Who, "warmth", warmth)); Game.AddNeed(new(Who, "cup", cup));
            if (hands) Game.AddNeed(new(Who, "hands", 100));
        }

        internal Kitchen Start(string place) { Game.EnrollActor(new(Who, place)); return this; }

        /// <summary>A drink only works at pots that aren't empty.</summary>
        internal Kitchen To(long until)
        {
            while (Now < until)
            {
                if (Ann is { Waiting: true, Step: { } step })
                {
                    bool works = step.TargetId?.StartsWith("empty") != true || step.ActionId == null;
                    Game.RespondAutonomy(new(Who, step.Token, works));
                    if (step.ActionId == "drink" && works) Drinks++;
                    if (step.ActionId == "fetch") Cups++;
                    log.Add($"{Now}{(step.ActionId == null ? ">" + step.Destination : ":" + step.TargetId + (works ? "+" : "-"))}");
                    continue;
                }
                Game.AdvanceAutonomy(new(Now + 1, 64, Game.ReadAutonomy(new()).Batch + 1));
                if (Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "warmth").Level == 0) Cold++;
            }
            return this;
        }
        public override string ToString() => string.Join(" ", log.Take(50)) + $" ({Drinks} drinks, {Cups} cups)";
        public void Dispose() => Game.Dispose();
    }

    // The pot at the camp is always empty. They know a full one in the barn, but no cup lasts that far. So it's no reason to turn around while they look for something else, however far they have to go.
    private static void BehindTheCamp()
    {
        foreach (int decay in new[] { 10, 20 })
            foreach (int behind in new[] { 1, 2, 3, 5 })
            {
                string road = string.Join(" ", Enumerable.Range(1, behind).Select(i => (i == 1 ? "camp" : "r" + (i - 1)) + "-" + (i == behind ? "inn" : "r" + i)));
                using var kitchen = new Kitchen("barn-camp:8 " + road, "barn=pot-far camp=empty,shelf inn=pot,shelf-inn", 20, 0, decay, most: 50).Start("barn").To(400);
                Require(kitchen.Drinks > 0, $"The inn is {behind} places away, a cup loses {decay}: {kitchen}");
            }
    }

    // The cup in their hand would do for one tea, but losing it as it is costs more than the tea gives. With a fresh one it's worth it.
    private static void NotWithThisCup()
    {
        using var kitchen = new Kitchen("camp-a camp-b:5 b-c:2 camp-d", "camp=pot,shelf", 60, 70, 10, cupLasts: 40, uses: 40, warms: 70, cold: 3, weight: 2, fetchTime: 3, retention: 10).Start("camp").To(300);
        Require(kitchen.Drinks > 10 && kitchen.Cold == 0, $"They keep warm: {kitchen}, cold for {kitchen.Cold} ticks.");
    }

    // The short way to the pot leads past some wolves, which the tea is well worth. The safe way takes longer than a cup lasts.
    private static void ThroughTheGorge()
    {
        foreach (int severity in new[] { 0, 5 })
        {
            using var kitchen = new Kitchen("camp-gorge gorge-inn camp-inn:9", "camp=shelf inn=pot", 20, 0, 10, cupLasts: 60, uses: 20).Start("camp").To(12);
            if (severity > 0) kitchen.Game.ReportHazard(new("wolves", "site", severity, "wolves", kitchen.Now, 5_000, 1, "watch", ["gorge"]));
            int before = kitchen.Drinks;
            kitchen.To(100);
            Require(kitchen.Drinks > before && kitchen.Cups < 40, $"Wolves of {severity}: {kitchen}");
        }
    }

    // A tea takes a cup and a warm pair of hands. The cup is fine, but their hands aren't, and nothing here helps with that. One of two isn't enough.
    private static void TwoThingsAtOnce()
    {
        using var kitchen = new Kitchen("camp-inn", "camp=pot,shelf", 20, 100, 0, hands: true);
        kitchen.Game.ReportNeedDelta(new("kitchen", "frost", Who, "hands", -90, 0, "guild", "frost"));
        kitchen.Start("camp").To(30);
        Require(kitchen.Drinks == 0 && kitchen.Cups == 0, $"They'd fetch a cup for nothing: {kitchen}");
    }
}
