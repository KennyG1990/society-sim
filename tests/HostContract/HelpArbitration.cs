#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class HelpArbitrationContract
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
                throw new Exception($"Wrong exception text '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest MakeManifest(string world = "help-arb") =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]);

    private static void TamperConcernsAndExpectReject(HostManifest manifest, string slot, Action<JsonArray> mutate)
    {
        byte[] original = File.ReadAllBytes(slot);
        try
        {
            int nl = Array.IndexOf(original, (byte)'\n');
            Require(nl > 0, "Invalid checkpoint header.");
            string header = Encoding.UTF8.GetString(original, 0, nl + 1);
            byte[] body = original[(nl + 1 + 32)..];
            string jsonText;
            bool compressed = header != "SocietySim.Host/1\n";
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
            var minds = root["behavior"]!["autonomy"]!["minds"]!.AsArray();
            JsonArray? target = null;
            foreach (var node in minds)
            {
                if (node?["helpConcerns"] is JsonArray arr)
                {
                    target = arr;
                    break;
                }
            }
            Require(target != null, "Expected helpConcerns array in checkpoint.");
            mutate(target!);

            byte[] nextPayload;
            if (!compressed)
                nextPayload = Encoding.UTF8.GetBytes(root.ToJsonString());
            else
            {
                using var ms = new MemoryStream();
                using (var br = new BrotliStream(ms, CompressionMode.Compress, leaveOpen: true))
                    br.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
                nextPayload = ms.ToArray();
            }
            byte[] digest = SHA256.HashData(nextPayload);
            byte[] framed = new byte[nl + 1 + 32 + nextPayload.Length];
            Encoding.UTF8.GetBytes(header, framed.AsSpan(0, nl + 1));
            digest.CopyTo(framed, nl + 1);
            nextPayload.CopyTo(framed, nl + 1 + 32);
            File.WriteAllBytes(slot, framed);

            Reject<Exception>(() =>
            {
                using var _ = EngineSession.Connect(manifest, slot);
            });
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    public static void Check(string directory)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("helpArbitration", out var arbCap) && arbCap.Module == "behavior" && arbCap.Version == 1,
            "Missing helpArbitration capability v1.");
        Require(caps.TryGetValue("help", out var helpCap) && helpCap.Version == 1,
            "Legacy help capability version must remain 1.");

        // 1. Registration-order independence (#188 repro) & reopen stability
        HelpIntent? firstRunIntent = null;
        HelpIntent? reverseRunIntent;
        string slotFwd = Path.Combine(directory, "help-arb-fwd.sim");
        string slotRev = Path.Combine(directory, "help-arb-rev.sim");
        for (int order = 0; order < 2; order++)
        {
            string slot = order == 0 ? slotFwd : slotRev;
            var manifest = MakeManifest("arb-order");
            HelpIntent? intent;
            using (var s = EngineSession.Connect(manifest, slot))
            {
                s.DefineNeed(new("charge", 100, 0));
                s.DefineNeed(new("water", 100, 0));
                s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
                s.BindActor(new("hk-a", "a", "unit", Capabilities: ["witness"]));
                s.BindActor(new("hk-b", "b", "peer", Capabilities: ["witness"]));
                s.AddNeed(new("a", "charge", 5));
                s.AddNeed(new("a", "water", 25));
                s.AddNeed(new("b", "charge", 100));
                s.AddNeed(new("b", "water", 100));
                s.EnrollActor(new("a", "bay"));
                s.EnrollActor(new("b", "bay"));

                var cCharge = new HelpConcern("a", "c-charge", 1, 0, 50, 2, "power",
                    [new("b", "power", true)], NeedId: "charge", Below: 40);
                var cWater = new HelpConcern("a", "c-water", 1, 0, 50, 2, "hydration",
                    [new("b", "hydration", true)], NeedId: "water", Below: 40);

                if (order == 0)
                {
                    Require(s.SetHelpConcern(cCharge) && s.SetHelpConcern(cWater), "Expected fwd concern registration.");
                    Require(!s.SetHelpConcern(cCharge), "Expected idempotent concern replay.");
                }
                else
                {
                    Require(s.SetHelpConcern(cWater) && s.SetHelpConcern(cCharge), "Expected rev concern registration.");
                }

                s.AdvanceAutonomy(new(2, 64, 1));
                intent = s.ReadHelpIntent(new("a"));
                Require(intent != null && intent.Outcome == "power" && intent.Reason == "need" && intent.Urgency == 87,
                    $"Expected charge power intent at tick 2 (got {intent}).");
                s.AdvanceAutonomy(new(3, 64, 2));
                Require(s.ReadHelpIntent(new("a")) == intent, "Expected identical intent at tick 3.");
                s.Save();
            }
            using (var s = EngineSession.Connect(manifest, slot))
            {
                var reopened = s.ReadHelpIntent(new("a"));
                Require(reopened == intent, "Expected intent preserved across save/reopen.");
                var concerns = s.ReadAutonomy(new("a")).Actor!.HelpConcerns!;
                Require(concerns.Length == 2 && concerns[0].State == "pending" && concerns[1].State == "watching",
                    "Expected two independent concerns after reopen.");
            }
            if (order == 0) firstRunIntent = intent;
            else
            {
                reverseRunIntent = intent;
                Require(firstRunIntent == reverseRunIntent,
                    "Reversed registration order produced different help choice.");
            }
        }

        // 2. Time-pressure (decay & deadline), trust, and wait-duration tie-breaks
        {
            string slot = Path.Combine(directory, "help-arb-priority.sim");
            var manifest = MakeManifest("arb-priority");
            using var s = EngineSession.Connect(manifest, slot);
            s.DefineNeed(new("steady", 100, 0));
            s.DefineNeed(new("fast", 100, 5));
            s.SetupAutonomy(new([new("pad", [], [])], Execution: "host"));
            s.BindActor(new("hk-u", "u", "unit", Capabilities: ["witness"]));
            s.BindActor(new("hk-p", "p", "peer", Capabilities: ["witness"]));
            s.AddNeed(new("u", "steady", 20));
            s.AddNeed(new("u", "fast", 20));
            s.AddNeed(new("p", "steady", 100));
            s.AddNeed(new("p", "fast", 100));
            s.EnrollActor(new("u", "pad"));
            s.EnrollActor(new("p", "pad"));

            s.SetHelpConcern(new("u", "z-steady", 1, 0, 50, 2, "steady-aid",
                [new("p", "steady-aid", true)], NeedId: "steady", Below: 40));
            s.SetHelpConcern(new("u", "a-fast", 1, 0, 50, 2, "fast-aid",
                [new("p", "fast-aid", true)], NeedId: "fast", Below: 40));

            s.AdvanceAutonomy(new(2, 64, 1));
            var decayPick = s.ReadHelpIntent(new("u"));
            Require(decayPick is { Outcome: "fast-aid", Reason: "need" } && decayPick.Urgency > 50,
                $"Expected decaying need to beat zero-decay equal deficit (got {decayPick}).");

            // 2B: tight-deadline blockedOrder beats mild need
            string slotDeadline = Path.Combine(directory, "help-arb-deadline.sim");
            using (var sd = EngineSession.Connect(MakeManifest("arb-deadline"), slotDeadline))
            {
                sd.DefineNeed(new("water", 100, 0));
                sd.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
                sd.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1)]));
                sd.BindActor(new("hk-u", "u", "unit", Capabilities: ["witness"]));
                sd.BindActor(new("hk-p", "p", "peer", Capabilities: ["witness"]));
                sd.AddNeed(new("u", "water", 25));
                sd.AddNeed(new("p", "water", 100));
                sd.EnrollActor(new("u", "bay"));
                sd.EnrollActor(new("p", "bay"));
                sd.OpenOrder(new("ord-rush", "u", "sub-rush", 1, "raw", "p", 1, "done", "bay", "ops", Deadline: 8, Importance: 90));
                sd.ReportFacility(new("u", "bay", "ops", 1, 0, Access: false, Accepting: false, Tools: []));
                sd.SetHelpConcern(new("u", "a-water", 1, 0, 50, 2, "drink", [new("p", "drink", true)], NeedId: "water", Below: 40));
                sd.SetHelpConcern(new("u", "z-rush", 1, 0, 50, 2, "clear", [new("p", "clear", true)], OrderId: "ord-rush"));
                sd.AdvanceAutonomy(new(2, 64, 1));
                var rushPick = sd.ReadHelpIntent(new("u"));
                Require(rushPick is { Reason: "blockedOrder", Outcome: "clear" },
                    $"Expected tight-deadline blockedOrder to beat mild water need (got {rushPick}).");
            }

            // 2C: trust tie-break and wait-duration tie-break on equal urgency
            string slotTies = Path.Combine(directory, "help-arb-ties.sim");
            using (var st = EngineSession.Connect(MakeManifest("arb-ties"), slotTies))
            {
                st.DefineNeed(new("water", 100, 0));
                st.DefineNeed(new("rest", 100, 0));
                st.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                foreach (var who in new[] { "u", "p1", "p2" })
                {
                    st.BindActor(new($"hk-{who}", who, "unit", Capabilities: ["witness"]));
                    st.AddNeed(new(who, "water", who == "u" ? 20 : 100));
                    st.AddNeed(new(who, "rest", who == "u" ? 20 : 100));
                    st.EnrollActor(new(who, "hub"));
                }
                // Lower trust in p2 via broken promise
                st.RecordSocial(new("pr-1", 0, "p2", "promise", Other: "u"));
                st.RecordSocial(new("br-1", 0, "p2", "broken", Other: "u", Reference: "pr-1"));
                st.SetHelpConcern(new("u", "a-lowtrust", 1, 0, 50, 2, "rest-aid",
                    [new("p2", "rest-aid", true)], MinimumTrust: 10, NeedId: "rest", Below: 40));
                st.SetHelpConcern(new("u", "z-trusted", 1, 0, 50, 2, "water-aid",
                    [new("p1", "water-aid", true)], MinimumTrust: 10, NeedId: "water", Below: 40));
                st.AdvanceAutonomy(new(2, 64, 1));
                var trustPick = st.ReadHelpIntent(new("u"));
                Require(trustPick is { Outcome: "water-aid", Recipient: "p1" },
                    $"Expected higher-trust listener concern to win equal-urgency tie (got {trustPick}).");

                // Higher trust peer wins, acknowledge it, and confirm lower-trust peer concern surfaces next
                Require(st.RespondHelp(new("u", trustPick!.EpisodeId, trustPick.Revision, "p1", 2, "delivered")),
                    "Expected delivered for trustPick.");
                Require(st.RespondHelp(new("u", trustPick.EpisodeId, trustPick.Revision, "p1", 2, "acknowledged")),
                    "Expected acknowledged for trustPick.");
                st.AdvanceAutonomy(new(3, 64, 2));
                var nextLowTrust = st.ReadHelpIntent(new("u"));
                Require(nextLowTrust is { Outcome: "rest-aid", Recipient: "p2" },
                    $"Expected secondary concern with p2 to surface after primary acknowledged (got {nextLowTrust}).");
            }
            string slotWait = Path.Combine(directory, "help-arb-wait.sim");
            using (var sw = EngineSession.Connect(MakeManifest("arb-wait"), slotWait))
            {
                sw.DefineNeed(new("water", 100, 0));
                sw.DefineNeed(new("rest", 100, 0));
                sw.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                foreach (var who in new[] { "u", "p" })
                {
                    sw.BindActor(new($"hk-{who}", who, "unit", Capabilities: ["witness"]));
                    sw.AddNeed(new(who, "water", who == "u" ? 20 : 100));
                    sw.AddNeed(new(who, "rest", who == "u" ? 100 : 100));
                    sw.EnrollActor(new(who, "hub"));
                }
                sw.SetHelpConcern(new("u", "z-early", 1, 0, 50, 3, "water-aid", [new("p", "water-aid", true)], NeedId: "water", Below: 40));
                sw.AdvanceAutonomy(new(1, 64, 1)); // z-early started waiting at tick 0 (Due wake 1)
                sw.ReportNeedDelta(new("arb-wait", "nd-r", "u", "rest", -80, 1, "host", "tire"));
                sw.SetHelpConcern(new("u", "a-late", 1, 1, 50, 2, "rest-aid", [new("p", "rest-aid", true)], NeedId: "rest", Below: 40));
                sw.AdvanceAutonomy(new(3, 64, 2));
                var waitPick = sw.ReadHelpIntent(new("u"));
                Require(waitPick is { Outcome: "water-aid" },
                    $"Expected longer-waiting concern z-early (Since=0) to beat a-late (Since=1) on equal urgency & trust (got {waitPick}).");
            }
        }

        // 3. Independent resolution, acknowledgement retention, cooldown expiry, and duplicate receipt immunity
        {
            string slot = Path.Combine(directory, "help-arb-lifecycle.sim");
            var manifest = MakeManifest("arb-lifecycle");
            HelpIntent? chargeSig;
            HelpIntent? waterSig;
            HelpReceipt dupReceipt;
            using (var s = EngineSession.Connect(manifest, slot))
            {
                s.DefineNeed(new("charge", 100, 0));
                s.DefineNeed(new("water", 100, 0));
                s.SetupAutonomy(new([new("camp", [], [])], Execution: "host"));
                s.BindActor(new("hk-a", "a", "unit", Capabilities: ["witness"]));
                s.BindActor(new("hk-b", "b", "peer", Capabilities: ["witness"]));
                s.AddNeed(new("a", "charge", 5));
                s.AddNeed(new("a", "water", 25));
                s.AddNeed(new("b", "charge", 100));
                s.AddNeed(new("b", "water", 100));
                s.EnrollActor(new("a", "camp"));
                s.EnrollActor(new("b", "camp"));

                s.SetHelpConcern(new("a", "c-charge", 1, 0, 50, 2, "power",
                    [new("b", "power", true)], NeedId: "charge", Below: 40, Cooldown: 4));
                s.SetHelpConcern(new("a", "c-water", 1, 0, 50, 2, "hydration",
                    [new("b", "hydration", true)], NeedId: "water", Below: 40, Cooldown: 4));

                s.AdvanceAutonomy(new(2, 64, 1));
                chargeSig = s.ReadHelpIntent(new("a"));
                Require(chargeSig is { Outcome: "power" }, "Expected charge first.");
                var deliv = new HelpReceipt("a", chargeSig!.EpisodeId, chargeSig.Revision, chargeSig.Recipient, 2, "delivered");
                dupReceipt = new HelpReceipt("a", chargeSig.EpisodeId, chargeSig.Revision, chargeSig.Recipient, 2, "acknowledged");
                Require(s.RespondHelp(deliv), "Expected delivered receipt.");
                Require(s.RespondHelp(dupReceipt), "Expected acknowledged receipt.");
                Require(!s.RespondHelp(dupReceipt), "Duplicate acknowledged receipt must be inert.");
                Reject<ArgumentException>(() => s.RespondHelp(deliv), "Stale");

                s.AdvanceAutonomy(new(3, 64, 2));
                waterSig = s.ReadHelpIntent(new("a"));
                Require(waterSig is { Outcome: "hydration" } && waterSig.EpisodeId != chargeSig.EpisodeId,
                    $"Expected secondary water concern to surface after primary acknowledged (got {waterSig}).");
                s.Save();
            }
            using (var s = EngineSession.Connect(manifest, slot))
            {
                Require(!s.RespondHelp(dupReceipt), "Duplicate receipt after reopen must remain inert.");
                var concerns = s.ReadAutonomy(new("a")).Actor!.HelpConcerns!;
                Require(concerns[0] is { State: "acknowledged", CooldownUntil: 6 }, "Expected charge cooldown retained.");
                Require(concerns[1] is { State: "pending" } && concerns[1].Signal == waterSig, "Expected water still pending.");

                // Resolve ONLY water -> charge waits for cooldown (tick 6), then starts fresh episode
                s.ReportNeedDelta(new("arb-lifecycle", "nd-w", "a", "water", 50, 3, "host", "drink"));
                s.AdvanceAutonomy(new(4, 64, 3));
                Require(s.ReadHelpIntent(new("a")) == null, "Expected silence after water resolved during charge cooldown.");
                concerns = s.ReadAutonomy(new("a")).Actor!.HelpConcerns!;
                Require(concerns[1].State == "resolved" && concerns[0].State == "acknowledged",
                    "Only water should resolve.");

                s.AdvanceAutonomy(new(6, 64, 4));
                var freshCharge = s.ReadHelpIntent(new("a"));
                Require(freshCharge != null && freshCharge.Outcome == "power" &&
                    freshCharge.EpisodeId != chargeSig.EpisodeId,
                    "Expected fresh charge episode after cooldown expired.");
                concerns = s.ReadAutonomy(new("a")).Actor!.HelpConcerns!;
                Require(concerns[0].Sequence == 2, $"Expected Sequence 2 after cooldown renewal (got {concerns[0].Sequence}).");
            }
        }

        // 4. Maintenance unit: energy + blocked order clearance WITHOUT invented physiological need, privacy, repair & transfer
        {
            string slot = Path.Combine(directory, "help-arb-maint.sim");
            var manifest = MakeManifest("arb-maint");
            using (var s = EngineSession.Connect(manifest, slot))
            {
                s.DefineNeed(new("energy", 100, 0));
                s.DefineResource(new("coolant", 10));
                s.SetupAutonomy(new(
                [
                    new("bay", ["vault-secret"], ["tank-a"]),
                    new("vault-secret", ["bay"], [])
                ], Execution: "host"));
                s.DefineProcedure(new("repair", 1,
                [
                    new("step-fix", "broken", "fixed", 1, Resource: "coolant", Units: 1)
                ]));
                s.BindActor(new("hk-bot", "bot", "maintenance", Capabilities: ["witness"]));
                s.BindActor(new("hk-tech", "tech", "peer", Capabilities: ["witness"]));
                s.AddNeed(new("bot", "energy", 100)); // zero physiological deficit!
                s.AddNeed(new("tech", "energy", 100));
                s.EnrollActor(new("bot", "bay"));
                s.EnrollActor(new("tech", "bay"));

                s.OpenOrder(new("ord-secret-9", "bot", "core-secret-id", 1, "broken", "repair", 1, "fixed",
                    "vault-secret", "ops", 15, Importance: 90));
                s.ReportFacility(new("bot", "bay", "ops", 1, 0, Access: false, Accepting: false, Tools: []));

                s.SetHelpConcern(new("bot", "c-clear", 1, 0, 50, 2, "clearance",
                    [new("tech", "clearance", true)], OrderId: "ord-secret-9") { Blockers = ["access"] });

                // Even with 100/100 energy, bot wakes and surfaces blockedOrder with no synthetic need!
                s.AdvanceAutonomy(new(2, 64, 1));
                var sig = s.ReadHelpIntent(new("bot"));
                Require(sig is { Reason: "blockedOrder", Outcome: "clearance", Recipient: "tech", Urgency: 68 },
                    $"Expected blockedOrder intent with urgency 68 (got {sig}).");
                string serializedSig = JsonSerializer.Serialize(sig);
                Require(!serializedSig.Contains("ord-secret-9") && !serializedSig.Contains("vault-secret") &&
                    !serializedSig.Contains("core-secret-id"),
                    "HelpIntent leaked internal orderId, destination, or subjectId!");

                var copy = s.ReadAutonomy(new("bot")).Actor!.HelpConcerns!;
                copy[0].Policy.Blockers![0] = "tampered";
                Require(s.ReadAutonomy(new("bot")).Actor!.HelpConcerns![0].Policy.Blockers![0] == "access",
                    "ReadAutonomy returned mutable Blockers array.");

                // Repairing facility access suppresses signal and rejects stale delivery receipt immediately
                s.ReportFacility(new("bot", "bay", "ops", 2, 2, Access: true, Accepting: false, Tools: []));
                s.SupplyTarget(new("tank-a", "coolant", 2, 1));
                s.AdvanceAutonomy(new(2, 64, 1)); // idempotent advance batch replay noop; poll directly:
                Require(s.ReadHelpIntent(new("bot")) == null, "Expected repaired facility to suppress blockedOrder signal.");
                Reject<ArgumentException>(() => s.RespondHelp(new("bot", sig!.EpisodeId, sig.Revision, "tech", 2, "delivered")));

                // Advance -> order proceeds or resolves; check concern resolved cleanly, then test TransferOrder -> withdrawn
                s.AdvanceAutonomy(new(3, 64, 2));
                var cs = s.ReadAutonomy(new("bot")).Actor!.HelpConcerns!.Single();
                Require(cs.State == "resolved", $"Expected resolved after blocker cleared (got {cs.State}).");
                s.Save();
            }

            // Fresh slot testing TransferOrder immediately withdrawing order concern
            string slotTx = Path.Combine(directory, "help-arb-tx.sim");
            using (var s = EngineSession.Connect(manifest, slotTx))
            {
                s.DefineNeed(new("energy", 100, 0));
                s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
                s.DefineProcedure(new("task", 1, [new("op", "raw", "done", 1)]));
                s.BindActor(new("hk-bot", "bot", "maintenance", Capabilities: ["witness"]));
                s.BindActor(new("hk-b2", "bot2", "maintenance", Capabilities: ["witness"]));
                s.BindActor(new("hk-tech", "tech", "peer", Capabilities: ["witness"]));
                foreach (var id in new[] { "bot", "bot2", "tech" })
                {
                    s.AddNeed(new(id, "energy", 100));
                    s.EnrollActor(new(id, "bay"));
                }
                s.OpenOrder(new("ord-tx", "bot", "subj-tx", 1, "raw", "task", 1, "done", "bay", "ops", 20, Importance: 80));
                s.ReportFacility(new("bot", "bay", "ops", 1, 0, Access: false, Accepting: false, Tools: []));
                s.SetHelpConcern(new("bot", "c-ord", 1, 0, 50, 2, "clearance",
                    [new("tech", "clearance", true)], OrderId: "ord-tx"));
                s.AdvanceAutonomy(new(2, 64, 1));
                var sig = s.ReadHelpIntent(new("bot"));
                Require(sig is { Reason: "blockedOrder" }, "Expected blockedOrder before transfer.");
                Require(s.TransferOrder(new("ord-tx", "bot", "bot2", "ops", 1)), "Expected transfer.");
                Require(s.ReadHelpIntent(new("bot")) == null, "Expected transferred order concern suppressed.");
                Reject<ArgumentException>(() => s.RespondHelp(new("bot", sig!.EpisodeId, sig.Revision, "tech", 2, "delivered")));
                Require(s.ReadAutonomy(new("bot")).Actor!.HelpConcerns!.Single().State == "withdrawn",
                    "Expected transferred order concern withdrawn.");
            }

            // Route passage repair & ReturnOrder resolution
            string slotRoute = Path.Combine(directory, "help-arb-route.sim");
            using (var s = EngineSession.Connect(manifest, slotRoute))
            {
                s.DefineNeed(new("energy", 100, 0));
                s.SetupAutonomy(new(
                [
                    new("bay", ["goal"], []),
                    new("goal", ["bay"], [])
                ], Execution: "host"));
                s.DefineProcedure(new("task", 1, [new("op", "raw", "done", 1)]));
                s.BindActor(new("hk-bot", "bot", "maintenance", Capabilities: ["witness"]));
                s.BindActor(new("hk-tech", "tech", "peer", Capabilities: ["witness"]));
                foreach (var id in new[] { "bot", "tech" })
                {
                    s.AddNeed(new(id, "energy", 100));
                    s.EnrollActor(new(id, "bay"));
                }
                s.SetPassage(new("bay", "goal", Open: false, Revision: 1));
                s.OpenOrder(new("ord-rt", "bot", "subj-rt", 1, "raw", "task", 1, "done", "goal", "ops", 30, Importance: 80));
                s.ReportFacility(new("bot", "bay", "ops", 1, 0, Access: true, Accepting: false, Tools: []));
                s.ReportFacility(new("bot", "goal", "ops", 1, 0, Access: true, Accepting: true, Tools: []));
                s.SetHelpConcern(new("bot", "c-route", 1, 0, 50, 2, "open-gate",
                    [new("tech", "open-gate", true)], OrderId: "ord-rt"));
                s.AdvanceAutonomy(new(2, 64, 1));
                var routeSig = s.ReadHelpIntent(new("bot"));
                Require(routeSig is { Reason: "blockedOrder", Outcome: "open-gate" }, "Expected route-blocked order intent.");
                s.SetPassage(new("bay", "goal", Open: true, Revision: 2));
                Require(s.ReadHelpIntent(new("bot")) == null, "Opening blocked passage must suppress signal immediately.");
                Reject<ArgumentException>(() => s.RespondHelp(new("bot", routeSig!.EpisodeId, routeSig.Revision, "tech", 2, "delivered")));

                // ReturnOrder immediately transitions active order concern to resolved
                s.SetPassage(new("bay", "goal", Open: false, Revision: 3));
                s.AdvanceAutonomy(new(4, 64, 2));
                Require(s.ReadHelpIntent(new("bot")) is { Reason: "blockedOrder" }, "Expected blockedOrder again when passage closed.");
                Require(s.ReturnOrder(new("ord-rt", "bot", "ops", 0, "bay", "subj-rt", 1, "raw")), "Expected ReturnOrder.");
                Require(s.ReadHelpIntent(new("bot")) == null &&
                    s.ReadAutonomy(new("bot")).Actor!.HelpConcerns!.Single().State == "resolved",
                    "ReturnOrder must resolve order concern immediately.");
            }
        }

        // 5. Animal: water + standalone missed commitment with NO invented need, external reach revocation/disconnect & self-remedy
        {
            string slot = Path.Combine(directory, "help-arb-animal.sim");
            var manifest = MakeManifest("arb-animal");
            HelpIntent? expectedFallback = null;
            using (var s = EngineSession.Connect(manifest, slot))
            {
                s.DefineNeed(new("water", 100, 0));
                s.DefineResource(new("grain", 10));
                s.DefineAction(new("graze", 1, "grain", 1, 1, [new("water", 5)]));
                s.SetupAutonomy(new([new("pasture", [], ["trough"])], Execution: "host"));
                s.BindActor(new("hk-calf", "calf", "animal", Capabilities: ["witness"]));
                s.BindActor(new("hk-mate", "mate", "animal", Capabilities: ["witness"]));
                s.BindActor(new("hk-keeper", "keeper", "operator"));
                s.AddNeed(new("calf", "water", 20));
                s.AddNeed(new("mate", "water", 100));
                s.EnrollActor(new("calf", "pasture"));
                s.EnrollActor(new("mate", "pasture"));

                s.SetCommitment(new("calf", "herd-duty", "keeper", 1, "graze", Start: 0, End: 2, Importance: 95, Urgency: 90));
                // Lower importance concern for water vs missedDuty
                s.SetHelpConcern(new("calf", "c-water", 1, 0, 50, 2, "drink",
                    [new("mate", "drink", true)], NeedId: "water", Below: 40));
                s.SetHelpConcern(new("calf", "c-herd", 1, 0, 50, 2, "assist",
                    [
                        new("keeper", "assist", true) { IdentityRevision = 1 },
                        new("mate", "assist", true)
                    ],
                    GoalId: "herd-duty"));

                s.ReportReach(new("arb-animal", "calf", "keeper", IdentityRevision: 1, Revision: 1, Tick: 0, Until: 20,
                    SiteId: "pasture", Outcome: "assist", Available: true, Permitted: true));

                // Miss herd-duty (End=2); at tick 4 delay=2 completes for missedDuty (importance 95 -> high urgency ~85 > water 50)
                s.AdvanceAutonomy(new(4, 64, 1));
                var sig = s.ReadHelpIntent(new("calf"));
                Require(sig is { Reason: "missedDuty", Outcome: "assist", Recipient: "keeper" },
                    $"Expected external keeper missedDuty intent (got {sig}).");

                // Revoke keeper permission -> immediately suppressed and receipt rejected; fallback to mate on next advance!
                s.ReportReach(new("arb-animal", "calf", "keeper", IdentityRevision: 1, Revision: 2, Tick: 4, Until: 20,
                    SiteId: "pasture", Outcome: "assist", Available: true, Permitted: false));
                Require(s.ReadHelpIntent(new("calf")) == null, "Expected revoked external listener suppressed.");
                Reject<ArgumentException>(() => s.RespondHelp(new("calf", sig!.EpisodeId, sig.Revision, "keeper", 4, "delivered")));
                s.AdvanceAutonomy(new(5, 64, 2));
                var fallback = s.ReadHelpIntent(new("calf"));
                Require(fallback is { Reason: "missedDuty", Recipient: "mate" } && fallback.EpisodeId != sig!.EpisodeId,
                    $"Expected fresh-episode fallback to co-located mate after keeper revoked (got {fallback}).");
                expectedFallback = fallback;

                // Reopen to verify persistence after keeper revocation
                s.Save();
            }
            using (var s = EngineSession.Connect(manifest, slot))
            {
                var reopenedFallback = s.ReadHelpIntent(new("calf"));
                Require(reopenedFallback == expectedFallback,
                    $"Expected reopened fallback intent preserved (got {reopenedFallback}).");
            }

            // External DisconnectAdapter test (keeper only contact -> DisconnectAdapter immediately suppresses & rejects RespondHelp)
            string slotDisc = Path.Combine(directory, "help-arb-disc.sim");
            using (var s = EngineSession.Connect(MakeManifest("arb-disc"), slotDisc))
            {
                s.DefineNeed(new("water", 100, 0));
                s.SetupAutonomy(new([new("pasture", [], [])], Execution: "host"));
                s.BindActor(new("hk-calf", "calf", "animal", Capabilities: ["witness"]));
                s.BindActor(new("hk-keeper", "keeper", "operator"));
                s.AddNeed(new("calf", "water", 10));
                s.EnrollActor(new("calf", "pasture"));
                s.SetHelpConcern(new("calf", "c-ext", 1, 0, 40, 2, "assist",
                    [new("keeper", "assist", true) { IdentityRevision = 1 }], NeedId: "water", Below: 40));
                s.ReportReach(new("arb-disc", "calf", "keeper", 1, 1, 0, 20, "pasture", "assist", true, true));
                s.AdvanceAutonomy(new(2, 64, 1));
                var extSig = s.ReadHelpIntent(new("calf"));
                Require(extSig is { Recipient: "keeper" }, "Expected external keeper signal.");
                s.DisconnectAdapter();
                Require(s.ReadHelpIntent(new("calf")) == null, "DisconnectAdapter must clear external reach immediately.");
                Reject<ArgumentException>(() => s.RespondHelp(new("calf", extSig!.EpisodeId, extSig.Revision, "keeper", 2, "delivered")));
            }

            // Fresh standalone missed-commitment + periodic self-remedy test
            string slotRem = Path.Combine(directory, "help-arb-remedy.sim");
            using (var s = EngineSession.Connect(manifest, slotRem))
            {
                s.DefineNeed(new("water", 100, 0));
                s.DefineResource(new("salt", 10));
                s.DefineAction(new("lick", 1, "salt", 1, 1, [new("water", 5)]));
                s.SetupAutonomy(new([new("pen", [], ["salt-post"])], Execution: "host"));
                s.BindActor(new("hk-a", "a", "animal", Capabilities: ["witness"]));
                s.BindActor(new("hk-m", "m", "animal", Capabilities: ["witness"]));
                s.AddNeed(new("a", "water", 100));
                s.AddNeed(new("m", "water", 100));
                s.EnrollActor(new("a", "pen"));
                s.EnrollActor(new("m", "pen"));

                s.SetCommitment(new("a", "daily-lick", "keeper", 1, "lick", Start: 0, End: 2, Importance: 80, Period: 10));
                s.SetHelpConcern(new("a", "c-lick", 1, 0, 50, 1, "care", [new("m", "care", true)], GoalId: "daily-lick"));
                s.AdvanceAutonomy(new(3, 64, 1));
                var sig = s.ReadHelpIntent(new("a"));
                Require(sig is { Reason: "missedDuty", Outcome: "care" }, "Expected missedDuty without invented need.");

                // Add stock in next periodic window [10..12] -> at tick 10 missed=false & local remedy -> suppressed
                s.SupplyTarget(new("salt-post", "salt", 2, 1));
                s.AdvanceAutonomy(new(10, 64, 2));
                Require(s.ReadHelpIntent(new("a")) == null, "Expected self-remedy / new window to suppress missedDuty.");
            }
        }

        // 6. Exclusivity, validation rejects, defensive copy isolation & checkpoint tamper rejection
        {
            string slot = Path.Combine(directory, "help-arb-guard.sim");
            var manifest = MakeManifest("arb-guard");
            using (var s = EngineSession.Connect(manifest, slot))
            {
                s.DefineNeed(new("energy", 100, 0));
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1)]));
                s.BindActor(new("hk-a", "a", "unit", Capabilities: ["witness"]));
                s.BindActor(new("hk-b", "b", "peer", Capabilities: ["witness"]));
                s.BindActor(new("hk-c", "c", "unit", Capabilities: ["witness"]));
                foreach (var id in new[] { "a", "b", "c" })
                {
                    s.AddNeed(new(id, "energy", 20));
                    s.EnrollActor(new(id, "hub"));
                }
                s.OpenOrder(new("ord-1", "a", "sub-1", 1, "raw", "p", 1, "done", "hub", "ops", 30));

                // Reject mixing modes
                Reject<ArgumentException>(() => s.SetHelpConcern(new("a", "bad1", 1, 0, 10, 1, "out",
                    [new("b", "out", true)], NeedId: "energy", Below: 40, OrderId: "ord-1")));
                Reject<ArgumentException>(() => s.SetHelpConcern(new("a", "bad2", 1, 0, 10, 1, "out",
                    [new("b", "out", true)])));
                Reject<ArgumentException>(() => s.SetHelpConcern(new("a", "bad3", 1, 0, 10, 1, "out",
                    [new("b", "out", true)], NeedId: "energy", Below: 40) { Blockers = ["access"] }));
                Reject<ArgumentException>(() => s.SetHelpConcern(new("a", "bad4", 1, 0, 10, 1, "out",
                    [new("b", "out", true)], OrderId: "ord-1") { Blockers = [] }));

                // Legacy policy rejects SetHelpConcern on actor 'c', and SetHelpConcern rejects SetHelpPolicy on 'a'
                s.SetHelpPolicy(new("c", 1, 0, 10, "energy", 40, 1, "power", [new("b", "power", true)]));
                Reject<ArgumentException>(() => s.SetHelpConcern(new("c", "c1", 1, 0, 10, 1, "power",
                    [new("b", "power", true)], NeedId: "energy", Below: 40)));

                for (int i = 0; i < 16; i++)
                    Require(s.SetHelpConcern(new("a", $"k{i:D2}", 1, 0, 30, 2, "power",
                        [new("b", "power", true)], NeedId: "energy", Below: 40)), $"Expected concern {i}.");
                Reject<ArgumentException>(() => s.SetHelpConcern(new("a", "k16", 1, 0, 30, 2, "power",
                    [new("b", "power", true)], NeedId: "energy", Below: 40)));
                Reject<ArgumentException>(() => s.SetHelpPolicy(new("a", 1, 0, 10, "energy", 40, 1, "power",
                    [new("b", "power", true)])));

                // Defensive copy isolation
                var copy = s.ReadAutonomy(new("a")).Actor!.HelpConcerns!;
                copy[0].Policy.Contacts[0] = new("c", "other", false);
                Require(s.ReadAutonomy(new("a")).Actor!.HelpConcerns![0].Policy.Contacts[0].ActorId == "b",
                    "ReadAutonomy returned mutable Contacts array.");

                s.AdvanceAutonomy(new(2, 64, 1));
                s.Save();
            }

            TamperConcernsAndExpectReject(manifest, slot, arr => arr[0]!["state"] = "acknowledged");
            TamperConcernsAndExpectReject(manifest, slot, arr => arr[1]!["state"] = "pending");
            TamperConcernsAndExpectReject(manifest, slot, arr =>
            {
                var tmp = arr[0]!.DeepClone();
                arr[0] = arr[1]!.DeepClone();
                arr[1] = tmp;
            });
        }

        // 7. Finding 1 & Finding 4: Dual NeedId+GoalId transition (missedDuty -> need), preemption across recipients, Revision >= 2, cooldowns & tie-breaks
        {
            // 7A: Dual NeedId+GoalId where fulfilling periodic window clears missedDuty while need < below still holds
            string slotDual = Path.Combine(directory, "help-arb-dual.sim");
            var manifestDual = MakeManifest("arb-dual");
            using (var s = EngineSession.Connect(manifestDual, slotDual))
            {
                s.DefineNeed(new("water", 100, 0));
                s.DefineNeed(new("charge", 100, 0));
                s.DefineResource(new("sip-res", 10));
                s.DefineAction(new("sip", 1, "sip-res", 1, 1, [new("water", 5)]));
                s.SetupAutonomy(new([new("hub", [], ["cup"])], Execution: "host"));
                foreach (var who in new[] { "a", "p" })
                {
                    s.BindActor(new($"hk-{who}", who, "unit", Capabilities: ["witness"]));
                    s.AddNeed(new(who, "water", who == "a" ? 20 : 100));
                    s.AddNeed(new(who, "charge", who == "a" ? 30 : 100));
                    s.EnrollActor(new(who, "hub"));
                }
                s.SetCommitment(new("a", "daily-drink", "ops", 1, "sip", Start: 0, End: 2, Importance: 50, Period: 10));
                s.SetHelpConcern(new("a", "c-need-duty", 1, 0, 50, 2, "hydration", [new("p", "hydration", true)],
                    NeedId: "water", Below: 40, GoalId: "daily-drink"));
                s.SetHelpConcern(new("a", "c-low", 1, 0, 50, 2, "power", [new("p", "power", true)],
                    NeedId: "charge", Below: 40));

                s.AdvanceAutonomy(new(2, 64, 1));
                var s1 = s.ReadHelpIntent(new("a"));
                Require(s1 is { Reason: "missedDuty", Outcome: "hydration" },
                    $"Expected missedDuty while daily-drink missed (got {s1}).");

                // Add stock at tick 2 -> window [10..12) opens at tick 10, sip completes at tick 11 (+5 water -> 25 < 40), fulfilling daily-drink
                s.SupplyTarget(new("cup", "sip-res", 2, 1));
                s.AdvanceAutonomy(new(11, 64, 2));
                var stepSip = s.ReadAutonomy(new("a")).Actor!.Step!;
                s.RespondAutonomy(new("a", stepSip.Token, true));
                s.AdvanceAutonomy(new(11, 64, 3));
                var s2 = s.ReadHelpIntent(new("a"));
                Require(s2 != null && s2.Reason == "need" && s2.Outcome == "hydration" && s2.EpisodeId != s1!.EpisodeId,
                    $"Expected dual concern to rotate cleanly to fresh 'need' episode after duty fulfilled (got {s2}).");
                Require(s.RespondHelp(new("a", s2!.EpisodeId, s2.Revision, "p", 11, "delivered")), "Expected delivery of rotated signal.");
                Require(s.RespondHelp(new("a", s2.EpisodeId, s2.Revision, "p", 11, "acknowledged")), "Expected ack.");
                s.AdvanceAutonomy(new(12, 64, 4));
                var sLow = s.ReadHelpIntent(new("a"));
                Require(sLow is { Outcome: "power", Reason: "need" }, $"Expected c-low to surface without starvation (got {sLow}).");
            }

            // 7B: Declined cooldown expiry -> fresh episode, plus preemption across recipients & Revision >= 2 checks
            string slotDecl = Path.Combine(directory, "help-arb-decl.sim");
            using (var s = EngineSession.Connect(MakeManifest("arb-decl"), slotDecl))
            {
                s.DefineNeed(new("charge", 100, 0));
                s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
                foreach (var who in new[] { "a", "b" })
                {
                    s.BindActor(new($"hk-{who}", who, "unit", Capabilities: ["witness"]));
                    s.AddNeed(new(who, "charge", who == "a" ? 5 : 100));
                    s.EnrollActor(new(who, "bay"));
                }
                s.SetHelpConcern(new("a", "c-2", 1, 0, 50, 1, "power",
                    [new("b", "power", true)], NeedId: "charge", Below: 40, Cooldown: 3));
                s.AdvanceAutonomy(new(1, 64, 1));
                var sigDecl1 = s.ReadHelpIntent(new("a"));
                Require(sigDecl1 is { Outcome: "power", Recipient: "b" }, "Expected initial c-2 signal.");
                Require(s.RespondHelp(new("a", sigDecl1!.EpisodeId, sigDecl1.Revision, "b", 1, "declined")), "Expected declined.");
                s.AdvanceAutonomy(new(3, 64, 2)); // inside CooldownUntil = 1 + 3 = 4
                Require(s.ReadHelpIntent(new("a")) == null &&
                    s.ReadAutonomy(new("a")).Actor!.HelpConcerns!.Single() is { State: "declined", CooldownUntil: 4 },
                    "Expected silence while declined cooldown active.");
                s.AdvanceAutonomy(new(4, 64, 3));
                var sigDecl2 = s.ReadHelpIntent(new("a"));
                Require(sigDecl2 != null && sigDecl2.EpisodeId != sigDecl1.EpisodeId &&
                    s.ReadAutonomy(new("a")).Actor!.HelpConcerns!.Single().Sequence == 2,
                    "Expected declined cooldown expiry to launch fresh Sequence=2 episode.");
            }

            string slot41 = Path.Combine(directory, "help-arb-41.sim");
            using (var s = EngineSession.Connect(MakeManifest("arb-41"), slot41))
            {
                s.DefineNeed(new("water", 100, 0));
                s.DefineNeed(new("charge", 100, 0));
                s.DefineNeed(new("stamina", 100, 0));
                s.DefineResource(new("task-res", 10));
                s.DefineAction(new("work-b", 1, "task-res", 1, 3, [new("stamina", 10)]));
                s.SetupAutonomy(new([new("bay", [], ["bench"])], Execution: "host"));
                foreach (var who in new[] { "a", "b", "c" })
                {
                    s.BindActor(new($"hk-{who}", who, "unit", Capabilities: ["witness"]));
                    s.AddNeed(new(who, "water", who == "a" ? 25 : 100));
                    s.AddNeed(new(who, "charge", 100));
                    s.AddNeed(new(who, "stamina", 100));
                    s.EnrollActor(new(who, "bay"));
                }
                s.SetHelpConcern(new("a", "c-1", 1, 0, 50, 1, "hydration",
                    [new("b", "hydration", true), new("c", "hydration", true)], NeedId: "water", Below: 40));
                s.AdvanceAutonomy(new(1, 64, 1));
                var sig1 = s.ReadHelpIntent(new("a"));
                Require(sig1 is { Recipient: "b" }, "Expected c-1 pending to b.");

                // Preempt c-1 by c-2 (Cooldown=10), leave c-1 completely untouched!
                s.ReportNeedDelta(new("arb-41", "d-chg", "a", "charge", -95, 1, "host", "drain"));
                s.SetHelpConcern(new("a", "c-2", 1, 1, 50, 1, "power", [new("c", "power", true)],
                    NeedId: "charge", Below: 40, Cooldown: 10));
                s.AdvanceAutonomy(new(2, 64, 2));
                var sig2 = s.ReadHelpIntent(new("a"));
                Require(sig2 is { Outcome: "power", Recipient: "c" }, "Expected c-2 to preempt c-1.");
                // Deliver & ack c-2, reduce c-2 Cooldown at Rev 2 (clamping CooldownUntil 12 -> 7), make b busy so c-1 switches to c with FRESH EpisodeId!
                Require(s.RespondHelp(new("a", sig2!.EpisodeId, sig2.Revision, "c", 2, "delivered")), "Deliver c-2.");
                Require(s.RespondHelp(new("a", sig2.EpisodeId, sig2.Revision, "c", 2, "acknowledged")), "Ack c-2.");
                Require(s.SetHelpConcern(new("a", "c-2", 2, 2, 50, 1, "power", [new("c", "power", true)],
                    NeedId: "charge", Below: 40, Cooldown: 5)), "Rev 2 cooldown clamp failed.");
                var cs2 = s.ReadAutonomy(new("a")).Actor!.HelpConcerns!;
                Require(cs2[0].Policy.Revision == 1 && cs2[1].Policy.Revision == 2 && cs2[1].CooldownUntil == 7,
                    "Expected independent rev 1 / rev 2 and clamped CooldownUntil=7.");

                // Make b busy at tick 2..5 with work-b (stamina only, no self-remedy for a's water)
                s.SupplyTarget(new("bench", "task-res", 1, 1));
                s.ReportNeedDelta(new("arb-41", "b-tire", "b", "stamina", -80, 2, "host", "drain"));
                s.AdvanceAutonomy(new(3, 64, 3));
                var sig1Fallback = s.ReadHelpIntent(new("a"));
                Require(sig1Fallback is { Recipient: "c", Outcome: "hydration" } && sig1Fallback.EpisodeId != sig1!.EpisodeId,
                    $"Expected c-1 to use fresh EpisodeId when surfacing to c after preemption (got {sig1Fallback}).");

                // Test deferred -> Rev 2 retry -> deferred cooldown expiry -> Rev 3 Cooldown=0 on acknowledged -> Rev 3 Active=false withdrawal
                Require(s.RespondHelp(new("a", sig1Fallback!.EpisodeId, sig1Fallback.Revision, "c", 3, "deferred")), "Defer c-1.");
                s.SetHelpConcern(new("a", "c-1", 2, 3, 50, 1, "hydration",
                    [new("c", "hydration", true)], NeedId: "water", Below: 40, Cooldown: 2));
                s.AdvanceAutonomy(new(4, 64, 4));
                var sig1Retry = s.ReadHelpIntent(new("a"));
                Require(sig1Retry is { Revision: 2, Recipient: "c" }, "Expected c-1 retry at rev 2.");
                Require(s.RespondHelp(new("a", sig1Retry!.EpisodeId, sig1Retry.Revision, "c", 4, "deferred")), "Defer c-1 rev 2.");
                s.AdvanceAutonomy(new(5, 64, 5));
                Require(s.ReadHelpIntent(new("a")) == null &&
                    s.ReadAutonomy(new("a")).Actor!.HelpConcerns![0] is { State: "deferred", CooldownUntil: 6 },
                    "Expected silence during deferred cooldown (CooldownUntil=6).");
                s.AdvanceAutonomy(new(6, 64, 6));
                var sig1AfterDefer = s.ReadHelpIntent(new("a"));
                Require(sig1AfterDefer != null && sig1AfterDefer.EpisodeId != sig1Retry.EpisodeId,
                    "Expected fresh EpisodeId after deferred cooldown expired.");
                Require(s.SetHelpConcern(new("a", "c-2", 3, 6, 50, 1, "power", [new("c", "power", true)],
                    NeedId: "charge", Below: 40, Cooldown: 0)), "Clearing cooldown while acknowledged failed.");
                Require(s.ReadAutonomy(new("a")).Actor!.HelpConcerns![1].CooldownUntil == null, "Expected CooldownUntil cleared when Cooldown=0.");
                Require(s.SetHelpConcern(new("a", "c-1", 3, 6, 50, 1, "hydration",
                    [new("c", "hydration", true)], NeedId: "water", Below: 40, Active: false)), "Withdraw c-1.");
                Require(s.ReadHelpIntent(new("a")) == null && s.ReadAutonomy(new("a")).Actor!.HelpConcerns![0].State == "withdrawn",
                    "Expected c-1 withdrawn cleanly.");
                s.Save();
            }
            using (var s = EngineSession.Connect(MakeManifest("arb-41"), slot41))
            {
                var concerns = s.ReadAutonomy(new("a")).Actor!.HelpConcerns!;
                Require(concerns[0].State == "withdrawn" && concerns[1].State == "acknowledged" && concerns[1].CooldownUntil == null,
                    "Expected withdrawn & acknowledged Cooldown=0 state persisted cleanly across reopen.");
            }

            // Equal-urgency tie-breaks: reversed registration order & Reason priority (need < missedDuty < blockedOrder)
            for (int ord = 0; ord < 2; ord++)
            {
                string slotTie = Path.Combine(directory, $"help-arb-eq-{ord}.sim");
                using var s = EngineSession.Connect(MakeManifest("arb-eq"), slotTie);
                s.DefineNeed(new("n1", 100, 0));
                s.DefineNeed(new("n2", 100, 0));
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                foreach (var who in new[] { "a", "b" })
                {
                    s.BindActor(new($"hk-{who}", who, "unit", Capabilities: ["witness"]));
                    s.AddNeed(new(who, "n1", who == "a" ? 20 : 100));
                    s.AddNeed(new(who, "n2", who == "a" ? 20 : 100));
                    s.EnrollActor(new(who, "hub"));
                }
                var cA = new HelpConcern("a", "a-concern", 1, 0, 50, 1, "out-a", [new("b", "out-a", true)], NeedId: "n1", Below: 40);
                var cZ = new HelpConcern("a", "z-concern", 1, 0, 50, 1, "out-z", [new("b", "out-z", true)], NeedId: "n2", Below: 40);
                if (ord == 0) { s.SetHelpConcern(cA); s.SetHelpConcern(cZ); }
                else { s.SetHelpConcern(cZ); s.SetHelpConcern(cA); }
                s.AdvanceAutonomy(new(1, 64, 1));
                Require(s.ReadHelpIntent(new("a")) is { Outcome: "out-a" }, "Equal-urgency reversed registration must pick a-concern deterministically.");
            }

            // Reason tie-break: need (urgency 70) beats blockedOrder (urgency 70) at equal trust and wait
            string slotReasonClean = Path.Combine(directory, "help-arb-reason-clean.sim");
            using (var s = EngineSession.Connect(MakeManifest("arb-reason-clean"), slotReasonClean))
            {
                s.DefineNeed(new("n", 100, 0));
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1)]));
                foreach (var who in new[] { "a", "b" })
                {
                    s.BindActor(new($"hk-{who}", who, "unit", Capabilities: ["witness"]));
                    s.AddNeed(new(who, "n", who == "a" ? 12 : 100)); // urgency = 70
                    s.EnrollActor(new(who, "hub"));
                }
                s.OpenOrder(new("ord-r", "a", "sub-r", 1, "raw", "p", 1, "done", "hub", "ops", Deadline: 5, Importance: 60)); // urgency at tick 2: 36 + (20-3)*2 = 70
                s.ReportFacility(new("a", "hub", "ops", 1, 0, Access: false, Accepting: false, Tools: []));
                s.SetHelpConcern(new("a", "a-ord", 1, 0, 50, 2, "ord-out", [new("b", "ord-out", true)], OrderId: "ord-r"));
                s.SetHelpConcern(new("a", "z-need", 1, 0, 50, 2, "need-out", [new("b", "need-out", true)], NeedId: "n", Below: 40));
                s.AdvanceAutonomy(new(2, 64, 1));
                Require(s.ReadHelpIntent(new("a")) is { Reason: "need", Urgency: 70, Outcome: "need-out" },
                    "Expected need to outrank equal-urgency blockedOrder on ReasonOrder despite ConcernId order.");
            }
        }

        // 8. Finding 2: Resolved concern re-triggers before Until (recurring need deficit & recurring order blocker)
        {
            string slotRec = Path.Combine(directory, "help-arb-recur.sim");
            var manifestRec = MakeManifest("arb-recur");
            using (var s = EngineSession.Connect(manifestRec, slotRec))
            {
                s.DefineNeed(new("water", 100, 5));
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1)]));
                s.BindActor(new("hk-a", "a", "unit", Capabilities: ["witness"]));
                s.BindActor(new("hk-b", "b", "peer", Capabilities: ["witness"]));
                s.AddNeed(new("a", "water", 25));
                s.AddNeed(new("b", "water", 100));
                s.EnrollActor(new("a", "hub", Threshold: 10));
                s.EnrollActor(new("b", "hub"));
                s.SetHelpConcern(new("a", "c-water", 1, 0, 50, 1, "hydration",
                    [new("b", "hydration", true)], NeedId: "water", Below: 40));

                s.AdvanceAutonomy(new(1, 64, 1)); // water=20 < 40, Since=0 -> emits Ep1
                var ep1 = s.ReadHelpIntent(new("a"));
                Require(ep1 != null, "Expected initial Ep1.");
                // Raise water to 50 at tick 1 -> resolves at tick 2
                s.ReportNeedDelta(new("arb-recur", "drink1", "a", "water", 30, 1, "host", "refill"));
                s.AdvanceAutonomy(new(2, 64, 2));
                Require(s.ReadAutonomy(new("a")).Actor!.HelpConcerns![0].State == "resolved", "Expected resolved at tick 2.");

                // By tick 5 (50 - 4*5 = 30 < 40), water decays below WatchBelow -> WatchBelow wakes and starts Ep2!
                s.AdvanceAutonomy(new(8, 64, 3));
                var ep2 = s.ReadHelpIntent(new("a"));
                Require(ep2 != null && ep2.EpisodeId != ep1!.EpisodeId &&
                    s.ReadAutonomy(new("a")).Actor!.HelpConcerns![0].Sequence == 2,
                    $"Expected recurring deficit before Until to start Sequence=2 fresh episode (got {ep2}).");
                s.Save();
            }

            // Recurring order blocker before Until (clear access -> finish step 1 -> lose access before step 2)
            string slotRecOrd = Path.Combine(directory, "help-arb-recur-ord.sim");
            using (var s = EngineSession.Connect(MakeManifest("arb-rec-ord"), slotRecOrd))
            {
                s.DefineNeed(new("energy", 100, 0));
                s.SetupAutonomy(new([new("bay", ["dest"], []), new("dest", ["bay"], [])], Execution: "host"));
                s.DefineProcedure(new("p", 1,
                [
                    new("op1", "raw", "mid", 1),
                    new("op2", "mid", "done", 1)
                ]));
                foreach (var who in new[] { "a", "b" })
                {
                    s.BindActor(new($"hk-{who}", who, "unit", Capabilities: ["witness"]));
                    s.AddNeed(new(who, "energy", 100));
                    s.EnrollActor(new(who, "bay"));
                }
                s.OpenOrder(new("ord-rec", "a", "sub-rec", 1, "raw", "p", 1, "done", "dest", "ops", 40, Importance: 80));
                s.ReportFacility(new("a", "bay", "ops", 1, 0, Access: false, Accepting: false, Tools: []));
                s.SetHelpConcern(new("a", "c-ord", 1, 0, 50, 1, "clear", [new("b", "clear", true)], OrderId: "ord-rec") { Blockers = ["access"] });
                s.AdvanceAutonomy(new(1, 64, 1));
                var ep1 = s.ReadHelpIntent(new("a"));
                Require(ep1 is { Reason: "blockedOrder" }, "Expected initial blockedOrder.");
                // Access opens -> starts op1 -> confirm step 1 at tick 2 -> c-ord is resolved
                s.ReportFacility(new("a", "bay", "ops", 2, 1, Access: true, Accepting: false, Tools: []));
                s.AdvanceAutonomy(new(2, 64, 2));
                var stepOp1 = s.ReadAutonomy(new("a")).Actor!.Step!;
                s.RespondAutonomy(new("a", stepOp1.Token, true) { Work = new("ord-rec", "sub-rec", 1, "mid", "bay", "ops") });
                Require(s.ReadAutonomy(new("a")).Actor!.HelpConcerns![0].State == "resolved", "Expected order concern resolved when access granted.");
                // Access closes again at tick 2 before op2 -> re-triggers Sequence=2 fresh EpisodeId by tick 4
                s.ReportFacility(new("a", "bay", "ops", 3, 2, Access: false, Accepting: false, Tools: []));
                s.AdvanceAutonomy(new(4, 64, 3));
                var ep2 = s.ReadHelpIntent(new("a"));
                Require(ep2 is { Reason: "blockedOrder" } && ep2.EpisodeId != ep1!.EpisodeId &&
                    s.ReadAutonomy(new("a")).Actor!.HelpConcerns![0].Sequence == 2,
                    $"Expected recurring order blocker to start Sequence=2 episode (got {ep2}).");
            }
        }

        // 9. Finding 3: Shortage custody loss (ReleaseShortageOrder, RefreshShortagePool timeout, RetireActor) & opt-out JSON parity
        {
            string slotSh = Path.Combine(directory, "help-arb-shortage.sim");
            var manifestSh = MakeManifest("arb-shortage");
            using (var s = EngineSession.Connect(manifestSh, slotSh))
            {
                s.DefineNeed(new("energy", 100, 0));
                s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
                s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 1)]));
                foreach (var who in new[] { "a", "b", "u1", "opt" })
                {
                    s.BindActor(new($"hk-{who}", who, "unit",
                        Tags: who == "b" ? ["tech"] : null, Capabilities: ["witness"]));
                    s.AddNeed(new(who, "energy", 100));
                    s.EnrollActor(new(who, "bay"));
                }
                s.PostShortageOrder(new("t-rel", "so-rel", "sub-rel", 1, "raw", "p", 1, "done", "bay", "ops", 40, Importance: 80));
                s.ClaimShortageOrder(new("t-rel", "a", "ops", 1, 0));
                s.ReportFacility(new("a", "bay", "ops", 1, 0, Access: false, Accepting: false, Tools: []));
                s.SetHelpConcern(new("a", "c-sh", 1, 0, 50, 1, "clear", [new("b", "clear", true)], OrderId: "so-rel"));
                s.AdvanceAutonomy(new(1, 64, 1));
                var shSig = s.ReadHelpIntent(new("a"));
                Require(shSig is { Reason: "blockedOrder" }, "Expected shortage order blockedOrder.");

                // ReleaseShortageOrder immediately withdraws order concern and rejects stale receipt & prevents episode reuse on re-claim
                Require(s.ReleaseShortageOrder(new("t-rel", "a", "ops", 2, 1, "yield")), "Expected ReleaseShortageOrder.");
                Require(s.ReadHelpIntent(new("a")) == null &&
                    s.ReadAutonomy(new("a")).Actor!.HelpConcerns!.Single().State == "withdrawn",
                    "ReleaseShortageOrder must withdraw order concern immediately.");
                Reject<ArgumentException>(() => s.RespondHelp(new("a", shSig!.EpisodeId, shSig.Revision, "b", 1, "delivered")));
                Require(s.ClaimShortageOrder(new("t-rel", "a", "ops", 3, 1)), "Expected re-claim without timeout.");
                Require(s.ReadHelpIntent(new("a")) == null &&
                    s.ReadAutonomy(new("a")).Actor!.HelpConcerns!.Single().State == "withdrawn",
                    "Re-claiming released shortage order must never revive pre-release concern episode.");

                // Timeout auto-requeue via RefreshShortagePool + RequeueShortageOnRetire both withdraw concern cleanly
                s.PostShortageOrder(new("t-to", "so-to", "sub-to", 1, "raw", "p", 1, "done", "bay", "ops", 40,
                    RequiredCapability: "tech", ClaimTimeout: 2));
                s.ClaimShortageOrder(new("t-to", "b", "ops", 1, 1));
                s.ReportFacility(new("b", "bay", "ops", 1, 1, Access: false, Accepting: false, Tools: []));
                s.SetHelpConcern(new("b", "c-to", 1, 1, 50, 1, "clear", [new("u1", "clear", true)], OrderId: "so-to"));
                s.AdvanceAutonomy(new(2, 64, 2));
                Require(s.ReadHelpIntent(new("b")) is { Reason: "blockedOrder" }, "Expected b blockedOrder before timeout.");
                s.AdvanceAutonomy(new(3, 64, 3)); // ClaimExpiresAt=3 -> auto-requeue in RefreshShortagePool
                Require(s.ReadHelpIntent(new("b")) == null &&
                    s.ReadAutonomy(new("b")).Actor!.HelpConcerns!.Single().State == "withdrawn",
                    "Shortage timeout requeue must withdraw order concern immediately.");

                s.PostShortageOrder(new("t-ret", "so-ret", "sub-ret", 1, "raw", "p", 1, "done", "bay", "ops", 40));
                s.ClaimShortageOrder(new("t-ret", "u1", "ops", 1, 3));
                s.ReportFacility(new("u1", "bay", "ops", 1, 3, Access: false, Accepting: false, Tools: []));
                s.SetHelpConcern(new("u1", "c-ret", 1, 3, 50, 1, "clear", [new("a", "clear", true)], OrderId: "so-ret"));
                s.AdvanceAutonomy(new(4, 64, 4));
                Require(s.ReadHelpIntent(new("u1")) is { Reason: "blockedOrder" }, "Expected u1 blockedOrder before retire.");
                Require(s.RetireActor(new(manifestSh.World, "loss-u1", "u1", 1, 0, 4, "retired")), "Expected RetireActor.");
                Require(s.ReadAutonomy(new("u1")).Actor!.HelpConcerns!.Single().State == "withdrawn",
                    "RequeueShortageOnRetire must mark order concern withdrawn.");
                s.Save();
            }
            using (var s = EngineSession.Connect(manifestSh, slotSh))
            {
                Require(s.ReadAutonomy(new("u1")).Actor!.HelpConcerns!.Single().State == "withdrawn",
                    "Expected shortage withdrawal saved cleanly.");
            }
            // Verify opt-out actor "opt" omits "helpConcerns" entirely under WhenWritingNull
            byte[] rawBytes = File.ReadAllBytes(slotSh);
            int nlIdx = Array.IndexOf(rawBytes, (byte)'\n');
            string hdr = Encoding.UTF8.GetString(rawBytes, 0, nlIdx + 1);
            byte[] pBytes = rawBytes[(nlIdx + 1 + 32)..];
            string jText = hdr == "SocietySim.Host/1\n" ? Encoding.UTF8.GetString(pBytes) : "";
            Require(jText != "", "Expected uncompressed SocietySim.Host/1 test checkpoint.");
            var optNode = JsonNode.Parse(jText)!["behavior"]!["autonomy"]!["minds"]!.AsArray()
                .Single(m => m!["profile"]!["actorId"]!.GetValue<string>() == "opt")!.AsObject();
            Require(!optNode.ContainsKey("helpConcerns"), "Opt-out actor must omit 'helpConcerns' via WhenWritingNull.");
        }

        Console.WriteLine("PASS: #188 help arbitration order-independence, multi-mode triggers, independent lifecycle, privacy & tamper guards.");
    }
}
