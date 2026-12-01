using System.Diagnostics;
using System.Text.Json;
using SocietySim;
using SocietySim.Hosting;

internal static class MemoryProfile
{
    private const int Count = 10_000;
    private static readonly HostManifest Manifest = new(1, "ram/actors", ["actorIds", "witnesses"], ["memory"]);
    private static readonly Process ProcessInfo = Process.GetCurrentProcess();

    public static void Run(string workload, string slot)
    {
        Sample("startup");
        switch (workload)
        {
            case "write":
                if (File.Exists(slot)) throw new IOException("Select a fresh checkpoint for the writer.");
                using (var memory = EngineSession.Connect(Manifest, slot))
                {
                    var ids = Enumerable.Range(0, Count).Select(i => $"actor-{i}").ToArray();
                    foreach (string id in ids) memory.RegisterActor(id);
                    Sample("registered");
                    for (int tick = 1; tick <= 4; tick++)
                        foreach (string id in ids)
                            memory.Observe(new($"{id}/{tick}", tick, "I saw the lantern change.", [id]));
                    Sample("observed");
                    memory.Save();
                    Sample("saved");
                    Retained(memory);
                }
                break;
            case "read":
                if (!File.Exists(slot)) throw new IOException("Supply the writer's existing checkpoint.");
                using (var memory = EngineSession.Connect(Manifest, slot))
                {
                    Sample("reopened");
                    for (int i = 0; i < Count; i++)
                    {
                        var recalled = memory.Recall($"actor-{i}", 2);
                        if (recalled.Length != 2 || recalled[0].EventId != $"actor-{i}/3" || recalled[1].EventId != $"actor-{i}/4")
                            throw new InvalidDataException("Cold recall failed.");
                    }
                    Sample("queried");
                    Retained(memory);
                }
                break;
            case "town":
                var town = GameWorld.FoundTown(Count, 71, [1]);
                Sample("founded");
                while (!town.AdvanceSlice(1440, 256, 8).Complete) { }
                if (town.LatestFrame.Tick != 1440 || town.Ask(1).ResidentId != 1)
                    throw new InvalidOperationException("Town did not reach the measured day.");
                Sample("dayOne");
                Retained(town);
                break;
            default:
                throw new ArgumentException("Choose write, read or town.");
        }
    }

    private static void Retained(object world)
    {
        // Keep the world alive while estimating the reachable managed heap.
        // Force collections only after the ordinary execution samples.
        long liveBytes = GC.GetTotalMemory(forceFullCollection: true);
        Sample("afterDiagnosticGC", liveBytes);
        GC.KeepAlive(world);
    }

    private static void Sample(string phase, long? retainedBytes = null)
    {
        ProcessInfo.Refresh();
        Console.WriteLine(JsonSerializer.Serialize(new {
            phase, workingSetBytes = ProcessInfo.WorkingSet64, peakWorkingSetBytes = ProcessInfo.PeakWorkingSet64,
            privateBytes = ProcessInfo.PrivateMemorySize64,
            managedBytes = retainedBytes ?? GC.GetTotalMemory(forceFullCollection: false)
        }));
    }
}
