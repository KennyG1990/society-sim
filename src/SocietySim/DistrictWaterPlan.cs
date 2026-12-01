using System.Security.Cryptography;
using System.Text.Json;

namespace Brickward.CombinedLoad;

// The study is a historical, reviewed manuscript. Replicas are metered on each ward's terrain.
internal static class DistrictWaterPlan
{
    private static readonly JsonElement Study = ReadStudy();
    private static JsonElement Review => Study.GetProperty("review");
    private static readonly int[] SiteRatings = Calibrate();
    public static string Paper => Review.GetProperty("claim_id").GetString()!;
    public static int Author => Review.GetProperty("author").GetInt32();
    public static int Reviewer => Review.GetProperty("reviewer").GetInt32();
    public static int Parts => Review.GetProperty("design").GetArrayLength();
    public static int PublishedCapacity => Review.GetProperty("model")[1].GetInt32();
    public static int Rated(int district) => SiteRatings[district];

    private static JsonElement ReadStudy()
    {
        using var stream = typeof(DistrictWaterPlan).Assembly.GetManifestResourceStream("district-water.json")
            ?? throw new InvalidDataException("Missing hydraulic study.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    private static int[] Calibrate()
    {
        var design = Review.GetProperty("design").Deserialize<int[]>()!;
        var samples = Review.GetProperty("samples").Deserialize<int[][]>()!;
        var links = Study.GetProperty("links").Deserialize<int[][]>()!;
        var sites = Study.GetProperty("siteCapacities").Deserialize<int[][]>()!;
        var held = Review.GetProperty("held_out").Deserialize<int[][]>()!;
        var identity = JsonSerializer.SerializeToUtf8Bytes(new object[] { Study.GetProperty("seed").GetInt32(),
            Author, design, samples, Review.GetProperty("model") });
        var hash = Convert.ToHexStringLower(SHA256.HashData(identity))[..16];
        if (Paper != $"hyd-{Author}-{hash}" || Author == Reviewer || Review.GetProperty("verdict").GetString() != "validated" ||
            Review.GetProperty("model")[0].GetString() != "minimum" || sites.Length != 16)
            throw new InvalidDataException("Invalid hydraulic study provenance.");
        var ratings = sites.Select(site => Measure(links, design, site)).ToArray();
        if (PublishedCapacity != ratings[0] || samples.Any(s => s[1] != Math.Min(s[0], ratings[0])) ||
            held.Length == 0 || held.Any(r => samples.Any(s => s[0] == r[0]) ||
                r[1] != Math.Min(r[0], PublishedCapacity) || r[2] != Math.Min(r[0], ratings[0])))
            throw new InvalidDataException("The published hydraulic study failed replication.");
        return ratings;
    }

    private static int Measure(int[][] links, int[] design, int[] capacities)
    {
        const int source = 0, sink = 8;
        var residual = new int[sink + 1, sink + 1];
        foreach (int edge in design)
            residual[links[edge][0], links[edge][1]] = capacities[edge];
        int total = 0;
        while (true)
        {
            var parent = Enumerable.Repeat(-1, sink + 1).ToArray();
            var queue = new Queue<int>();
            parent[source] = source;
            queue.Enqueue(source);
            while (queue.TryDequeue(out int from) && parent[sink] < 0)
                for (int to = 0; to <= sink; to++)
                    if (parent[to] < 0 && residual[from, to] > 0)
                    {
                        parent[to] = from;
                        queue.Enqueue(to);
                    }
            if (parent[sink] < 0) return total;
            int flow = int.MaxValue;
            for (int to = sink; to != source; to = parent[to])
                flow = Math.Min(flow, residual[parent[to], to]);
            for (int to = sink; to != source; to = parent[to])
            {
                residual[parent[to], to] -= flow;
                residual[to, parent[to]] += flow;
            }
            total += flow;
        }
    }
}
