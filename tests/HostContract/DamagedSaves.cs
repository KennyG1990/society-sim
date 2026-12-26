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
        SaveEdits.Open(World, slot, save => save["epoch"]!["sequence"] = long.MaxValue, game =>
        {
            byte[] next = game.ExportCheckpointBytes();
            Require((long?)SaveEdits.Text(next)["epoch"]!["sequence"] == long.MaxValue, "It stays there, and doesn't start again.");
            EngineSession.OpenFromBytes(World, next).Dispose();
        });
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
        NotYet(directory);
        Console.WriteLine("PASS: #563 whatever is wrong with a save ends in InvalidDataException");
    }

    // These saves are all fine. What the game wants to switch on just doesn't go with them yet. A game that restores a backup when a save is broken mustn't do that here.
    private static void NotYet(string directory)
    {
        var needs = ModuleCatalog.Describe().ToDictionary(m => m.Id, m => m.RequiresModules ?? [], StringComparer.Ordinal);
        string[] own = [.. ModuleCatalog.Describe().SelectMany(m => m.Requires).Distinct()];
        string[] WithNeeds(IEnumerable<string> modules)
        {
            var all = new SortedSet<string>(modules, StringComparer.Ordinal);
            for (int before = 0; before != all.Count;) { before = all.Count; foreach (string id in all.ToArray()) all.UnionWith(needs[id]); }
            return [.. all];
        }
        void Then(string name, string[] first, Action<EngineSession> act, string[] later, string why)
        {
            string slot = Path.Combine(directory, name + ".sim");
            var world = new HostManifest(1, name, own, WithNeeds(first));
            using (var game = EngineSession.Connect(world, slot)) { act(game); game.Save(); }
            Mistake(why, () => EngineSession.Connect(world with { Enable = WithNeeds([.. first, .. later]) }, slot));
            EngineSession.Connect(world, slot).Dispose();
        }
        void Ann(EngineSession game) => game.BindActor(new("ann", "ann", "person", Affiliations: ["north"], Capabilities: ["witness"]));
        Then("coalitions", ["identity", "social", "coalitions"], g => { Ann(g); g.FormCoalition(new("e", 100, "union", "ann", "guild")); }, ["behavior"], "Coalition history is ahead of behavior.");
        Then("affect", ["identity", "affect"], g => { Ann(g); g.SetMoodPolicy(new(0, BaselineMorale: 50)); g.AdvanceMood(new(100)); }, ["behavior"], "Affect history is ahead of behavior.");
        Then("skills", ["identity", "skills"], g => { Ann(g); g.SetStartingSkill(new("e", 100, "ann", "sewing", 1, "host")); }, ["behavior"], "Skills history is ahead of behavior.");
        Then("network", ["identity", "network"], g => { Ann(g); g.DefineSettlement(new("e", 100, "town")); }, ["behavior"], "Settlement network history is ahead of behavior.");
        Then("cards", ["identity", "memory", "retrieval"], g => { Ann(g); g.Learn(new("sensors/old", "intelligence", "reported", "host", 0, "An old card.", ["ann"])); }, ["sensors"], "Cannot enable sensors while");
        Then("roster", ["economy", "workday"], g =>
        {
            foreach (string who in new[] { "ann", "bob" }) g.OpenAccount(new(who, "coin", 50));
            g.SetUpWorkday(new([new("bob", "yard", "bob")], [new("way", "yard", "mill", "flour", "ann", 5, 1, 1, 1, 1, 1)]));
        }, ["identity"], "Actor 'bob' is unbound or lacks 'paidWork'.");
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
        Require(said is ArgumentException or InvalidOperationException && said.Message.Contains(why, StringComparison.Ordinal), $"Expected '{why}', got {said?.GetType().Name} '{said?.Message}'.");
    }
}
