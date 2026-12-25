#nullable enable
using System;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>What a program had written when it ended in the middle of saving goes the next time (#595).</summary>
internal static class UnfinishedSavesContract
{
    private static readonly HostManifest Manifest = new(1, "unfinished", ["actorIds"], ["identity"]);

    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        string slot = Path.Combine(directory, "town.sim"), left = slot + ".saving.tmp", other = Path.Combine(directory, "other.sim.saving.tmp"), export = Path.Combine(directory, "copy.sim");
        string[] Files() => [.. Directory.GetFiles(directory).Select(f => Path.GetFileName(f)!).Where(f => !f.EndsWith(".lock")).Order(StringComparer.Ordinal)];
        using (var game = EngineSession.Connect(Manifest, slot)) { game.BindActor(new("a", "ann", "person")); game.Save(); }
        File.WriteAllText(left, "Half a save.");
        File.WriteAllText(other, "Half of another one.");
        using (var game = EngineSession.Connect(Manifest, slot))
        {
            Require(game.ResolveActor(new(ActorId: "ann")) != null && !File.Exists(left) && File.Exists(other), "The save opens. Only its own leftover is gone.");
            // One that comes up while the session goes on is no obstacle either.
            File.WriteAllText(left, "Half a save.");
            game.BindActor(new("b", "bob", "person"));
            game.Save();
            string ticket = game.BeginSave();
            while (game.SaveStatus(ticket).State == "writing") System.Threading.Thread.Sleep(1);
            Require(game.SaveStatus(ticket).State == "durable", "Saved in the background.");
            game.ExportCheckpoint(export);
            bool refused = false;
            try { game.ExportCheckpoint(left); } catch (ArgumentException) { refused = true; }
            Require(refused, "Nobody can export to where it writes its saves.");
        }
        Require(Files().SequenceEqual(["copy.sim", "other.sim.saving.tmp", "town.sim"]), string.Join(" ", Files()));
        using (var again = EngineSession.Connect(Manifest, slot)) Require(again.ResolveActor(new(ActorId: "bob")) != null, "Everything is saved.");
        Console.WriteLine("PASS: #595 what a program left in the middle of saving goes the next time");
    }
}
