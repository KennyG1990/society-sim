#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Somebody has changed single values in the save. Then it either opens and can be saved again, or it's refused with InvalidDataException. A game that catches only that one
/// goes on (#563).
/// </summary>
internal sealed class DamagedSavesAreRefused : StoryRule
{
    internal override string Name => "a damaged save opens or is refused";
    private const int Tries = 16;
    private HostManifest? manifest;

    internal override void Begin(HostManifest manifest) => this.manifest = manifest;

    internal override void End(StoryGame game)
    {
        byte[] save = game.Save();
        var values = new List<string[]>();
        Values(SaveEdits.Text(save), [], values);
        // The world's name makes each story try other ones. A shorter story tries the same ones as before, as far as they are still there.
        foreach (var (path, how) in values.SelectMany(v => Enumerable.Range(0, Ways).Select(w => (Path: v, How: w))).OrderBy(x => Order($"{manifest!.World}/{string.Join('/', x.Path)}{x.How}")).Take(Tries))
        {
            string what = "";
            byte[] damaged = SaveEdits.Edited(save, whole => what = Damage(whole, path, how));
            try
            {
                using var opened = EngineSession.OpenFromBytes(manifest!, damaged);
                using var again = EngineSession.OpenFromBytes(manifest!, opened.ExportCheckpointBytes());
            }
            catch (InvalidDataException) { }
            // The save is fine, but not with these modules.
            catch (Exception e) when (e.Message.EndsWith("Align clocks before activation.", StringComparison.Ordinal) || e.Message.StartsWith("Cannot enable sensors while", StringComparison.Ordinal) || e.Message.Contains("is unbound or lacks", StringComparison.Ordinal)) { }
            catch (Exception e)
            {
                throw new BrokenRule(Name, $"it ends in {e.GetType().Name}", $"/{string.Join('/', path)} {what}. {e.Message} {string.Join(" < ", (e.StackTrace ?? "").Split('\n').Take(3).Select(l => l.Trim()))}");
            }
        }
    }

    private static void Values(JsonNode? node, string[] path, List<string[]> into)
    {
        switch (node)
        {
            case JsonObject o: foreach (var (key, value) in o) Values(value, [.. path, key], into); break;
            case JsonArray a: for (int i = 0; i < a.Count; i++) Values(a[i], [.. path, $"{i}"], into); break;
            default: into.Add(path); break;
        }
    }

    private const int Ways = 6;
    private static string Damage(JsonObject whole, string[] steps, int how)
    {
        JsonNode at = whole;
        foreach (string step in steps[..^1]) at = at is JsonArray list ? list[int.Parse(step)]! : at[step]!;
        string last = steps[^1];
        var old = at is JsonArray a ? a[int.Parse(last)] : at[last];
        if (how == 0) { if (at is JsonArray l) l.RemoveAt(int.Parse(last)); else at.AsObject().Remove(last); return "is gone"; }
        JsonNode? now = how == 1 ? null : old?.GetValueKind() switch
        {
            System.Text.Json.JsonValueKind.Number => how switch { 2 => long.MaxValue, 3 => -1, 4 => 0, _ => (old.AsValue().TryGetValue(out long n) ? n : 0) + 1 },
            System.Text.Json.JsonValueKind.String => how switch { 2 => "", 3 => "nobody", 4 => new string('x', 300), _ => old.GetValue<string>() + "x" },
            System.Text.Json.JsonValueKind.True => false,
            System.Text.Json.JsonValueKind.False => true,
            _ => how
        };
        if (at is JsonArray into) into[int.Parse(last)] = now; else at[last] = now;
        return $"is {now?.ToJsonString() ?? "null"} instead of {old?.ToJsonString() ?? "null"}";
    }

    private static uint Order(string text)
    {
        uint h = 2166136261;
        foreach (char c in text) h = (h ^ c) * 16777619;
        h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13;
        return h;
    }
}
