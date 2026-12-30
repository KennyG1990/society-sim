#nullable enable
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SocietySim.Hosting;

/// <summary>
/// With other names in the same order, the same things happen, as long as everybody weighs things alike. If people have an eye of their own, somebody with another name is another person. The other names are full of characters that somebody might use to join or split names.
/// </summary>
internal sealed partial class NamesDontMatter : StoryRule
{
    internal override string Name => "names don't matter";
    // All letters a made-up name can have, and what takes their place, both in order. A search for words takes names apart at anything but letters
    // and digits, so where there's one, the other names have letters, too. There's no slash, because the guide gives that a meaning in receipts.
    private const string Letters = "abdefgiklmnoprstuvz", Marks = " !#$%()*,.5:;=?@[|~", Others = "BCEGHJKLMNPQRTUVWXZ";
    private StoryGame? twin;
    private string instead = Marks;
    private bool chance;

    internal override void Begin(HostManifest manifest)
    {
        if (manifest.Enable.Contains("behavior") && manifest.Judgment != "exact") return;
        instead = manifest.Enable.Contains("retrieval") || manifest.Enable.Contains("deliberation") ? Others : Marks;
        twin = new(manifest with { World = Renamed(manifest.World) });
    }

    internal override void After(Step step, Answer answer, StoryGame game)
    {
        if (twin == null) return;
        var other = twin.Tell(twin.Line(new(step.Op, JsonNode.Parse(Renamed(step.Data.ToJsonString(Story.Plain)))!.AsObject())));
        string one = WithoutDigests(Renamed(answer.Text)), two = WithoutDigests(other.Text);
        // How far a question to a language model has got depends on the time of day.
        if (step.Op is "beginContext" or "contextStatus") return;
        // Chance in a choice of places comes from a digest of the names.
        chance |= step.Op == "defineRubric" && step.Data["chance"] != null;
        if (chance && step.Op == "choosePlace") return;
        // Of two things that happened in the same tick, the one with the smaller ID comes first in what somebody remembers, and if there are too many, only the first ones get in. Some IDs are digests of names.
        if (one != two && step.Op is "prepareDecision" or "prepareReply" && WithoutWhich(one) == WithoutWhich(two)) return;
        if (one != two && step.Op == "advanceAutonomy" && LookedElsewhere(one, two, game))
        {
            twin.Dispose();
            twin = null;
            return;
        }
        Require(one == two, $"{step.Op} is answered differently with other names", () => $"{answer.Line}\n  {other.Line}{Difference(one, two)}");
    }

    // What somebody remembers, with everything about it except which of the things from the same tick it is.
    private static string WithoutWhich(string text)
    {
        return Plain(JsonNode.Parse(text))!.ToJsonString();
        static JsonNode? Plain(JsonNode? node) => node switch
        {
            JsonArray list when list.Count > 0 && list.All(n => n is JsonObject row && row["tick"] is JsonValue && row["text"] is JsonValue) =>
                new JsonArray([.. list.Select(n => $"{n!["tick"]} {n["domain"]}").Select(s => JsonValue.Create(s))]),
            JsonArray list => new JsonArray([.. list.Select(Plain)]),
            JsonObject row => new JsonObject(row.Select(p => KeyValuePair.Create(p.Key, Plain(p.Value)))),
            _ => node?.DeepClone()
        };
    }

    // Whoever looks for the place of something they promised takes equally near places in an order that's different each time. It comes from a digest
    // of the names. From then on, the two worlds go their own ways.
    private static bool LookedElsewhere(string one, string two, StoryGame game)
    {
        JsonNode?[] a = Events(one), b = Events(two);
        int at = 0;
        while (at < a.Length && at < b.Length && JsonNode.DeepEquals(a[at], b[at])) at++;
        if (at == a.Length || at == b.Length || (string?)a[at]!["kind"] != "explore" || (string?)b[at]!["kind"] != "explore") return false;
        foreach (var e in new[] { a[at]!, b[at]! })
            // Equally near in all, but the first road can be longer.
            foreach (string name in new[] { "destination", "dueTick" }) e["step"]!.AsObject().Remove(name);
        return JsonNode.DeepEquals(a[at], b[at]) && game.Promised;
        static JsonNode?[] Events(string text) => JsonNode.Parse(text)!["result"]?["events"] is JsonArray all ? [.. all] : [];
    }

    private string Renamed(string text) => MadeUp().Replace(text, m => string.Concat(m.Value[..^6], string.Concat(m.Value[^6..].Select(c => instead[Letters.IndexOf(c)]))));

    // A digest of a name looks different with another name.
    private static string WithoutDigests(string text) => Digest().Replace(text, "#");

    [GeneratedRegex("[a-z]+-(?:[bdfgklmnprstvz][aeiou]){3}(?![a-z])")] private static partial Regex MadeUp();
    [GeneratedRegex("[0-9a-fA-F]{32,64}|(?<=sustained-)[0-9a-f]{16}")] private static partial Regex Digest();

    public override void Dispose() => twin?.Dispose();
}
