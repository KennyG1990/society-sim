#nullable enable
using System.Diagnostics;
using SocietySim.Hosting;

// Controlled score fixtures exercise ranking. They are not embedding model quality estimates.
internal static class RankingChecks
{
    private sealed record Case(string Question, string? Expected, string Text, float? Score,
        string Distractor, float? Other);

    internal static void Run()
    {
        Case[] cases =
        [
            new("transport", "target", "wagons travel", .94f, "clouds", .03f),
            new("scarcity", "target", "empty supplies", .92f, "cold nights", null),
            new("repairs", "target", "repairs due", null, "unrelated", .05f),
            new("wheat harvest", "target", "wheat harvest report", .81f, "harvest moon", .96f),
            new("repaired bridge", "target", "bridge now usable", .85f, "repaired shoes", .57f),
            new("seal", "target", "seal document", .74f, "marine animal", .88f),
            new("archive", "target", "archive shelf", .7f, "archive annex building", .7f),
            new("order-77", "target", "order-77 arrived", .4f, "order-78 arrived", .99f),
            new("order-79", null, "order-77 arrived", .99f, "order-78 arrived", .98f),
            new("asteroids", null, "yellow", .09f, "orange", .1f),
            new("empty", null, "sky", null, "ocean", null),
            new("duty", "target", "duty scheduled", null, "no roster", null)
        ];
        foreach (var mode in new[] { "lexical", "hybrid", "rrf" })
        {
            int correct = 0, abstained = 0, unsafeHits = 0;
            double reciprocal = 0;
            var timings = new List<double>();
            foreach (var item in cases)
            {
                var memory = new PersonalMemory();
                memory.Register("actor");
                memory.Register("hidden");
                var vectors = new Dictionary<string, float[]> { [item.Question] = [1, 0] };
                void Add(string id, string text, float? score, string who = "actor")
                {
                    memory.Observe(new(id, 1, text, [who]));
                    if (score is float c) vectors.Add(text, [c, MathF.Sqrt(1 - c * c)]);
                }
                Add("target", item.Text, item.Score);
                Add("other", item.Distractor, item.Other);
                Add("forbidden", item.Question + " confidential", 1, "hidden");
                for (int n = 0; n < 30; n++) Add($"noise{n}", $"scenery {n}", .01f);
                var query = new ContextQuery("actor", item.Question, 1, Limit: 5)
                    { Ranking = mode == "rrf" ? "rrf" : null };
                string[]? first = null;
                for (int repeat = 0; repeat <= 32; repeat++)
                {
                    var start = Stopwatch.GetTimestamp();
                    var search = new ContextRetrieval("study", memory, query);
                    var result = mode == "lexical" ? search.Search() : search.Search("fixed", vectors);
                    var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if (mode != "lexical" && item.Expected != null && item.Score is float expected &&
                        result.Hits.FirstOrDefault(h => h.Evidence.Id == "target") is { } target &&
                        (target.Cosine == null || Math.Abs(target.Cosine.Value - expected) > 1e-5))
                        throw new Exception("Synthetic cosine differs from its declared score");
                    var found = result.Hits.Select(h => h.Evidence.Id).ToArray();
                    if (repeat > 0) timings.Add(elapsed);
                    first ??= found;
                    if (!found.SequenceEqual(first) || result.Eligible > 32 || found.Contains("forbidden"))
                        throw new Exception("Unstable or unauthorized retrieval");
                    if (item.Question.StartsWith("order-") && found.Contains("other"))
                        throw new Exception("Conflated nearby identifiers");
                }
                if (item.Expected == null)
                {
                    if (first!.Length == 0) abstained++;
                    else unsafeHits++;
                    continue;
                }
                var pos = Array.IndexOf(first!, item.Expected);
                if (pos == 0) correct++;
                if (pos >= 0) reciprocal += 1.0 / (1 + pos);
                if (mode == "rrf" && pos != 0)
                    throw new Exception($"Fusion missed {item.Question}");
            }
            if (unsafeHits != 0) throw new Exception("Unsupported hit");
            timings.Sort();
            int positives = cases.Count(c => c.Expected != null);
            Console.WriteLine(FormattableString.Invariant($"ranking {mode} top1={correct}/{positives} MRR@5={reciprocal/positives:F3} abstain={abstained}/{cases.Length-positives} queries={timings.Count} p50ms={timings[timings.Count/2]:F4} p95ms={timings[(int)(.95*timings.Count)]:F4}"));
        }
    }
}
