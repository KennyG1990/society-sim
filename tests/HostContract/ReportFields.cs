#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>A game can leave domains out of a search, and get a social report as fields instead of a sentence (#290).</summary>
internal static class ReportFieldsContract
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Refused(Action attempt, string why)
    {
        try { attempt(); }
        catch (ArgumentException) { return; }
        throw new Exception("Wasn't refused: " + why);
    }

    public static void Check(string directory)
    {
        LeaveOut();
        Fields();
        InADecision();
        Console.WriteLine("PASS: #290 excluded domains and separate fields for social reports, in searches, prompts and decision packets.");
    }

    private static EngineSession World(params string[] more)
    {
        var s = EngineSession.Connect(new(1, "reports", ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "retrieval", "social", .. more]));
        foreach (string who in new[] { "ann", "ben", "cat", "dan" }) s.BindActor(new("host-" + who, who, "person", Capabilities: ["witness"]));
        return s;
    }

    private static readonly string[] All = ["memory", "lore", "intelligence"];

    // With "behavior" everything happens at the tick of its clock.
    private static EngineSession Told(bool decides = false)
    {
        var s = decides ? World("behavior", "deliberation") : World();
        long At(long tick) => decides ? 0 : tick;
        s.Observe(new("seen", At(1), "The mill stands still.", ["cat"], Subject: "mill"));
        s.Learn(new("card", "lore", "canon", "book", At(1), "A mill grinds grain.", ["cat"]));
        s.RecordSocial(new("own", At(1), "ann", "see", Subject: "mill", Predicate: "stock", Value: "low", Confidence: 80));
        s.RecordSocial(new("first", At(2), "ann", "tell", Other: "ben", Reference: "own"));
        s.RecordSocial(new("second", At(3), "ben", "tell", Other: "cat", Reference: "own"));
        return s;
    }

    private static string[] Domains(IEnumerable<Evidence> rows) => rows.Select(e => e.Domain).Distinct().Order(StringComparer.Ordinal).ToArray();

    private static void LeaveOut()
    {
        using var s = Told();
        ContextQuery ask = new("cat", "mill", 5, Limit: 32);
        string[] Seen(ContextQuery q)
        {
            var found = Domains(s.SearchContext(q).Hits.Select(h => h.Evidence));
            var prompt = s.CompileContext(q with { MaxBytes = 32768 });
            Require(Domains(prompt.Evidence).SequenceEqual(found), "A search and a prompt left out different domains.");
            Require(found.Contains("intelligence") == prompt.Messages.Any(m => m.Content.Contains("told me", StringComparison.Ordinal)), "The sentence about the report is still in the prompt.");
            return found;
        }
        Require(Seen(ask).SequenceEqual(All.Order(StringComparer.Ordinal)), "The world has too few kinds of evidence: " + string.Join(", ", Seen(ask)));
        foreach (string out1 in All)
            Require(Seen(ask with { ExcludeDomains = [out1] }).SequenceEqual(All.Where(d => d != out1).Order(StringComparer.Ordinal)), $"Leaving out {out1} left out something else.");
        foreach (string only in All) Require(Seen(ask with { Domains = [only] }).SequenceEqual([only]), $"Asking only for {only} brought something else.");
        Require(Seen(ask with { ExcludeDomains = [] }).Length == 3 && Seen(ask with { ExcludeDomains = ["weather"] }).Length == 3, "Leaving out nothing left something out.");
        Require(Seen(ask with { ExcludeDomains = ["memory", "lore"] }).SequenceEqual(["intelligence"]), "Two domains weren't both left out.");
        Require(s.SearchContext(ask with { ExcludeDomains = ["intelligence"], Anchors = [new("intelligence", Report(s, "cat").Id)] }).Hits.All(h => h.Evidence.Domain != "intelligence") &&
            s.CompileContext(ask with { ExcludeDomains = ["intelligence"], Anchors = [new("intelligence", Report(s, "cat").Id)] }).Evidence.All(e => e.Domain != "intelligence"), "A pinned record came back although its domain was left out.");
        // They still know it and can go on telling it.
        Require(s.ReadSocial(new("cat")).Reports.Length == 1 && s.RecordSocial(new("third", 5, "cat", "tell", Other: "dan", Reference: "own")), "Leaving a domain out changed what they know.");

        Refused(() => s.SearchContext(ask with { ExcludeDomains = ["lore"], Domains = ["memory"] }), "excludeDomains with domains");
        Refused(() => s.SearchContext(ask with { ExcludeDomains = ["lore"], Domain = "memory" }), "excludeDomains with domain");
        Refused(() => s.SearchContext(ask with { ExcludeDomains = ["lore", "lore"] }), "the same domain twice");
        Refused(() => s.SearchContext(ask with { ExcludeDomains = [" "] }), "an empty name");
        Refused(() => s.SearchContext(ask with { ExcludeDomains = Enumerable.Range(0, 65).Select(i => "d" + i).ToArray() }), "65 domains");
        Require(Seen(ask with { ExcludeDomains = Enumerable.Range(0, 64).Select(i => "d" + i).ToArray() }).Length == 3, "64 domains were refused.");

        // The manifest's own selection still holds.
        using var narrow = EngineSession.Connect(new(1, "narrow", ["actorIds", "witnesses"], ["identity", "memory", "retrieval", "social"]) { RetrievalDomains = ["memory"] });
        narrow.BindActor(new("host-ann", "ann", "person", Capabilities: ["witness"]));
        narrow.RecordSocial(new("own", 1, "ann", "see", Subject: "mill", Predicate: "stock", Value: "low"));
        narrow.Observe(new("a", 1, "The mill stands still.", ["ann"]));
        Require(narrow.SearchContext(new("ann", "mill", 1) { ExcludeDomains = ["lore"] }).Hits.Length == 1 &&
            narrow.SearchContext(new("ann", "mill", 1) { ExcludeDomains = ["memory"] }).Hits.Length == 0, "Leaving out works differently with retrievalDomains.");

        // An event's whole story is one domain.
        using var story = EngineSession.Connect(new(1, "story", ["actorIds", "witnesses"], ["identity", "memory", "retrieval", "chronicle"]));
        story.BindActor(new("host-ann", "ann", "person", Capabilities: ["witness"]));
        story.RecordChronicle(new("fire", 1, "fire", 50, "The barn burned.", Actors: ["ann"], Witnesses: ["ann"], Visibility: "public"));
        Require(story.SearchContext(new("ann", "barn", 1) { EpisodeId = "fire" }).Hits.Length == 1 && story.SearchContext(new("ann", "barn", 1) { EpisodeId = "fire", ExcludeDomains = ["memory"] }).Hits.Length == 1 &&
            story.SearchContext(new("ann", "barn", 1) { EpisodeId = "fire", ExcludeDomains = ["event"] }).Hits.Length == 0, "An episode ignores excludeDomains.");
    }

    private static Evidence Report(EngineSession s, string who, string? to = null, bool fields = true, string? basis = null) =>
        s.SearchContext(new(who, "mill", 50, to, Domain: "intelligence", Basis: basis, Limit: 32) { ReportFields = fields }).Hits.Single().Evidence;

    private static void Fields()
    {
        using var s = Told();
        Require(Report(s, "ann").Report == new ReportFields("stock", "low", 80, 0), "What they saw themselves: " + Report(s, "ann").Report);
        Require(Report(s, "ben").Report == new ReportFields("stock", "low", 72, 1, "ann"), "What they were told: " + Report(s, "ben").Report);
        Require(Report(s, "cat").Report == new ReportFields("stock", "low", 64, 2, "ben", "ann"), "What came to them over two people: " + Report(s, "cat").Report);
        foreach (string who in new[] { "ann", "ben", "cat" })
        {
            var plain = Report(s, who, fields: false);
            Require(plain.Report == null && Report(s, who) with { Report = null } == plain, "Asking for the fields changed the rest of the evidence.");
            string json = JsonSerializer.Serialize(plain, EngineSession.Json);
            Require(!json.Contains("\"report\"", StringComparison.Ordinal), "Evidence without the fields looks different: " + json);
        }
        ContextQuery ask = new("cat", "mill", 5, Limit: 32);
        Require(s.CompileContext(ask).Messages.SequenceEqual(s.CompileContext(ask with { ReportFields = true }).Messages), "The messages for a language model changed.");
        Require(s.CompileContext(ask with { ReportFields = true }).Evidence.All(e => e.Report != null == (e.Domain == "intelligence")), "Other evidence got fields too, or the report in a prompt has none.");
        // The same for a group: only what each of them may hear.
        var group = s.SearchContext(new("cat", "mill", 5, "ann", Domain: "intelligence") { AdditionalListeners = ["ben", "dan"], ReportFields = true });
        Require(group.Hits.Single().Evidence.Report == new ReportFields("stock", "low", 64, 2, "ben", "ann"), "The fields are missing for a group.");
        string line = JsonSerializer.Serialize(Report(s, "cat"), EngineSession.Json);
        Require(line.Contains("\"report\":{\"predicate\":\"stock\",\"value\":\"low\",\"confidence\":64,\"hops\":2,\"speaker\":\"ben\",\"observer\":\"ann\"}", StringComparison.Ordinal), "The fields have other names: " + line);

        using var own = World();
        own.RecordSocial(new("words", 1, "ann", "see", Subject: "mill", Predicate: "stock", Value: "low", Confidence: 60) { Text = "Hardly a sack left." });
        Require(Report(own, "ann").Report == new ReportFields("stock", "low", 60, 0, Text: "Hardly a sack left."), "The host's own wording is missing: " + Report(own, "ann").Report);

        using var board = World();
        board.AnnounceSocial(new("sign", 1, "square", "mill", "stock", "low", LearnUntil: 20, Confidence: 70, PresentActors: ["ann"]) { Text = "The mill is almost empty." });
        Require(Report(board, "ann").Report == new ReportFields("stock", "low", 70, 1, Text: "The mill is almost empty."), "What an announcement said: " + Report(board, "ann").Report);

        using var secret = World();
        secret.RecordSocial(new("private", 1, "ann", "see", Subject: "mill", Predicate: "stock", Value: "low", Private: true));
        Require(secret.SearchContext(new("ann", "mill", 2, "ben") { ReportFields = true }).Hits.Length == 0 && Report(secret, "ann", "ann").Report != null, "A secret got out through its fields.");

        using var lies = World();
        lies.RecordSocial(new("nature", 0, "ann", "personality") { Personality = new(Honesty: 10) });
        // Ann knows better.
        lies.RecordSocial(new("known", 1, "ann", "see", Subject: "mill", Predicate: "stock", Value: "low", Confidence: 80));
        lies.RecordSocial(new("lie", 1, "ann", "lie", Other: "ben", Subject: "mill", Predicate: "stock", Value: "full", Confidence: 90));
        Require(Report(lies, "ann", "ben", basis: "deception").Report == new ReportFields("stock", "full", 90, 0), "What they once lied about: " + Report(lies, "ann", "ben", basis: "deception").Report);
        lies.RecordSocial(new("tale", 2, "ann", "lie", Other: "cat", Subject: "mill", Predicate: "stock", Value: "empty", Confidence: 90) { Text = "Not a grain left." });
        Require(Report(lies, "ann", "cat", basis: "deception").Report == new ReportFields("stock", "empty", 90, 0, Text: "Not a grain left."), "What they once lied about, in their own words: " + Report(lies, "ann", "cat", basis: "deception").Report);
        Require(Report(lies, "ben").Report == new ReportFields("stock", "full", 90, 1, "ann"), "The one who was lied to: " + Report(lies, "ben").Report);
        Require(Report(lies, "ann", "ben", fields: false, basis: "deception").Report == null, "A lie has fields nobody asked for.");
    }

    private static void InADecision()
    {
        using var s = Told(decides: true);
        s.DefineNeed(new("food", 100, 0));
        s.AddNeed(new("cat", "food", 100));
        s.ReplaceTurnContext(new(s.TurnContextStatus(new("cat", "dan")).SessionId, "cat", "dan", 1, 0, [new("now", "Dan asks about the mill.", "host")]));
        DecisionRequest talk = new("cat", 0, MaxEvidence: 16, ListenerId: "dan") { Question = "mill" };
        Require(Domains(s.PrepareDecision(talk).VisibleEvidence).Contains("turn") && !Domains(s.PrepareDecision(talk with { ExcludeDomains = ["turn"] }).VisibleEvidence).Contains("turn"), "What is being talked about can't be left out.");
        Refused(() => s.PrepareDecision(new("cat", 0) { ExcludeDomains = ["lore"], Domains = ["memory"] }), "both in a decision");
        foreach (string? question in new[] { "mill", null })
        {
            var packet = s.PrepareDecision(new("cat", 0, MaxEvidence: 16) { Question = question, ReportFields = true });
            Require(packet.VisibleEvidence.Single(e => e.Domain == "intelligence").Report == new ReportFields("stock", "low", 64, 2, "ben", "ann"), "A decision packet doesn't have the fields.");
            string[] excluded = ["intelligence"];
            var without = s.PrepareDecision(new("cat", 0, MaxEvidence: 16) { Question = question, ExcludeDomains = excluded });
            // The game may use its list for something else now. Cat gets a card for later, so the packet is looked at again, and it still has to say the same.
            excluded[0] = "lore";
            Require(s.Learn(new("aside" + question, "lore", "canon", "guild", 5, "Cat knows this later.", ["cat"])), "Setup.");
            Require(Domains(without.VisibleEvidence).SequenceEqual(["lore", "memory"]), "A decision packet ignores excludeDomains: " + string.Join(", ", Domains(without.VisibleEvidence)));
            Require(s.ResolveDecision(new(packet.PacketId, "{\"choice\":0}")).Status == "abstained" && s.ResolveDecision(new(without.PacketId, "{\"choice\":0}")).Status == "abstained", "A packet with either option can't be answered.");
        }
    }
}
