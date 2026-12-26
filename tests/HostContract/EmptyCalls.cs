#nullable enable
using System.Collections;
using System.Reflection;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>A call that has null where a row belongs is refused, whatever the command and wherever the list is. Nothing changes, and the next command works (#558).</summary>
internal static class EmptyCallsContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        EveryCommand();
        FromCSharp();
        Console.WriteLine("PASS: #558 no call with an empty row gets through");
    }

    private static void EveryCommand()
    {
        var specs = ModuleCatalog.Describe();
        var manifest = new HostManifest(1, "empty", [.. specs.SelectMany(s => s.Requires).Distinct().Where(r => !specs.Any(s => s.Owns.Contains(r)))], [.. specs.Select(s => s.Id)]);
        using var game = new StoryGame(manifest);
        Require(game.Tell("""{"id":1,"op":"bindActor","data":{"hostKey":"a","actorId":"ann","kind":"person"}}""").Worked, "Setup: a world with every module.");
        string before = Convert.ToHexString(game.Save());
        int lists = 0, commands = 0;
        foreach (string op in specs.SelectMany(s => s.Operations).Append("configure").Append("applyHostFrame").Append("beginDeltaFeed").Append("pollDeltas").Distinct())
        {
            Require(op == "setupWorkday" || StoryWriter.Knows(op), $"Nobody knows what {op} takes.");
            if ((op == "setupWorkday" ? typeof(WorkdaySetup) : StoryWriter.Takes(op)) is not { } type) continue;
            commands++;
            foreach (string data in Lists(type, []))
            {
                lists++;
                var answer = game.Tell($"{{\"id\":{lists + 1},\"op\":\"{op}\",\"data\":{data}}}");
                Require(!answer.Accepted && answer.Text.Contains("A row is empty.", StringComparison.Ordinal), $"{op} {data}: {answer.Text}");
            }
        }
        Require(commands > 250 && lists > 150, $"Setup: {lists} lists in {commands} commands.");
        Require(before == Convert.ToHexString(game.Save()) && game.Tell("""{"id":9999,"op":"bindActor","data":{"hostKey":"b","actorId":"ben","kind":"person"}}""").Worked, "Nothing has changed, and it goes on.");
    }

    // A call for each list somewhere in this type, with the way there and what can't be left out: {"tick":0,"goals":[{"goalId":"x","needs":[null]}]}.
    private static IEnumerable<string> Lists(Type type, Type[] above)
    {
        if (above.Contains(type) || type.Namespace?.StartsWith("SocietySim", StringComparison.Ordinal) != true || !type.IsClass) yield break;
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && p.GetIndexParameters().Length == 0))
        {
            string name = JsonNamingPolicy.CamelCase.ConvertName(property.Name), start = Needed(type, property.Name);
            var of = property.PropertyType;
            if (of != typeof(string) && typeof(IEnumerable).IsAssignableFrom(of) && of != typeof(JsonElement))
            {
                bool map = typeof(IDictionary).IsAssignableFrom(of);
                var row = of.IsArray ? of.GetElementType()! : of.GetGenericArguments().LastOrDefault();
                if (row == null || row.IsValueType) continue;
                yield return $"{{{start}\"{name}\":{(map ? "{\"x\":null}" : "[null]")}}}";
                foreach (string inner in Lists(row, [.. above, type])) yield return $"{{{start}\"{name}\":{(map ? $"{{\"x\":{inner}}}" : $"[{inner}]")}}}";
            }
            else foreach (string inner in Lists(of, [.. above, type])) yield return $"{{{start}\"{name}\":{inner}}}";
        }
    }

    private static string Needed(Type type, string but) => string.Concat((type.GetConstructors().MaxBy(c => c.GetParameters().Length)?.GetParameters() ?? [])
        .Where(p => !p.HasDefaultValue && !string.Equals(p.Name, but, StringComparison.OrdinalIgnoreCase)).Select(p => $"\"{JsonNamingPolicy.CamelCase.ConvertName(p.Name!)}\":{Anything(p.ParameterType)},"));

    private static string Anything(Type type) => type == typeof(string) ? "\"x\"" : type == typeof(bool) ? "false" : type.IsValueType ? "0" : typeof(IDictionary).IsAssignableFrom(type) ? "{}"
        : typeof(IEnumerable).IsAssignableFrom(type) ? "[]" : $"{{{Needed(type, "").TrimEnd(',')}}}";

    // A game in C# hands over the rows themselves. Two methods looked into them before they had checked them.
    private static void FromCSharp()
    {
        var world = new HostManifest(1, "rows", ["actorIds", "accountIds", "openingBalances", "witnesses", "opportunities", "actionOutcomes"], ["identity", "economy", "social", "institutions", "behavior", "commerce", "deliberation"]);
        using var game = EngineSession.Connect(world);
        game.BindActor(new("ann", "ann", "person")); game.OpenAccount(new("ann", "coin", 10));
        game.ExportCheckpointBytes(out string before);
        void Refused(Action call)
        {
            string? said = null;
            try { call(); } catch (ArgumentException e) { said = e.Message; }
            Require(said == "A row is empty.", $"Expected a refusal, got '{said ?? "nothing"}'.");
        }
        Refused(() => game.Govern(new("will", 0, "town", "ann", "nominate") { Allocations = [null!] }));
        foreach (int list in new[] { 0, 1, 2, 3 })
            Refused(() => game.CheckpointOperation(new("ann", "order", "subject", "guild", 1, 1, "token", "check", 0, "hall", "guild", "make", 1, "cut", 1, 1, "half", "why",
                ConsumedInputs: list == 0 ? [null!] : null, RemainingInputs: list == 1 ? [null!] : null, AppliedEffects: list == 2 ? [null!] : null, RemainingEffects: list == 3 ? [null!] : null)));
        game.ExportCheckpointBytes(out string after);
        Require(before == after, "Nothing has changed.");
    }
}
