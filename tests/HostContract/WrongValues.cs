#nullable enable
using SocietySim.Hosting;

/// <summary>A command with a value that doesn't fit says which field is wrong and what it needs (#652).</summary>
internal static class WrongValuesContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        using var game = new StoryGame(new(1, "wrong", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        int id = 0;
        const string Whole = "a whole number from -2147483648 to 2147483647";
        foreach (var (op, data, error) in new[]
        {
            // What the game has named itself isn't in the message. So it's always the same, whatever the name.
            ("defineLadder", """{"capabilityId":"c","version":1,"serves":{"food":null}}""", $"Each value in 'serves' has to be {Whole}."),
            ("defineLadder", """{"capabilityId":"c","version":1,"serves":{"a b.c['d']":null}}""", $"Each value in 'serves' has to be {Whole}."),
            ("setCharacter", """{"actorId":"ada","revision":1,"leanings":{"calm":-9223372036854775808}}""", $"Each value in 'leanings' has to be {Whole}."),
            ("setCharacter", """{"actorId":"ada","revision":1,"leanings":{"":true}}""", $"Each value in 'leanings' has to be {Whole}."),
            ("setCharacter", """{"actorId":"ada","revision":1,"leanings":{"a\nb":true}}""", $"Each value in 'leanings' has to be {Whole}."),
            ("setCharacter", "{\"actorId\":\"ada\",\"revision\":1,\"leanings\":{\"" + string.Concat(Enumerable.Repeat("['", 100_000)) + "\\n\":true}}", $"Each value in 'leanings' has to be {Whole}."),
            ("setCharacter", """{"actorId":"ada","revision":1,"leanings":[1]}""", "'leanings' has to be an object."),
            // Null where that isn't allowed.
            ("setCharacter", """{"actorId":null,"revision":1}""", "'actorId' has to be text."),
            ("setGroupPlan", """{"affiliationId":"north","revision":1,"siteId":"camp","lacks":null}""", "'lacks' has to be a list."),
            ("setCharacter", """{"actorId":"ada","revision":"one"}""", $"'revision' has to be {Whole}."),
            ("setCharacter", """{"actorId":7,"revision":1}""", "'actorId' has to be text."),
            ("offerProject", """{"affiliationId":"north","projectId":"p","revision":1,"closes":"food"}""", "'closes' has to be a list."),
            ("offerProject", """{"affiliationId":"north","projectId":"p","revision":1,"closes":["food",{}]}""", "'closes[1]' has to be text."),
            ("setGroupPlan", """{"affiliationId":"north","revision":1,"siteId":"camp","lacks":[{"lackId":"food","attribute":"meals","points":1.5}]}""", $"'lacks[0].points' has to be {Whole}."),
            ("setGroupPlan", """{"affiliationId":"north","revision":1,"siteId":"camp","lacks":[{"lackId":"food","attribute":"meals","points":1,"leanings":{"x":true}}]}""", $"Each value in 'lacks[0].leanings' has to be {Whole}."),
            ("advanceAutonomy", """{"until":"soon","budget":8,"batch":1}""", "'until' has to be a whole number from -9223372036854775808 to 9223372036854775807."),
            ("advanceAutonomy", """{"until":10000000000000000000,"budget":8,"batch":1}""", "'until' has to be a whole number from -9223372036854775808 to 9223372036854775807."),
        })
        {
            string text = game.Tell($$"""{"id":{{++id}},"op":"{{op}}","data":{{data}}}""").Text;
            var reply = System.Text.Json.Nodes.JsonNode.Parse(text)!;
            Require(reply["ok"]!.GetValue<bool>() == false && (string?)reply["error"] == error, $"{op} {data}: {text}");
        }
        // An unknown field keeps its own message, whatever its name.
        string unknown = game.Tell("""{"id":99,"op":"setCharacter","data":{"actorId":"ada","revision":1,"it doesn't allow":7}}""").Text;
        Require(unknown.Contains("could not be mapped", StringComparison.Ordinal), unknown);
        // The same for a manifest file.
        var run = System.Reflection.Assembly.Load("SocietySim.Cli").GetType("SocietySim.Cli.ModuleCommands", throwOnError: true)!.GetMethod("Run")!;
        string file = Path.Combine(directory, "manifest.json");
        foreach (var (manifest, error) in new[] { ("[]", "The manifest has to be an object."), ("""{"version":"x","world":"e","provides":[],"enable":[]}""", $"'version' has to be {Whole}."), ("""{"version":1,"world":"e","provides":[],"enable":null}""", "'enable' has to be a list.") })
        {
            File.WriteAllText(file, manifest);
            string said = "nothing";
            try { run.Invoke(null, [new[] { "check-config", file }]); }
            catch (System.Reflection.TargetInvocationException e) { said = e.InnerException!.Message; }
            Require(said == error, $"{manifest}: {said}");
        }
        Console.WriteLine("PASS: #652 a wrong value names its field");
    }
}
