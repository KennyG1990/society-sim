#nullable enable
using System.Diagnostics;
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

    private static void DecisionRetrievalReviewChecks()
    {
        var caps = ModuleCatalog.Capabilities();
        foreach (string cap in new[] { "practiceScope", "episodeRecall", "groupAudience", "rankFusion", "lessonLineage" })
            Require(caps.TryGetValue(cap, out var info) && info.Module == "retrieval" && info.Version == 1,
                $"Missing retrieval capability {cap}.");
        Require(caps.TryGetValue("decisionRetrieval", out var delInfo) && delInfo.Module == "deliberation" && delInfo.Version == 1,
            "Missing decisionRetrieval capability on deliberation.");

        // F1 & F5: Unscoped automatic decision newest-visible backfill + unknown-serial anchor clearing
        var mfBasic = new HostManifest(1, "rev-basic", ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "retrieval", "behavior", "deliberation"]);
        using (var s = EngineSession.Connect(mfBasic))
        {
            s.BindActor(new("hk-a1", "a1", "unit", Capabilities: ["witness"]));
            s.DefineNeed(new("hull", 100, 1, 10));
            s.DefineResource(new("parts", 100));
            s.DefineAction(new("repair", 1, "parts", 1, 1, [new("hull", 20)]));
            s.SupplyTarget(new("depot", "parts", 10, 1));
            s.AddNeed(new("a1", "hull", 40));
            s.SetupAutonomy(new([new("base", [], ["depot"])]));

            s.AdvanceAutonomy(new(1, 16, 1));
            s.Observe(new("ev-tanks", 1, "Enemy tanks are crossing the river toward us", ["a1"]));
            s.AdvanceAutonomy(new(2, 16, 2));
            s.Observe(new("ev-fuel", 2, "Fuel is nearly gone", ["a1"]));

            var noMatchBackfill = s.PrepareDecision(new("a1", 2));
            Require(noMatchBackfill.VisibleEvidence.Select(e => e.Id).SequenceEqual(["ev-fuel", "ev-tanks"]),
                "Automatic decision dropped recent memories when none matched legal moves.");

            s.Observe(new("ev-kit", 0, "repair kit in north bunker", ["a1"]));
            var matchFirst = s.PrepareDecision(new("a1", 2));
            Require(matchFirst.VisibleEvidence.Select(e => e.Id).SequenceEqual(["ev-kit", "ev-fuel", "ev-tanks"]),
                "Automatic decision failed to rank matching memory before newest backfill.");

            var explicitMismatch = s.PrepareDecision(new("a1", 2) { Question = "amphibians" });
            Require(explicitMismatch.VisibleEvidence.Length == 0,
                "Explicit mismatching question unexpectedly backfilled unrelated rows.");

            s.Learn(new("scene-1", "lore", "canon", "observer", 0, "The accordion rests by the window.", ["a1"]));
            var missingSerial = s.CompileContext(new("a1", "Where is order-77?", 2, Anchors: [new("lore", "scene-1")]));
            Require(missingSerial.Evidence.Length == 0 && missingSerial.Outcome == "no-match" && missingSerial.OmittedForBudget == 0,
                "Missing exact serial retained unrelated pinned anchor or misreported outcome.");
            var normalAnchor = s.CompileContext(new("a1", "Where is the accordion?", 2, Anchors: [new("lore", "scene-1")]));
            Require(normalAnchor.Evidence.Single().Id == "scene-1",
                "Answerable query dropped its matching record.");
        }

        // F2 & F4: 1,000-memory prepare/resolve latency, fast-path invalidation accuracy, and small maxBytes with long target IDs
        var mfBench = new HostManifest(1, "rev-bench", ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "retrieval", "behavior", "deliberation"]);
        using (var s = EngineSession.Connect(mfBench))
        {
            s.BindActor(new("hk-b", "bench", "unit", Capabilities: ["witness"]));
            s.BindActor(new("hk-o", "other", "unit", Capabilities: ["witness"]));
            s.DefineNeed(new("hull", 100, 1, 10));
            var targetIds = new string[8];
            for (int k = 0; k < 8; k++)
            {
                string resId = $"long_resource_identifier_{k}_abcdefghijklmnopqrstuvwxyz";
                string actId = $"long_action_identifier_{k}_abcdefghijklmnopqrstuvwxyz";
                string tgtId = $"long_target_identifier_{k}_abcdefghijklmnopqrstuvwxyz";
                targetIds[k] = tgtId;
                s.DefineResource(new(resId, 100));
                s.DefineAction(new(actId, 1, resId, 1, 1, [new("hull", 20)]));
                s.SupplyTarget(new(tgtId, resId, 10, 1));
            }
            s.AddNeed(new("bench", "hull", 40));
            for (int i = 0; i < 1000; i++)
                s.Observe(new($"m{i:D4}", 0, $"Routine logistics log entry {i} along sector corridor", ["bench"]));

            // F4: AutoFocus never pushes 384 or 512 maxBytes over the fixed budget despite 8 long target names
            foreach (int smallBudget in new[] { 384, 512 })
            {
                var smallPkt = s.PrepareDecision(new("bench", 0) { MaxBytes = smallBudget });
                Require(smallPkt.LegalMoves.Length == 8, "Expected 8 legal moves on small budget decision packet.");
            }

            // Warm up JIT before measuring
            for (int w = 0; w < 5; w++)
            {
                var wp = s.PrepareDecision(new("bench", 0));
                s.ResolveDecision(new(wp.PacketId, "{\"choice\":0}"));
            }
            var prepMs = new double[100];
            var resMs = new double[100];
            for (int run = 0; run < 100; run++)
            {
                long t0 = Stopwatch.GetTimestamp();
                var pkt = s.PrepareDecision(new("bench", 0));
                prepMs[run] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;

                long t1 = Stopwatch.GetTimestamp();
                s.ResolveDecision(new(pkt.PacketId, "{\"choice\":0}"));
                resMs[run] = Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
            }
            Array.Sort(prepMs);
            Array.Sort(resMs);
            double prepP50 = prepMs[50], prepP95 = prepMs[95];
            double resP50 = resMs[50], resP95 = resMs[95];
            Console.WriteLine(FormattableString.Invariant(
                $"PASS decision retrieval benchmark n=1000 prepareP50={prepP50:F4}ms prepareP95={prepP95:F4}ms resolveP50={resP50:F4}ms resolveP95={resP95:F4}ms"));
            Require(prepP50 < 20.0 && resP50 < 2.0 && resP50 < prepP50 * 0.25,
                $"Expected fast prepare (<20ms) and O(1) resolve (<2ms and <25% of prepare), got prepare={prepP50:F4}ms resolve={resP50:F4}ms.");

            // Unrelated observation preserves validity; relevant mutations invalidate
            var live = s.PrepareDecision(new("bench", 0));
            s.Observe(new("other-only", 0, "Unrelated chatter for other actor", ["other"]));
            Require(s.ResolveDecision(new(live.PacketId, "{\"choice\":0}")).Status == "abstained",
                "Unrelated observation wrongly invalidated decision packet.");

            var staleMem = s.PrepareDecision(new("bench", 0));
            s.Observe(new("bench-new", 0, "hull damage blocks long_action_identifier_0_abcdefghijklmnopqrstuvwxyz at long_target_identifier_0_abcdefghijklmnopqrstuvwxyz", ["bench"]));
            try { s.ResolveDecision(new(staleMem.PacketId, "{\"choice\":0}")); throw new Exception("Relevant memory did not invalidate packet."); }
            catch (InvalidOperationException) { }

            var staleTarget = s.PrepareDecision(new("bench", 0));
            s.ReconcileTarget(new("rev-bench", "long_target_identifier_0_abcdefghijklmnopqrstuvwxyz", 0, 1, 0, "host", "empty"));
            try { s.ResolveDecision(new(staleTarget.PacketId, "{\"choice\":0}")); throw new Exception("Target depletion did not invalidate packet."); }
            catch (InvalidOperationException) { }

            var staleRole = s.PrepareDecision(new("bench", 0));
            s.BindActor(new("hk-b", "bench", "unit", Roles: ["scout"], Capabilities: ["witness"], ExpectedRevision: 1));
            try { s.ResolveDecision(new(staleRole.PacketId, "{\"choice\":0}")); throw new Exception("Actor revision change did not invalidate packet."); }
            catch (InvalidOperationException) { }

            var staleDef = s.PrepareDecision(new("bench", 0));
            s.DefineAction(new("long_action_identifier_2_abcdefghijklmnopqrstuvwxyz", 2,
                "long_resource_identifier_2_abcdefghijklmnopqrstuvwxyz", 1, 2, [new("hull", 25)]));
            try { s.ResolveDecision(new(staleDef.PacketId, "{\"choice\":0}")); throw new Exception("Action version bump did not invalidate packet."); }
            catch (InvalidOperationException) { }

            s.SetupAutonomy(new([new("base", [], targetIds)]));
            s.EnrollActor(new("bench", "base"));
            var staleCommit = s.PrepareDecision(new("bench", 0));
            s.SetCommitment(new("bench", "g1", "hq", 1, "long_action_identifier_1_abcdefghijklmnopqrstuvwxyz", 0, 5, 50,
                TargetId: "long_target_identifier_1_abcdefghijklmnopqrstuvwxyz"));
            try { s.ResolveDecision(new(staleCommit.PacketId, "{\"choice\":0}")); throw new Exception("Commitment update did not invalidate packet."); }
            catch (InvalidOperationException) { }
        }

        DecisionPrepareResolveScaleChecks();
        DecisionCacheSourceChecks();

        Console.WriteLine("PASS PR #319 decision retrieval backfill, small-budget auto-focus, capabilities, unknown-serial anchors, and 1000-memory benchmark.");
    }

    private static void DecisionPrepareResolveScaleChecks()
    {
        var mfBatch = new HostManifest(1, "rev-batch-bench", ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "retrieval", "behavior", "deliberation"]);
        using var s = EngineSession.Connect(mfBatch);
        s.DefineNeed(new("hull", 100, 1, 10));
        for (int k = 0; k < 8; k++)
        {
            s.DefineResource(new($"res_{k}", 100));
            s.DefineAction(new($"act_{k}", 1, $"res_{k}", 1, 1, [new("hull", 20)]));
            s.SupplyTarget(new($"tgt_{k}", $"res_{k}", 10, 1));
        }
        s.BindActor(new("hk-unrel", "unrelated", "unit", Capabilities: ["witness"]));
        for (int a = 0; a < 40; a++)
        {
            string aid = $"a{a:D2}";
            s.BindActor(new($"hk-{aid}", aid, "unit", Capabilities: ["witness"]));
            s.AddNeed(new(aid, "hull", 40));
            for (int i = 0; i < 1000; i++)
                s.Observe(new($"b-{aid}-{i:D4}", 0, $"Sector maintenance entry {i} for unit {aid}", [aid]));
        }

        for (int w = 0; w < 3; w++)
        {
            var wp = s.PrepareDecision(new($"a{w:D2}", 0));
            Require(s.ResolveDecision(new(wp.PacketId, "{\"choice\":0}")).Status == "abstained", "Warmup resolve failed.");
        }

        var pkts = new DecisionPacket[40];
        var prepAllMs = new double[40];
        var resAllMs = new double[40];
        for (int a = 0; a < 40; a++)
        {
            long t0 = Stopwatch.GetTimestamp();
            pkts[a] = s.PrepareDecision(new($"a{a:D2}", 0));
            prepAllMs[a] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        for (int a = 0; a < 40; a++)
        {
            long t1 = Stopwatch.GetTimestamp();
            var rec = s.ResolveDecision(new(pkts[a].PacketId, "{\"choice\":0}"));
            resAllMs[a] = Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
            Require(rec.Status == "abstained", "Prepare-all/resolve-all unexpected status.");
        }
        Array.Sort(prepAllMs);
        Array.Sort(resAllMs);
        double prepAllP50 = prepAllMs[20];
        double resAllP50 = resAllMs[20];
        Require(resAllP50 < 2.0 && resAllP50 < prepAllP50 * 0.25,
            $"Prepare-all/resolve-all missed target: prepareAllP50={prepAllP50:F4}ms resolveAllP50={resAllP50:F4}ms.");

        var unrelMs = new double[20];
        for (int i = 0; i < 20; i++)
        {
            var pkt = s.PrepareDecision(new("a00", 0));
            s.Observe(new($"unrel-obs-{i}", 0, $"Unrelated dispatch log {i}", ["unrelated"]));
            long t2 = Stopwatch.GetTimestamp();
            var rec = s.ResolveDecision(new(pkt.PacketId, "{\"choice\":0}"));
            unrelMs[i] = Stopwatch.GetElapsedTime(t2).TotalMilliseconds;
            Require(rec.Status == "abstained", "Unrelated observation invalidated actor packet.");
        }
        Array.Sort(unrelMs);
        double unrelP50 = unrelMs[10];
        Require(unrelP50 < 2.0 && unrelP50 < prepAllP50 * 0.25,
            $"Unrelated-observation resolve missed target: prepareAllP50={prepAllP50:F4}ms unrelatedResolveP50={unrelP50:F4}ms.");
        Console.WriteLine(FormattableString.Invariant(
            $"PASS decision prepare-all/resolve-all (40x1000) prepareAllP50={prepAllP50:F4}ms resolveAllP50={resAllP50:F4}ms unrelatedResolveP50={unrelP50:F4}ms"));
    }

    private static void DecisionCacheSourceChecks()
    {
        static void ExpectStale(EngineSession sess, string packetId, string why)
        {
            try
            {
                sess.ResolveDecision(new(packetId, "{\"choice\":0}"));
                throw new Exception($"Expected stale packet invalidation: {why}");
            }
            catch (InvalidOperationException) { }
        }

        var mfSources = new HostManifest(1, "rev-sources", ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "retrieval", "behavior", "deliberation", "social", "affect", "sensors", "chronicle"]);
        using var s = EngineSession.Connect(mfSources);
        s.DefineNeed(new("hull", 100, 1, 10));
        s.DefineResource(new("parts", 100));
        s.DefineAction(new("repair", 1, "parts", 1, 1, [new("hull", 20)]));
        s.SupplyTarget(new("depot", "parts", 10, 1));
        s.BindActor(new("hk-a1", "a1", "unit", Affiliations: ["aff-a"], Capabilities: ["witness"]));
        s.BindActor(new("hk-lst", "listener", "unit", Affiliations: ["aff-a"], Capabilities: ["witness"]));
        s.BindActor(new("hk-oth", "other", "unit", Affiliations: ["aff-other"], Capabilities: ["witness"]));
        s.BindActor(new("hk-tmp", "temp", "unit", Affiliations: ["aff-other"], Capabilities: ["witness"]));
        foreach (string aid in new[] { "a1", "listener", "other", "temp" })
        {
            s.AddNeed(new(aid, "hull", 40));
            s.RecordLifecycle(new($"seed-{aid}", 0, aid, "seed"));
        }

        // 1. Memory/Knowledge non-interference and per-source invalidation
        var pPrivOther = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.Learn(new("priv-other", "lore", "canon", "src", 0, "Secret note about repair depot for other.", ["other"]));
        Require(s.ResolveDecision(new(pPrivOther.PacketId, "{\"choice\":0}")).Status == "abstained",
            "Private knowledge for another actor wrongly invalidated packet.");

        var pObs = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.Observe(new("obs-a1", 0, "repair kit stored at depot", ["a1"]));
        ExpectStale(s, pObs.PacketId, "own Observe");

        var pPub = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.Learn(new("pub-lore", "lore", "canon", "src", 0, "Public handbook for repair at depot", [], Public: true));
        ExpectStale(s, pPub.PacketId, "public Learn");

        var pPrivA1 = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.Learn(new("priv-a1", "lore", "canon", "src", 0, "Assigned repair duty at depot", ["a1"]));
        ExpectStale(s, pPrivA1.PacketId, "private Learn to actor");

        s.Learn(new("lesson-src", "lore", "canon", "other", 0, "Special repair technique at depot", ["other"]));
        var pTeach = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.Teach(new("lesson-a1", "other", "a1", 0, new("lore", "lesson-src")));
        ExpectStale(s, pTeach.PacketId, "Teach to actor");

        // 2. Social visible record
        var pSoc = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.RecordSocial(new("soc-see", 0, "a1", "see", Subject: "depot", Predicate: "stock", Value: "ready"));
        ExpectStale(s, pSoc.PacketId, "RecordSocial see");

        // 3. Affect + listener observation unlocking affect cause via CanListenerSeeAffectEvidence
        s.Observe(new("aff-ev-mem", 0, "Hardship at depot", ["a1"], Site: "depot"));
        var pAff = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.RecordAffect(new("aff-hard", 0, "a1", "hardship", "aff-ev-mem", Site: "depot", Intensity: 2));
        ExpectStale(s, pAff.PacketId, "RecordAffect");

        s.RecordSocial(new("shared-help", 0, "other", "help", Other: "a1"));
        s.RecordAffect(new("aff-res", 0, "a1", "rescue", "shared-help", OtherActorId: "other", Intensity: 2));
        var pLstAff = s.PrepareDecision(new("a1", 0, MaxEvidence: 16, ListenerId: "listener") { Question = "rescue" });
        s.Observe(new("shared-help", 0, "Witnessed help event", ["listener"]));
        ExpectStale(s, pLstAff.PacketId, "Listener Observe unlocking Affect cause");

        // 4. SensorContacts new track + in-place Summary update
        var pSensNew = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16, Question = "radar contact" });
        s.ReportSensorDetection(new("det-1", 0, "trk-1", "aff-a", "contact", 90, SiteId: "depot", ObserverActorId: "a1",
            Summary: "Initial radar contact near depot"));
        ExpectStale(s, pSensNew.PacketId, "new ReportSensorDetection");

        var pSensUpd = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16, Question = "radar contact" });
        s.ReportSensorDetection(new("det-2", 0, "trk-1", "aff-a", "contact", 90, SiteId: "depot", ObserverActorId: "a1",
            Summary: "Updated radar contact confirmed"));
        ExpectStale(s, pSensUpd.PacketId, "in-place ReportSensorDetection Summary update");

        var pSensCap = s.PrepareDecision(new("a1", 0, MaxEvidence: 0) { MaxContacts = 1 });
        s.ReportSensorDetection(new("det-3", 0, "trk-2", "aff-a", "contact", 50, SiteId: "depot", ObserverActorId: "a1",
            Summary: "Lower-confidence second contact"));
        ExpectStale(s, pSensCap.PacketId, "OmittedContacts increase under MaxContacts=1");

        // 5. TurnContext non-interference + scoped invalidation
        var scopeA1 = s.TurnContextStatus(new("a1", "listener"));
        var scopeOther = s.TurnContextStatus(new("other", "listener"));
        var pTurnOther = s.PrepareDecision(new("a1", 0, MaxEvidence: 16, ListenerId: "listener") { Question = "turn signal" });
        s.ReplaceTurnContext(new(scopeOther.SessionId, "other", "listener", 1, 0, [new("tf-other", "unrelated turn signal", "host")]));
        Require(s.ResolveDecision(new(pTurnOther.PacketId, "{\"choice\":0}")).Status == "abstained",
            "Other audience ReplaceTurnContext wrongly invalidated packet.");

        var pTurnSelf = s.PrepareDecision(new("a1", 0, MaxEvidence: 16, ListenerId: "listener") { Question = "turn signal" });
        s.ReplaceTurnContext(new(scopeA1.SessionId, "a1", "listener", 1, 0, [new("tf-a1", "urgent turn signal at depot", "host")]));
        ExpectStale(s, pTurnSelf.PacketId, "matching audience ReplaceTurnContext");

        // 6. ActorIdentity revision via BindActor
        var pBind = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.BindActor(new("hk-a1", "a1", "unit", Roles: ["lead"], Affiliations: ["aff-a"], Capabilities: ["witness"], ExpectedRevision: 1));
        ExpectStale(s, pBind.PacketId, "BindActor identity revision change");

        // 7. Lifecycle departure (listener + actor)
        var pLifeLst = s.PrepareDecision(new("a1", 0, MaxEvidence: 16, ListenerId: "temp"));
        s.RecordLifecycle(new("life-mig", 0, "temp", "migrate"));
        ExpectStale(s, pLifeLst.PacketId, "listener lifecycle migrate");

        var pLifeSelf = s.PrepareDecision(new("a1", 0) { MaxEvidence = 16 });
        s.RecordLifecycle(new("life-die", 0, "a1", "death", Reason: "expired"));
        ExpectStale(s, pLifeSelf.PacketId, "actor lifecycle death");

        // 8. Behavior/Deliberation envelope changes + Fork operation budget
        var pAct = s.PrepareDecision(new("other", 0));
        Require(pAct.LegalMoves.Length == 1 && pAct.LegalMoves[0].ActionId == "repair",
            "Expected legal move 'repair' before DefineAction version bump.");
        s.DefineAction(new("repair", 2, "parts", 1, 1, [new("hull", 25)]));
        ExpectStale(s, pAct.PacketId, "DefineAction version bump");

        var pRec = s.PrepareDecision(new("other", 0));
        Require(pRec.LegalMoves.Length == 1, "Expected legal move before ReconcileTarget.");
        s.ReconcileTarget(new("rev-sources", "depot", 0, 1, 0, "host", "depleted"));
        ExpectStale(s, pRec.PacketId, "ReconcileTarget");

        s.SetupAutonomy(new([new("base", [], ["depot"])]));
        s.EnrollActor(new("other", "base"));
        var pAmb = s.PrepareDecision(new("other", 0));
        s.SetAmbition(new("other", "hull", 1, 10));
        ExpectStale(s, pAmb.PacketId, "SetAmbition");

        var pCom = s.PrepareDecision(new("other", 0));
        s.SetCommitment(new("other", "g-o", "hq", 1, "repair", 0, 5, 50));
        ExpectStale(s, pCom.PacketId, "SetCommitment");

        using var fork = s.Fork(new ForkOptions(MaxOperations: 1));
        var fp = fork.PrepareDecision(new("other", 0));
        Require(fork.ResolveDecision(new(fp.PacketId, "{\"choice\":0}")).Status == "abstained",
            "First ResolveDecision in fork should consume single allowed operation.");
        try
        {
            fork.Observe(new("fork-over", 0, "exceeds single operation budget", ["other"]));
            throw new Exception("Fork ResolveDecision did not charge operation budget.");
        }
        catch (InvalidOperationException) { }

        static void ExpectInvalid(Action act, string why)
        {
            try
            {
                act();
                throw new Exception($"Expected ArgumentException: {why}");
            }
            catch (ArgumentException) { }
        }

        // 9. MaxEvidence == 0 still runs ContextRetrieval query validation
        ExpectInvalid(() => s.PrepareDecision(new("other", 0, MaxEvidence: 0) { Question = " " }),
            "MaxEvidence=0 with blank Question");
        ExpectInvalid(() => s.PrepareDecision(new("other", 0, MaxEvidence: 0) { MaxBytes = 100 }),
            "MaxEvidence=0 with out-of-range MaxBytes");
        ExpectInvalid(() => s.PrepareDecision(new("other", 0, MaxEvidence: 0) { Domains = ["event", "event"] }),
            "MaxEvidence=0 with duplicate Domains");
        ExpectInvalid(() => s.PrepareDecision(new("other", 0, MaxEvidence: 0) { Practice = new PracticeScope() }),
            "MaxEvidence=0 with empty Practice");
        ExpectInvalid(() => s.PrepareDecision(new("other", 0, MaxEvidence: 0) { EpisodeId = "ep-1", Practice = new PracticeScope("repair") }),
            "MaxEvidence=0 with conflicting EpisodeId and Practice");
        ExpectInvalid(() => s.PrepareDecision(new("other", 0, MaxEvidence: 0) { AdditionalListeners = ["listener"] }),
            "MaxEvidence=0 with AdditionalListeners and null ListenerId");
    }

    public static void TransportChecks()
    {
        // Dummy credentials exist only in this test executable. It receives an in-memory handler.
        Environment.SetEnvironmentVariable("OPENROUTER_API_KEY", "fixture");
        Environment.SetEnvironmentVariable("SOCIETYSIM_OPENROUTER_EMBED_MODEL", "fixture:free");
        SnapshotChecks();
        RankingChecks.Run();
        LineageChecks();
        DecisionRetrievalReviewChecks();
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
