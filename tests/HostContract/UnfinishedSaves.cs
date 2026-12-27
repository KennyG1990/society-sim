#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SocietySim.Hosting;

/// <summary>What a program had written when it ended in the middle of saving goes the next time (#595).</summary>
internal static class UnfinishedSavesContract
{
    private static readonly HostManifest Manifest = new(1, "unfinished", ["actorIds"], ["identity"]);

    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    // Where a session writes this save first. If that changed, what older ones have left would stay for good.
    private static string LeftOf(string slot) => slot + "." + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("unfinished " + Path.GetFileName(slot).ToLowerInvariant())))[..32] + ".tmp";

    public static void Check(string directory)
    {
        string slot = Path.Combine(directory, "town.sim"), left = LeftOf(slot), other = LeftOf(Path.Combine(directory, "other.sim")), export = Path.Combine(directory, "copy.sim");
        string[] Files() => [.. Directory.GetFiles(directory).Select(f => Path.GetFileName(f)!).Where(f => !f.EndsWith(".lock")).Order(StringComparer.Ordinal)];
        using (var game = EngineSession.Connect(Manifest, slot)) { game.BindActor(new("a", "ann", "person")); game.Save(); }
        byte[] whole = File.ReadAllBytes(slot);
        // This is what one looks like: the checksum comes last.
        byte[] half = [.. "SocietySim.Host/B\n"u8, .. new byte[32], .. "and so on"u8];
        File.WriteAllBytes(left, half);
        File.WriteAllBytes(other, half);
        using (var game = EngineSession.Connect(Manifest, slot))
        {
            Require(game.ResolveActor(new(ActorId: "ann")) != null && !File.Exists(left) && File.Exists(other), "The save opens. Only its own leftover is gone.");
            // One that comes up while the session goes on is no obstacle either.
            File.WriteAllBytes(left, half);
            game.BindActor(new("b", "bob", "person"));
            game.Save();
            Require(!File.Exists(left), "The save is written there, so it's gone.");
            string ticket = game.BeginSave();
            while (game.SaveStatus(ticket).State == "writing") System.Threading.Thread.Sleep(1);
            Require(game.SaveStatus(ticket).State == "durable", "Saved in the background.");
            game.ExportCheckpoint(export);
            bool refused = false;
            try { game.ExportCheckpoint(left); } catch (ArgumentException) { refused = true; }
            Require(refused, "Nobody can export to where it writes its saves.");
        }
        // Even one that was finished and only had to replace the save goes. The save has everything up to then.
        foreach (byte[] what in new[] { [], whole })
        {
            File.WriteAllBytes(left, what);
            EngineSession.Connect(Manifest, slot).Dispose();
            Require(Files().SequenceEqual([.. new[] { "copy.sim", Path.GetFileName(other), "town.sim" }.Order(StringComparer.Ordinal)]), string.Join(" ", Files()));
        }
        using (var again = EngineSession.Connect(Manifest, slot)) Require(again.ResolveActor(new(ActorId: "bob")) != null, "Everything is saved.");
        InTheWay(Path.Combine(directory, "way"), half);
        Console.WriteLine("PASS: #595 what a program left in the middle of saving goes the next time");
    }

    // Something else has that name, or it can't be deleted. The save opens and is saved all the same, and nothing is lost.
    private static void InTheWay(string directory, byte[] half)
    {
        foreach (string what in new[] { "a note", "read-only", "a folder", "in use" })
        {
            string folder = Path.Combine(directory, what), slot = Path.Combine(folder, "town.sim"), left = LeftOf(slot);
            Directory.CreateDirectory(folder);
            using (var game = EngineSession.Connect(Manifest, slot)) { game.BindActor(new("a", "ann", "person")); game.Save(); }
            if (what == "a note") File.WriteAllText(left, "Buy milk.");
            else if (what == "a folder") Directory.CreateDirectory(left);
            else File.WriteAllBytes(left, half);
            byte[]? before = what == "a folder" ? null : File.ReadAllBytes(left);
            if (what == "read-only") File.SetAttributes(left, FileAttributes.ReadOnly);
            using (var reader = what == "in use" ? new FileStream(left, FileMode.Open, FileAccess.Read, FileShare.Read) : null)
            using (var game = EngineSession.Connect(Manifest, slot))
            {
                game.BindActor(new("c", "cy", "person"));
                game.Save();
                string ticket = game.BeginSave();
                while (game.SaveStatus(ticket).State == "writing") System.Threading.Thread.Sleep(1);
                Require(game.SaveStatus(ticket).State == "durable", $"{what}: saved in the background.");
            }
            // Outside of Windows, a file can be deleted although it's read-only or somebody has it open.
            bool stays = what is "a note" or "a folder" || OperatingSystem.IsWindows();
            Require(before == null ? Directory.Exists(left) : File.Exists(left) == stays && (!stays || File.ReadAllBytes(left).SequenceEqual(before)), $"{what}: it's still there.");
            using (var again = EngineSession.Connect(Manifest, slot)) Require(again.ResolveActor(new(ActorId: "cy")) != null, $"{what}: everything is saved.");
            Require(Directory.GetFiles(folder, "town.sim.*.tmp").All(f => f == left), $"{what}: nothing else is left.");
            if (what == "read-only" && File.Exists(left)) File.SetAttributes(left, FileAttributes.Normal);
        }
    }
}
