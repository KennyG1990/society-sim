#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Whatever somebody has heard, somebody told them, and whoever told them knew it. This keeps its own plain list of who has ever known what,
/// and compares it with what the engine says each of them knows. The same goes for what they remember: only who was there does.
/// </summary>
internal sealed class NewsComesFromSomewhere : StoryRule
{
    internal override string Name => "nobody knows what they can't";
    private bool social, memory;
    private readonly SortedSet<string> remember = new(StringComparer.Ordinal);
    // Who was there when something happened.
    private readonly Dictionary<string, HashSet<string>> there = new(StringComparer.Ordinal);
    private readonly SortedSet<string> people = new(StringComparer.Ordinal);
    // Everybody's reports by the message that brought them, and how many hands each origin had been through when it reached them.
    private readonly Dictionary<string, Dictionary<string, SocialReport>> had = new(StringComparer.Ordinal);
    private readonly HashSet<(string Who, string Origin)> ever = [];

    internal override void Begin(HostManifest manifest) => (social, memory) = (manifest.Enable.Contains("social"), manifest.Enable.Contains("memory"));

    internal override void End(StoryGame game)
    {
        if (!memory) return;
        foreach (string who in people.Union(remember))
            foreach (var past in StoryGame.Peek(() => game.Session.Recall(who, 64)) ?? [])
                Require(!there.TryGetValue(past.EventId, out var witnesses) || witnesses.Contains(who), "somebody remembers what they weren't there for", () => $"{who} remembers {past}");
    }

    internal override void After(Step step, Answer answer, StoryGame game)
    {
        if (!answer.Worked) return;
        var data = JsonNode.Parse(answer.Line)!["data"]!;
        if (step.Op == "bindActor") people.Add((string)data["actorId"]!);
        // Somebody can remember things without the game having said who they are.
        if (step.Op == "registerActor") remember.Add((string)data["actorId"]!);
        if (step.Op == "observe") there[(string)data["eventId"]!] = [.. data["witnesses"]!.AsArray().Select(w => (string)w!)];
        if (!social) return;
        var fresh = new List<(string Who, SocialReport Report)>();
        foreach (string who in people)
        {
            var before = had.GetValueOrDefault(who) ?? [];
            var now = game.Session.ReadSocial(new(who)).Reports.ToDictionary(r => r.Receipt + "|" + r.Origin, StringComparer.Ordinal);
            fresh.AddRange(now.Where(r => !before.ContainsKey(r.Key)).Select(r => (who, r.Value)));
            had[who] = now;
        }
        foreach (var (who, report) in fresh) ever.Add((who, report.Origin));
        string? by = step.Op == "recordSocial" ? (string?)data["actorId"] : null, other = step.Op == "recordSocial" ? (string?)data["other"] : null, kind = step.Op == "recordSocial" ? (string?)data["kind"] : null;
        foreach (var (who, report) in fresh)
        {
            string News() => $"{who} knows {report}. {answer.Line}";
            Require(kind == null || who == by && kind != "tell" && kind != "lie" || who == other || kind is "rival" or "contest" or "assemble", $"{kind} brings news to somebody it isn't for", News);
            Require(!report.Private || who == report.Observer, "somebody knows somebody else's secret", News);
            if (report.Speaker is not { } speaker || speaker == who) continue;
            Require(ever.Contains((speaker, report.Origin)) || report.Observer == speaker, "somebody was told what the speaker never knew", News);
            Require(report.Received >= report.Observed, "somebody heard it before it happened", News);
        }
    }
}
