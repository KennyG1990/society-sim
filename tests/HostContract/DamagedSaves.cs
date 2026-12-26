#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Whatever is wrong with a save, opening it ends in InvalidDataException with the reason inside (#563). The random stories try that with any value of any save (StoryDamage.cs).
/// </summary>
internal static class DamagedSavesContract
{
    private static readonly HostManifest World = new(1, "damaged", ["actorIds", "accountIds", "openingBalances", "witnesses", "opportunities", "actionOutcomes", "incidentReports", "ruleDefinitions"], ["identity", "economy", "social", "law", "behavior"]) { CheckpointEncoding = "br2" };
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        string slot = Path.Combine(directory, "town.sim");
        using (var game = EngineSession.Connect(World, slot))
        {
            foreach (string who in new[] { "ann", "bob" }) { game.BindActor(new(who, who, "person", Capabilities: ["witness"])); game.OpenAccount(new(who, "coin", 10)); }
            game.RecordSocial(new("saw", 0, "ann", "see", Subject: "well", Predicate: "state", Value: "dry"));
            game.Save();
        }
        Refused(slot, "Supply a nonblank", save => save["economy"]!["accounts"]![0]!["account"] = "");
        // This module has always said so itself.
        SaveEdits.Refuse(World, slot, "Inconsistent social history. > Invalid social event: actorId isn't bound to anybody.", save => save["social"]!["events"]![0]!["actorId"] = "nobody");
        Refused(slot, "", save => save["civic"] = new JsonArray(new JsonObject()));
        // The save has been written so often that its counter is at the end. It can still be saved.
        SaveEdits.Open(World, slot, save => save["epoch"]!["sequence"] = long.MaxValue, game => EngineSession.OpenFromBytes(World, game.ExportCheckpointBytes()).Dispose());
        // This one is fine. The game only can't switch behavior on yet, because its clock starts at 0. And what's wrong with the manifest is no fault of the save.
        var social = World with { World = "social", Enable = ["identity", "social"] };
        string other = Path.Combine(directory, "social.sim");
        using (var game = EngineSession.Connect(social, other))
        {
            game.BindActor(new("ann", "ann", "person", Capabilities: ["witness"])); game.RecordSocial(new("saw", 5, "ann", "see", Subject: "well", Predicate: "state", Value: "dry"));
            game.Save();
        }
        Mistake("Social history is ahead of behavior. Align clocks before activation.", () => EngineSession.Connect(social with { Enable = ["identity", "social", "behavior"] }, other));
        Mistake("missingProvider: actorIds", () => EngineSession.Connect(social with { Provides = [] }, other));
        EngineSession.Connect(social, other).Dispose();
        Console.WriteLine("PASS: #563 whatever is wrong with a save ends in InvalidDataException");
    }

    private static void Refused(string slot, string why, Action<JsonObject> edit)
    {
        SaveEdits.Refuse(World, slot, "Something in this save can't be right: ", edit);
        if (why != "") SaveEdits.Refuse(World, slot, why, edit);
    }

    private static void Mistake(string why, Func<EngineSession> open)
    {
        Exception? said = null;
        try { open().Dispose(); } catch (Exception e) { said = e; }
        Require(said is ArgumentException && said.Message.Contains(why, StringComparison.Ordinal), $"Expected '{why}', got {said?.GetType().Name} '{said?.Message}'.");
    }
}
