#nullable enable
using System;
using System.IO;
using SocietySim.Hosting;

/// <summary>A refused lifecycle event leaves nothing behind (#553). After it, everything works as if nobody had tried.</summary>
internal static class RefusedLifecycleContract
{
    private static readonly HostManifest World = new(1, "beginnings", ["actorIds"], ["identity"]);

    internal static void Check(string directory)
    {
        LifecycleEvent[] wrong =
        [
            // Of somebody nobody has recorded yet.
            new("wrong", 5, "ann", "stage", Stage: "elder"),
            new("wrong", 5, "ann", "migrate"),
            new("wrong", 5, "ann", "death"),
            new("wrong", 5, "ann", "assignGuardian", GuardianId: "gus"),
            new("wrong", 5, "ann", "handoffCare", GuardianId: "gus"),
            // Nobody who needs care can work.
            new("wrong", 5, "ann", "seed", NeedsCare: true, CanWork: true),
            new("wrong", 5, "ann", "birth", NeedsCare: true, CanWork: true),
            new("wrong", 5, "ann", "arrive", NeedsCare: true, CanWork: true)
        ];
        foreach (bool first in new[] { true, false })
            foreach (bool reopen in new[] { false, true })
                foreach (var e in wrong)
                {
                    // A guardian has to be there already, so there these can't be the first event.
                    if (first && e.GuardianId != null) continue;
                    string what = $"{e.Kind}, {(first ? "first of all" : "after a seed")}, reopened {reopen}", slot = Path.Combine(directory, $"refused-{e.Kind}-{first}-{reopen}.sim");
                    var s = EngineSession.Connect(World, slot);
                    foreach (string who in new[] { "ann", "gus", "ivy" }) s.BindActor(new(who, who, "person"));
                    if (!first) s.RecordLifecycle(new("gus", 2, "gus", "seed"));
                    try { s.RecordLifecycle(e); throw new Exception($"Setup: it isn't refused. {what}"); }
                    catch (ArgumentException) { }
                    if (reopen)
                    {
                        s.Save();
                        s.Dispose();
                        s = EngineSession.Connect(World, slot);
                    }
                    try
                    {
                        foreach (string who in new[] { "gus", "ann", "ivy" })
                            if (s.RecordLifecycle(new(who, 2, who, "seed")) == (who == "gus" && !first)) throw new Exception($"{who} counts twice or not at all. {what}");
                    }
                    catch (ArgumentException refused) { throw new Exception($"A seed is refused because of an earlier refused event: {refused.Message} {what}"); }
                    if (s.LifecycleStatus(new()).Actors.Length != 3) throw new Exception($"Not everybody is there. {what}");
                    // What was accepted still counts: after a birth nobody is a seed any more.
                    s.BindActor(new("bea", "bea", "person"));
                    s.BindActor(new("cid", "cid", "person"));
                    s.RecordLifecycle(new("bea", 2, "bea", "birth", GuardianId: "ann"));
                    try { s.RecordLifecycle(new("cid", 2, "cid", "seed")); }
                    catch (ArgumentException) { s.Dispose(); continue; }
                    throw new Exception($"Somebody is a seed after the first birth. {what}");
                }
        Console.WriteLine("PASS: RefusedLifecycle (#553)");
    }
}
