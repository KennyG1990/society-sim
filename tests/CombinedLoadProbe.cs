// Combined all-15-module multi-decade parity, demographic/coin conservation & peak-load probe.
using System.Diagnostics;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SocietySim.Hosting;

JsonSerializerOptions probeJson = new(JsonSerializerDefaults.Web)
{
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
};

static void Check(bool ok, string msg)
{
    if (!ok) throw new Exception(msg);
}

static void Limit()
{
    if (Environment.WorkingSet >= 2L * 1024 * 1024 * 1024)
        throw new Exception($"Process RSS exceeded 2 GiB bound: {Environment.WorkingSet}");
}

static HostManifest AllModulesManifest(string world) => new(
    1,
    world,
    [
        "actorIds", "witnesses", "reportIntents", "ruleDefinitions",
        "accountIds", "openingBalances", "placeIds", "goodIds",
        "opportunities", "actionOutcomes", "unitIds", "arrivalReceipts", "outcomeReceipts"
    ],
    [
        "identity", "memory", "retrieval", "witnessReports", "economy", "behavior", "workday",
        "law", "police", "fire", "social", "commerce", "deliberation", "institutions", "cooperation"
    ])
{
    Judgment = "exact",
    CheckpointEncoding = "br2",
    Compaction = new CompactionPolicy(32, 64, 64)
};

static double Percentile(List<double> sorted, double q)
{
    int idx = Math.Clamp((int)Math.Ceiling(q * sorted.Count) - 1, 0, sorted.Count - 1);
    return Math.Round(sorted[idx], 3);
}

static (Dictionary<string, string> fields, string autonomyJson) CanonicalFieldHashes(EngineSession s, long upToTick, IReadOnlyList<string> accounts,
    string focusMind, string coopActor, JsonSerializerOptions jsonOpts)
{
    string H(object o) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(o, jsonOpts)));
    var autoObj = s.ReadAutonomy(new(focusMind));
    string autoJson = JsonSerializer.Serialize(autoObj, jsonOpts);
    var dict = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["balances"] = H(accounts.Select(a => new { a, b = s.Balance(a) }).ToArray()),
        ["demographics"] = H(s.LifecycleStatus(new(null, 0, upToTick)).Demographics),
        ["lifecycleActors"] = H(s.LifecycleStatus(new(null, 0, upToTick)).Actors),
        ["lifecycleCare"] = H(s.LifecycleStatus(new(null, 0, upToTick)).Care),
        ["households"] = H(s.HouseholdStatus()),
        ["mayorRecall"] = H(s.Recall("mayor", 8)),
        ["institution"] = H(s.ReadInstitution(new("city", "mayor"))),
        ["trade"] = H(s.ReadTrade()),
        ["workday"] = H(s.ReadWorkday()),
        ["contests"] = H(s.ContestStatus()),
        ["cases"] = H(s.CaseStatus()),
        ["social"] = H(s.ReadSocial(new("mayor"))),
        ["autonomy"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(autoJson))),
        ["cooperation"] = H(s.ReadCooperation(new(coopActor)))
    };
    return (dict, autoJson);
}

static string CanonicalStateHash(Dictionary<string, string> fields, JsonSerializerOptions jsonOpts) =>
    Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(fields, jsonOpts)));

static BigInteger TotalCoins(EngineSession s, IEnumerable<string> accounts)
{
    BigInteger sum = 0;
    foreach (string a in accounts) sum += s.Balance(a).Amount;
    return sum;
}

static (Dictionary<string, string> hashes, Dictionary<string, Dictionary<string, string>> fields, long finalBytes, EpochSummary epoch) RunMultiDecade(
    string dir, string world, int seed, int years, int[] checkpoints, JsonSerializerOptions jsonOpts)
{
    string slot = Path.Combine(dir, $"{world}.sim");
    var manifest = AllModulesManifest(world);
    var rng = new Random(seed);
    var cpSet = checkpoints.ToHashSet();
    var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
    var fieldMap = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
    var accounts = new List<string>
    {
        "mayor", "tech", "doc", "patient", "pol", "fireunit", "w1", "employer", "merchant", "landlord",
        "mind-0", "cg1", "liar", "coop1", "coop2", "coop3", "retiree", "city-fund", "hh-fund", "tenant-def"
    };
    BigInteger initialTotal = 0;

    EngineSession OpenFresh()
    {
        var s = EngineSession.Connect(manifest, slot);
        void BindAndOpen(string id, long amt, string[]? caps = null)
        {
            caps ??= ["witness", "paidWork"];
            s.BindActor(new(id, id, "citizen", Capabilities: caps));
            s.OpenAccount(new(id, "coin", amt));
            initialTotal += amt;
        }
        BindAndOpen("mayor", 50000);
        BindAndOpen("tech", 200);
        BindAndOpen("doc", 200);
        BindAndOpen("patient", 200);
        BindAndOpen("pol", 200);
        BindAndOpen("fireunit", 200);
        BindAndOpen("w1", 200);
        BindAndOpen("employer", 10000);
        BindAndOpen("merchant", 5000);
        BindAndOpen("landlord", 5000);
        BindAndOpen("mind-0", 200);
        BindAndOpen("cg1", 200);
        BindAndOpen("liar", 200);
        BindAndOpen("coop1", 500);
        BindAndOpen("coop2", 500);
        BindAndOpen("coop3", 500);
        BindAndOpen("retiree", 100);
        BindAndOpen("tenant-def", 5);
        s.OpenAccount(new("city-fund", "coin", 0));
        s.OpenAccount(new("hh-fund", "coin", 1000));
        initialTotal += 1000;

        foreach (string a in new[] { "mayor", "tech", "doc", "patient", "pol", "fireunit", "w1", "employer", "merchant", "landlord",
                                     "mind-0", "cg1", "liar", "coop1", "coop2", "coop3", "retiree", "tenant-def" })
            s.RecordLifecycle(new($"seed-{a}", 0, a, "seed", "adult", HomeSite: "plaza", NeedsCare: false, CanWork: true));

        // Behavior setup + mind-0 + coop trio (3 members at outpost triggers live mutual aid)
        s.DefineNeed(new("rest", 100, 1));
        s.DefineNeed(new("aid", 100, 0));
        s.DefineResource(new("bed", 1000));
        s.DefineAction(new("sleep", 1, "bed", 1, 1, [new("rest", 50)]));
        s.SupplyTarget(new("dorm-bed", "bed", 1000, 1));
        s.SetupAutonomy(new([new("plaza", ["outpost"], ["dorm-bed"]), new("outpost", ["plaza"], [])], Execution: "sim"));
        s.AddNeed(new("mind-0", "rest", 80));
        s.EnrollActor(new("mind-0", "plaza"));
        s.AddNeed(new("coop1", "aid", 60));
        s.AddNeed(new("coop2", "aid", 95));
        s.AddNeed(new("coop3", "aid", 95));
        s.EnrollActor(new("coop1", "outpost"));
        s.EnrollActor(new("coop2", "outpost"));
        s.EnrollActor(new("coop3", "outpost"));
        s.SetCooperation(new("coop1", "aid", 1, 80, 0, 50, 10, 0, 0));
        s.SetCooperation(new("coop2", "aid", 1, 60, 0, 50, 10, 0, 0));
        s.SetCooperation(new("coop3", "aid", 1, 0, 0, 0, 10, 20, 20));

        // Workday dedicated worker w1
        s.SetUpWorkday(new(
            [new WorkResident("w1", "plaza", "w1")],
            [new WorkRoute("route-grain", "plaza", "outpost", "grain", "employer", 200, 1, 1, 1, 5, 200)]
        ));

        // Social city group + charter + liar personality + initial lore + law rule
        s.RecordSocial(new("c-f", 0, "mayor", "found", Subject: "city"));
        foreach (string m in new[] { "tech", "doc", "patient", "pol", "fireunit", "merchant", "landlord", "cg1", "liar", "retiree" })
        {
            s.RecordSocial(new($"c-j-{m}", 0, m, "join", Subject: "city"));
            s.RecordSocial(new($"c-v-{m}", 0, m, "support", Subject: "city", Other: "mayor"));
        }
        s.RecordSocial(new("liar-p", 0, "liar", "personality") { Personality = new(10, 95, 10, 10) });
        s.Govern(new("c-ch", 0, "city", "mayor", "charter", Site: "plaza", Account: "city-fund"));
        foreach (string staff in new[] { "tech", "doc", "pol", "fireunit" })
            s.Govern(new($"vol-{staff}", 0, "city", staff, "volunteer"));
        s.Govern(new("c-in-0", 0, "city", "mayor", "contribute", Amount: 2000));
        s.Govern(new("c-app-p", 0, "city", "mayor", "appropriate", Service: "police", Amount: 1000) { PerCallCost = 5 });
        s.Govern(new("c-app-f", 0, "city", "mayor", "appropriate", Service: "fire", Amount: 1000) { PerCallCost = 5 });
        s.Govern(new("c-u0", 0, "city", "mayor", "defineUtility", Site: "plaza", Service: "water", Units: 100, Amount: 4) { UtilityId = "util-w" });
        s.Govern(new("c-fac0", 0, "city", "mayor", "openFacility", Site: "plaza", Service: "clinic", Units: 8, Amount: 2) { FacilityId = "fac-1", StaffMin = 1 });
        s.Govern(new("c-fac-s", 0, "city", "mayor", "staffFacility", Other: "doc") { FacilityId = "fac-1" });
        s.Govern(new("c-zm", 0, "city", "mayor", "zoneMarket", Site: "plaza", Units: 2));

        s.RegisterUnit(new("police", "pol"));
        s.RegisterUnit(new("fire", "fireunit"));
        s.DefineRule(new("rule-t", "theft", "Statute forbids theft.", 0));
        s.Learn(new("canon-1", "rules", "canon", "statute", 0, "Statute forbids theft.", [], Public: true));

        // Firm & leases
        s.Trade(new("firm-0", "openFirm", "merchant", 0, Site: "plaza") { FirmId = "guild-mill" });
        s.Trade(new("lease-main", "grantLease", "landlord", 0, Other: "merchant", Site: "plaza", Due: years + 100)
            { Lease = new(5, 1, 0, 2, "guild-mill") });
        s.Trade(new("lease-def", "grantLease", "landlord", 0, Other: "tenant-def", Site: "plaza", Due: years + 100)
            { Lease = new(10, 1, 0, 1) });
        s.Trade(new("lot-init", "stock", "merchant", 0, Site: "plaza", Good: "grain", Units: 2000));

        // Household
        s.RecordHousehold(new("hh-0", 0, "hh-1", "form", ActorId: "cg1", Site: "plaza", Account: "hh-fund"));
        s.Save();
        return s;
    }

    var s = OpenFresh();
    string? lastSavedSha = null;
    long batch = 1;
    var activeMigrants = new Queue<string>();
    var pendingSteps = new Dictionary<string, PendingStep>(StringComparer.Ordinal);
    int completedActions = 0;

    try
    {
        for (int y = 1; y <= years; y++)
        {
            s.AdvanceWorkday(new(y));
            s.ConsumeStock(new($"use-{y}", "outpost", "grain", 1));
            s.Transfer(new($"stipend-{y}", "employer", "hh-fund", 1));
            AdvanceResult step;
            do
            {
                step = s.AdvanceAutonomy(new(y, 128, batch++));
                foreach (var ev in step.Events)
                {
                    if (ev.Kind == "act" && ev.Step?.TargetId == "dorm-bed")
                        pendingSteps[ev.ActorId] = ev.Step;
                    else if (ev.Kind == "completed" && ev.Step?.TargetId == "dorm-bed")
                    {
                        Check(pendingSteps.Remove(ev.ActorId, out var started) && started == ev.Step, $"Step mismatch at y={y}");
                        completedActions++;
                    }
                }
            } while (!step.CaughtUp);
            Check(step.Waiting == 0, $"Unexpected waiting host actors at y={y}");
            Check(s.ReadBehavior(new(TargetId: "dorm-bed")).Stock!.Reserved == pendingSteps.Count,
                $"Reservation drift at y={y}: reserved={s.ReadBehavior(new(TargetId: "dorm-bed")).Stock!.Reserved} pending={pendingSteps.Count}");
            Check(pendingSteps.Values.All(st => st.DueTick > y), $"Overdue unresolved step at y={y}");

            // Bind newborn every year, assign care for 1 tick, mature prior child at y-1 & retire on milestones
            string kid = $"kid-{y}";
            s.BindActor(new(kid, kid, "citizen", Capabilities: ["witness"]));
            s.RecordLifecycle(new($"b-{y}", y, kid, "birth", "child", HomeSite: "plaza", NeedsCare: true, CanWork: false));
            s.RecordHousehold(new($"hh-j-{y}", y, "hh-1", "join", ActorId: kid));
            s.RecordHousehold(new($"hh-c-{y}", y, "hh-1", "coverCare", DependentId: kid, CaregiverId: "cg1", UntilTick: y + 1));

            if (y > 1)
            {
                string prevKid = $"kid-{y - 1}";
                s.RecordLifecycle(new($"mat-{y}", y, prevKid, "stage", "adult", NeedsCare: false, CanWork: true));
                s.RecordHousehold(new($"hh-l-{y}", y, "hh-1", "leave", ActorId: prevKid));
                if (y % 4 == 0)
                {
                    s.RecordLifecycle(new($"mig-{y}", y, prevKid, "migrate", Reason: "travel"));
                    activeMigrants.Enqueue(prevKid);
                }
            }
            if (y % 8 == 0 && activeMigrants.Count > 0)
            {
                string ret = activeMigrants.Dequeue();
                s.RecordLifecycle(new($"ret-{y}", y, ret, "arrive", HomeSite: "plaza"));
            }
            if (y == 35)
                s.RecordLifecycle(new("d-retiree", y, "retiree", "death", Reason: "natural"));

            // Commerce payday + default tenant at y=5
            s.Trade(new($"rent-{y}", "payRent", "merchant", y, Reference: "lease-main"));
            if (y == 5)
                s.Trade(new("def-t5", "defaultLease", "landlord", y, Reference: "lease-def"));

            // Utility outage & funded maintenance; facility enrollment/serve/release every year
            s.Govern(new($"uo-{y}", y, "city", "tech", "recordOutage", Units: 10) { UtilityId = "util-w" });
            s.Govern(new($"um-{y}", y, "city", "mayor", "maintainUtility", Other: "tech", Amount: 4) { UtilityId = "util-w" });
            s.Govern(new($"fe-{y}", y, "city", "mayor", "enrollFacility", Reference: "patient") { FacilityId = "fac-1" });
            s.Govern(new($"fs-{y}", y, "city", "mayor", "serveFacility", Other: "doc", Reference: "patient", Amount: 2) { FacilityId = "fac-1" });
            s.Govern(new($"fr-{y}", y, "city", "mayor", "releaseFacility", Reference: "patient") { FacilityId = "fac-1" });

            // Epistemic cycle: observe + report + police/fire dispatch + serve + lie/adjudicate + sourced reply
            // Also emit one ambient non-cited observation so br2 epoch compaction folds old ambient logs while retaining cited ones.
            s.Observe(new($"ambient-{y}", y, $"Quiet plaza watch {y}.", ["mayor"]));
            string obsId = $"obs-{y}";
            string repId = $"rep-{y}";
            string svc = (y % 2 == 1) ? "police" : "fire";
            string unit = (y % 2 == 1) ? "pol" : "fireunit";
            s.Observe(new(obsId, y, $"Market incident {y}.", ["mayor"], "plaza", "theft"));
            s.ReportFromMemory(new(repId, "mayor", obsId));
            var disp = s.RequestResponse(new(svc, repId));
            Check(disp.State == "enRoute", $"Dispatch failed at y={y}");
            s.Arrive(new(svc, repId, unit, "plaza"));
            s.Resolve(new(svc, repId, unit, "Resolved"));
            s.Govern(new($"srv-{y}", y, "city", "mayor", "serve", Site: "plaza", Other: unit, Reference: "mayor", Service: svc, Account: repId, Amount: 5));

            string lieId = $"lie-{y}";
            s.RecordSocial(new(lieId, y, "liar", "lie", Other: "mayor", Subject: "plaza", Predicate: "culprit", Value: "doc", Confidence: 90));
            bool rejectedLie = false;
            try { s.Adjudicate(new($"c-lie-{y}", repId, "mayor", y, "upheld", [lieId])); }
            catch (ArgumentException) { rejectedLie = true; }
            Check(rejectedLie, $"Failed to reject lie in adjudicate at y={y}");
            s.Adjudicate(new($"c-ok-{y}", repId, "mayor", y, "upheld", [obsId], [$"{lieId}"]));

            var reply = s.PrepareReply(new PrepareReplyRequest(Query: new("mayor", "What happened at market?", y), Presentation: "sourced"));
            Check(reply.Options.Length >= 1, $"Empty reply options at y={y}");

            // Deliberation decision packet every year (choose 0 abstain or 1)
            if (s.ReadAutonomy(new("mind-0")).Actor is { RetiredAt: null })
            {
                s.SetAmbition(new("mind-0", "rest", y, y + 5));
                var pkt = s.PrepareDecision(new("mind-0", y, 4, 4));
                string resp = pkt.LegalMoves.Length > 0 ? "{\"choice\":1,\"reason\":\"routine\"}" : "{\"choice\":0}";
                s.ResolveDecision(new(pkt.PacketId, resp));
            }

            if (y % 3 == 0)
                s.RecordContest(new($"con-{y}", y, "match", "plaza", ["merchant", "landlord"], ["merchant"],
                    Stakes: [new("landlord", "merchant", 1)]));

            if (y % 5 == 1)
            {
                s.Govern(new($"bal-o-{y}", y, "city", "mayor", "openBallot") { BallotId = $"b-{y}", CloseTick = y + 1, Candidates = ["yes", "no"] });
                s.Govern(new($"bal-v1-{y}", y, "city", "mayor", "castSecretBallot") { BallotId = $"b-{y}", Choice = "yes" });
                s.Govern(new($"bal-v2-{y}", y, "city", "doc", "castSecretBallot") { BallotId = $"b-{y}", Choice = "yes" });
            }
            if (y % 5 == 2)
                s.Govern(new($"bal-c-{y}", y, "city", "mayor", "closeBallot") { BallotId = $"b-{y - 1}" });

            // Replenish treasury periodically from merchant/employer to sustain 60-90y
            if (y % 10 == 0)
                s.Govern(new($"top-{y}", y, "city", "mayor", "contribute", Amount: 500));

            // Strict yearly demographic & economic conservation
            var dem = s.LifecycleStatus(new(null, 0, y)).Demographics;
            Check(dem.Reconciled && dem.Closing == dem.Opening + dem.Births + dem.Arrivals - dem.Deaths - dem.Departures,
                $"Demographic mismatch at y={y}");
            Check(TotalCoins(s, accounts) == initialTotal, $"Coin conservation failure at y={y}");

            if (y == 30 || y == 60 || y == years)
            {
                var (fh, autoJson) = CanonicalFieldHashes(s, y, accounts, "mind-0", "coop1", jsonOpts);
                fh["_autoRaw"] = autoJson;
                fieldMap[$"y{y}"] = fh;
                hashes[$"y{y}"] = CanonicalStateHash(fh.Where(kv => kv.Key != "_autoRaw").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal), jsonOpts);
            }

            if (cpSet.Contains(y) || y == years)
            {
                var tk = s.BeginSave();
                CheckpointReceipt st;
                while ((st = s.SaveStatus(tk)).State == "writing") { }
                Check(st.State == "durable", $"Save failed at y={y}: {st.Error}");
                lastSavedSha = st.PayloadSha256!;
                s.Dispose();
                s = EngineSession.OpenVerified(manifest, slot, lastSavedSha);
                Limit();
            }
        }

        // Verify zero secret ballot choices persisted even after decompressing br2 payload
        Check(completedActions > 0, "Expected autonomous actions to complete across multi-decade run");
        Check(s.ReadCooperation(new("coop1")).Last?.Reason == "served", $"Expected 3-member cooperation quorum to execute live mutual aid, got: {s.ReadCooperation(new("coop1")).Last}");
        byte[] savedBytes = File.ReadAllBytes(slot);
        int headerPrefix = Encoding.UTF8.GetByteCount("SocietySim.Host/E\n") + 32;
        using (var ms = new MemoryStream(savedBytes, headerPrefix, savedBytes.Length - headerPrefix))
        using (var brotli = new BrotliStream(ms, CompressionMode.Decompress))
        using (var sr = new StreamReader(brotli, Encoding.UTF8))
        {
            string decompressed = sr.ReadToEnd();
            using var doc = JsonDocument.Parse(decompressed);
            string instJson = doc.RootElement.GetProperty("institution").GetRawText();
            Check(instJson.Contains("castSecretBallot"), "Expected castSecretBallot log entries in br2 checkpoint");
            Check(!instJson.Contains("\"choice\""), "Secret ballot voter choice leaked into br2 checkpoint");
        }
        var epoch = s.ReadStats().Epoch!;
        long finalBytes = savedBytes.LongLength;
        s.Dispose();
        return (hashes, fieldMap, finalBytes, epoch);
    }
    finally
    {
        s.Dispose();
    }
}

static object RunScaledPeakLoad(string dir, int actorCount)
{
    string slot = Path.Combine(dir, $"scale-{actorCount}.sim");
    var manifest = AllModulesManifest($"scale-{actorCount}");
    var accounts = new List<string> { "mayor", "city-fund", "employer", "landlord" };
    var latencies = new List<double>();
    BigInteger initialTotal = 10_000_000;

    using var s = EngineSession.Connect(manifest, slot);
    s.OpenAccount(new("mayor", "coin", 5_000_000));
    s.OpenAccount(new("city-fund", "coin", 0));
    s.OpenAccount(new("employer", "coin", 2_500_000));
    s.OpenAccount(new("landlord", "coin", 2_500_000));
    s.BindActor(new("mayor", "mayor", "leader", Capabilities: ["witness"]));
    s.RecordLifecycle(new("seed-mayor", 0, "mayor", "seed", "adult", HomeSite: "ward-0"));

    s.DefineNeed(new("rest", 100, 1));
    s.DefineResource(new("bed", 10_000));
    s.DefineAction(new("sleep", 1, "bed", 1, 1, [new("rest", 60)]));
    s.SupplyTarget(new("dorm-0", "bed", 10_000, 1));
    s.SetupAutonomy(new([new("ward-0", [], ["dorm-0"])], Execution: "sim"));

    s.RecordSocial(new("sc-f", 0, "mayor", "found", Subject: "city"));
    for (int i = 0; i < actorCount; i++)
    {
        string id = $"a-{i:D4}";
        accounts.Add(id);
        s.BindActor(new(id, id, "citizen", Capabilities: ["witness", "paidWork"]));
        s.OpenAccount(new(id, "coin", 100));
        initialTotal += 100;
        s.RecordLifecycle(new($"seed-{i}", 0, id, "seed", "adult", HomeSite: "ward-0", NeedsCare: false, CanWork: true));
        if (i < 60)
        {
            s.RecordSocial(new($"sc-j-{i}", 0, id, "join", Subject: "city"));
            s.RecordSocial(new($"sc-v-{i}", 0, id, "support", Subject: "city", Other: "mayor"));
        }
    }
    s.Govern(new("sc-ch", 0, "city", "mayor", "charter", Site: "ward-0", Account: "city-fund"));
    s.Govern(new("sc-in", 0, "city", "mayor", "contribute", Amount: 100_000));
    s.Govern(new("sc-zm", 0, "city", "mayor", "zoneMarket", Site: "ward-0", Units: 8));
    s.Govern(new("sc-ut", 0, "city", "mayor", "defineUtility", Site: "ward-0", Service: "water", Units: 1000, Amount: 5) { UtilityId = "u0" });
    s.Govern(new("sc-fc", 0, "city", "mayor", "openFacility", Site: "ward-0", Service: "clinic", Units: 200, Amount: 2) { FacilityId = "f0", StaffMin = 2 });
    for (int i = 0; i < 4; i++)
        s.Govern(new($"vol-{i}", 0, "city", $"a-{i:D4}", "volunteer"));
    s.Govern(new("st-0", 0, "city", "mayor", "staffFacility", Other: "a-0000") { FacilityId = "f0" });
    s.Govern(new("st-1", 0, "city", "mayor", "staffFacility", Other: "a-0001") { FacilityId = "f0" });

    // Partition rest of actors: 700 autonomy, 200 in 50 households, 20 workday, rest commerce/leases/contest
    for (int i = 60; i < 760; i++)
    {
        string id = $"a-{i:D4}";
        s.AddNeed(new(id, "rest", i % 5 == 0 ? 5 : 85));
        s.EnrollActor(new(id, "ward-0"));
    }
    for (int h = 0; h < 50; h++)
    {
        int b = 760 + h * 4;
        s.RecordHousehold(new($"h-f-{h}", 0, $"hh-{h}", "form", ActorId: $"a-{b:D4}", Site: "ward-0"));
        for (int k = 1; k < 4; k++)
            s.RecordHousehold(new($"h-j-{h}-{k}", 0, $"hh-{h}", "join", ActorId: $"a-{b + k:D4}"));
    }
    var wdRes = Enumerable.Range(960, 20).Select(i => new WorkResident($"a-{i:D4}", "ward-0", $"a-{i:D4}")).ToArray();
    s.SetUpWorkday(new(wdRes, [new WorkRoute("rw-0", "ward-0", "outpost", "grain", "employer", 20, 1, 1, 1, 5, 50)]));

    // Synchronized peak burst across 5 ticks
    long batch = 1;
    var sw = Stopwatch.StartNew();
    for (int tick = 1; tick <= 5; tick++)
    {
        for (int p = 0; p < 50; p++)
        {
            long t0 = Stopwatch.GetTimestamp();
            var res = s.AdvanceAutonomy(new(tick, 128, batch++));
            latencies.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            if (res.CaughtUp) break;
        }
        long tGov0 = Stopwatch.GetTimestamp();
        s.AdvanceWorkday(new(tick));
        s.Govern(new($"uo-{tick}", tick, "city", "mayor", "recordOutage", Units: 50) { UtilityId = "u0" });
        s.Govern(new($"um-{tick}", tick, "city", "mayor", "maintainUtility", Other: "a-0002", Amount: 5) { UtilityId = "u0" });
        latencies.Add(Stopwatch.GetElapsedTime(tGov0).TotalMilliseconds);
        if (tick == 1)
            s.Govern(new("pk-bo", 1, "city", "mayor", "openBallot") { BallotId = "pk-b", CloseTick = 5, Candidates = ["opt1", "opt2"] });
        for (int v = 0; v < 12; v++)
        {
            int vi = (tick - 1) * 12 + v;
            s.Govern(new($"pk-bv-{vi}", tick, "city", "a-" + vi.ToString("D4"), "castSecretBallot")
                { BallotId = "pk-b", Choice = v % 2 == 0 ? "opt1" : "opt2" });
        }
        if (tick == 5)
            s.Govern(new("pk-bc", 5, "city", "mayor", "closeBallot") { BallotId = "pk-b" });
    }
    double burstSec = Math.Round(sw.Elapsed.TotalSeconds, 3);
    latencies.Sort();
    double p50 = Percentile(latencies, 0.50);
    double p95 = Percentile(latencies, 0.95);
    double p99 = Percentile(latencies, 0.99);
    double pMax = Percentile(latencies, 1.0);
    Check(p99 < 250.0, $"Peak combined burst p99 exceeded 250 ms: {p99}");
    Check(TotalCoins(s, accounts) == initialTotal, "Scale coin conservation failed");
    Check(s.LifecycleStatus(new(null, 0, 5)).Demographics.Reconciled, "Scale demographic reconciliation failed");

    var saveSw = Stopwatch.StartNew();
    var tk = s.BeginSave();
    CheckpointReceipt st;
    while ((st = s.SaveStatus(tk)).State == "writing") { }
    Check(st.State == "durable", st.Error ?? "save failed");
    long saveMs = saveSw.ElapsedMilliseconds;
    s.Dispose();

    var openSw = Stopwatch.StartNew();
    long peakBytes = Environment.WorkingSet;
    long reopenMs;
    EpochSummary ep;
    using (var s2 = EngineSession.OpenVerified(manifest, slot, st.PayloadSha256!))
    {
        reopenMs = openSw.ElapsedMilliseconds;
        Check(TotalCoins(s2, accounts) == initialTotal, "Post-reopen coin conservation failed");
        ep = s2.ReadStats().Epoch!;
        peakBytes = Math.Max(peakBytes, Environment.WorkingSet);
    }
    Limit();
    return new
    {
        actors = actorCount,
        samples = latencies.Count,
        burstSeconds = burstSec,
        p50Ms = p50,
        p95Ms = p95,
        p99Ms = p99,
        maxMs = pMax,
        saveMs,
        reopenMs,
        checkpointBytes = new FileInfo(slot).Length,
        peakWorkingSetMiB = Math.Round(peakBytes / (1024.0 * 1024.0), 1),
        epoch = ep
    };
}

using var tmp = new TemporaryDirectoryGuard();
string root = tmp.PathDir;

// 1. 60-year uninterrupted vs interrupted (y15/y30/y45) determinism & conservation
string unintDir = Path.Combine(root, "unint");
string intDir = Path.Combine(root, "int");
Directory.CreateDirectory(unintDir);
Directory.CreateDirectory(intDir);
var (uHashes, uFields, uBytes, uEpoch) = RunMultiDecade(unintDir, "parity-60y", 101, 60, [], probeJson);
var (iHashes, iFields, iBytes, iEpoch) = RunMultiDecade(intDir, "parity-60y", 101, 60, [15, 30, 45], probeJson);
if (uHashes["y30"] != iHashes["y30"] || uHashes["y60"] != iHashes["y60"])
{
    var diff30 = uFields["y30"].Where(kv => kv.Key != "_autoRaw" && iFields["y30"][kv.Key] != kv.Value).Select(kv => kv.Key);
    var diff60 = uFields["y60"].Where(kv => kv.Key != "_autoRaw" && iFields["y60"][kv.Key] != kv.Value).Select(kv => kv.Key);
    throw new Exception($"60y parity mismatch: y30=[{string.Join(",", diff30)}] y60=[{string.Join(",", diff60)}]\nU30={uFields["y30"]["_autoRaw"]}\nI30={iFields["y30"]["_autoRaw"]}");
}

// 2. 90-year second-seed compaction & conservation
var (s90Hashes, _, s90Bytes, s90Epoch) = RunMultiDecade(root, "sweep-90y", 202, 90, [20, 40, 60, 80], probeJson);
Check(s90Epoch.FoldedObservations > 0 && s90Epoch.FoldedTransfers > 0 && s90Epoch.FoldedUses > 0,
    $"Expected non-zero br2 compaction across 90y: {s90Epoch}");

// 3. 1,000-actor all-15-module peak load
var scale = RunScaledPeakLoad(root, 1000);

Console.WriteLine(JsonSerializer.Serialize(new
{
    parity60y = new { seed = 101, y30 = uHashes["y30"], y60 = uHashes["y60"], uninterruptedBytes = uBytes, interruptedBytes = iBytes, uEpoch, iEpoch },
    sweep90y = new { seed = 202, y90 = s90Hashes["y90"], checkpointBytes = s90Bytes, epoch = s90Epoch },
    peak1000 = scale
}, probeJson));

sealed class TemporaryDirectoryGuard : IDisposable
{
    public readonly string PathDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "c6-probe-" + Guid.NewGuid().ToString("N"));
    public TemporaryDirectoryGuard() => Directory.CreateDirectory(PathDir);
    public void Dispose() { try { if (Directory.Exists(PathDir)) Directory.Delete(PathDir, true); } catch { } }
}
