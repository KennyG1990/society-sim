#nullable enable
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SocietySim.Hosting;

internal static class ContextValidation
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    // Test transport only. It never opens a socket or starts a model.
    private sealed class Transport : HttpMessageHandler
    {
        public string ExpectedHost = "openrouter.ai";
        public string Mode = "normal";
        public int Calls;
        public TaskCompletionSource<bool>? Wait;
        public string[] Inputs = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Calls++;
            var uri = req.RequestUri!;
            bool desktop = ExpectedHost == "127.0.0.1";
            Require(uri.Host == ExpectedHost && (desktop ? uri.Scheme == "http" && uri.Port == 4315 : uri.Scheme == "https"), "Wrong provider endpoint.");
            Require(desktop ? req.Headers.Authorization == null : req.Headers.Authorization?.Scheme == "Bearer", "Unexpected bearer handling.");
            var doc = await req.Content!.ReadFromJsonAsync<JsonElement>(token);
            Inputs = doc.GetProperty("input").EnumerateArray().Select(x => x.GetString()!).ToArray();
            Require(Inputs.All(t => !t.Contains("FORBIDDEN")), "Hidden data left the engine.");
            if (ExpectedHost == "openrouter.ai") Require(doc.GetProperty("model").GetString()!.EndsWith(":free"), "Billable model.");
            else Require(doc.GetProperty("dimensions").GetInt32() == 256, "Wrong Player2 shape.");
            if (Wait != null) await Wait.Task.WaitAsync(token);
            if (Mode == "429") return new(HttpStatusCode.TooManyRequests);
            if (Mode == "malformed") return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { model = "fake", data = new[] { new { index = 22, embedding = new[] { 1, 2 } } } }) };
            var data = Inputs.Select((s, i) => new { index = i, embedding = s.Contains("cloud") ? new[] { 0, 1 } : new[] { 1, 0 } }).Reverse();
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { model = "fixture", data }) };
        }
    }

    private static void SnapshotChecks()
    {
        var delayed=new Transport { Wait=new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var http=new HttpClient(delayed);
        using var s=EngineSession.ConnectWithTransport(new(1,"branch",["actorIds","witnesses"],["memory","retrieval"]),http);
        foreach (string actor in new[]{"a","b","c"}) s.RegisterActor(actor);
        var scope=s.TurnContextStatus(new("a","b"));
        var q=new ContextQuery("a","Which phase?",7,"b",Domain:"turn");
        s.ReplaceTurnContext(new(scope.SessionId,"a","c",1,7,[new("now","FORBIDDEN","eye")]));
        s.ReplaceTurnContext(new(scope.SessionId,"a","b",1,7,[new("now","Resting","eye")]));
        var prior=s.PrepareReply(new(q with { RecordId="now" }));
        s.ResolveReply(new(prior.Turn,"{\"choice\":1}"));
        var next=q with { Question="What changed?",FollowUpTo=prior.Turn };
        var stale=s.BeginContext(new(next,"openrouter"));
        Require(SpinWait.SpinUntil(()=>delayed.Inputs.Contains("Resting"),4000),"Did not capture old snapshot.");
        s.ReplaceTurnContext(new(scope.SessionId,"a","b",2,7,[new("now","Migrating","eye")]));
        delayed.Wait.SetResult(true);
        try { s.ContextStatus(stale); throw new Exception("Stale ticket was readable."); }
        catch (InvalidOperationException) { }
        try { s.PrepareReply(new(ContextTicket:stale)); throw new Exception("Prepared reply from stale snapshot."); }
        catch (InvalidOperationException) { }
        Require(s.SearchContext(next).Hits.Length==0,"Semantic probe got a lexical shortcut.");
        string fresh="";
        Require(SpinWait.SpinUntil(()=>
        {
            try { fresh=s.BeginContext(new(next,"openrouter"));return true; }
            catch(InvalidOperationException){return false;}
        },4000),"Old provider never drained.");
        Require(SpinWait.SpinUntil(()=>s.ContextStatus(fresh).State=="ready",4000),"New snapshot timed out.");
        var packet=s.ContextStatus(fresh).Packet!;
        Require(packet.WithVectors==1 && packet.Method=="openrouter/fixture" &&
            packet.Evidence.Single() is { Text:"Migrating",SnapshotRevision:2 } &&
            !delayed.Inputs.Contains("Resting") && delayed.Calls==2,"Stale information in semantic follow-up.");
        Require(s.PrepareReply(new(ContextTicket:fresh)).Options.Single().Account.Text=="Migrating","Wrong reply evidence.");
        Console.WriteLine("PASS delayed semantic ticket, new revision, follow-up and listener isolation via in-memory transport.");
    }

    private static void LineageChecks()
    {
        var memory = new PersonalMemory();
        foreach (var actor in new[] { "mentor", "student" }) memory.Register(actor);
        memory.Learn(new("manual", "lore", "canon", "school", 2, "Work in pairs", ["mentor"],
            UntilTick: 10, DiscloseTo: ["student"]));
        memory.Teach(new("lesson", "mentor", "student", 4, new("lore", "manual")));
        var image = memory.Capture();
        var lesson = image.Cards!.Single(c => c.RecordId == "lesson");
        foreach (var changed in new[]
        {
            lesson with { UntilTick = 12 }, lesson with { DiscloseTo = null },
            lesson with { LessonDepth = 7 }, lesson with { Practice = new("unrelated") },
            lesson with { OriginId = "different" }, lesson with { Text = "New doctrine" }
        })
        {
            var bad = image with { Cards = image.Cards!.Select(c => c == lesson ? changed : c).ToArray() };
            try { PersonalMemory.Restore(bad); }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException) { continue; }
            throw new Exception("Altered lineage survived restore.");
        }
        // Simulate a reader's pre-lineage lesson and replay the original teaching interaction.
        var legacy = image with { Cards = image.Cards!.Select(c => c with { LessonDepth = null, OriginId = null }).ToArray() };
        var old = PersonalMemory.Restore(legacy);
        Require(!old.Teach(new("lesson", "mentor", "student", 4, new("lore", "manual"))), "Duplicate legacy lesson");
        Console.WriteLine("PASS lesson tampering, restriction and legacy receipt replay.");
    }

    public static void TransportChecks()
    {
        // Dummy credentials exist only in this test executable. It receives an in-memory handler.
        Environment.SetEnvironmentVariable("OPENROUTER_API_KEY", "fixture");
        Environment.SetEnvironmentVariable("SOCIETYSIM_OPENROUTER_EMBED_MODEL", "fixture:free");
        SnapshotChecks();
        RankingChecks.Run();
        LineageChecks();
        Environment.SetEnvironmentVariable("PLAYER2_API_KEY", "fixture");
        var memory = new PersonalMemory();
        foreach (var person in new[] { "sender", "listener", "elsewhere" }) memory.Register(person);
        memory.Observe(new("road", 1, "A flood washed out the bridge. The wagons did not cross.", ["sender"]));
        memory.Observe(new("cloud", 2, "cloud", ["sender"]));
        memory.Observe(new("secret", 1, "FORBIDDEN observation", ["elsewhere"]));
        memory.Learn(new("rumor", "gossip", "belief", "elsewhere", 1, "FORBIDDEN confidence", ["sender"], DiscloseTo: []));
        var query = new ContextQuery("sender", "Which hold-up stopped the deliveries?", 2, "listener");
        var search = new ContextRetrieval("slot", memory, query);
        Require(search.Search().Hits.Length == 0, "Paraphrase has a lexical shortcut.");
        var handler = new Transport();
        using var http = new HttpClient(handler);
        using var hosted = new HostedContext(http);
        ContextJob Poll(string ticket)
        {
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline)
            {
                var receipt = hosted.Status(ticket);
                if (receipt.State == "ready") return receipt;
                Thread.Sleep(1);
            }
            throw new TimeoutException();
        }
        handler.Wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var id = hosted.Begin(search, new(query, "openrouter"));
        Require(hosted.Status(id).State == "working", "Blocked on slow provider.");
        try { hosted.Begin(search, new(query, "openrouter")); throw new Exception("Duplicate provider calls admitted."); }
        catch (InvalidOperationException) { }
        handler.Wait.SetResult(true);
        var first = Poll(id);
        Require(first.Packet!.Evidence.Single().Id == "road" && first.Packet.WithVectors == 2 && handler.Inputs.Length == 3, "Batched out-of-order vectors misassigned.");
        Require(first.Packet.Evidence[0].Text.EndsWith("did not cross."), "Negation lost.");
        Poll(hosted.Begin(search, new(query, "openrouter")));
        Require(handler.Inputs.Length == 1, "Evidence embeddings billed twice on warm cache.");
        var fused = query with { Ranking = "rrf" };
        var resultRrf = Poll(hosted.Begin(new ContextRetrieval("slot", memory, fused), new(fused, "openrouter")));
        Require(resultRrf.Packet!.Method.EndsWith("+rrf", StringComparison.Ordinal) &&
            resultRrf.Packet.Evidence.Single().Id == "road" && handler.Inputs.Length == 1,
            "Rank fusion lost its admitted batch or requested extra evidence.");
        var group = fused with { AdditionalListeners = ["elsewhere"] };
        int callsBeforeGroup = handler.Calls;
        var shared = Poll(hosted.Begin(new ContextRetrieval("slot", memory, group), new(group, "openrouter")));
        Require(shared.Detail == "group-local" && shared.Packet!.Evidence.Length == 0 &&
            handler.Calls == callsBeforeGroup, "Group query left the local evidence boundary.");
        foreach (var failure in new[] { "429", "malformed" })
        {
            handler.Mode = failure;
            var result = Poll(hosted.Begin(search, new(query, "openrouter")));
            Require(result.Detail != null && result.Packet!.Method == "lexical", "Provider failure hidden.");
        }
        handler.Mode = "normal";
        handler.ExpectedHost = "api.player2.game";
        Environment.SetEnvironmentVariable("SOCIETYSIM_ALLOW_METERED_PLAYER2", null);
        int before = handler.Calls;
        Require(Poll(hosted.Begin(search, new(query, "player2"))).Detail == "metered-provider-disabled" && handler.Calls == before, "Unexpected billed request.");
        Environment.SetEnvironmentVariable("SOCIETYSIM_ALLOW_METERED_PLAYER2", "1");
        Require(Poll(hosted.Begin(search, new(query, "player2", 1))).Packet!.WithVectors == 1 && handler.Inputs.Length == 2, "Provider selection or limit failed.");
        handler.ExpectedHost = "127.0.0.1";
        Require(Poll(hosted.Begin(search, new(query, "player2-desktop", 1))).Packet!.Method == "player2-desktop/fixture",
            "Player2 gateway did not return its own recorded model.");
        Console.WriteLine("PASS: hosted transport, desktop gateway, disclosure, polling, cache, 429, invalid vectors and spend opt-in.");
    }

    private sealed record Row(string Id, long Tick, string Text, float[] Vector);
    private sealed record Labeled(string Question, string[] Expected, float[] Vector, string Kind);
    private sealed record Bank(Row[] Rows, Labeled[] Queries);

    public static void Replay(string path)
    {
        var bank = JsonSerializer.Deserialize<Bank>(File.ReadAllText(path), EngineSession.Json)!;
        var memory = new PersonalMemory();
        memory.Register("captain");
        foreach (var row in bank.Rows) memory.Observe(new(row.Id, row.Tick, row.Text, ["captain"]));
        // These six records describe habits and aspirations. They give no answer about
        // ammunition stock, debt settlement, injury, Ira Kade, the Erebus, the Ianamus job, shield upgrades or a pirate attack.
        var emptyBank = new HashSet<string> { "m03", "m11", "m15", "m25", "m37", "m46" };
        var emptyQuestions = new HashSet<int> { 2, 8, 16, 21, 25, 32, 35, 43 };
        memory.Register("uninformed");
        foreach (var row in bank.Rows.Where(r => emptyBank.Contains(r.Id)))
            memory.Observe(new("subset/" + row.Id, row.Tick, row.Text, ["uninformed"]));
        foreach (string arm in new[] { "chronological", "lexical", "half", "full" })
        {
            var vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);
            foreach (var row in bank.Rows.OrderBy(r => r.Tick).Take(arm == "full" ? bank.Rows.Length : arm == "half" ? bank.Rows.Length / 2 : 0))
                vectors.Add(row.Text, row.Vector);
            int hit1 = 0, hit3 = 0, para3 = 0, para = 0;
            var misses = new List<int>();
            var falseMatches = new List<int>();
            var nearMissSelections = new Dictionary<int, string>();
            foreach (var (q, index) in bank.Queries.Select((q, i) => (q, i)))
            {
                var search = new ContextRetrieval("replay", memory, new("captain", q.Question, 9999, Limit: 3));
                vectors[q.Question] = q.Vector;
                var ranked = arm == "chronological" ? memory.Recall("captain", 3).Reverse().Select(x => x.EventId).ToArray()
                    : search.Search(arm, arm == "lexical" ? null : vectors).Hits.Select(h => h.Evidence.Id).ToArray();
                bool hit = ranked.Any(q.Expected.Contains);
                if (ranked.Length > 0 && q.Expected.Contains(ranked[0])) hit1++;
                if (hit) hit3++; else misses.Add(index + 1);
                if (q.Kind == "para") { para++; if (hit) para3++; }
                if (emptyQuestions.Contains(index + 1))
                {
                    var absent = new ContextRetrieval("replay", memory, new("uninformed", q.Question, 9999, Limit: 3));
                    if (arm == "chronological" || absent.Search(arm, arm == "lexical" ? null : vectors).Hits.Length > 0)
                        falseMatches.Add(index + 1);
                    // A harder counterfactual retains near misses. The known gold and a directly
                    // conflicting debt ledger entry are removed. Returned neighbors are candidates, not proof.
                    var counter = new PersonalMemory();
                    counter.Register("captain");
                    foreach (var r in bank.Rows.Where(r => !q.Expected.Contains(r.Id) && !(index == 7 && r.Id == "m19")))
                        counter.Observe(new(r.Id, r.Tick, r.Text, ["captain"]));
                    var sparse = new ContextRetrieval("counterfactual", counter, new("captain", q.Question, 9999, Limit: 1));
                    string? neighbor = arm == "chronological" ? counter.Recall("captain", 1)[0].EventId :
                        sparse.Search(arm, arm == "lexical" ? null : vectors).Hits.FirstOrDefault()?.Evidence.Id;
                    if (neighbor != null) nearMissSelections[index + 1] = neighbor;
                }
                vectors.Remove(q.Question);
            }
            Console.WriteLine(JsonSerializer.Serialize(new { arm, total = bank.Queries.Length, hit1, hit3, para, para3, missed = misses, empty = emptyQuestions.Count, falseMatches, nearMissSelections }));
        }
    }
}
