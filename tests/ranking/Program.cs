using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SocietySim.Hosting;

if (args.Length != 2) throw new ArgumentException("Usage: Ranking <private capture> <new CSV>");
const string digest = "449d1e4ff215d36153f2747308a4aa761465b13636610234923a7dc190a4518a";
// The collector persists the Python plan in insertion order. Pin the actual bytes as well
// as the canonical sorted-key ID, so relabeling an old capture cannot reuse its scores.
using var raw = JsonDocument.Parse(File.ReadAllBytes(args[0]));
var bytes = System.Text.Encoding.UTF8.GetBytes(raw.RootElement.GetProperty("plan").GetRawText());
Check(raw.RootElement.GetProperty("digest").GetString() == digest &&
      Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) ==
      "1d8f4f8bb81e789174cbd5d160cc48c4a08516e37157fb9e0784283d2ca0748f", "Stale plan");
var capture = raw.RootElement.Deserialize<Capture>(JsonSerializerOptions.Web)!;
var bank = capture.Plan;
Check(capture.Vectors.Count == 720 && bank.Episodes.Length == 80 && bank.Facts.Count == 320, "Incomplete bank");
Check(bank.Facts.Values.Concat(bank.Episodes.SelectMany(e => e.Questions.Values))
    .All(t => capture.Vectors.ContainsKey(t)), "Missing input");
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
// Process only. Every hosted instance is constructed with the replay handler, never a socket.
Environment.SetEnvironmentVariable("SOCIETYSIM_ALLOW_METERED_PLAYER2", "1");
Environment.SetEnvironmentVariable("SOCIETYSIM_PLAYER2_GAME_KEY", null);
var transport = new Replay(capture);
using var http = new HttpClient(transport);
var reverse = bank.Facts.ToDictionary(x => x.Value, x => x.Key);
var normalized = capture.Vectors.ToDictionary(x => x.Key, x =>
{
    var norm = Math.Sqrt(x.Value.Sum(f => (double)f * f));
    Check(norm > 0 && double.IsFinite(norm) && x.Value.Length == 256, "Bad vector");
    return x.Value.Select(f => (float)(f / norm)).ToArray();
});
var controls = new PersonalMemory();
controls.Register("actor");
controls.Register("listener");
controls.Register("outsider");
controls.Observe(new("left", 1, "Order AX-47 was returned.", ["actor"]));
controls.Observe(new("right", 2, "Order AX-48 was delivered.", ["actor"]));
foreach (var mode in new string?[] { null, "rrf" })
{
    foreach (var (question, expected) in new[] { ("Where is AX-47?", "left"), ("Where is AX-49?", "") })
    {
        var query = new ContextQuery("actor", question, 3, "listener") { Ranking = mode };
        var exact = await Hosted(controls, query, 8, "exact-or-empty");
        Check(string.Join(" ", Ids(exact)) == expected && transport.Calls == 0, "Serial bypass");
        var empty = await Hosted(controls, query with { ActorId = "outsider", Question = "Any news?" }, 8, "exact-or-empty");
        Check(empty.Evidence.Length == 0 && transport.Calls == 0, "Empty bypass");
    }
    var probe = new ContextQuery("actor", "Which order was returned?", 3, "listener") { Ranking = mode };
    transport.Fail = true;
    var outage = await Hosted(controls, probe, 8, "provider-http-503");
    Check(transport.Calls == 1 && outage.WithVectors == 0 && Ids(outage).First() == "left", "HTTP fallback");
    transport.Fail = false;
}

var lines = new List<string> { "# bank " + digest, "scene,kind,cap,ranker,usedFusion,inputs,evidence,micros" };
for (int i = 0; i < bank.Episodes.Length; i++)
{
    var episode = bank.Episodes[i];
    var scene = $"s{i:00}";
    foreach (var (kind, text) in episode.Questions)
    {
        var allowed = episode.Ids.Where(id => kind != "missing" || id != scene + "B").ToArray();
        var memory = new PersonalMemory();
        foreach (var actor in new[] { "actor", "listener", "outsider" }) memory.Register(actor);
        long tick = 0;
        foreach (string id in allowed)
            memory.Observe(new(id, ++tick, bank.Facts[id], ["actor"]));
        // Tempting evidence. Must be excluded before selection, replay and compilation.
        memory.Observe(new("private", 40, "HIDDEN witness " + text, ["outsider"]));
        memory.Learn(new("sealed", "gossip", "belief", "outsider", 41, "HIDDEN private " + text, ["actor"], DiscloseTo: []));
        memory.Learn(new("old", "lore", "canon", "actor", 42, "HIDDEN expired " + text, ["actor"], UntilTick: 45));
        memory.Observe(new("later", 60, "HIDDEN future " + text, ["actor"]));

        foreach (int cap in new[] { 8, 32 })
        {
            string[]? baseline = null;
            foreach (var mode in i % 2 == 0 ? new string?[] { null, "rrf" } : new string?[] { "rrf", null })
            {
                var q = new ContextQuery("actor", text, 50, "listener") { Ranking = mode };
                var packet = await Hosted(memory, q, cap, null);
                var inputs = transport.Inputs;
                Check(transport.Calls == 1 && inputs[0] == text &&
                    inputs.Length == Math.Min(cap, allowed.Length) + 1, "Wrong host budget");
                baseline ??= inputs;
                Check(baseline.SequenceEqual(inputs) && inputs.Distinct().Count() == inputs.Length, "Different inputs");
                var selected = inputs.Skip(1).Select(t => reverse[t]).ToArray();
                Check(selected.All(allowed.Contains) && packet.Eligible == allowed.Length &&
                    packet.WithVectors == selected.Length, "Wrong eligibility or coverage");
                var source = "player2-desktop/" + capture.Model;
                Check(packet.Method == source || mode == "rrf" && packet.Method == source + "+rrf", "Unexpected ranker");
                Check(Ids(packet).All(allowed.Contains) && packet.Messages.All(m => !m.Content.Contains("HIDDEN")), "Leak");

                // Time just a fresh retrieval and compile. Transport, polling and normalization are excluded.
                var space = inputs.ToDictionary(t => t, t => normalized[t]);
                ContextPacket Run()
                {
                    var retrieval = new ContextRetrieval("trial", memory, q);
                    return retrieval.Compile(retrieval.Search(source, space));
                }
                var check = Run();
                Check(Ids(check).SequenceEqual(Ids(packet)) && check.Messages.SequenceEqual(packet.Messages), "Replay mismatch");
                long start = Stopwatch.GetTimestamp();
                for (int k = 0; k < 3; k++) Run();
                double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds / 3;
                lines.Add(string.Join(",", scene, kind, cap, mode ?? "hybrid", packet.Method == source ? 0 : 1,
                    string.Join(" ", selected), string.Join(" ", Ids(packet)), us.ToString("F2")));
            }
        }
    }
}
Check(lines.Count == 1922, "Incomplete replay");
using var file = new StreamWriter(new FileStream(args[1], FileMode.CreateNew));
foreach (string line in lines) file.WriteLine(line);
Console.WriteLine($"{lines.Count - 2} retrievals, exact IDs, empty, privacy, HTTP fallback, parity OK");

static string[] Ids(ContextPacket p) => p.Evidence.Select(e => e.Id).ToArray();
static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidDataException(message);
}

async Task<ContextPacket> Hosted(PersonalMemory memory, ContextQuery query, int cap, string? reason)
{
    transport.Calls = 0;
    transport.Inputs = [];
    using var hosted = new HostedContext(http);
    var search = new ContextRetrieval("trial", memory, query);
    Check(search.Candidates.All(c => !c.Item.Text.Contains("HIDDEN")), "Hidden candidate");
    HostedQuery request = cap == 8 ? new(query, "player2-desktop") : new(query, "player2-desktop", cap);
    var ticket = hosted.Begin(search, request);
    using var until = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    ContextJob job;
    while ((job = hosted.Status(ticket)).State == "working") await Task.Delay(1, until.Token);
    Check(job.State == "ready" && job.Packet != null && job.Detail == reason, $"Host failure {job.Detail}");
    return job.Packet!;
}

record Episode(string[] Ids, Dictionary<string, string> Questions);
record Plan(Dictionary<string, string> Facts, Episode[] Episodes);
record Capture(Plan Plan, string Model, Dictionary<string, float[]> Vectors);

sealed class Replay(Capture data) : HttpMessageHandler
{
    public int Calls;
    public bool Fail;
    public string[] Inputs = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Calls++;
        if (request.Method != HttpMethod.Post || request.RequestUri?.AbsoluteUri != "http://127.0.0.1:4315/v1/embeddings")
            throw new InvalidDataException("Expected desktop embeddings");
        var body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
        if (body.GetProperty("dimensions").GetInt32() != 256) throw new InvalidDataException("Dimensions");
        Inputs = body.GetProperty("input").EnumerateArray().Select(x => x.GetString()!).ToArray();
        if (Fail) return new(HttpStatusCode.ServiceUnavailable);
        var rows = Inputs.Select((t, i) => new { index = i, embedding = data.Vectors[t] }).ToArray();
        return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { model = data.Model, data = rows }) };
    }
}
