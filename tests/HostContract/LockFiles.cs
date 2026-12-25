#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading;
using SocietySim.Hosting;

/// <summary>Only one session at a time has a save open, and it leaves no lock file behind (#587).</summary>
internal static class LockFilesContract
{
    private static readonly HostManifest Manifest = new(1, "locks", ["actorIds"], ["identity"]);

    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static bool Refused(Action open)
    {
        try { open(); }
        catch (IOException) { return true; }
        return false;
    }

    public static void Check(string directory)
    {
        OneAtATime(Path.Combine(directory, "one.sim"));
        AfterARefusal(Path.Combine(directory, "broken.sim"));
        ManyAtOnce(Path.Combine(directory, "many.sim"));
        OnlyByName(Path.Combine(directory, "other.sim"));
        Require(Directory.GetFiles(directory, "*.lock") is [var other] && Path.GetFileName(other) == "other.sim.lock", "Nothing is left but the other save.");
        Console.WriteLine("PASS: #587 one session per save, and no lock file is left behind");
    }

    private static void OneAtATime(string slot)
    {
        string file = slot + ".lock";
        void Gone(string when) => Require(!File.Exists(file), $"{when}: the lock file is still there.");
        using (var game = EngineSession.Connect(Manifest, slot))
        {
            Require(File.Exists(file) && Refused(() => EngineSession.Connect(Manifest, slot).Dispose()), "A second session is refused.");
            game.BindActor(new("a", "ann", "person"));
            game.Save();
            using (game.Fork()) { }
            Require(File.Exists(file) && Refused(() => EngineSession.Connect(Manifest, slot).Dispose()), "Also after saving and after a fork, and after somebody was refused.");
        }
        Gone("Closed");
        // One from before that was left behind keeps nobody out, and goes as well.
        File.WriteAllText(file, "");
        using (var game = EngineSession.Connect(Manifest, slot)) Require(game.ResolveActor(new(ActorId: "ann")) != null, "The save opens.");
        Gone("Closed again");
        // A session without a save has no lock.
        using (EngineSession.Connect(Manifest)) Gone("Without a save");
    }

    private static void AfterARefusal(string slot)
    {
        File.WriteAllText(slot, "This is no save.");
        try { EngineSession.Connect(Manifest, slot).Dispose(); }
        catch (InvalidDataException)
        {
            Require(!File.Exists(slot + ".lock"), "A save that can't be opened leaves no lock file.");
            File.Delete(slot);
            using var game = EngineSession.Connect(Manifest, slot);
            return;
        }
        throw new Exception("Expected a broken save to be refused.");
    }

    // Somebody has given another save the name of this one's lock file. It still locks, and isn't deleted.
    private static void OnlyByName(string slot)
    {
        using (var game = EngineSession.Connect(Manifest, slot + ".lock")) { game.BindActor(new("a", "ann", "person")); game.Save(); }
        using (EngineSession.Connect(Manifest, slot)) Require(Refused(() => EngineSession.Connect(Manifest, slot).Dispose()), "A second session is refused.");
        using (var game = EngineSession.Connect(Manifest, slot + ".lock")) Require(game.ResolveActor(new(ActorId: "ann")) != null, "The other save is still there.");
    }

    // Eight of them open and close the same save again and again. Never do two have it at once, and whoever comes too early only hears that it's in use.
    private static void ManyAtOnce(string slot)
    {
        int inside = 0, opened = 0; Exception? wrong = null;
        long end = Environment.TickCount64 + 1_500;
        var all = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
        {
            while (Environment.TickCount64 < end && wrong == null)
                try
                {
                    using var game = EngineSession.Connect(Manifest, slot);
                    if (Interlocked.Increment(ref inside) != 1) wrong = new Exception("Two sessions have the same save.");
                    Interlocked.Increment(ref opened);
                    Interlocked.Decrement(ref inside);
                }
                catch (IOException) { }
                catch (Exception other) { wrong = other; }
        })).ToArray();
        foreach (var one in all) one.Start();
        foreach (var one in all) one.Join();
        Require(wrong == null && opened > 20, $"{opened} opened. {wrong}");
    }
}
