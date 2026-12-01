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
        var gcBefore = GC.GetTotalPauseDuration();
        long observationMs, saveMs, reopenMs;
        using (var session = EngineSession.Connect(manifest, path))
        {
            foreach (string actor in ids) session.RegisterActor(actor);
            for (int tick = 1; tick <= 4; tick++)
                foreach (string actor in ids)
                    session.Observe(new($"{actor}/{tick}", tick, "I saw the lantern change.", [actor]));
            observationMs = watch.ElapsedMilliseconds;
            watch.Restart();
            session.Save();
            saveMs = watch.ElapsedMilliseconds;
        }
        // Report phases separately so an adapter can distinguish startup, save and hot queries.
        watch.Restart();
        using (var resumed = EngineSession.Connect(manifest, path))
        {
            reopenMs = watch.ElapsedMilliseconds;
            watch.Restart();
            foreach (string actor in ids)
            {
                var entries = resumed.Recall(actor, 2);
                if (entries.Length != 2 || entries[0].EventId != $"{actor}/3" || entries[1].EventId != $"{actor}/4")
                    throw new InvalidOperationException("Memory index, witness binding or recall limit changed on reload.");
            }
        }
        Console.WriteLine($"PASS: {count} actors, {4 * count} observations, {new FileInfo(path).Length} checkpoint bytes, " +
                          $"open/register/observe {observationMs} ms, save {saveMs} ms, reopen {reopenMs} ms, " +
                          $"query all {watch.ElapsedMilliseconds} ms, process GC pauses {(GC.GetTotalPauseDuration() - gcBefore).TotalMilliseconds:F1} ms.");
    }
}
