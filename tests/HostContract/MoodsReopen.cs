#nullable enable
using SocietySim.Hosting;

/// <summary>What somebody feels can go back to something they've seen. A save with that opens with and without memory, also if memory has folded what they saw while moods were switched off. And moods can be switched on in the same call in which memory goes off (#629).</summary>
internal static class MoodsReopenContract
{
    private static readonly string[] All = ["affect", "identity", "memory", "social"];

    private static HostManifest With(string[] modules) => new(1, "moods", modules.Contains("memory") ? ["actorIds", "witnesses"] : ["actorIds"], modules) { CheckpointEncoding = "br2", Compaction = new(1, 1, 1) };

    private static string Mood(EngineSession game) => System.Text.Json.JsonSerializer.Serialize(game.AffectStatus(new("ann")), EngineSession.Json);

    private static string Norms(EngineSession game) => System.Text.Json.JsonSerializer.Serialize(game.CoalitionStatus(), EngineSession.Json);

    public static void Check(string directory)
    {
        byte[] first;
        string mood;
        using (var game = EngineSession.Connect(With(All), Path.Combine(directory, "moods.sim")))
        {
            foreach (string who in new[] { "ann", "bob" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            game.Observe(new("fire", 1, "The mill burned.", ["ann"]));
            game.RecordAffect(new("grief", 1, "ann", "hardship", "fire"));
            first = game.ExportCheckpointBytes();
            mood = Mood(game);
        }
        foreach (string[] between in new[] { All, ["identity", "memory", "social"], ["identity", "social"], ["identity"], ["affect", "identity", "social"], ["affect", "identity"] })
        foreach (string[] then in new[] { All, ["affect", "identity", "social"], ["affect", "identity"], ["affect", "identity", "memory"] })
        {
            string what = $"{string.Join(", ", between)}, then {string.Join(", ", then)}";
            byte[] save = first;
            for (int round = 0; round < 2; round++)
            {
                using var game = EngineSession.OpenFromBytes(With(between), save);
                if (between.Contains("memory")) for (int i = 0; i < 9; i++) game.Observe(new($"rain{round}-{i}", 10 + 10 * round + i, "It rains.", ["ann", "bob"]));
                save = game.ExportCheckpointBytes();
            }
            using (var game = EngineSession.OpenFromBytes(With(then), save))
            {
                if (Mood(game) != mood) throw new Exception($"{what}: {Mood(game)} instead of {mood}");
                save = game.ExportCheckpointBytes();
            }
            using var again = EngineSession.OpenFromBytes(With(All), save);
            if (Mood(again) != mood) throw new Exception($"{what}, and all of them again: {Mood(again)} instead of {mood}");
        }
        Switched();
        Retired();
        Coalitions();
        Console.WriteLine("PASS: #629 moods open with and without memory");
    }

    // In a running session, from any set of modules to any other. What goes off in that very call isn't in the save yet, and moods still need it.
    private static void Switched()
    {
        string[][] sets = [All, ["affect", "identity", "memory"], ["identity", "memory", "social"], ["identity", "memory"], ["identity", "social"], ["identity"], ["affect", "identity", "social"], ["affect", "identity"]];
        foreach (bool deed in new[] { false, true })
        {
            byte[] save;
            string mood;
            using (var game = EngineSession.Connect(With(All)))
            {
                foreach (string who in new[] { "ann", "bob" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
                game.Observe(new("fire", 1, "The mill burned.", ["ann"]));
                if (deed) game.RecordSocial(new("deed", 2, "bob", "help", "ann"));
                game.RecordAffect(deed ? new("thanks", 3, "ann", "recognition", "deed", "bob") : new("grief", 3, "ann", "hardship", "fire"));
                save = game.ExportCheckpointBytes();
                mood = Mood(game);
            }
            foreach (string[] from in sets) foreach (string[] to in sets)
            {
                using var game = EngineSession.OpenFromBytes(With(from), save);
                game.Configure(With(to));
                if (to.Contains("affect") && Mood(game) != mood) throw new Exception($"From {string.Join(", ", from)} to {string.Join(", ", to)}: {Mood(game)} instead of {mood}");
            }
        }
    }

    // The same for a coalition, if somebody has reported something that only they have seen, and memory goes off.
    private static void Coalitions()
    {
        static HostManifest Without(params string[] modules) => new(1, "norms", ["actorIds", "witnesses"], modules);
        using var game = EngineSession.Connect(Without("coalitions", "identity", "memory", "social"));
        foreach (string who in new[] { "ann", "bob" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        game.Observe(new("theft", 1, "Bob took it.", ["ann"], Subject: "bob"));
        game.DefineNorm(new("norm", 1, "no-theft", "conduct", 10, 8, 2, "Don't steal."));
        if (!game.ReportNormBreach(new("breach", 1, "no-theft", "ann", "bob", "theft"))) throw new Exception("Setup: she reports it.");
        byte[] save = game.ExportCheckpointBytes();
        string view = Norms(game);
        if (!view.Contains("witnessed")) throw new Exception($"Setup: she saw it herself: {view}");
        using (var direct = EngineSession.OpenFromBytes(Without("coalitions", "identity", "social"), save))
            if (Norms(direct) != view) throw new Exception($"Opened without memory: {Norms(direct)} instead of {view}");
        using var again = EngineSession.OpenFromBytes(Without("identity", "memory", "social"), save);
        again.Configure(Without("coalitions", "identity", "social"));
        if (Norms(again) != view) throw new Exception($"Coalitions on, memory off: {Norms(again)} instead of {view}");
    }

    // The same for somebody who has retired, if behavior goes off.
    private static void Retired()
    {
        static HostManifest Without(params string[] modules) => new(1, "moods", ["actorIds", "witnesses", "opportunities", "actionOutcomes"], modules);
        using var game = EngineSession.Connect(Without("affect", "behavior", "identity", "memory"));
        game.DefineNeed(new("food", 100, 0));
        game.SetupAutonomy(new([new("home", [], [])], Execution: "host"));
        foreach (string who in new[] { "ann", "bob" }) { game.BindActor(new(who, who, "person", Capabilities: ["witness"])); game.AddNeed(new(who, "food", 90)); game.EnrollActor(new(who, "home")); }
        game.Observe(new("fire", 0, "The mill burned.", ["ann"]));
        game.RecordAffect(new("grief", 0, "ann", "hardship", "fire"));
        game.RetireActor(new("moods", "gone", "ann", 1, 0, 0, "left"));
        string mood = Mood(game);
        using var again = EngineSession.OpenFromBytes(Without("behavior", "identity", "memory"), game.ExportCheckpointBytes());
        again.Configure(Without("affect", "identity", "memory"));
        if (Mood(again) != mood) throw new Exception($"Ann has retired: {Mood(again)} instead of {mood}");
    }
}
