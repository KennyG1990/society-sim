using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record HostedQuery(ContextQuery Query, string Provider, int MaxDocuments = 8);
public sealed record ContextJob(string Ticket, string State, ContextPacket? Packet = null, string? Detail = null);

// A hosted request reads one immutable, already permission-filtered view. The game loop polls the ticket.
internal sealed class HostedContext : IDisposable
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly HttpClient DesktopClient = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        { Timeout = TimeSpan.FromSeconds(12) };
    private readonly CancellationTokenSource stop = new();
    private readonly Dictionary<string, float[]> cache = new(StringComparer.Ordinal);
    private (string Actor, string? Listener) audience;
    private string? cacheModel;
    private int cacheDimensions;
    private string? ticket;
    private ContextQuery? capturedQuery;
    internal ContextQuery? Captured => capturedQuery;
    private Task<ContextJob>? pending;
    private readonly HttpClient? transport;
    internal HostedContext(HttpClient? transport = null) => this.transport = transport;

    public string Begin(ContextRetrieval search, HostedQuery request)
    {
        if (pending is { IsCompleted: false }) throw new InvalidOperationException("A context request is still running.");
        if (request.MaxDocuments is < 1 or > 64) throw new ArgumentException("maxDocuments must be 1–64.");
        if (request.Provider is not ("openrouter" or "player2" or "player2-desktop")) throw new ArgumentException("Choose openrouter, player2 or player2-desktop.");
        // Validate the fixed message budget before any provider request.
        search.Compile(new("lexical", 0, 0, []));
        string id = Guid.NewGuid().ToString("N");
        var token = stop.Token;
        pending = Task.Run(() => Run(search, request, id, token));
        ticket = id;
        capturedQuery = search.Query;
        return id;
    }

    public ContextJob Status(string id)
    {
        if (id != ticket || pending == null) throw new ArgumentException("Unknown or superseded context ticket.");
        return pending.IsCompleted ? pending.GetAwaiter().GetResult() : new(id, "working");
    }

    public (ContextQuery Query, ContextJob Job) Completed(string id)
    {
        var job = Status(id);
        if (job.Packet == null) throw new InvalidOperationException("Context is still being prepared.");
        return (capturedQuery!, job);
    }

    private async Task<ContextJob> Run(ContextRetrieval search, HostedQuery request, string id, CancellationToken token)
    {
        ContextJob Fallback(string detail) => new(id, "ready", search.Compile(search.Search()), detail);
        if (search.Query.AdditionalListeners != null) return Fallback("group-local");
        if (search.Candidates.Length == 0 || search.Query.MatchFields || search.Query.RecordId != null || search.ExactIdentifiers || search.Query.Order != null)
            return Fallback("exact-or-empty");
        bool router = request.Provider == "openrouter";
        bool desktop = request.Provider == "player2-desktop";
        string? key = desktop ? null : Environment.GetEnvironmentVariable(router ? "OPENROUTER_API_KEY" : "PLAYER2_API_KEY");
        string? gameKey = router ? null : Environment.GetEnvironmentVariable("SOCIETYSIM_PLAYER2_GAME_KEY");
        if (!desktop && string.IsNullOrWhiteSpace(key)) return Fallback("credentials-unavailable");
        if (!router && Environment.GetEnvironmentVariable("SOCIETYSIM_ALLOW_METERED_PLAYER2") != "1")
            return Fallback("metered-provider-disabled");
        string model = Environment.GetEnvironmentVariable("SOCIETYSIM_OPENROUTER_EMBED_MODEL") ?? "nvidia/nemotron-3.5-embed-1b:free";
        if (router && !model.EndsWith(":free", StringComparison.Ordinal)) return Fallback("free-model-required");
        try
        {
            var currentAudience = (search.Query.ActorId, search.Query.ListenerId);
            if (currentAudience != audience) cache.Clear();
            audience = currentAudience;
            string signature = router ? "openrouter/" + model : request.Provider;
            // A fresh query anchors every batch to the provider's actual model and dimensions.
            var ordered = search.Candidates.OrderByDescending(c => c.Lexical).ThenBy(c => c.Item.Tick)
                .ThenBy(c => c.Item.Id, StringComparer.Ordinal).Select(c => c.Item.Text).Distinct(StringComparer.Ordinal);
            var texts = new List<string> { search.Query.SearchText };
            foreach (var text in ordered)
            {
                if (texts.Count > request.MaxDocuments) break;
                if (text != texts[0] && !(cacheModel?.StartsWith(signature + "|", StringComparison.Ordinal) == true && cache.ContainsKey(text)))
                    texts.Add(text);
            }
            var uri = request.Provider switch
            {
                "openrouter" => "https://openrouter.ai/api/v1/embeddings",
                "player2-desktop" => "http://127.0.0.1:4315/v1/embeddings",
                _ => "https://api.player2.game/v1/embeddings"
            };
            using var message = new HttpRequestMessage(HttpMethod.Post, uri);
            if (!desktop) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            if (!router && !string.IsNullOrWhiteSpace(gameKey)) message.Headers.Add("player2-game-key", gameKey);
            message.Content = router ? JsonContent.Create(new { model, input = texts, encoding_format = "float" })
                : JsonContent.Create(new { input = texts, dimensions = 256 });
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            token = deadline.Token;
            var http = transport ?? (desktop ? DesktopClient : Client);
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return Fallback("provider-http-" + (int)response.StatusCode);
            await response.Content.LoadIntoBufferAsync(8 * 1024 * 1024, token).ConfigureAwait(false);
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            var root = json.RootElement;
            var actualModel = root.GetProperty("model").GetString();
            if (string.IsNullOrWhiteSpace(actualModel)) throw new InvalidDataException();
            var data = root.GetProperty("data");
            if (data.GetArrayLength() != texts.Count) throw new InvalidDataException();
            var batch = new float[texts.Count][];
            int dimension = 0;
            foreach (var item in data.EnumerateArray())
            {
                int index = item.GetProperty("index").GetInt32();
                if ((uint)index >= batch.Length || batch[index] != null) throw new InvalidDataException();
                var raw = item.GetProperty("embedding");
                int n = raw.GetArrayLength();
                if (n is < 1 or > 8192 || (dimension != 0 && n != dimension)) throw new InvalidDataException();
                dimension = n;
                var v = raw.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                double norm = Math.Sqrt(v.Sum(x => (double)x * x));
                if (!double.IsFinite(norm) || norm <= 0) throw new InvalidDataException();
                for (int j = 0; j < n; j++) v[j] = (float)(v[j] / norm);
                batch[index] = v;
            }
            string space = signature + "|" + actualModel;
            if (space != cacheModel || cacheDimensions != dimension) cache.Clear();
            cacheModel = space;
            cacheDimensions = dimension;
            // Bound retained vectors to roughly 8 MiB of floats, independently of world population.
            int capacity = Math.Min(2048, 8 * 1024 * 1024 / (sizeof(float) * dimension));
            for (int i = 1; i < texts.Count; i++)
            {
                if (cache.Count >= capacity && !cache.ContainsKey(texts[i])) cache.Remove(cache.Keys.First());
                cache[texts[i]] = batch[i];
            }
            var available = new Dictionary<string, float[]>(cache, StringComparer.Ordinal) { [texts[0]] = batch[0] };
            var ranked = search.Search(request.Provider + "/" + actualModel, available);
            return new(id, "ready", search.Compile(ranked));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or
            JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            return Fallback("provider-unavailable-or-invalid");
        }
    }
    public void Dispose() { stop.Cancel(); stop.Dispose(); }
}
