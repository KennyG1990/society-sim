using System.Diagnostics;
using SocietySim.Hosting;

internal static class ModularLoad
{
    public static void Check(string directory)
    {
        const int count = 10_000;
        string path = Path.Combine(directory, "actor-memory.sim");
        var manifest = new HostManifest(1, "scale/actors", ["actorIds", "witnesses"], ["memory"]);
        var ids = Enumerable.Range(0, count).Select(i => $"actor-{i}").ToArray();
        var watch = Stopwatch.StartNew();
        using (var session = EngineSession.Connect(manifest, path))
        {
            foreach (string actor in ids) session.RegisterActor(actor);
            for (int tick = 1; tick <= 4; tick++)
                foreach (string actor in ids)
                    session.Observe(new($"{actor}/{tick}", tick, "I saw the lantern change.", [actor]));
            session.Save();
        }
        var saveElapsed = watch.ElapsedMilliseconds;
        watch.Restart();
        using (var resumed = EngineSession.Connect(manifest, path))
        {
            foreach (string actor in ids)
            {
                var entries = resumed.Recall(actor, 2);
                if (entries.Length != 2 || entries[0].EventId != $"{actor}/3" || entries[1].EventId != $"{actor}/4")
                    throw new InvalidOperationException("Memory index, witness binding or recall limit changed on reload.");
            }
        }
        Console.WriteLine($"PASS: {count} actors, {4 * count} observations, {new FileInfo(path).Length} checkpoint bytes, " +
                          $"register/observe/save {saveElapsed} ms, reopen/query {watch.ElapsedMilliseconds} ms.");
    }
}
