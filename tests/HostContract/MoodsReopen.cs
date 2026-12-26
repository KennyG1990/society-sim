#nullable enable
using SocietySim.Hosting;

/// <summary>What somebody feels can go back to something they've seen. A save with that opens with and without memory, also if memory has folded what they saw while moods were switched off (#629).</summary>
internal static class MoodsReopenContract
{
    private static readonly string[] All = ["affect", "identity", "memory", "social"];

    private static HostManifest With(string[] modules) => new(1, "moods", modules.Contains("memory") ? ["actorIds", "witnesses"] : ["actorIds"], modules) { CheckpointEncoding = "br2", Compaction = new(1, 1, 1) };

    private static string Mood(EngineSession game) => System.Text.Json.JsonSerializer.Serialize(game.AffectStatus(new("ann")), EngineSession.Json);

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
        Console.WriteLine("PASS: #629 moods open with and without memory");
    }
}
