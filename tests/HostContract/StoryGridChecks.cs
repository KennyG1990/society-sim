#nullable enable
using SocietySim.Hosting;

/// <summary>The grid that shows which part changes what (#727) finds a link that's there, and nothing where there's none.</summary>
internal static class StoryGridContract
{
    public static void Check(string directory)
    {
        WhatsMoreThanChance();
        AFoundLink();
        BothWays();
        Console.WriteLine("PASS: #727 the grid shows what a module changes");
    }

    // The smallest cases on both sides, worked out by hand: eleven worlds that all go one way happen twice in 2,048 times.
    private static void WhatsMoreThanChance()
    {
        foreach (var (up, down, clear) in new[] { (0, 0, false), (10, 0, false), (11, 0, true), (0, 11, true), (14, 1, true), (13, 1, false), (20, 5, false), (25, 5, true), (5, 25, true), (50, 50, false), (600, 400, true), (520, 480, false) })
            if (StoryGrid.Clear(up, down) != clear) throw new Exception($"{up} up and {down} down: {!clear}");
    }

    // Whoever plays these worlds makes everybody needier whenever there's a chronicle. Nothing in the engine does that. So only that row may show it, and only in what follows from it.
    private static void AFoundLink()
    {
        string[] rows = StoryGrid.Draw(["chronicle", "sensors"], 0, 40, () => new Needier()).Split('\n'), plain = StoryGrid.Draw(["chronicle", "sensors"], 0, 40).Split('\n');
        string[] Row(string[] grid, string module) => [.. grid.Single(r => r.StartsWith($"| `{module}`", StringComparison.Ordinal)).Split('|').Select(f => f.Trim())];
        int empty = Array.IndexOf([.. rows.Single(r => r.StartsWith("| Switched off", StringComparison.Ordinal)).Split('|').Select(f => f.Trim())], "Empty needs");
        if (Row(rows, "chronicle")[empty] != "less") throw new Exception($"The link isn't found:\n{string.Join('\n', rows)}");
        foreach (var (grid, module) in new[] { (rows, "sensors"), (plain, "sensors"), (plain, "chronicle") })
            if (Row(grid, module).Any(f => f is "more" or "less")) throw new Exception($"There's nothing to find for {module}:\n{string.Join('\n', grid)}");
        if (StoryGrid.Draw(["chronicle"], 0, 40, () => new Needier()) != StoryGrid.Draw(["chronicle"], 0, 40, () => new Needier())) throw new Exception("The same worlds give another grid.");
    }

    // The same, but in every other world they get less needy from it. That makes a difference in most worlds, and still says nothing about where it leads.
    private static void BothWays()
    {
        string grid = StoryGrid.Draw(["chronicle"], 0, 60, () => new Needier(bothWays: true));
        string[] row = [.. grid.Split('\n')[^1].Split('|').Select(f => f.Trim())];
        if (row.Any(f => f is "more" or "less") || int.Parse(row[2]) < 20) throw new Exception($"It goes both ways:\n{grid}");
    }

    private sealed class Needier(bool bothWays = false) : StoryRule
    {
        private HostManifest world = null!;
        private int times;
        internal override string Name => "needier";
        internal override void Begin(HostManifest manifest) => world = manifest;
        internal override void After(Step step, Answer answer, StoryGame game)
        {
            if (!world.Enable.Contains("chronicle") || !game.Lives || ++times % 5 != 0) return;
            bool fill = bothWays && world.World.Sum(c => c) % 2 == 0;
            var most = game.Session.DescribeBehavior().Needs.ToDictionary(n => n.NeedId, n => n.Capacity);
            foreach (var who in StoryGame.Peek(() => game.Session.ReadAutonomyStatuses())?.Actors ?? [])
                foreach (var need in StoryGame.Peek(() => game.Session.ReadBehavior(new(who.ActorId)))?.Levels ?? [])
                    if (need.Level != (fill ? most[need.NeedId] : 0)) StoryGame.Peek(() => (object)game.Session.ReportNeedDelta(new(world.World, $"needier-{times}-{who.ActorId}-{need.NeedId}", who.ActorId, need.NeedId, (fill ? most[need.NeedId] : 0) - need.Level, game.Now, "game", "test")));
        }
    }
}
