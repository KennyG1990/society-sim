#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class SustainedActivitiesContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest MakeManifest(string world, string? encoding = null) =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = encoding
        };

    private static string CheckpointDigestHex(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        return Convert.ToHexStringLower(raw.AsSpan(nl + 1, 32));
    }

    private static JsonObject ReadBehaviorJson(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        Require(nl > 0, "Invalid checkpoint header.");
        string header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        byte[] body = raw[(nl + 1 + 32)..];
        string jsonText;
        if (header == "SocietySim.Host/1\n")
            jsonText = Encoding.UTF8.GetString(body);
        else
        {
            using var ms = new MemoryStream(body);
            using var br = new BrotliStream(ms, CompressionMode.Decompress);
            using var sr = new StreamReader(br, Encoding.UTF8);
            jsonText = sr.ReadToEnd();
        }
        return JsonNode.Parse(jsonText)!.AsObject()["behavior"]!.AsObject();
    }

    private static void TamperBehaviorAndExpectReject(HostManifest manifest, string slot, Action<JsonObject> mutate)
    {
        byte[] original = File.ReadAllBytes(slot);
        try
        {
            int nl = Array.IndexOf(original, (byte)'\n');
            Require(nl > 0, "Invalid checkpoint header.");
            string header = Encoding.UTF8.GetString(original, 0, nl + 1);
            byte[] body = original[(nl + 1 + 32)..];
            bool compressed = header != "SocietySim.Host/1\n";
            string jsonText;
            if (!compressed)
                jsonText = Encoding.UTF8.GetString(body);
            else
            {
                using var ms = new MemoryStream(body);
                using var br = new BrotliStream(ms, CompressionMode.Decompress);
                using var sr = new StreamReader(br, Encoding.UTF8);
                jsonText = sr.ReadToEnd();
            }

            var root = JsonNode.Parse(jsonText)!.AsObject();
            mutate(root["behavior"]!.AsObject());

            byte[] outBody;
            if (!compressed)
                outBody = Encoding.UTF8.GetBytes(root.ToJsonString());
            else
            {
                using var ms = new MemoryStream();
                using (var br = new BrotliStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
                    br.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
                outBody = ms.ToArray();
            }
            byte[] digest = SHA256.HashData(outBody);
            byte[] headBytes = Encoding.UTF8.GetBytes(header);
            byte[] tampered = new byte[headBytes.Length + digest.Length + outBody.Length];
            headBytes.CopyTo(tampered, 0);
            digest.CopyTo(tampered, headBytes.Length);
            outBody.CopyTo(tampered, headBytes.Length + digest.Length);
            File.WriteAllBytes(slot, tampered);

            bool rejected = false;
            try
            {
                using var s = EngineSession.OpenVerified(manifest, slot, Convert.ToHexStringLower(digest));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
            {
                rejected = true;
            }
            Require(rejected, "Expected OpenVerified to reject tampered sustained activity checkpoint.");
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    private static void TestOptOutParity(string directory)
    {
        string slot = Path.Combine(directory, "sus-optout.sim");
        using (var s = EngineSession.Connect(MakeManifest("sus-opt"), slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("rest", 1, "slot", 1, 1, [new("energy", 10)]));
            s.SupplyTarget(new("bay", "slot", 5, 1));
            s.SetupAutonomy(new([new("hub", [], ["bay"])], Execution: "host"));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 50));
            s.EnrollActor(new("a", "hub", 75));
            var step = s.AdvanceAutonomy(new(1, 16, 1)).Events.Single(e => e.Kind == "act").Step!;
            s.RespondAutonomy(new("a", step.Token, true));
            s.Save();
        }
        var beh = ReadBehaviorJson(slot);
        Require(!beh["autonomy"]!.AsObject().ContainsKey("sustained"),
            "Opt-out checkpoint must omit sustained key completely.");
    }

    private static void TestTwoAgentsDifferentDepletion(string directory)
    {
        string slot = Path.Combine(directory, "sus-diff.sim");
        using var s = EngineSession.Connect(MakeManifest("sus-diff"), slot);
        s.DefineNeed(new("charge", 100, 0));
        s.DefineResource(new("bay", 10));
        s.SupplyTarget(new("dock1", "bay", 2, 1));
        s.SetupAutonomy(new([new("station", [], ["dock1"])], Execution: "host"));
        s.BindActor(new("hk-a1", "a1", "unit"));
        s.BindActor(new("hk-a2", "a2", "unit"));
        s.AddNeed(new("a1", "charge", 60));
        s.AddNeed(new("a2", "charge", 15));
        s.EnrollActor(new("a1", "station", 75));
        s.EnrollActor(new("a2", "station", 75));
        Require(s.DefineSustainedActivity(new("recharge", 1, "station", IntervalTicks: 2, MinDuration: 2, MaxDuration: 30,
            [new("charge", 10)], TargetId: "dock1", WindowStart: 0, WindowEnd: 40, CheckInterval: 2, StopThreshold: 90, SafeInterruptInterval: 2)),
            "DefineSustainedActivity failed.");

        var evs = s.AdvanceAutonomy(new(0, 16, 1)).Events;
        var st1 = evs.Single(e => e.ActorId == "a1" && e.Kind == "sustainedStart");
        var st2 = evs.Single(e => e.ActorId == "a2" && e.Kind == "sustainedStart");
        string occ1 = s.ReadAutonomy(new("a1")).Actor!.Choice!.GoalId!;
        string occ2 = s.ReadAutonomy(new("a2")).Actor!.Choice!.GoalId!;
        Require(st1.SiteId == "station" && st2.SiteId == "station", "Expected start at station.");

        Require(s.ReportSustainedActivity(new("sus-diff", "ev-en-1", "a1", occ1, "recharge", "entered", 0)).State == "occupied", "a1 enter failed.");
        Require(s.ReportSustainedActivity(new("sus-diff", "ev-en-2", "a2", occ2, "recharge", "entered", 0)).State == "occupied", "a2 enter failed.");

        var adv6 = s.AdvanceAutonomy(new(6, 16, 2));
        Require(adv6.CaughtUp && adv6.Events.Length == 0, "Large advance during occupied must not spin.");
        var d1 = s.ReportSustainedActivity(new("sus-diff", "ev-occ-1", "a1", occ1, "recharge", "occupied", 6, Elapsed: 6, SafeInterrupt: true));
        var d2 = s.ReportSustainedActivity(new("sus-diff", "ev-occ-2", "a2", occ2, "recharge", "occupied", 6, Elapsed: 6, SafeInterrupt: true));
        Require(d1.Decision == "endEarly" && d1.Reason == "recovered" && d1.State == "releasing" && d1.CreditedIntervals == 3,
            $"Recovered actor should request early release at tick 6, got {d1}.");
        Require(d2.Decision == "continue" && d2.Reason == "continuing" && d2.State == "occupied" && d2.NextCheckTick == 8,
            $"Depleted actor should continue at tick 6, got {d2}.");

        var rel1 = s.ReportSustainedActivity(new("sus-diff", "ev-rel-1", "a1", occ1, "recharge", "released", 6, Elapsed: 6));
        Require(rel1.State == "released" && rel1.Decision == "ended", "a1 released mismatch.");
        Require(s.ReadBehavior(new("a1")).Levels!.Single().Level == 90, "a1 expected 90.");

        s.AdvanceAutonomy(new(16, 16, 3));
        var d2End = s.ReportSustainedActivity(new("sus-diff", "ev-occ-2b", "a2", occ2, "recharge", "occupied", 16, Elapsed: 16, SafeInterrupt: true));
        Require(d2End.Decision == "endEarly" && d2End.Reason == "recovered" && d2End.CreditedIntervals == 8,
            $"a2 expected recovered at tick 16, got {d2End}.");
        s.ReportSustainedActivity(new("sus-diff", "ev-rel-2", "a2", occ2, "recharge", "released", 16, Elapsed: 16));
        Require(s.ReadBehavior(new("a2")).Levels!.Single().Level == 95, "a2 expected 95.");
    }

    private static void TestDeniedPausedClockAndMissingPlace(string directory)
    {
        string slot = Path.Combine(directory, "sus-guards.sim");
        using var s = EngineSession.Connect(MakeManifest("sus-guards"), slot);
        s.DefineNeed(new("rest", 100, 0));
        s.DefineResource(new("slot", 10));
        s.SupplyTarget(new("nest", "slot", 4, 1));
        s.SetupAutonomy(new([new("den", ["edge"], ["nest"]), new("edge", ["den"], [])], Execution: "host"));
        s.BindActor(new("hk-u", "u", "creature"));
        s.AddNeed(new("u", "rest", 20));
        s.EnrollActor(new("u", "den", 75));
        s.DefineSustainedActivity(new("sleep", 1, "den", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
            [new("rest", 10)], TargetId: "nest", CheckInterval: 2, StopThreshold: 90));

        // 1. entryDenied gives zero recovery
        var b0 = s.AdvanceAutonomy(new(0, 16, 1));
        Require(b0.Events.Single().Kind == "sustainedStart", "Expected initial sustainedStart.");
        string occ0 = s.SustainedActivityStatus(new("u")).Active.Single().OccurrenceId;
        var den = s.ReportSustainedActivity(new("sus-guards", "ev-deny", "u", occ0, "sleep", "entryDenied", 0, Reason: "occupiedByOther"));
        Require(den.State == "denied" && den.Decision == "denied" && den.CreditedIntervals == 0, "entryDenied mismatch.");
        Require(s.ReadBehavior(new("u")).Levels!.Single().Level == 20, "entryDenied must grant 0 recovery.");

        // Advance to tick 1 -> retries start cleanly
        var b1 = s.AdvanceAutonomy(new(1, 16, 2));
        Require(b1.Events.Single(e => e.Tick == 1).Kind == "sustainedStart", "Expected retry sustainedStart at tick 1.");
        string occ1 = s.SustainedActivityStatus(new("u")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new("sus-guards", "ev-en-1", "u", occ1, "sleep", "entered", 1));

        // 2. Paused clock: forged elapsed > clock fails; elapsed=0 gives zero recovery
        Reject<ArgumentException>(() => s.ReportSustainedActivity(
            new("sus-guards", "ev-bad-el", "u", occ1, "sleep", "occupied", 1, Elapsed: 2)), "clock");
        var zeroRep = s.ReportSustainedActivity(
            new("sus-guards", "ev-pause", "u", occ1, "sleep", "occupied", 1, Elapsed: 0));
        Require(zeroRep.CreditedIntervals == 0 && s.ReadBehavior(new("u")).Levels!.Single().Level == 20,
            "Paused clock must grant zero free recovery.");

        // 3. Detached target freezes further interval recovery even when elapsed grows while trapped in releaseBlocked
        s.ReviseHabitat(new(1, "detach", "den", "nest"));
        var adv5 = s.AdvanceAutonomy(new(5, 16, 3));
        Require(adv5.Events.Any(e => e.Kind == "sustainedRelease"), "Detached target should trigger sustainedRelease.");
        var blk = s.ReportSustainedActivity(new("sus-guards", "ev-blk", "u", occ1, "sleep", "releaseBlocked", 5, Elapsed: 4, Reason: "exitJammed"));
        Require(blk.State == "releasing" && blk.CreditedIntervals == 0 && s.ReadBehavior(new("u")).Levels!.Single().Level == 20,
            "Missing/detached place must give zero free recovery.");
        var rel = s.ReportSustainedActivity(new("sus-guards", "ev-rel-det", "u", occ1, "sleep", "released", 5, Elapsed: 4));
        Require(rel.State == "released" && rel.CreditedIntervals == 0 && s.ReadBehavior(new("u")).Levels!.Single().Level == 20,
            "Detached target must still give zero free recovery upon release.");

        // 4. ReportFacility(Access: false) triggers accessLost when site entry later denied
        s.ReviseHabitat(new(2, "attach", "den", "nest"));
        s.AdvanceAutonomy(new(6, 16, 4));
        string occ2 = s.SustainedActivityStatus(new("u")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new("sus-guards", "ev-en-2", "u", occ2, "sleep", "entered", 6));
        s.ReportFacility(new("u", "den", "gate", 1, 6, false, true, []));
        var accLost = s.AdvanceAutonomy(new(6, 16, 5));
        Require(accLost.Events.Any(e => e.Kind == "sustainedRelease"), "Expected accessLost release.");
        var st2 = s.SustainedActivityStatus(new("u")).Active.Single();
        Require(st2.Reason == "accessLost" && st2.State == "releasing", $"Expected accessLost, got {st2}.");
        s.AdvanceAutonomy(new(10, 16, 6));
        var relAcc = s.ReportSustainedActivity(new("sus-guards", "ev-rel-acc", "u", occ2, "sleep", "released", 10, Elapsed: 4));
        Require(relAcc.CreditedIntervals == 0 && s.ReadBehavior(new("u")).Levels!.Single().Level == 20,
            "Denied access site must grant zero free recovery.");
    }

    private static void TestSaveReplayObligationCustodyAndReleaseLock(string directory, string? encoding)
    {
        string tag = encoding ?? "plain";
        string slot = Path.Combine(directory, $"sus-custody-{tag}.sim");
        var mf = MakeManifest($"sus-c-{tag}", encoding);
        SustainedActivityReport occReport;
        string occId;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineNeed(new("dutySat", 100, 0));
            s.DefineNeed(new("workSat", 100, 0));
            s.DefineResource(new("slot", 20));
            s.DefineAction(new("heavyOp", 1, "slot", 1, 1, [new("energy", -30), new("workSat", 15)]));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("energy", -5), new("dutySat", 15)]));
            s.SupplyTarget(new("bench", "slot", 10, 1));
            s.SupplyTarget(new("post", "slot", 10, 1));
            s.SetupAutonomy(new([
                new("bay", ["worksite"], []),
                new("worksite", ["bay"], ["bench", "post"])
            ], Execution: "host", Retention: 200));
            s.BindActor(new("hk-w", "w", "unit"));
            s.AddNeed(new("w", "energy", 20));
            s.AddNeed(new("w", "dutySat", 80));
            s.AddNeed(new("w", "workSat", 80));
            s.EnrollActor(new("w", "bay", 75));
            s.DefineProcedure(new("p1", 1, [new("op1", "raw", "done", 1, Resource: "slot", Units: 1, Effects: [new("energy", -30), new("workSat", 15)])]));
            s.ReportFacility(new("w", "worksite", "ops", 1, 0, true, true, [], ["slot"]));
            s.OpenOrder(new("ord-1", "w", "subj-1", 1, "raw", "p1", 1, "done", "worksite", "ops", 100, Importance: 40, Source: "ops"));

            // Sustained rest at home "bay" (Importance = 50 > order Importance = 40; actor only has 20 < 30 energy anyway)
            s.DefineSustainedActivity(new("restAtBay", 1, "bay", IntervalTicks: 2, MinDuration: 2, MaxDuration: 24,
                [new("energy", 20)], CheckInterval: 2, StopThreshold: 90, SafeInterruptInterval: 2, Importance: 50));

            var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
            Require(adv0.Events.Single().Kind == "sustainedStart", "Expected restAtBay start.");
            occId = s.SustainedActivityStatus(new("w")).Active.Single().OccurrenceId;
            var enDec = s.ReportSustainedActivity(new(mf.World, "ev-en", "w", occId, "restAtBay", "entered", 0));
            Require(enDec.Custody is { OrderId: "ord-1", SubjectId: "subj-1" },
                $"Expected Custody order preserved on enter, got {enDec.Custody}.");

            s.AdvanceAutonomy(new(2, 16, 2));
            occReport = new(mf.World, "ev-occ-2", "w", occId, "restAtBay", "occupied", 2, Elapsed: 2, SafeInterrupt: true);
            var dec2 = s.ReportSustainedActivity(occReport);
            Require(dec2.CreditedIntervals == 1 && dec2.Decision == "continue" && dec2.State == "occupied" &&
                s.ReadBehavior(new("w")).Levels!.Single(l => l.NeedId == "energy").Level == 40,
                $"Expected energy 40 and continue at tick 2, got {dec2}.");
            s.Save();
        }

        // Reopen verified, replay ev-occ-2 (zero duplicate credit!), add high-priority obligation, test SafeInterrupt gating & releaseBlocked!
        using (var re = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            var replay = re.ReportSustainedActivity(occReport);
            Require(!replay.Applied && ReadBehaviorLevelCheck(re) == 40, "EventId replay must not double-credit.");

            // Introduce high-priority obligation in [3, 30)
            re.SetCommitment(new("w", "duty-urgent", "ops", 1, "patrol", 3, 30, Importance: 80, TargetId: "post"));

            // Advance to tick 3 (not on SafeInterruptInterval=2 and SafeInterrupt=false) -> holdForSafePoint!
            re.AdvanceAutonomy(new(3, 16, 3));
            var blkSafe = re.ReportSustainedActivity(new(mf.World, "ev-unsafe", "w", occId, "restAtBay", "occupied", 3, Elapsed: 3, SafeInterrupt: false));
            Require(blkSafe.State == "occupied" && blkSafe.Decision == "continue" && blkSafe.PendingReleaseReason == "obligation",
                $"Expected holdForSafePoint while SafeInterrupt=false, got {blkSafe}.");

            // At tick 4, SafeInterrupt=true (Elapsed=4 on SafeInterruptInterval=2) -> endEarly reason="obligation", transitions to releasing!
            re.AdvanceAutonomy(new(4, 16, 4));
            var reqRel = re.ReportSustainedActivity(new(mf.World, "ev-safe-4", "w", occId, "restAtBay", "occupied", 4, Elapsed: 4, SafeInterrupt: true));
            Require(reqRel.State == "releasing" && reqRel.Decision == "endEarly" && reqRel.Reason == "obligation" &&
                reqRel.CreditedIntervals == 2 && ReadBehaviorLevelCheck(re) == 60 &&
                reqRel.Resume.CommitmentGoalId == "duty-urgent" && reqRel.Resume.OrderId == "ord-1" &&
                reqRel.Custody.OrderId == "ord-1",
                $"Expected endEarly with Resume+Custody, got {reqRel}.");

            // Advance while physical release is blocked -> NEVER choose patrol or order work while releasing!
            re.AdvanceAutonomy(new(5, 16, 5));
            var blocked = re.ReportSustainedActivity(new(mf.World, "ev-rel-blk", "w", occId, "restAtBay", "releaseBlocked", 5, Elapsed: 4, Reason: "doorLocked"));
            Require(blocked.State == "releasing" && blocked.Decision == "endEarly", "Expected still releasing.");
            var advHeld = re.AdvanceAutonomy(new(6, 16, 6));
            Require(advHeld.Events.All(e => e.Kind is not ("act" or "seek")),
                "Must never choose incompatible action or travel while physical release remains uncertain.");
            Require(re.OrderStatus(new("ord-1")).Holder == "w", "Order custody must remain intact during occupancy/release.");

            // Confirm physical release at tick 6 (Elapsed: 4) -> walk to worksite (6->7), obligation patrol executes (7->8), then original ord-1 executes (8->9)!
            var relOk = re.ReportSustainedActivity(new(mf.World, "ev-rel-ok", "w", occId, "restAtBay", "released", 6, Elapsed: 4));
            Require(relOk.State == "released" && relOk.Decision == "ended", "Expected released.");

            // Actor walks bay -> worksite (6->7), does patrol (7->8), then heavyOp for ord-1 (at tick 8)!
            var steps1 = re.AdvanceAutonomy(new(6, 16, 7));
            var walk = steps1.Events.Single(e => e.Kind is "seek" or "explore").Step!;
            var awaitWalk = re.AdvanceAutonomy(new(7, 16, 8));
            Require(awaitWalk.Events.Any(e => e.Kind == "awaiting" && e.Step?.Token == walk.Token), "Expected awaiting walk.");
            re.RespondAutonomy(new("w", walk.Token, true));

            var steps2 = re.AdvanceAutonomy(new(7, 16, 9));
            var actPatrol = steps2.Events.Single(e => e.Kind == "act" && e.Step?.ActionId == "patrol").Step!;
            var awaitPatrol = re.AdvanceAutonomy(new(8, 16, 10));
            Require(awaitPatrol.Events.Any(e => e.Kind == "awaiting" && e.Step?.Token == actPatrol.Token), "Expected awaiting patrol.");
            re.RespondAutonomy(new("w", actPatrol.Token, true));

            // Order must still be held and runnable now that energy = 60 - 5 = 55 >= 30!
            var steps3 = re.AdvanceAutonomy(new(8, 16, 11));
            var workEv = steps3.Events.Single(e => e.Kind == "operate");
            Require(workEv.Step?.Work?.OrderId == "ord-1", "Original order must resume cleanly without being lost.");
        }
    }

    private static void TestSparseVsFrequentParity(string directory)
    {
        int RunParity(bool sparse)
        {
            string slot = Path.Combine(directory, $"sus-par-{(sparse ? "sp" : "fr")}.sim");
            using var s = EngineSession.Connect(MakeManifest("sus-par"), slot);
            s.DefineNeed(new("energy", 100, 1)); // continuous decay of 1/tick
            s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 20));
            s.EnrollActor(new("a", "hub", 75));
            s.DefineSustainedActivity(new("rest", 1, "hub", IntervalTicks: 2, MinDuration: 4, MaxDuration: 20,
                [new("energy", 12)], CheckInterval: 2, StopThreshold: 80));

            s.AdvanceAutonomy(new(0, 16, 1));
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new("sus-par", "e0", "a", occId, "rest", "entered", 0));

            if (!sparse)
            {
                long b = 1;
                for (int t = 2; t <= 10; t += 2)
                {
                    s.AdvanceAutonomy(new(t, 16, ++b));
                    s.ReportSustainedActivity(new("sus-par", $"ef-{t}", "a", occId, "rest", "occupied", t, Elapsed: t, SafeInterrupt: true));
                }
            }
            else
            {
                s.AdvanceAutonomy(new(10, 16, 2));
                var d = s.ReportSustainedActivity(new("sus-par", "es-10", "a", occId, "rest", "occupied", 10, Elapsed: 10, SafeInterrupt: true));
                Require(d.CreditedIntervals == 5, $"Sparse should credit all 5 intervals, got {d.CreditedIntervals}.");
            }
            return s.ReadBehavior(new("a")).Levels!.Single().Level;
        }

        int lvlFreq = RunParity(false);
        int lvlSparse = RunParity(true);
        Require(lvlFreq == lvlSparse, $"Sparse ({lvlSparse}) vs frequent ({lvlFreq}) parity mismatch.");
    }

    private static void TestMixedAndTamperRejections(string directory)
    {
        string slot = Path.Combine(directory, "sus-tamper.sim");
        var mf = MakeManifest("sus-tamper", "br2");
        string occId;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("ping", 1, "slot", 1, 1, [new("energy", 5)]));
            s.SupplyTarget(new("t1", "slot", 5, 1));
            s.SetupAutonomy(new([new("hub", [], ["t1"])], Execution: "mixed"));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 30));
            s.EnrollActor(new("a", "hub", 75));
            s.DefineSustainedActivity(new("rest", 1, "hub", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
                [new("energy", 10)], TargetId: "t1"));

            string sid = s.ReadExecution(new()).SessionId!;
            s.AdvanceAutonomy(new(0, 16, 1) { SessionId = sid });
            occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            Reject<ArgumentException>(() => s.ReportSustainedActivity(
                new(mf.World, "e-bad-sess", "a", occId, "rest", "entered", 0, Revision: 0, SessionId: "wrong")), "session");
            Reject<ArgumentException>(() => s.ReportSustainedActivity(
                new(mf.World, "e-bad-rev", "a", occId, "rest", "entered", 0, Revision: 1, SessionId: sid)), "revision");

            s.ReportSustainedActivity(new(mf.World, "e-ok-0", "a", occId, "rest", "entered", 0, Revision: 0, SessionId: sid));
            s.AdvanceAutonomy(new(2, 16, 2) { SessionId = sid });
            s.ReportSustainedActivity(new(mf.World, "e-ok-2", "a", occId, "rest", "occupied", 2, Elapsed: 2, Revision: 0, SessionId: sid));
            s.Save();
        }

        // Reopen with fresh sessionId
        using (var re = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            string reSid = re.ReadExecution(new()).SessionId!;
            re.AdvanceAutonomy(new(4, 16, 3) { SessionId = reSid });
            var dec = re.ReportSustainedActivity(new(mf.World, "e-ok-4", "a", occId, "rest", "occupied", 4, Elapsed: 4, Revision: 0, SessionId: reSid));
            Require(dec.CreditedIntervals == 2 && re.ReadBehavior(new("a")).Levels!.Single().Level == 50, "Mixed reload credit mismatch.");
        }

        // Tamper suite
        TamperBehaviorAndExpectReject(mf, slot, beh =>
        {
            beh["autonomy"]!["sustained"]!["active"]![0]!.AsObject()["creditedIntervals"] = 99;
        });
        TamperBehaviorAndExpectReject(mf, slot, beh =>
        {
            beh["autonomy"]!["sustained"]!["active"]![0]!.AsObject()["observedElapsed"] = 99;
        });
        TamperBehaviorAndExpectReject(mf, slot, beh =>
        {
            var act0 = beh["autonomy"]!["sustained"]!["active"]![0]!.DeepClone();
            beh["autonomy"]!["sustained"]!["active"]!.AsArray().Add(act0);
        });
        TamperBehaviorAndExpectReject(mf, slot, beh =>
        {
            beh["autonomy"]!["sustained"]!["active"]![0]!.AsObject()["observedElapsed"] = 1;
        });
        TamperBehaviorAndExpectReject(mf, slot, beh =>
        {
            var dup = beh["autonomy"]!["sustained"]!["active"]![0]!.DeepClone().AsObject();
            dup["actorId"] = "a";
            dup["state"] = "released";
            dup["decision"] = "ended";
            dup["endedAt"] = 4;
            dup["lastReportTick"] = 4;
            beh["autonomy"]!["sustained"]!.AsObject()["history"] = new JsonArray(dup);
        });
        TamperBehaviorAndExpectReject(mf, slot, beh =>
        {
            var ev = new JsonObject
            {
                ["actorId"] = "a",
                ["activityId"] = "rest",
                ["until"] = 1
            };
            beh["autonomy"]!["sustained"]!.AsObject()["denials"] = new JsonArray(ev.DeepClone(), ev);
        });
        TamperBehaviorAndExpectReject(mf, slot, beh =>
        {
            beh["autonomy"]!["sustained"]!["digest"] = "0000000000000000000000000000000000000000000000000000000000000000";
        });
    }

    private static void TestHazardAndReleaseBlockedStickyFreeze(string directory)
    {
        string slot = Path.Combine(directory, "sus-hz-freeze.sim");
        var mf = MakeManifest("sus-hz", "br2");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineResource(new("slot", 10));
        s.SupplyTarget(new("bed1", "slot", 5, 1));
        s.SupplyTarget(new("bed2", "slot", 5, 1));
        s.SetupAutonomy(new([
            new("siteA", [], ["bed1"]),
            new("siteB", [], ["bed2"])
        ], Execution: "host"));
        s.BindActor(new("hk-a1", "a1", "unit"));
        s.BindActor(new("hk-a2", "a2", "unit"));
        s.AddNeed(new("a1", "energy", 20));
        s.AddNeed(new("a2", "energy", 80));
        s.EnrollActor(new("a1", "siteA", 75));
        s.EnrollActor(new("a2", "siteB", 90));
        s.DefineSustainedActivity(new("restA", 1, "siteA", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
            [new("energy", 10)], TargetId: "bed1", StopThreshold: 95));
        s.DefineSustainedActivity(new("restB", 1, "siteB", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
            [new("energy", 10)], TargetId: "bed2", StopThreshold: 90));

        s.AdvanceAutonomy(new(0, 16, 1));
        string occ1 = s.SustainedActivityStatus(new("a1")).Active.Single().OccurrenceId;
        string occ2 = s.SustainedActivityStatus(new("a2")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new(mf.World, "hz-en-1", "a1", occ1, "restA", "entered", 0));
        s.ReportSustainedActivity(new(mf.World, "hz-en-2", "a2", occ2, "restB", "entered", 0));

        // Put a2 into soft release ("recovered") at tick 2 (energy 80 -> 90 >= StopThreshold 90)
        s.AdvanceAutonomy(new(2, 16, 2));
        var d2Soft = s.ReportSustainedActivity(new(mf.World, "hz-occ-2", "a2", occ2, "restB", "occupied", 2, Elapsed: 2, SafeInterrupt: true));
        Require(d2Soft.State == "releasing" && d2Soft.Reason == "recovered" && d2Soft.CreditedIntervals == 1, "Expected soft recovered release.");

        // Report global hazard at tick 4 without running AdvanceAutonomy again after hazard report!
        s.AdvanceAutonomy(new(4, 16, 3));
        s.ReportHazard(new("hz-storm", "global", 60, "storm", 4, 20, 1, "wx"));
        var d1Hz = s.ReportSustainedActivity(new(mf.World, "hz-occ-1", "a1", occ1, "restA", "occupied", 4, Elapsed: 4, SafeInterrupt: true));
        Require(d1Hz.State == "releasing" && d1Hz.Reason == "hazard" && d1Hz.CreditedIntervals == 0,
            $"Hazard must immediately freeze credits before crediting interval, got {d1Hz}.");
        Require(s.ReadBehavior(new("a1")).Levels!.Single().Level == 20, "a1 must gain 0 energy once hazard begins.");

        // Soft releasing a2 must promote to sticky hazard reason and freeze further recovery on releaseBlocked/occupied/released!
        var d2HzOcc = s.ReportSustainedActivity(new(mf.World, "hz-occ-2b", "a2", occ2, "restB", "occupied", 4, Elapsed: 4, SafeInterrupt: true));
        Require(d2HzOcc.State == "releasing" && d2HzOcc.Reason == "hazard" && d2HzOcc.CreditedIntervals == 1,
            $"Soft release under hazard must upgrade to sticky hazard and freeze, got {d2HzOcc}.");

        // releaseBlocked with host reason "doorLocked" MUST NOT clear sticky "hazard"
        var blk1 = s.ReportSustainedActivity(new(mf.World, "hz-blk-1", "a1", occ1, "restA", "releaseBlocked", 4, Elapsed: 4, Reason: "doorLocked"));
        Require(blk1.Reason == "hazard", $"releaseBlocked must preserve sticky hazard reason, got {blk1.Reason}.");
        s.AdvanceAutonomy(new(6, 16, 4));
        var rel1 = s.ReportSustainedActivity(new(mf.World, "hz-rel-1", "a1", occ1, "restA", "released", 6, Elapsed: 4));
        Require(rel1.Reason == "hazard" && rel1.CreditedIntervals == 0 && s.ReadBehavior(new("a1")).Levels!.Single().Level == 20,
            "Released after sticky hazard must preserve reason and grant 0 energy.");
    }

    private static void TestNoThrashAcrossBlockedCompetitorsAndStopThreshold(string directory)
    {
        string slot = Path.Combine(directory, "sus-nothrash.sim");
        var mf = MakeManifest("sus-nt", "br2");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineNeed(new("duty", 100, 0));
        s.DefineResource(new("slot", 10));
        s.DefineAction(new("work", 1, "slot", 5, 1, [new("energy", -5), new("duty", 10)]));
        s.SupplyTarget(new("post", "slot", 1, 1)); // available 1 < action units 5 -> commitment unfeasible!
        s.SetupAutonomy(new([
            new("bay", ["shop"], ["post"]),
            new("shop", ["bay"], [])
        ], Execution: "host"));
        s.BindActor(new("hk-a", "a", "unit"));
        s.BindActor(new("hk-ops", "ops", "unit"));
        s.AddNeed(new("a", "energy", 40));
        s.AddNeed(new("a", "duty", 90));
        s.EnrollActor(new("a", "shop", 75));
        s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1, Resource: "slot", Units: 1)]));
        // Actor visits bay first so ALL reachable sites (shop and bay) are known!
        s.SetCommitment(new("a", "goal-blk", "ops", 1, "work", 0, 40, Importance: 80, TargetId: "post"));
        s.BorrowAsset(new("rig-blk", "rig", "ops", "ops", "a", "ops", "ev-brw", 0, "shop", "good", 20, [new("bay", 1)], ["ops"], Importance: 80, Source: "ops"));
        s.ReportAssetState(new("rig-blk", "ev-miss", "ops", 0, "shop", "missing", "missing", 1, PossessionConfirmed: false, ActorId: "a", Source: "ops"));

        // StopThreshold = 60 < Profile.Threshold = 75
        s.DefineSustainedActivity(new("rest", 1, "bay", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
            [new("energy", 20)], StopThreshold: 60, SafeInterruptInterval: 2, Importance: 50, SafeToInterruptBeforeMin: true));

        // Walk shop -> bay so both shop & bay are known, then open blocked order before entering rest
        var b0 = s.AdvanceAutonomy(new(0, 16, 1));
        var explore = b0.Events.Single(e => e.ActorId == "a" && e.Kind == "explore").Step!;
        s.AdvanceAutonomy(new(1, 16, 2));
        s.RespondAutonomy(new("a", explore.Token, true));
        s.OpenOrder(new("ord-blk", "a", "subj-blk", 1, "raw", "p", 1, "done", "shop", "ops", 100, Importance: 80, Source: "ops"));

        var b1 = s.AdvanceAutonomy(new(1, 16, 3));
        Require(b1.Events.Single().Kind == "sustainedStart", "Expected sustainedStart at bay.");
        string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        var enDec = s.ReportSustainedActivity(new(mf.World, "nt-en", "a", occId, "rest", "entered", 1));
        Require(enDec.State == "occupied" && enDec.Decision == "continue" && enDec.PendingReleaseReason == null,
            $"Blocked obligation/order/borrowedAsset must NOT abort sustained start, got {enDec}.");

        // Advance to tick 3 -> recovers 40 -> 60 (StopThreshold=60 reached!) -> ends "recovered"
        s.AdvanceAutonomy(new(3, 16, 4));
        var occDec = s.ReportSustainedActivity(new(mf.World, "nt-occ", "a", occId, "rest", "occupied", 3, Elapsed: 2, SafeInterrupt: true));
        Require(occDec.State == "releasing" && occDec.Reason == "recovered", $"Expected recovered at 60, got {occDec}.");
        s.ReportSustainedActivity(new(mf.World, "nt-rel", "a", occId, "rest", "released", 3, Elapsed: 2));

        // Even though energy=60 < Profile.Threshold=75, energy >= StopThreshold=60 so sustained MUST NOT thrash/restart!
        var bAfter = s.AdvanceAutonomy(new(4, 16, 5));
        Require(bAfter.Events.All(e => e.Kind != "sustainedStart"),
            "Actor already >= StopThreshold must NOT restart sustained activity on next tick.");
    }

    private static void TestRuleUpgradeAndBindActorTagRevocation(string directory)
    {
        string slot = Path.Combine(directory, "sus-up-tag.sim");
        var mf = MakeManifest("sus-ut", "br2");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.SetupAutonomy(new([
                new("siteA", ["siteB"], []),
                new("siteB", ["siteA"], [])
            ], Execution: "host"));
            s.BindActor(new("hk-a", "a", "unit", Tags: ["staff"]));
            s.AddNeed(new("a", "energy", 30));
            s.EnrollActor(new("a", "siteA", 75));
            s.DefineSustainedActivity(new("shift", 1, "siteA", IntervalTicks: 2, MinDuration: 2, MaxDuration: 10,
                [new("energy", 10)], RequiredTag: "staff"));

            s.AdvanceAutonomy(new(0, 16, 1));
            string occ1 = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new(mf.World, "up-en-1", "a", occ1, "shift", "entered", 0));
            s.AdvanceAutonomy(new(2, 16, 2));
            s.ReportSustainedActivity(new(mf.World, "up-rel-1", "a", occ1, "shift", "released", 2, Elapsed: 2));

            // Upgrade version 2 changing siteId/intervalTicks/maxDuration!
            Require(s.DefineSustainedActivity(new("shift", 2, "siteB", IntervalTicks: 5, MaxDuration: 20, MinDuration: 5,
                EffectsPerInterval: [new("energy", 20)], RequiredTag: "staff")),
                "Rule v2 upgrade should succeed.");

            // Walk to siteB (2->3) and enter v2, then revoke "staff" via BindActor (zero agreements present!)
            var b2 = s.AdvanceAutonomy(new(2, 16, 3));
            var walk = b2.Events.Single(e => e.Kind is "seek" or "explore").Step!;
            s.AdvanceAutonomy(new(3, 16, 4));
            s.RespondAutonomy(new("a", walk.Token, true));
            var b3 = s.AdvanceAutonomy(new(3, 16, 5));
            Require(b3.Events.Single().Kind == "sustainedStart", "Expected v2 start at siteB.");
            string occ2 = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new(mf.World, "up-en-2", "a", occ2, "shift", "entered", 3));

            s.BindActor(new("hk-a", "a", "unit", Tags: [], ExpectedRevision: 1));
            var bRev = s.AdvanceAutonomy(new(3, 16, 6));
            Require(bRev.Events.Single().Kind == "sustainedRelease", "BindActor tag revocation must wake and emit sustainedRelease immediately.");
            s.AdvanceAutonomy(new(8, 16, 7));
            var rel2 = s.ReportSustainedActivity(new(mf.World, "up-rel-2", "a", occ2, "shift", "released", 8, Elapsed: 5));
            Require(rel2.Reason == "ineligible" && rel2.CreditedIntervals == 0,
                $"Tag revocation must preserve ineligible reason and freeze credits, got {rel2}.");
            s.Save();
        }

        using var re = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
        var status = re.SustainedActivityStatus(new() { IncludeHistory = true });
        Require(status.Rules.Length == 2 && status.History!.Length == 2, "Expected both rule versions and both historical occurrences after reload.");
    }

    private static void TestCustodyAndRetirementBlocks(string directory)
    {
        string slot = Path.Combine(directory, "sus-custody-blk.sim");
        var mf = new HostManifest(
            1,
            "sus-cb",
            ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
            ["identity", "economy", "social", "institutions", "behavior"])
        { CheckpointEncoding = "br2" };

        using var s = EngineSession.Connect(mf, slot);
        foreach (var (actor, bal) in new[] { ("owner", 10), ("heir", 0), ("peer", 5) })
        {
            s.BindActor(new($"hk-{actor}", actor, "villager"));
            s.OpenAccount(new(actor, "coin", bal));
        }
        s.OpenAccount(new("est-fund", "coin", 0));
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("farm", [], [])], Execution: "sim"));
        foreach (string actor in new[] { "owner", "heir", "peer" })
        {
            s.AddNeed(new(actor, "rest", actor == "owner" ? 20 : 90));
            s.EnrollActor(new(actor, "farm", 75));
        }
        s.DefineSustainedActivity(new("sleep", 1, "farm", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20, [new("rest", 10)]));
        s.RecordLifecycle(new("lc-arr-own", 0, "owner", "arrive", Stage: "adult", HomeSite: "farm"));
        s.RecordSocial(new("soc-f", 0, "peer", "found", Subject: "g1"));
        s.RecordSocial(new("soc-j1", 0, "owner", "join", Subject: "g1"));
        s.RecordSocial(new("soc-j2", 0, "heir", "join", Subject: "g1"));
        s.RecordSocial(new("soc-v1", 0, "owner", "support", Subject: "g1", Other: "peer"));
        s.RecordSocial(new("soc-v2", 0, "heir", "support", Subject: "g1", Other: "peer"));
        s.Govern(new("civ-ch", 0, "g1", "peer", "charter", Site: "farm", Account: "est-fund"));
        s.Govern(new("civ-con", 0, "g1", "peer", "contribute", Amount: 2, Reference: "fund"));
        s.Govern(new("civ-vol", 0, "g1", "peer", "volunteer"));
        s.Govern(new("civ-dep", 0, "g1", "peer", "dependent", Other: "heir"));
        s.Govern(new("civ-nom", 0, "g1", "owner", "nominate", Other: "heir"));
        s.Govern(new("civ-mat", 0, "g1", "peer", "mature", Other: "heir"));
        s.Govern(new("civ-acc", 0, "g1", "heir", "acceptEstate", Other: "owner", Reference: "civ-nom"));

        // owner enters sustained occupancy -> blocks settleEstate, stage revocation, CheckContact/tell, and instruction!
        var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
        Require(adv0.Events.Single(e => e.ActorId == "owner").Kind == "sustainedStart", "Expected owner sustainedStart.");
        string occId = s.SustainedActivityStatus(new("owner")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new(mf.World, "cb-en", "owner", occId, "sleep", "entered", 0));

        Reject<ArgumentException>(() => s.Govern(new("civ-set-blk", 0, "g1", "owner", "settleEstate", Other: "heir", Reference: "civ-nom", Amount: 10)), "Settle work");
        Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-stg-blk", 0, "owner", "stage", Stage: "elder", CanWork: false)));
        Reject<ArgumentException>(() => s.RecordSocial(new("soc-tell-blk", 0, "peer", "tell", Other: "owner", Subject: "g1")));
        Reject<ArgumentException>(() => s.Govern(new("civ-inst-blk", 0, "g1", "peer", "instruct", Site: "farm", Other: "peer", Reference: "owner", Amount: 1, Service: "skill")));

        // Release owner -> settleEstate now succeeds!
        s.AdvanceAutonomy(new(2, 16, 2));
        s.ReportSustainedActivity(new(mf.World, "cb-rel", "owner", occId, "sleep", "released", 2, Elapsed: 2));
        Require(s.Govern(new("civ-set-ok", 2, "g1", "owner", "settleEstate", Other: "heir", Reference: "civ-nom", Amount: 10)),
            "settleEstate should succeed after sustained occupancy is released.");
    }

    private static void TestObligationSymmetryNoThrash(string directory)
    {
        // (a) Lower-importance commitment outscores higher-importance commitment, while bestSus outscores the winner -> no thrash!
        {
            string slot = Path.Combine(directory, "sus-sym-lowgoal.sim");
            var mf = MakeManifest("sus-sym-a", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("energy", 100, 0, Weight: 2));
            s.DefineNeed(new("dutyLow", 100, 0, Weight: 1));
            s.DefineNeed(new("dutyHigh", 100, 0, Weight: 1));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("actLow", 1, "slot", 1, 1, [new("dutyLow", 50)]));
            s.DefineAction(new("actHigh", 1, "slot", 1, 1, [new("dutyHigh", 1)]));
            s.SupplyTarget(new("postLow", "slot", 5, 1));
            s.SupplyTarget(new("postHigh", "slot", 5, 1));
            s.SetupAutonomy(new([new("bay", [], ["postLow", "postHigh"])], Execution: "host"));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 10));
            s.AddNeed(new("a", "dutyLow", 0));
            s.AddNeed(new("a", "dutyHigh", 99));
            s.EnrollActor(new("a", "bay", 75));
            // gLow (Imp 20): 100^2 - 50^2 + 2000 = 9500. gHigh (Imp 80): 1^2 + 8000 = 8001 (< 9500).
            // rest (Imp 50): 2 * (90^2 - 0) = 16200 (> 9500).
            s.SetCommitment(new("a", "gLow", "ops", 1, "actLow", 0, 30, Importance: 20, TargetId: "postLow"));
            s.SetCommitment(new("a", "gHigh", "ops", 1, "actHigh", 0, 30, Importance: 80, TargetId: "postHigh"));
            s.DefineSustainedActivity(new("rest", 1, "bay", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
                [new("energy", 30)], StopThreshold: 95, SafeInterruptInterval: 2, Importance: 50, SafeToInterruptBeforeMin: true));

            var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
            Require(adv0.Events.Single().Kind == "sustainedStart", "Expected sustainedStart when gLow beats gHigh.");
            string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            var enDec = s.ReportSustainedActivity(new(mf.World, "syma-en", "a", occId, "rest", "entered", 0, SafeInterrupt: true));
            Require(enDec.State == "occupied" && enDec.Decision == "continue" && enDec.PendingReleaseReason == null,
                $"Lower-importance commitment winning Arbitrate must NOT thrash on entered, got {enDec}.");
            s.AdvanceAutonomy(new(2, 16, 2));
            var occDec = s.ReportSustainedActivity(new(mf.World, "syma-occ", "a", occId, "rest", "occupied", 2, Elapsed: 2, SafeInterrupt: true));
            Require(occDec.State == "occupied" && occDec.Decision == "continue" && occDec.PendingReleaseReason == null,
                $"Lower-importance commitment winning Arbitrate must NOT thrash on occupied, got {occDec}.");
        }

        // (b) Blocked order triggers blockedOrderNeeds recovery plan (plan != null) while an unexplored site + due gHigh exist -> no thrash!
        {
            string slot = Path.Combine(directory, "sus-sym-orderneeds.sim");
            var mf = MakeManifest("sus-sym-b", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("energy", 100, 0, Weight: 2));
            s.DefineNeed(new("workSat", 100, 0));
            s.DefineNeed(new("duty", 100, 0));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 10)]));
            s.DefineAction(new("snack", 1, "slot", 1, 1, [new("energy", 10)]));
            s.SupplyTarget(new("post", "slot", 5, 1));
            s.SupplyTarget(new("vending", "slot", 5, 1));
            // Actor starts at shop; bay is unexplored; gHigh targets post at bay.
            s.SetupAutonomy(new([
                new("shop", ["bay"], ["vending"]),
                new("bay", ["shop"], ["post"])
            ], Execution: "host"));
            s.BindActor(new("hk-b", "b", "unit"));
            s.AddNeed(new("b", "energy", 40)); // < Threshold 75 => wants = true
            s.AddNeed(new("b", "workSat", 80));
            s.AddNeed(new("b", "duty", 90));
            s.EnrollActor(new("b", "shop", 75));
            s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1, Resource: "slot", Units: 1, Effects: [new("energy", -60), new("workSat", 15)])]));
            s.ReportFacility(new("b", "shop", "ops", 1, 0, true, true, [], ["slot"]));
            s.OpenOrder(new("ord-need", "b", "subj", 1, "raw", "p", 1, "done", "shop", "ops", 100, Importance: 40, Source: "ops"));
            s.SetCommitment(new("b", "gHigh", "ops", 1, "patrol", 0, 30, Importance: 80, TargetId: "post"));
            // rest (Score ~ 7000+) beats snack (2*(60^2 - 50^2) = 2200)
            s.DefineSustainedActivity(new("rest", 1, "shop", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
                [new("energy", 25)], StopThreshold: 95, SafeInterruptInterval: 2, Importance: 50, SafeToInterruptBeforeMin: true));

            var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
            Require(adv0.Events.Single().Kind == "sustainedStart", "Expected sustainedStart when blockedOrderNeeds produces ordinary plan.");
            string occId = s.SustainedActivityStatus(new("b")).Active.Single().OccurrenceId;
            var enDec = s.ReportSustainedActivity(new(mf.World, "symb-en", "b", occId, "rest", "entered", 0, SafeInterrupt: true));
            Require(enDec.State == "occupied" && enDec.Decision == "continue" && enDec.PendingReleaseReason == null,
                $"blockedOrderNeeds suppressing explore must agree across Think and entered, got {enDec}.");
        }
    }

    private static void TestCooperationExcludesSustainedOccupant(string directory)
    {
        string slot = Path.Combine(directory, "sus-coop.sim");
        var mf = new HostManifest(
            1,
            "sus-coop",
            ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
            ["identity", "economy", "social", "institutions", "cooperation", "behavior"])
        { CheckpointEncoding = "br2" };
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("charge", 100, 0));
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("hall", [], [])], Execution: "sim"));
        foreach (var (id, charge, rest, init, contrib, maxShare, fee) in new (string, int, int, int, int, int, int)[]
        {
            ("a", 95, 20, 80, 5, 0, 0),
            ("b", 95, 95, 60, 5, 0, 0),
            ("w", 95, 95, 40, 0, 12, 5),
            ("r", 65, 95, 0, 0, 0, 0)
        })
        {
            s.BindActor(new($"hk-{id}", id, "unit"));
            s.OpenAccount(new(id, "coin", 20));
            s.AddNeed(new(id, "charge", charge));
            s.AddNeed(new(id, "rest", rest));
            s.EnrollActor(new(id, "hall", 75));
            s.SetCooperation(new(id, "charge", 1, init, 25, contrib, 5, maxShare, fee));
        }
        s.DefineSustainedActivity(new("sleep", 1, "hall", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20, [new("rest", 10)]));

        // Tick 0: 'a' starts sustained activity and enters; 'r' begins waiting for cooperation.
        var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
        Require(adv0.Events.Any(e => e.ActorId == "a" && e.Kind == "sustainedStart"), "Expected 'a' sustainedStart.");
        string occA = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new(mf.World, "coop-en-a", "a", occA, "sleep", "entered", 0));

        // Tick 1: TryOrganize runs for 'r'. Must NOT include occupied 'a' and must NOT throw in CheckContact!
        s.AdvanceAutonomy(new(1, 16, 2));
        var coop = s.ReadCooperation(new("r"));
        Require(coop.Last is { Reason: "served", Worker: "w" }, $"Expected served by 'w' without 'a', got {coop.Last}.");
        var meeting = coop.Last!;
        Require(meeting.Votes!.All(v => v.Actor != "a" && v.Choice != "a") &&
                meeting.Payments!.All(p => p.Actor != "a"),
            "Sustained occupant 'a' must be excluded from Cooperation votes and contributions.");
    }

    private static void TestDirectReleaseStickyHazardAndDepletion(string directory)
    {
        string slot = Path.Combine(directory, "sus-rel-sticky.sim");
        var mf = MakeManifest("sus-rel-st", "br2");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineNeed(new("stamina", 100, 0));
        s.DefineNeed(new("joy", 100, 0));
        s.SetupAutonomy(new([
            new("siteA", [], []),
            new("siteB", [], [])
        ], Execution: "host"));
        s.BindActor(new("hk-a", "a", "unit"));
        s.BindActor(new("hk-b", "b", "unit"));
        s.AddNeed(new("a", "energy", 20));
        s.AddNeed(new("a", "stamina", 90));
        s.AddNeed(new("a", "joy", 90));
        s.AddNeed(new("b", "energy", 90));
        s.AddNeed(new("b", "stamina", 10));
        s.AddNeed(new("b", "joy", 20));
        s.EnrollActor(new("a", "siteA", 75));
        s.EnrollActor(new("b", "siteB", 75));
        s.DefineSustainedActivity(new("restA", 1, "siteA", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20, [new("energy", 10)]));
        s.DefineSustainedActivity(new("burnB", 1, "siteB", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20, [new("stamina", -10), new("joy", 20)]));

        s.AdvanceAutonomy(new(0, 16, 1));
        string occA = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        string occB = s.SustainedActivityStatus(new("b")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new(mf.World, "st-en-a", "a", occA, "restA", "entered", 0));
        s.ReportSustainedActivity(new(mf.World, "st-en-b", "b", occB, "burnB", "entered", 0));

        // Direct "released" for 'b' across 2 intervals (tick 4, elapsed 4): interval 1 depletes stamina (10 -> 0).
        s.AdvanceAutonomy(new(4, 16, 2));
        var relB = s.ReportSustainedActivity(new(mf.World, "st-rel-b", "b", occB, "burnB", "released", 4, Elapsed: 4));
        Require(relB.Reason == "needDepleted" && relB.CreditedIntervals == 1,
            $"Direct release after cost depletion must report needDepleted and 1 interval, got {relB}.");

        // Report site hazard on siteA, then direct "released" with Reason=null (without prior "occupied" report!).
        s.ReportHazard(new("hz-siteA", "site", 60, "gas", 4, 20, 1, "env") { SiteIds = ["siteA"] });
        var relA = s.ReportSustainedActivity(new(mf.World, "st-rel-a", "a", occA, "restA", "released", 4, Elapsed: 4));
        Require(relA.Reason == "hazard" && relA.CreditedIntervals == 0 &&
                s.ReadBehavior(new("a")).Levels!.Single(l => l.NeedId == "energy").Level == 20,
            $"Direct release under hazard must report hazard and freeze credits, got {relA}.");
    }

    private static void TestInvestigateLeadBeatsSustainedInAssignedAndUnassigned(string directory)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            bool withOrder = pass == 0;
            string slot = Path.Combine(directory, $"sus-lead-{(withOrder ? "asg" : "free")}.sim");
            var mf = MakeManifest($"sus-ld-{pass}", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("energy", 100, 0));
            s.DefineNeed(new("duty", 100, 0, Weight: 10));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 50)]));
            s.SupplyTarget(new("postN", "slot", 5, 1));
            s.SetupAutonomy(new([
                new("shop", ["north"], []),
                new("north", ["shop"], ["postN"])
            ], Execution: "host", Retention: 200));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 50));
            s.AddNeed(new("a", "duty", 0)); // huge gain > bestSus
            s.EnrollActor(new("a", "shop", 75));
            s.SetCommitment(new("a", "g-north", "ops", 1, "patrol", 0, 30, Importance: 30, TargetId: "postN"));
            s.ReportDirection(new("a", "g-north", 1, 1, 0, 30, "north", "postN", "scout", "observed"));
            if (withOrder)
            {
                s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1, Resource: "slot", Units: 1)]));
                s.OpenOrder(new("ord-low", "a", "subj", 1, "raw", "p", 1, "done", "north", "ops", 100, Importance: 10, Source: "ops"));
            }
            s.DefineSustainedActivity(new("rest", 1, "shop", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
                [new("energy", 20)], StopThreshold: 90, Importance: 50));

            var adv = s.AdvanceAutonomy(new(0, 16, 1));
            var ev = adv.Events.Single(e => e.ActorId == "a");
            Require(ev.Kind == "seek" && ev.Step?.Destination == "north" &&
                    s.ReadAutonomy(new("a")).Actor!.Choice!.Reason == "investigate",
                $"High-valued Investigate lead must beat bestSus in {(withOrder ? "assigned" : "unassigned")} path, got {ev.Kind}->{ev.Step?.Destination} ({s.ReadAutonomy(new("a")).Actor!.Choice!.Reason}).");
        }
    }

    private static void TestHelpSeekingExcludesOccupiedPeerAndDoesNotSpin(string directory)
    {
        string slot = Path.Combine(directory, "sus-help-guards.sim");
        var mf = MakeManifest("sus-hlp", "br2");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 100, 0));
        s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
        foreach (string id in new[] { "a", "p", "c" })
        {
            s.BindActor(new($"hk-{id}", id, "unit", Tags: id is "a" or "p" ? ["occupant"] : []));
            s.AddNeed(new(id, "energy", 20));
            s.EnrollActor(new(id, "hub", 75));
        }
        s.DefineSustainedActivity(new("rest", 1, "hub", IntervalTicks: 2, MinDuration: 4, MaxDuration: 20,
            [new("energy", 10)], RequiredTag: "occupant", StopThreshold: 90, CheckInterval: 2, SafeInterruptInterval: 2));

        // 'c' has a concern targeting 'p' with Delay=1; 'a' has a concern targeting 'c' with Delay=5 while occupied.
        s.SetHelpConcern(new("c", "c-en", 1, 0, 50, 1, "aid", [new("p", "aid", true)], NeedId: "energy", Below: 50));
        s.SetHelpConcern(new("a", "c-watch", 1, 0, 50, 5, "aid", [new("c", "aid", true)], NeedId: "energy", Below: 50));

        // 'a' and 'p' enter sustained occupancy ('c' lacks "occupant" tag so stays free).
        var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
        string occA = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        string occP = s.SustainedActivityStatus(new("p")).Active.Single().OccurrenceId;
        s.ReportSustainedActivity(new(mf.World, "hlp-en-a", "a", occA, "rest", "entered", 0));
        s.ReportSustainedActivity(new(mf.World, "hlp-en-p", "p", occP, "rest", "entered", 0));

        // Legacy help policy actor 'd' at hub
        s.BindActor(new("hk-d", "d", "unit", Tags: []));
        s.AddNeed(new("d", "energy", 80));
        s.EnrollActor(new("d", "hub", 75));
        s.SetHelpPolicy(new("d", 1, 0, 50, "energy", 90, 1, "aid", [new("p", "aid", true)]));

        // Advance to tick 2 -> neither 'c' nor 'd' can select occupied 'p', AND occupied 'a' must not spin every tick!
        long turnsA0 = s.ReadAutonomy(new("a")).Actor!.Turns;
        var adv2 = s.AdvanceAutonomy(new(2, 16, 2));
        Require(s.ReadHelpIntent(new("c")) == null && s.ReadHelpIntent(new("d")) == null,
            "HelpSeeking must never emit a HelpIntent targeting a sustained-occupied peer.");

        // Advance occupied 'a' through ticks 3..5 while c-watch is watching/noListener: must not wake every tick!
        var adv5 = s.AdvanceAutonomy(new(5, 16, 3));
        long turnsA5 = s.ReadAutonomy(new("a")).Actor!.Turns;
        Require(adv5.CaughtUp && adv5.Events.All(e => e.ActorId != "a") && turnsA5 == turnsA0 &&
                s.ReadAutonomy(new("a")).Actor!.Due > 5,
            $"Occupied actor with active help concern must not spin on m.Due = tick + 1 (turns {turnsA0}->{turnsA5}, due={s.ReadAutonomy(new("a")).Actor!.Due}).");
    }

    private static void TestActiveHazardDoesNotThrashSustainedStart(string directory)
    {
        string slot = Path.Combine(directory, "sus-hz-nothrash.sim");
        var mf = MakeManifest("sus-hz-nt", "br2");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 100, 0));
        s.SetupAutonomy(new([
            new("exposed", [], []),
            new("bunker", [], []) { Sheltered = true }
        ], Execution: "host"));
        s.BindActor(new("hk-a1", "a1", "unit"));
        s.BindActor(new("hk-a2", "a2", "unit"));
        s.AddNeed(new("a1", "energy", 10)); // BestSustainedCandidate score = 8100 > HazardScore(10)=2000
        s.AddNeed(new("a2", "energy", 10));
        s.EnrollActor(new("a1", "exposed", 75));
        s.EnrollActor(new("a2", "bunker", 75));
        s.DefineSustainedActivity(new("restExp", 1, "exposed", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20, [new("energy", 10)]));
        s.DefineSustainedActivity(new("restBnk", 1, "bunker", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20, [new("energy", 10)]));
        s.ReportHazard(new("hz-low", "global", 10, "storm", 0, 20, 1, "wx"));

        var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
        Require(adv0.Events.All(e => !(e.ActorId == "a1" && e.Kind == "sustainedStart")),
            "Unsheltered hazardous site must NOT emit sustainedStart even when sustained score > hazard score.");
        Require(s.SustainedActivityStatus(new("a1")).Active.Length == 0,
            "a1 must not enter an unsheltered hazardous sustained activity.");

        var st2 = adv0.Events.Single(e => e.ActorId == "a2");
        Require(st2.Kind == "sustainedStart" && st2.SiteId == "bunker",
            $"Sheltered site under global hazard should start cleanly, got {st2.Kind}.");
        string occ2 = s.SustainedActivityStatus(new("a2")).Active.Single().OccurrenceId;
        var en2 = s.ReportSustainedActivity(new(mf.World, "hz-bnk-en", "a2", occ2, "restBnk", "entered", 0, SafeInterrupt: true));
        Require(en2.State == "occupied" && en2.Decision == "continue", $"Sheltered sustained must continue, got {en2}.");
    }

    private static void TestSameTickBlockedExitSymmetry(string directory)
    {
        string slot = Path.Combine(directory, "sus-blk-exit.sim");
        var mf = MakeManifest("sus-blk-ex", "br2");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineNeed(new("duty", 100, 0));
        s.DefineResource(new("slot", 10));
        s.DefineAction(new("patrol", 1, "slot", 1, 1, [new("duty", 20)]));
        s.SupplyTarget(new("post", "slot", 5, 1));
        s.SetupAutonomy(new([
            new("shop", ["bay"], []),
            new("bay", ["shop"], ["post"])
        ], Execution: "host", Retention: 200));
        s.BindActor(new("hk-a", "a", "unit"));
        s.AddNeed(new("a", "energy", 30)); // < Threshold 75 => wants = true
        s.AddNeed(new("a", "duty", 80));
        s.EnrollActor(new("a", "shop", 75));

        // Walk shop -> bay once so bay is known, then return or keep walkBlocked at shop
        // Actually set bay already in Commitment -> actor walks toward unexplored bay at tick 0 -> walk arrives/blocked at tick 1!
        s.SetCommitment(new("a", "g-patrol", "ops", 1, "patrol", 0, 30, Importance: 80, TargetId: "post"));
        var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
        var explore = adv0.Events.Single(e => e.ActorId == "a" && e.Kind == "explore").Step!;
        var await1 = s.AdvanceAutonomy(new(1, 16, 2));
        Require(await1.Events.Any(e => e.Kind == "awaiting" && e.Step?.Token == explore.Token), "Expected awaiting explore.");

        // Define sustained activity at shop, then fail walk to bay at tick 1!
        s.DefineSustainedActivity(new("rest", 1, "shop", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
            [new("energy", 20)], StopThreshold: 95, SafeInterruptInterval: 2, Importance: 50, SafeToInterruptBeforeMin: true));
        s.RespondAutonomy(new("a", explore.Token, false));

        // At tick 1, LastResult == blocked(Destination: "bay", Tick: 1) -> BuildPlanningKnown strips "bay" from shop exits.
        // Neither bay nor explore is reachable at tick 1 -> Think starts rest at shop!
        var adv1 = s.AdvanceAutonomy(new(1, 16, 3));
        Require(adv1.Events.Single().Kind == "sustainedStart",
            $"Expected sustainedStart at shop after blocked walk on tick 1, got {adv1.Events.Single().Kind}.");
        string occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
        var enDec = s.ReportSustainedActivity(new(mf.World, "blk-ex-en", "a", occId, "rest", "entered", 1, SafeInterrupt: true));
        Require(enDec.State == "occupied" && enDec.Decision == "continue" && enDec.PendingReleaseReason == null,
            $"Same-tick blocked exit must agree between Think and entered report (zero thrash), got {enDec}.");
    }

    private static void TestLongElapsedRestoreAboveMaxCost(string directory)
    {
        string slot = Path.Combine(directory, "sus-long-rel.sim");
        var mf = MakeManifest("sus-long", "br2");
        string occId;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
            s.BindActor(new("hk-a", "a", "unit"));
            s.AddNeed(new("a", "energy", 20));
            s.EnrollActor(new("a", "hub", 75));
            s.DefineSustainedActivity(new("rest", 1, "hub", IntervalTicks: 2, MinDuration: 2, MaxDuration: 10, [new("energy", 10)]));

            s.AdvanceAutonomy(new(0, 16, 1));
            occId = s.SustainedActivityStatus(new("a")).Active.Single().OccurrenceId;
            s.ReportSustainedActivity(new(mf.World, "lng-en", "a", occId, "rest", "entered", 0));

            const int longElapsed = 1_000_005; // > MaxCost (1_000_000)
            s.AdvanceAutonomy(new(longElapsed, 16, 2));
            var rel = s.ReportSustainedActivity(new(mf.World, "lng-rel", "a", occId, "rest", "released", longElapsed, Elapsed: longElapsed));
            Require(rel.State == "released" && rel.ObservedElapsed == longElapsed && rel.CreditedIntervals == 5,
                $"Long elapsed release mismatch: {rel}.");
            s.Save();
        }

        using var re = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
        var hist = re.SustainedActivityStatus(new() { IncludeHistory = true }).History!.Single();
        Require(hist.OccurrenceId == occId && hist.ObservedElapsed == 1_000_005 && hist.CreditedIntervals == 5,
            $"Long elapsed checkpoint reload mismatch: {hist}.");
    }

    private static void TestShortageClaimRespectsSustainedScore(string directory)
    {
        string slot = Path.Combine(directory, "sus-short-floor.sim");
        var mf = MakeManifest("sus-sh-fl", "br2");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 100, 0, Weight: 2));
        s.DefineResource(new("slot", 10));
        s.SupplyTarget(new("bench", "slot", 5, 1));
        s.SetupAutonomy(new([new("shop", [], ["bench"])], Execution: "host"));
        s.BindActor(new("hk-a", "a", "unit"));
        s.BindActor(new("hk-ops", "ops", "unit"));
        s.AddNeed(new("a", "energy", 10)); // rest score = 2 * 90^2 = 16200
        s.EnrollActor(new("a", "shop", 75));

        s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1, Resource: "slot", Units: 1)]));
        // Shortage Importance=20 => score 2000 < bestSus 16200!
        s.PostShortageOrder(new("tkt-low", "so-low", "sub-low", 1, "raw", "p", 1, "done", "shop", "ops", 100, Importance: 20));
        s.DefineSustainedActivity(new("rest", 1, "shop", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
            [new("energy", 30)], StopThreshold: 95, Importance: 50));

        var adv0 = s.AdvanceAutonomy(new(0, 16, 1));
        Require(adv0.Events.Single().Kind == "sustainedStart",
            $"Expected sustainedStart over lower-scoring open shortage, got {adv0.Events.Single().Kind}.");
        var tkt = s.ShortageStatus(new("tkt-low")).Tickets.Single();
        Require(tkt.Status == "open" && tkt.Claimant == null,
            $"Higher-scoring sustained recovery must NOT claim lower-scoring shortage ticket, got {tkt.Status} by {tkt.Claimant}.");
    }

    private static int ReadBehaviorLevelCheck(EngineSession s) =>
        s.ReadBehavior(new("w")).Levels!.Single(l => l.NeedId == "energy").Level;

    public static void Check(string directory)
    {
        Directory.CreateDirectory(directory);
        TestOptOutParity(directory);
        TestTwoAgentsDifferentDepletion(directory);
        TestDeniedPausedClockAndMissingPlace(directory);
        TestSaveReplayObligationCustodyAndReleaseLock(directory, null);
        TestSaveReplayObligationCustodyAndReleaseLock(directory, "br2");
        TestSparseVsFrequentParity(directory);
        TestMixedAndTamperRejections(directory);
        TestHazardAndReleaseBlockedStickyFreeze(directory);
        TestNoThrashAcrossBlockedCompetitorsAndStopThreshold(directory);
        TestRuleUpgradeAndBindActorTagRevocation(directory);
        TestCustodyAndRetirementBlocks(directory);
        TestObligationSymmetryNoThrash(directory);
        TestCooperationExcludesSustainedOccupant(directory);
        TestDirectReleaseStickyHazardAndDepletion(directory);
        TestInvestigateLeadBeatsSustainedInAssignedAndUnassigned(directory);
        TestHelpSeekingExcludesOccupiedPeerAndDoesNotSpin(directory);
        TestActiveHazardDoesNotThrashSustainedStart(directory);
        TestSameTickBlockedExitSymmetry(directory);
        TestLongElapsedRestoreAboveMaxCost(directory);
        TestShortageClaimRespectsSustainedScore(directory);
        Console.WriteLine("PASS: #213 sustained activities, differential depletion, paused/denied/missing guards, sparse/frequent parity, custody preservation, reload/replay, and tamper rejection.");
    }
}
