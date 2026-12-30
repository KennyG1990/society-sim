#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class StepControlAndSponsorship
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

    private static List<LifeEvent> AdvanceToTick(EngineSession s, long until, ref long batch, string? sessionId = null, int budget = 32)
    {
        var all = new List<LifeEvent>();
        for (int guard = 0; guard < 32; guard++)
        {
            var res = s.AdvanceAutonomy(new(until, budget, ++batch) { SessionId = sessionId });
            all.AddRange(res.Events);
            if (res.Tick >= until && res.CaughtUp) return all;
        }
        throw new Exception($"AdvanceToTick failed to reach {until}.");
    }

    private static string ExtractJsonPayload(string checkpointPath)
    {
        byte[] raw = File.ReadAllBytes(checkpointPath);
        int nl = Array.IndexOf(raw, (byte)'\n');
        Require(nl > 0, "Invalid checkpoint header.");
        string header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        byte[] body = raw[(nl + 1 + 32)..];
        if (header == "SocietySim.Host/1\n")
            return Encoding.UTF8.GetString(body);

        using var ms = new MemoryStream(body);
        using var br = new BrotliStream(ms, CompressionMode.Decompress);
        using var sr = new StreamReader(br, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private static void WriteTamperedCheckpoint(string path, string? encoding, string sourcePath, Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(ExtractJsonPayload(sourcePath))!.AsObject();
        mutate(root);
        byte[] rawJson = Encoding.UTF8.GetBytes(root.ToJsonString());
        byte[] payload = rawJson;
        if (encoding is "br1" or "br2")
        {
            using var ms = new MemoryStream();
            using (var br = new BrotliStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                br.Write(rawJson, 0, rawJson.Length);
            payload = ms.ToArray();
        }
        byte[] hdr = encoding switch
        {
            "br2" => "SocietySim.Host/E\n"u8.ToArray(),
            "br1" => "SocietySim.Host/B\n"u8.ToArray(),
            _ => "SocietySim.Host/1\n"u8.ToArray()
        };
        byte[] digest = SHA256.HashData(payload);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(hdr);
        fs.Write(digest);
        fs.Write(payload);
    }

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        CheckCapabilitiesAndOptOutParity(root);
        CheckStepAttribution(root);
        CheckRejectionDispositionAndSuppressions(root);
        CheckStepCancellation(root);
        CheckCaravanSponsorship(root);
        Console.WriteLine("PASS: StepControlAndSponsorship (#271/#273) all 5 contract suites verified.");
    }

    private static void CheckCapabilitiesAndOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        foreach (string cap in new[] { "stepAttribution", "rejectionDisposition", "stepCancellation" })
            Require(caps[cap].Module == "behavior" && caps[cap].Version == 1, $"Missing behavior capability {cap}.");
        Require(caps["caravanSponsorship"].Module == "network" && caps["caravanSponsorship"].Version == 1,
            "Missing network caravanSponsorship capability.");

        var byId = ModuleCatalog.Describe().ToDictionary(m => m.Id);
        var beh = byId["behavior"];
        var net = byId["network"];
        Require(beh.StepAttributionVersion == 1 && beh.RejectionDispositionVersion == 1 &&
                beh.StepCancellationVersion == 1 && beh.Operations.Contains("cancelStep"),
            "Incomplete behavior catalog contract for step control.");
        Require(net.CaravanSponsorshipVersion == 1, "Missing network caravanSponsorshipVersion.");

        foreach (string? enc in new string?[] { null, "br2" })
        {
            string label = enc ?? "plain";
            byte[] BuildOptOutBaseline(string path)
            {
                var cfg = new HostManifest(
                    1,
                    $"optout-{label}",
                    ["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
                    ["identity", "behavior", "economy", "commerce", "network"])
                { Judgment = "exact",
                    CheckpointEncoding = enc,
                    Compaction = enc == "br2"
                        ? new CompactionPolicy(1, 1, 1)
                        {
                            RetainHabitatChanges = 1,
                            RetainNeedDeltas = 1,
                            RetainSettledOrders = 1,
                            RetainSettledHazards = 1
                        }
                        : null
                };
                using (var s = EngineSession.Connect(cfg, path))
                {
                    s.BindActor(new("actor-a", "actor-a", "carrier"));
                    s.BindActor(new("lead", "lead", "courier"));
                    s.OpenAccount(new("lead", "coin", 50));
                    s.Trade(new("seed-lot", "stock", "lead", 0, Site: "origin", Good: "timber", Units: 4));

                    s.DefineNeed(new("energy", 100, 1, Weight: 3));
                    s.DefineResource(new("ration", 20));
                    s.DefineAction(new("restock", 1, "ration", 1, 2, [new("energy", 40)], RetryDelay: 2));
                    s.SupplyTarget(new("cache-a", "ration", 5, 1));
                    s.SetupAutonomy(new([
                        new("origin", [], ["cache-a"]),
                        new("outpost", ["origin"], [])
                    ], Execution: "host"));
                    s.AddNeed(new("actor-a", "energy", 50));
                    s.EnrollActor(new("actor-a", "origin", Threshold: 80));

                    s.DefineSettlement(new("ds-1", 0, "origin"));
                    s.DefineSettlement(new("ds-2", 0, "outpost"));
                    s.DefineRoute(new("dr-1", 0, "r-1", "origin", "outpost", 1, 2));

                    var step = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single().Step!;
                    Require(step.Attribution == null, "Opt-out world must not populate Attribution.");
                    s.AdvanceAutonomy(new(step.DueTick, 16, 2));
                    s.RespondAutonomy(new("actor-a", step.Token, false));

                    Require(s.DispatchCaravan(new("dc-1", 2, "car-1", "r-1", "origin", "outpost", "lead",
                        Cargo: [new("seed-lot", "timber", 4)], CoinEscrow: 10, CoinAccount: "lead")),
                        "Baseline caravan dispatch failed.");
                    s.AdvanceAutonomy(new(4, 16, 3));
                    s.ArriveCaravan(new("ac-1", 4, "car-1"));
                    s.Save();
                }
                return File.ReadAllBytes(path);
            }

            string slotA = Path.Combine(root, $"optout-{label}-a.sim");
            string slotB = Path.Combine(root, $"optout-{label}-b.sim");
            byte[] bytesA = BuildOptOutBaseline(slotA);
            byte[] bytesB = BuildOptOutBaseline(slotB);
            Require(bytesA.SequenceEqual(bytesB), $"Opt-out byte parity mismatch on {label}.");

            string json = ExtractJsonPayload(slotA);
            foreach (string forbidden in new[]
            {
                "\"attribution\"", "\"suppressions\"", "\"stepCancellations\"",
                "\"attributeCauses\"", "\"sponsorId\"", "\"disposition\"",
                "\"retryAfterTicks\"", "\"reasonCode\""
            })
            {
                Require(!json.Contains(forbidden, StringComparison.Ordinal),
                    $"Unexpected opt-out field {forbidden} serialized in {label} checkpoint.");
            }
        }
    }

    private static void CheckStepAttribution(string root)
    {
        string slot = Path.Combine(root, "attr.sim");
        var cfg = new HostManifest(
            1,
            "attr-world",
            ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "social", "affect", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["stepAttribution"] = 1 }
        };

        using (var s = EngineSession.Connect(cfg, slot))
        {
            s.BindActor(new("a-need", "a-need", "worker", Capabilities: ["witness"]));
            // Bind "guard" tag on a-goal so only a-goal takes patrol; a-right explores glade first before ConsiderOffer
            s.BindActor(new("a-goal", "a-goal", "worker", Tags: ["guard"]));
            s.BindActor(new("a-right", "a-right", "worker"));
            s.BindActor(new("broker", "broker", "coordinator"));
            s.BindActor(new("custodian", "custodian", "coordinator"));
            s.BindActor(new("a-shelter", "a-shelter", "worker", Capabilities: ["witness"]));
            s.BindActor(new("a-order", "a-order", "worker"));
            s.BindActor(new("a-asset", "a-asset", "worker"));
            s.BindActor(new("a-disc", "a-disc", "worker"));
            s.BindActor(new("a-ret", "a-ret", "worker"));

            s.RegisterActor("a-need");
            s.RegisterActor("a-shelter");

            s.DefineNeed(new("energy", 100, 0, Weight: 4));
            s.DefineNeed(new("focus", 100, 0, Weight: 2));
            s.DefineResource(new("ration", 30));
            s.DefineResource(new("permitRes", 30));
            s.DefineResource(new("toolRes", 30));
            s.DefineResource(new("hobbyRes", 30));

            s.DefineAction(new("eat", 1, "ration", 1, 2, [new("energy", 40)]));
            s.DefineAction(new("patrol", 1, "permitRes", 1, 2, [new("focus", 15)], RequiredTag: "guard") { Family = "duty" });
            s.DefineAction(new("useTool", 1, "toolRes", 1, 2, [new("focus", 25)]) { AgreementOnly = true, Family = "tools" });
            s.DefineAction(new("maintain", 1, "hobbyRes", 1, 2, [new("energy", 15)]) { Discretionary = true });

            s.SupplyTarget(new("bin-need", "ration", 10, 1));
            s.SupplyTarget(new("bin-remote-right", "toolRes", 10, 1));
            s.SupplyTarget(new("bin-goal", "permitRes", 10, 1));
            s.SupplyTarget(new("bin-disc", "hobbyRes", 5, 1));

            s.SetupAutonomy(new([
                new("hub", ["annex"], ["bin-need", "bin-goal"]) { Tags = ["plaza"] },
                new("annex", ["hub"], []),
                new("meadow", ["glade"], []),
                new("glade", ["meadow"], ["bin-remote-right"]),
                new("haven", ["ridge"], ["bin-disc"]) { Sheltered = true },
                new("ridge", ["haven"], [])
            ], Execution: "host")
            {
                AttributeCauses = true
            });
            s.DefineProcedure(new("proc-1", 1,
                [new("step-1", "raw", "done", 2, null, "ration", 1, Effects: [new("energy", -5)])]));

            // Need + Affect + PersonalMemory deduplication and synthetic outcome filtering
            s.AddNeed(new("a-need", "energy", 30));
            s.AddNeed(new("a-need", "focus", 100));
            s.EnrollActor(new("a-need", "hub", Threshold: 80));
            s.Observe(new("ev-dedup", 0, "Alert near hub.", ["a-need"], Site: "hub", Subject: "supply"));
            s.Observe(new("ev-mem-only", 0, "Low reserve reported at annex.", ["a-need"], Site: "hub", Subject: "reserve"));
            s.Observe(new("behavior/synth", 0, "Synthetic outcome should be ignored.", ["a-need"], Site: "hub", Subject: "eat"));
            s.RecordAffect(new("af-1", 0, "a-need", "hardship", "ev-dedup", Site: "hub", Intensity: 3));

            // Commitment Goal
            s.AddNeed(new("a-goal", "energy", 100));
            s.AddNeed(new("a-goal", "focus", 50));
            s.EnrollActor(new("a-goal", "hub", Threshold: 80));
            s.SetCommitment(new("a-goal", "g-patrol", "council", 1, "patrol", 0, 10, 90, "bin-goal"));

            // Linked Right actor: explore glade at tick 0 so glade enters Sightings before ConsiderOffer at tick 2
            s.AddNeed(new("a-right", "energy", 100));
            s.AddNeed(new("a-right", "focus", 70));
            s.EnrollActor(new("a-right", "meadow", Threshold: 80));
            s.AddNeed(new("broker", "energy", 100));
            s.AddNeed(new("broker", "focus", 100));
            s.EnrollActor(new("broker", "meadow", Threshold: 80));

            // Shelter hazard: high severity at ridge for a-shelter -> haven, low severity at hub as secondary cause for a-need
            s.AddNeed(new("a-shelter", "energy", 100));
            s.EnrollActor(new("a-shelter", "ridge", Threshold: 80));
            Require(s.ReportHazard(new("hz-1", "site", 60, "gale", 0, 1, "sensor", SiteIds: ["ridge"], Active: true)),
                "ReportHazard failed.");
            Require(s.ReportHazard(new("hz-low", "site", 1, "haze", 0, 1, "sensor", SiteIds: ["hub"], Active: true)),
                "ReportHazard low failed.");

            // Work order at local facility -> BeginWork (operate)
            s.AddNeed(new("a-order", "energy", 100));
            s.EnrollActor(new("a-order", "hub", Threshold: 80));
            Require(s.OpenOrder(new("ord-1", "a-order", "crate", 1, "raw", "proc-1", 1, "done", "annex", "ops", 20, Importance: 70)),
                "OpenOrder failed.");
            Require(s.ReportFacility(new("a-order", "hub", "ops", 1, 0, true, true, [])),
                "ReportFacility failed.");

            // Immediate BorrowedAsset return at annex (hazard-free site)
            s.AddNeed(new("custodian", "energy", 100));
            s.EnrollActor(new("custodian", "annex", Threshold: 80));
            s.AddNeed(new("a-asset", "energy", 100));
            s.EnrollActor(new("a-asset", "annex", Threshold: 80));
            Require(s.BorrowAsset(new("asset-1", "kit", "custodian", "custodian", "a-asset", "ops", "borrow-1", 0, "annex",
                "good", 0, [new AssetReturnSite("annex")], ["custodian"], Importance: 85)),
                "BorrowAsset failed.");
            Require(s.ReportFacility(new("a-asset", "annex", "ops", 1, 0, true, true, [])),
                "ReportFacility for a-asset failed.");

            // Discretionary selfMaintenance at unsheltered-safe haven where hereSeverity == 0
            s.AddNeed(new("a-disc", "energy", 85));
            s.EnrollActor(new("a-disc", "haven", Threshold: 80)
            {
                Discretionary = new DiscretionaryPolicy(Enabled: true, Cooldown: 1, DwellTicks: 1,
                    SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });

            // Explorer / return actor at hub (no hz-low on haven, explore at tick 0? Give warmth at annex/haven later)
            s.AddNeed(new("a-ret", "energy", 100));
            s.AddNeed(new("a-ret", "focus", 100));
            s.EnrollActor(new("a-ret", "hub", Threshold: 80));

            var adv = s.AdvanceAutonomy(new(0, 32, 1));
            var byActor = adv.Events.ToDictionary(e => e.ActorId, e => e.Step!);

            // Verify Need + Affect + Memory (deduplicated against ev-dedup and excluding behavior/synth)
            var needAttr = byActor["a-need"].Attribution!;
            Require(needAttr.PrimaryKind == "need" && needAttr.PrimaryId == "energy", $"Bad need primary: {needAttr}");
            Require(needAttr.Causes.Length is > 0 and <= 8, "Unexpected cause count.");
            Require(needAttr.Causes[0] is { Kind: "need", ReferenceId: "energy" }, "Primary need cause must be first.");
            Require(needAttr.Causes.Any(c => c is { Kind: "affect", ReferenceId: "ev-dedup" }), "Missing affect cause.");
            Require(!needAttr.Causes.Any(c => c is { Kind: "observation", ReferenceId: "ev-dedup" }),
                "Memory cause duplicated already-included affect evidence.");
            Require(needAttr.Causes.Any(c => c is { Kind: "observation", ReferenceId: "ev-mem-only" }),
                "Missing non-duplicate witness observation cause.");
            Require(!needAttr.Causes.Any(c => c.ReferenceId == "behavior/synth"),
                "Synthetic behavior/ observation leaked into step attribution.");
            Require(needAttr.Causes.Any(c => c is { Kind: "hazard", ReferenceId: "hz-low" }),
                "Active hazard should contribute secondary cause on local step.");

            var goalAttr = byActor["a-goal"].Attribution!;
            Require(goalAttr.PrimaryKind == "goal" && goalAttr.PrimaryId == "g-patrol", $"Bad goal attr: {goalAttr}");

            // At tick 0, a-right has wants=false (focus=100) OR if focus=40 and wants=true it explores annex; let's drop focus=40 BEFORE adv or check below!
            var shelterAttr = byActor["a-shelter"].Attribution!;
            Require(shelterAttr.PrimaryKind == "hazard" && shelterAttr.PrimaryId == "hz-1" &&
                    shelterAttr.Causes.Count(c => c is { Kind: "hazard", ReferenceId: "hz-1" }) == 1,
                $"Bad shelter hazard attr: {shelterAttr}");

            var orderAttr = byActor["a-order"].Attribution!;
            Require(orderAttr.PrimaryKind == "order" && orderAttr.PrimaryId == "ord-1", $"Bad order attr: {orderAttr}");

            var assetAttr = byActor["a-asset"].Attribution!;
            Require(assetAttr.PrimaryKind == "asset" && assetAttr.PrimaryId == "asset-1", $"Bad asset attr: {assetAttr}");

            var discAttr = byActor["a-disc"].Attribution!;
            Require(discAttr.PrimaryKind == "discretionary" && discAttr.PrimaryId == "maintain", $"Bad discretionary attr: {discAttr}");
            Require(!assetAttr.Causes.Any(c => c is { Kind: "hazard", ReferenceId: "hz-1" }),
                $"Asset at hazard-free annex must not receive off-site hz-1: {assetAttr}");
            Require(!discAttr.Causes.Any(c => c is { Kind: "hazard", ReferenceId: "hz-1" }),
                $"Discretionary at sheltered haven must not receive off-site hz-1: {discAttr}");

            s.Save();
        }

        // Verify persistence and TripToken survival across reload + linked right walk + act step + explore/return walk
        using (var s = EngineSession.Connect(cfg, slot))
        {
            var gStep = s.ReadAutonomy(new("a-goal")).Actor!.Step!;
            Require(gStep.Attribution?.PrimaryKind == "goal", "Attribution lost after reload.");
            var expRight = s.ReadAutonomy(new("a-right")).Actor!.Step!;
            Require(expRight.ActionId == null && expRight.Destination == "glade" && expRight.Attribution?.PrimaryKind == "explore",
                $"Expected explore walk to glade for a-right at tick 0, got {expRight.Attribution}");

            long batch = s.ReadAutonomy(new()).Batch;
            AdvanceToTick(s, 1, ref batch);
            s.RespondAutonomy(new("a-right", expRight.Token, true));
            // Advance at tick 1 so a-right runs Look() at glade (recording bin-remote-right in Sightings) and emits "return" walk to meadow
            var retEv = AdvanceToTick(s, 1, ref batch);
            var retHome = retEv.First(e => e.ActorId == "a-right" && e.Kind != "awaiting" && e.Step != null).Step!;
            Require(retHome.ActionId == null && retHome.Purpose == "return" && retHome.Destination == "meadow" &&
                    retHome.Attribution is { PrimaryKind: "return", PrimaryId: "meadow" },
                $"Expected return walk attribution glade->meadow, got {retHome.Attribution}");

            AdvanceToTick(s, retHome.DueTick, ref batch);
            s.RespondAutonomy(new("a-right", retHome.Token, true));

            // Back at meadow at tick 2 with glade/bin-remote-right in sightings and focus=70 < 80 -> ConsiderOffer accepts and emits "right" WALK then "right" ACT
            Require(s.ReportEntitlement(new("attr-world", "ent-tool", "council", 1, 2, 25, true, SiteId: "glade", TargetId: "bin-remote-right")),
                "Entitlement failed.");
            var rightProp = new Proposal("prop-right", 1, "a-right", "broker", "council", 10,
                [new OfferTerm("rightOnly")
                {
                    Rights = [new LinkedRight("r-tool", "ent-tool", 2, 20, false, "useTool", 1, "bin-remote-right", MaxUses: 1)],
                    ValidUntil = 25
                }]);
            Require(s.SubmitOffer(rightProp), "Submit linked right failed.");
            var rightDec = s.ConsiderOffer(new("prop-right", 1, "a-right", "council"));
            Require(rightDec.Decision == "accept" && rightDec.Token != null, $"Expected accept for prop-right, got {rightDec}");
            Require(s.AuthorizeOffer(new("prop-right", 1, "a-right", "council", rightDec.TermId!, rightDec.Token!, true)),
                "Authorize linked right failed.");

            var walkEv = AdvanceToTick(s, 2, ref batch);
            var rightWalk = walkEv.First(e => e.ActorId == "a-right" && e.Kind != "awaiting" && e.Step != null).Step!;
            Require(rightWalk.ActionId == null && rightWalk.Destination == "glade" &&
                    rightWalk.Attribution is { PrimaryKind: "right", PrimaryId: "r-tool" } &&
                    rightWalk.Attribution.Causes.Any(c => c is { Kind: "right", ReferenceId: "prop-right", SubjectId: "r-tool" }),
                $"Expected linked-right walk attribution meadow->glade, got {rightWalk.Attribution}");

            AdvanceToTick(s, rightWalk.DueTick, ref batch);
            s.RespondAutonomy(new("a-right", rightWalk.Token, true));

            var actEv = AdvanceToTick(s, 3, ref batch);
            var rightAct = actEv.First(e => e.ActorId == "a-right" && e.Kind != "awaiting" && e.Step != null).Step!;
            Require(rightAct.ActionId == "useTool" && rightAct.Attribution is { PrimaryKind: "right", PrimaryId: "r-tool" },
                $"Expected linked-right act attribution at glade, got {rightAct.Attribution}");
        }

        // Checkpoint tamper rejections for attribution
        void ExpectReject(string tag, Action<JsonObject> mutate)
        {
            string tampered = Path.Combine(root, $"attr-{tag}.sim");
            WriteTamperedCheckpoint(tampered, null, slot, mutate);
            Reject<InvalidDataException>(() =>
            {
                using var _ = EngineSession.Connect(cfg, tampered);
            });
        }

        ExpectReject("false-optin", r => r["behavior"]!["autonomy"]!["setup"]!.AsObject()["attributeCauses"] = false);
        ExpectReject("attr-without-optin", r =>
        {
            var aut = r["behavior"]!["autonomy"]!.AsObject();
            aut["setup"]!.AsObject().Remove("attributeCauses");
        });
        ExpectReject("bad-kind", r =>
        {
            var mind = r["behavior"]!["autonomy"]!["minds"]!.AsArray()
                .OfType<JsonObject>().First(m => m["profile"]!["actorId"]!.GetValue<string>() == "a-goal");
            mind["step"]!["attribution"]!.AsObject()["primaryKind"] = "unknownKind";
        });
        ExpectReject("dup-cause", r =>
        {
            var mind = r["behavior"]!["autonomy"]!["minds"]!.AsArray()
                .OfType<JsonObject>().First(m => m["profile"]!["actorId"]!.GetValue<string>() == "a-goal");
            var causes = mind["step"]!["attribution"]!["causes"]!.AsArray();
            causes.Add(causes[0]!.DeepClone());
        });
        ExpectReject("future-tick", r =>
        {
            var mind = r["behavior"]!["autonomy"]!["minds"]!.AsArray()
                .OfType<JsonObject>().First(m => m["profile"]!["actorId"]!.GetValue<string>() == "a-goal");
            mind["step"]!["attribution"]!["causes"]![0]!.AsObject()["tick"] = 9999;
        });
        ExpectReject("over-limit", r =>
        {
            var mind = r["behavior"]!["autonomy"]!["minds"]!.AsArray()
                .OfType<JsonObject>().First(m => m["profile"]!["actorId"]!.GetValue<string>() == "a-goal");
            var causes = mind["step"]!["attribution"]!["causes"]!.AsArray();
            for (int i = 0; i < 8; i++)
                causes.Add(new JsonObject { ["kind"] = "observation", ["referenceId"] = $"extra-{i}" });
        });
        ExpectReject("empty-causes", r =>
        {
            var mind = r["behavior"]!["autonomy"]!["minds"]!.AsArray()
                .OfType<JsonObject>().First(m => m["profile"]!["actorId"]!.GetValue<string>() == "a-goal");
            mind["step"]!["attribution"]!.AsObject()["causes"] = new JsonArray();
        });

        CheckExtendedAttributionCases(root);
    }

    private static void CheckExtendedAttributionCases(string root)
    {
        // 1. Directions.Investigate ("goal"), destination-scoped walk hazard (ignoring unrelated high site hazard)
        string slot1 = Path.Combine(root, "attr-ext1.sim");
        var cfg = new HostManifest(1, "attr-ext1", ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "affect", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["stepAttribution"] = 1 }
        };
        using (var s = EngineSession.Connect(cfg, slot1))
        {
            s.BindActor(new("a-inv", "a-inv", "worker"));
            s.BindActor(new("a-hazw", "a-hazw", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 10));
            s.DefineNeed(new("focus", 100, 0, Weight: 2));
            s.DefineResource(new("toolRes", 20));
            s.DefineResource(new("foodRes", 20));
            s.DefineAction(new("craftTool", 1, "toolRes", 1, 2, [new("focus", 30)]));
            s.DefineAction(new("eatFood", 1, "foodRes", 1, 1, [new("energy", 80)]));
            s.SupplyTarget(new("bin-inv", "toolRes", 5, 1));
            s.SupplyTarget(new("bin-food", "foodRes", 5, 1));
            s.SetupAutonomy(new([
                new("hub", ["annex"], []),
                new("annex", ["hub"], ["bin-inv"]),
                new("origin", ["cave"], []),
                new("cave", ["origin"], ["bin-food"]),
                new("volcano", [], [])
            ], Execution: "host") { AttributeCauses = true });

            s.AddNeed(new("a-inv", "energy", 100));
            s.AddNeed(new("a-inv", "focus", 50));
            s.EnrollActor(new("a-inv", "hub", Threshold: 80));
            s.SetCommitment(new("a-inv", "g-inv", "council", 1, "craftTool", 0, 10, 90, "bin-inv"));
            s.ReportDirection(new("a-inv", "g-inv", 1, 1, 0, 10, "annex", "bin-inv", "scout", "reported"));

            s.AddNeed(new("a-hazw", "energy", 100));
            s.AddNeed(new("a-hazw", "focus", 70));
            s.EnrollActor(new("a-hazw", "origin", Threshold: 80));

            long batch = 0;
            var ev0 = AdvanceToTick(s, 0, ref batch);
            var invWalk = ev0.First(e => e.ActorId == "a-inv" && e.Step != null).Step!;
            Require(invWalk.ActionId == null && invWalk.Purpose == "seek" && invWalk.Destination == "annex" &&
                    invWalk.Attribution is { PrimaryKind: "goal", PrimaryId: "g-inv" } &&
                    invWalk.Attribution.Causes[0] is { Kind: "goal", ReferenceId: "g-inv", SubjectId: "investigate" },
                $"Expected investigate walk to attribute committed goal, got {invWalk.Attribution}");

            var exploreCave = ev0.First(e => e.ActorId == "a-hazw" && e.Step != null).Step!;
            AdvanceToTick(s, 1, ref batch);
            s.RespondAutonomy(new("a-hazw", exploreCave.Token, true));
            var retEv = AdvanceToTick(s, 1, ref batch);
            var retOrigin = retEv.First(e => e.ActorId == "a-hazw" && e.Kind != "awaiting" && e.Step != null).Step!;
            AdvanceToTick(s, 2, ref batch);
            s.RespondAutonomy(new("a-hazw", retOrigin.Token, true));

            // Now cave is in Sightings; report lower site hazard on cave and higher unrelated hazard on volcano
            s.ReportNeedDelta(new("attr-ext1", "nd-hw", "a-hazw", "energy", -90, 2, "host", "hunger"));
            s.ReportHazard(new("hz-cave", "site", 20, "smoke", 2, 20, "sensor", SiteIds: ["cave"]));
            s.ReportHazard(new("hz-volc", "site", 80, "lava", 2, 20, "sensor", SiteIds: ["volcano"]));
            var seekCave = AdvanceToTick(s, 2, ref batch).First(e => e.ActorId == "a-hazw" && e.Kind != "awaiting" && e.Step != null).Step!;
            Require(seekCave.Destination == "cave" &&
                    seekCave.Attribution!.Causes.Any(c => c is { Kind: "hazard", ReferenceId: "hz-cave" }) &&
                    !seekCave.Attribution.Causes.Any(c => c is { Kind: "hazard", ReferenceId: "hz-volc" }),
                $"Expected cave walk to attribute destination hz-cave and ignore unrelated hz-volc: {seekCave.Attribution}");
        }

        // 2. shortage, sustained, Purpose == "test" (Trials), and natural <= 8 causes / <= 4 affects caps
        string slot2 = Path.Combine(root, "attr-ext2.sim");
        var cfg2 = new HostManifest(1, "attr-ext2", ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "affect", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["stepAttribution"] = 1 }
        };
        using (var s = EngineSession.Connect(cfg2, slot2))
        {
            s.BindActor(new("a-short", "a-short", "worker", Tags: ["ops"]));
            s.BindActor(new("a-test", "a-test", "worker"));
            s.BindActor(new("a-cap", "a-cap", "worker", Capabilities: ["witness"]));
            s.BindActor(new("a-sus", "a-sus", "worker"));
            s.RegisterActor("a-cap");

            s.DefineNeed(new("energy", 100, 0, Weight: 4));
            s.DefineResource(new("trialRes", 20));
            s.DefineAction(new("mixTrial", 1, "trialRes", 1, 2, [new("energy", 40)]));
            s.SupplyTarget(new("bin-trial", "trialRes", 5, 1));
            s.SupplyTarget(new("bin-short", "trialRes", 5, 1));
            s.SupplyTarget(new("bin-cap", "trialRes", 5, 1));

            s.SetupAutonomy(new([
                new("siteA", [], ["bin-trial"]),
                new("siteB", [], ["bin-short"]),
                new("siteC", [], ["bin-cap"]),
                new("siteD", ["siteE"], []),
                new("siteE", ["siteD"], [])
            ], Trials: [new TrialLaw("trialRes", 2, 1)], Execution: "host") { AttributeCauses = true });
            s.DefineProcedure(new("proc-ext", 1,
                [new("op-ext", "raw", "done", 2, null, "trialRes", 1, Effects: [new("energy", -5)])]));

            s.AddNeed(new("a-test", "energy", 40));
            s.EnrollActor(new("a-test", "siteA", Threshold: 80));

            s.AddNeed(new("a-short", "energy", 100));
            s.EnrollActor(new("a-short", "siteB", Threshold: 80));
            Require(s.PostShortageOrder(new("st-attr", "ord-st", "crate", 1, "raw", "proc-ext", 1, "done", "siteB", "ops", 20, Importance: 80, RequiredCapability: "ops")),
                "PostShortageOrder failed.");
            Require(s.ReportFacility(new("a-short", "siteB", "ops", 1, 0, true, true, [])),
                "ReportFacility for a-short failed.");

            s.AddNeed(new("a-cap", "energy", 30));
            s.EnrollActor(new("a-cap", "siteC", Threshold: 80));
            s.ReportHazard(new("hz-c", "site", 15, "mist", 0, 20, "sensor", SiteIds: ["siteC"]));
            for (int i = 1; i <= 5; i++)
            {
                s.Observe(new($"ev-cap-{i}", 0, $"Alert {i} at siteC.", ["a-cap"], Site: "siteC", Subject: "supply"));
                s.RecordAffect(new($"af-cap-{i}", 0, "a-cap", "hardship", $"ev-cap-{i}", Site: "siteC", Intensity: i % 3 + 1));
            }
            for (int i = 1; i <= 3; i++)
                s.Observe(new($"obs-ex-{i}", 0, $"Extra note {i} at siteC.", ["a-cap"], Site: "siteC", Subject: "reserve"));

            s.AddNeed(new("a-sus", "energy", 50));
            s.EnrollActor(new("a-sus", "siteD", Threshold: 80));

            long batch = 0;
            var ev0 = AdvanceToTick(s, 0, ref batch).ToDictionary(e => e.ActorId, e => e.Step!);
            Require(ev0["a-test"].Purpose == "test" && ev0["a-test"].Attribution is { PrimaryKind: "need", PrimaryId: "energy" },
                $"Expected Purpose==test attribution, got {ev0["a-test"].Attribution}");
            Require(ev0["a-short"].Attribution is { PrimaryKind: "shortage", PrimaryId: "st-attr" },
                $"Expected shortage attribution, got {ev0["a-short"].Attribution}");
            var capAttr = ev0["a-cap"].Attribution!;
            Require(capAttr.Causes.Length == 8 &&
                    capAttr.Causes.Count(c => c.Kind == "affect") == 4 &&
                    capAttr.Causes.Count(c => c.Kind == "hazard") == 1 &&
                    capAttr.Causes.Count(c => c.Kind == "observation") == 2,
                $"Expected capped 1 primary + 4 affect + 1 hazard + 2 observations = 8 causes, got {capAttr}");

            // Complete a-sus explore siteE -> return siteD -> remote sustained walk
            AdvanceToTick(s, 1, ref batch);
            s.RespondAutonomy(new("a-sus", ev0["a-sus"].Token, true));
            var susRet = AdvanceToTick(s, 1, ref batch).First(e => e.ActorId == "a-sus" && e.Kind != "awaiting" && e.Step != null).Step!;
            AdvanceToTick(s, 2, ref batch);
            s.RespondAutonomy(new("a-sus", susRet.Token, true));
            Require(s.DefineSustainedActivity(new("sus-attr", 1, "siteE", 1, 2, 4, [new("energy", 20)],
                WindowStart: 2, WindowEnd: 20, StopThreshold: 90, Importance: 95)), "DefineSustainedActivity failed.");
            var susWalk = AdvanceToTick(s, 2, ref batch).First(e => e.ActorId == "a-sus" && e.Kind != "awaiting" && e.Step != null).Step!;
            Require(susWalk.ActionId == null && susWalk.Destination == "siteE" &&
                    susWalk.Attribution is { PrimaryKind: "sustained", PrimaryId: "sus-attr" },
                $"Expected sustained walk attribution, got {susWalk.Attribution}");
        }
    }

    private static void CheckRejectionDispositionAndSuppressions(string root)
    {
        // 1. Transient rejection -> RetryAfterTicks cooldown, ComputeSleepDelay wakeup, skip Remember & RecordFamilyOutcome
        string tSlot = Path.Combine(root, "disp-transient.sim");
        var tCfg = new HostManifest(1, "disp-t", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["rejectionDisposition"] = 1 }
        };
        using (var s = EngineSession.Connect(tCfg, tSlot))
        {
            s.BindActor(new("w1", "w1", "worker"));
            s.BindActor(new("w2", "w2", "worker"));
            s.BindActor(new("w3", "w3", "worker"));
            s.DefineNeed(new("energy", 100, 1, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineResource(new("hobby", 20));
            s.DefineAction(new("gather", 1, "ration", 1, 1, [new("energy", 50)], RetryDelay: 2) { Family = "forage" });
            s.DefineAction(new("craft", 1, "ration", 1, 1, [new("energy", 45)]) { Family = "craft" });
            s.DefineAction(new("tidy", 1, "hobby", 1, 1, [new("energy", 10)]) { Discretionary = true });
            s.SupplyTarget(new("bin-1", "ration", 10, 1));
            s.SupplyTarget(new("bin-tidy", "hobby", 10, 1));
            s.SetupAutonomy(new([new("hub", [], ["bin-1", "bin-tidy"])], Execution: "host") { AttributeCauses = true });
            s.AddNeed(new("w1", "energy", 50));
            s.AddNeed(new("w2", "energy", 50));
            s.AddNeed(new("w3", "energy", 90));
            s.EnrollActor(new("w1", "hub", Threshold: 80));
            s.EnrollActor(new("w2", "hub", Threshold: 80));
            s.EnrollActor(new("w3", "hub", Threshold: 80)
            {
                Discretionary = new DiscretionaryPolicy(Enabled: true, Cooldown: 0, DwellTicks: 1,
                    SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });

            var ev1 = s.AdvanceAutonomy(new(0, 16, 1)).Events.ToDictionary(e => e.ActorId, e => e.Step!);
            s.AdvanceAutonomy(new(1, 16, 2)); // advance to DueTick = 1 so Waiting = true
            // Reject metadata on Success = true must fail
            Reject<ArgumentException>(() => s.RespondAutonomy(new("w1", ev1["w1"].Token, true) { Disposition = "transient" }),
                "only allowed on failed");
            Reject<ArgumentException>(() => s.RespondAutonomy(new("w1", ev1["w1"].Token, false) { RetryAfterTicks = 2 }),
                "valid disposition");
            Reject<ArgumentException>(() => s.RespondAutonomy(new("w1", ev1["w1"].Token, false) { Disposition = "bogus" }),
                "Invalid rejection disposition");
            Reject<ArgumentException>(() => s.RespondAutonomy(new("w1", ev1["w1"].Token, false) { Disposition = "transient", RetryAfterTicks = 0 }),
                "1..MaxCost");
            Reject<ArgumentException>(() => s.RespondAutonomy(new("w1", ev1["w1"].Token, false) { Disposition = "transient", ReasonCode = "   " }));
            Reject<ArgumentException>(() => s.RespondAutonomy(new("w1", ev1["w1"].Token, false) { Disposition = "transient", ReasonCode = new string('x', 257) }));

            // Reject w1 with transient Disposition, RetryAfterTicks = 4; reject w2 WITHOUT Disposition (legacy lossy failure)
            s.RespondAutonomy(new("w1", ev1["w1"].Token, false)
            {
                Disposition = "transient",
                RetryAfterTicks = 4,
                ReasonCode = "slotBusy"
            });
            s.RespondAutonomy(new("w2", ev1["w2"].Token, false));
            s.RespondAutonomy(new("w3", ev1["w3"].Token, false)
            {
                Disposition = "transient",
                RetryAfterTicks = 6,
                ReasonCode = "tidyBusy"
            });

            var m1 = s.ReadAutonomy(new("w1")).Actor!;
            Require(m1.Suppressions is { Length: 1 } &&
                    m1.Suppressions[0] is { ActionId: "gather", TargetId: "bin-1", Disposition: "transient", Until: 5, ReasonCode: "slotBusy" },
                "Missing expected transient suppression on w1.");
            Require(m1.Experience.All(e => e.Losses == 0),
                "Transient rejection must not record negative Remember experience.");

            var m2 = s.ReadAutonomy(new("w2")).Actor!;
            Require(m2.Suppressions == null && m2.Experience.Single(e => e.ActionId == "gather").Losses == 1,
                "Plain failure without Disposition must preserve negative Remember.");
            var incW1 = s.InclinationStatus(new("w1")).Actors.Single().FamilyExperience.FirstOrDefault(f => f.Family == "forage");
            var incW2 = s.InclinationStatus(new("w2")).Actors.Single().FamilyExperience.Single(f => f.Family == "forage");
            Require((incW1 == null || incW1.Losses == 0) && incW2.Losses == 1,
                $"Transient rejection must preserve RecordFamilyOutcome while plain failure penalizes it: w1={incW1?.Losses}, w2={incW2.Losses}");
            Require(s.ReadAutonomy(new("w3")).Actor!.Discretionary?.Preferences == null,
                "Transient rejection must not penalize w3.Discretionary.Preferences.");
            m1.Suppressions![0] = m1.Suppressions[0] with { ReasonCode = "mutatedByCaller" };
            Require(s.ReadAutonomy(new("w1")).Actor!.Suppressions![0].ReasonCode == "slotBusy",
                "ReadAutonomy must return a defensive copy of Suppressions.");

            // Next tick at 1: w1 pivots from suppressed gather->bin-1 to craft->bin-1; reject craft transiently for 5 ticks so Until = 7!
            var ev2 = s.AdvanceAutonomy(new(1, 16, 3)).Events.First(e => e.ActorId == "w1").Step!;
            Require(s.ReadAutonomy(new("w3")).Actor!.Due == 7,
                $"ComputeSleepDelay should clamp !wants sleep to transient expiry tick 7, got {s.ReadAutonomy(new("w3")).Actor!.Due}");
            Require(ev2.ActionId == "craft", $"Expected pivot to craft after gather suppressed, got {ev2.ActionId}");
            s.AdvanceAutonomy(new(2, 16, 4));
            s.RespondAutonomy(new("w1", ev2.Token, false)
            {
                Disposition = "transient",
                RetryAfterTicks = 5,
                ReasonCode = "craftBusy"
            });

            // Advance up to tick 4: w1 has gather suppressed until 5 and craft until 7 -> sleeps ("idle" with Step == null) until wake at tick 5!
            var b3 = s.AdvanceAutonomy(new(4, 16, 5));
            Require(!b3.Events.Any(e => e.ActorId == "w1" && (e.Step != null || e.Kind != "idle")),
                "Suppressed w1 acted before transient RetryAfterTicks expired.");
            Require(s.ReadAutonomy(new("w1")).Actor!.Due == 5, $"ComputeSleepDelay should schedule w1 wakeup at expiry tick 5, got {s.ReadAutonomy(new("w1")).Actor!.Due}");

            var b4 = s.AdvanceAutonomy(new(5, 16, 6));
            var wakeStep = b4.Events.Single(e => e.ActorId == "w1").Step!;
            Require(wakeStep.ActionId == "gather", $"Expected w1 to retry gather at expiry tick 5, got {wakeStep.ActionId}");
            s.AdvanceAutonomy(new(wakeStep.DueTick, 16, 7));
            s.RespondAutonomy(new("w1", wakeStep.Token, true));
            s.Save();
        }

        // 2. Structural rejection in mixed + host modes, lifting on SupplyTarget / ReconcileTarget / ReviseHabitat, Discretionary, and Seek travel rejection
        string sSlot = Path.Combine(root, "disp-struct.sim");
        HostManifest sCfg = new(1, "disp-s", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["rejectionDisposition"] = 1 }
        };
        using (var s = EngineSession.Connect(sCfg, sSlot))
        {
            s.BindActor(new("u1", "u1", "worker"));
            s.BindActor(new("u2", "u2", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineResource(new("part", 20));
            s.DefineAction(new("fetch", 1, "ration", 1, 1, [new("energy", 40)], RetryDelay: 1));
            s.DefineAction(new("repair", 1, "part", 1, 1, [new("energy", 30)]) { Discretionary = true });
            s.SupplyTarget(new("bin-a", "ration", 5, 1));
            s.SupplyTarget(new("bin-b", "ration", 5, 1));
            s.SupplyTarget(new("bin-c", "part", 5, 1));
            s.SetupAutonomy(new([
                new("hub", ["remote"], ["bin-a", "bin-c"]),
                new("remote", ["hub"], ["bin-b"])
            ], Execution: "mixed"));

            // u2 uses Cooldown = 3 so after failing at tick 1 it wakes cleanly at tick 4 once ReviseHabitat lifts its suppression
            s.AddNeed(new("u1", "energy", 60));
            s.AddNeed(new("u2", "energy", 90));
            s.EnrollActor(new("u1", "remote", Threshold: 80));
            s.EnrollActor(new("u2", "hub", Threshold: 80)
            {
                Discretionary = new DiscretionaryPolicy(Enabled: true, Cooldown: 3, DwellTicks: 1,
                    SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });

            string sid = s.ReadExecution(new()).SessionId;
            s.SetExecutor(new(sid, "u1", "host", 1, 0, 0));
            s.SetExecutor(new(sid, "u2", "host", 1, 0, 0));

            long sBatch = 0;
            var ev0 = AdvanceToTick(s, 0, ref sBatch, sid).ToDictionary(e => e.ActorId, e => e.Step!);
            AdvanceToTick(s, 1, ref sBatch, sid);
            s.RespondExecution(new(sid, "u1", 1, ev0["u1"].Token, false)
            {
                Disposition = "structural",
                ReasonCode = "noPad"
            });
            s.RespondExecution(new(sid, "u2", 1, ev0["u2"].Token, false)
            {
                Disposition = "structural",
                ReasonCode = "toolBroken"
            });
            var m1 = s.ReadAutonomy(new("u1")).Actor!;
            Require(m1.Experience.Single(e => e.ActionId == "fetch").Losses == 1, "Structural rejection should keep Remember loss.");
            Require(m1.Suppressions!.Single() is { Disposition: "structural", TargetId: "bin-b", Until: null, ReasonCode: "noPad" },
                "Structural suppression missing.");

            var u1Walk = AdvanceToTick(s, 1, ref sBatch, sid).First(e => e.ActorId == "u1" && e.Step != null).Step!;
            Require(u1Walk.ActionId == null && u1Walk.Destination == "hub", $"Expected walk to hub, got {u1Walk}");
            AdvanceToTick(s, 2, ref sBatch, sid);
            s.RespondExecution(new(sid, "u1", 1, u1Walk.Token, true));

            var u1HubFetch = AdvanceToTick(s, 2, ref sBatch, sid).First(e => e.ActorId == "u1" && e.Step != null).Step!;
            Require(u1HubFetch.TargetId == "bin-a", $"Expected fetch@bin-a at hub, got {u1HubFetch}");
            AdvanceToTick(s, 3, ref sBatch, sid);
            s.RespondExecution(new(sid, "u1", 1, u1HubFetch.Token, false)
            {
                Disposition = "structural",
                ReasonCode = "hubBlocked"
            });

            // Lift bin-b while leaving bin-a structurally suppressed -> u1 seeks remote for known bin-b!
            s.SupplyTarget(new("bin-b", "ration", 6, 2));
            var u1Seek = AdvanceToTick(s, 3, ref sBatch, sid).First(e => e.ActorId == "u1" && e.Step != null).Step!;
            Require(u1Seek.ActionId == null && u1Seek.Destination == "remote" && u1Seek.NextAction == "fetch" && u1Seek.TargetId == "bin-b",
                $"Expected seek to remote bin-b, got {u1Seek}");
            AdvanceToTick(s, 4, ref sBatch, sid);
            s.RespondExecution(new(sid, "u1", 1, u1Seek.Token, false)
            {
                Disposition = "structural",
                ReasonCode = "pathBlocked"
            });
            var afterSeekReject = s.ReadAutonomy(new("u1")).Actor!;
            Require(afterSeekReject.Suppressions!.Any(sup => sup.TargetId == "bin-b" && sup.ReasonCode == "pathBlocked"),
                "Seek travel rejection should record suppression for destination TargetId.");

            // Lift bin-a via SupplyTarget(rev=2), bin-b via ReconcileTarget(rev=1), and u2 discretionary(bin-c) via ReviseHabitat!
            s.SupplyTarget(new("bin-a", "ration", 6, 2));
            s.ReconcileTarget(new("disp-s", "bin-b", 6, 1, 4, "host", "cleared"));
            s.ReviseHabitat(new(1, "connect", "hub", "remote", 2));
            s.Save();
        }

        // Verify lifted suppressions on reload & reject tampered suppression revisions
        using (var s = EngineSession.Connect(sCfg, sSlot))
        {
            string sid2 = s.ReadExecution(new()).SessionId;
            long batch2 = s.ReadAutonomy(new()).Batch;
            long wakeU1 = s.ReadAutonomy(new("u1")).Actor!.Due;
            long wakeU2 = s.ReadAutonomy(new("u2")).Actor!.Due;
            var adv = AdvanceToTick(s, Math.Max(4, Math.Max(wakeU1, wakeU2)), ref batch2, sid2);
            Require(adv.Any(e => e.ActorId == "u1" && e.Step?.TargetId == "bin-a"),
                "SupplyTarget revision bump should lift structural suppression on bin-a.");
            Require(adv.Any(e => e.ActorId == "u2" && e.Step is { ActionId: "repair", TargetId: "bin-c" }),
                "ReviseHabitat MapRevision bump should lift structural suppression on discretionary u2.");
            Require(s.ReadAutonomy(new("u1")).Actor!.Suppressions == null &&
                    s.ReadAutonomy(new("u2")).Actor!.Suppressions == null,
                "Expected lifted structural suppressions to be pruned on u1 and u2.");
        }

        // Tamper saved suppression revision/until bounds
        string tmpWithSup = Path.Combine(root, "disp-sup-saved.sim");
        using (var s = EngineSession.Connect(sCfg, tmpWithSup))
        {
            s.BindActor(new("x1", "x1", "worker"));
            s.DefineNeed(new("energy", 100, 1, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("eat", 1, "ration", 1, 1, [new("energy", 40)]));
            s.SupplyTarget(new("bin-x", "ration", 5, 1));
            s.SetupAutonomy(new([new("hub", [], ["bin-x"])], Execution: "host"));
            s.AddNeed(new("x1", "energy", 40));
            s.EnrollActor(new("x1", "hub", Threshold: 80));
            var step = s.AdvanceAutonomy(new(0, 8, 1)).Events.Single().Step!;
            s.AdvanceAutonomy(new(1, 8, 2));
            s.RespondAutonomy(new("x1", step.Token, false) { Disposition = "structural", ReasonCode = "r0" });
            s.Save();
        }
        string badSupRev = Path.Combine(root, "disp-bad-rev.sim");
        WriteTamperedCheckpoint(badSupRev, null, tmpWithSup, r =>
        {
            var sup = r["behavior"]!["autonomy"]!["minds"]![0]!["suppressions"]![0]!.AsObject();
            sup["targetSupplyRevision"] = 999;
        });
        Reject<InvalidDataException>(() =>
        {
            using var _ = EngineSession.Connect(sCfg, badSupRev);
        });
        string badSupUntil = Path.Combine(root, "disp-bad-until.sim");
        WriteTamperedCheckpoint(badSupUntil, null, tmpWithSup, r =>
        {
            var sup = r["behavior"]!["autonomy"]!["minds"]![0]!["suppressions"]![0]!.AsObject();
            sup["until"] = 10_000_000;
        });
        Reject<InvalidDataException>(() =>
        {
            using var _ = EngineSession.Connect(sCfg, badSupUntil);
        });
        foreach (var (tamperTag, tamperField, tamperVal) in new (string, string, long)[]
        {
            ("rec-rev", "targetReconciliationRevision", 999),
            ("map-rev", "mapRevision", 999),
            ("version", "version", 99)
        })
        {
            string badPath = Path.Combine(root, $"disp-bad-{tamperTag}.sim");
            WriteTamperedCheckpoint(badPath, null, tmpWithSup, r =>
            {
                var sup = r["behavior"]!["autonomy"]!["minds"]![0]!["suppressions"]![0]!.AsObject();
                sup[tamperField] = tamperVal;
            });
            Reject<InvalidDataException>(() =>
            {
                using var _ = EngineSession.Connect(sCfg, badPath);
            });
        }

        CheckExtendedDispositionCoverage(root);
    }

    private static void CheckExtendedDispositionCoverage(string root)
    {
        // A. RetryDelay fallback when RetryAfterTicks == null, structural RetryAfterTicks expiry, and remote selfMaintenance walk suppression
        string slot = Path.Combine(root, "disp-ext.sim");
        var cfg = new HostManifest(1, "disp-ext", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int>
            {
                ["rejectionDisposition"] = 1,
                ["stepCancellation"] = 1
            }
        };
        using (var s = EngineSession.Connect(cfg, slot))
        {
            s.BindActor(new("w-def", "w-def", "worker"));
            s.BindActor(new("w-sb", "w-sb", "worker"));
            s.BindActor(new("d1", "d1", "worker"));
            s.DefineNeed(new("energy", 100, 1, Weight: 3));
            s.DefineNeed(new("defNeed", 100, 1, Weight: 3));
            s.DefineNeed(new("structNeed", 100, 1, Weight: 3));
            s.DefineResource(new("defRes", 30));
            s.DefineResource(new("structRes", 30));
            s.DefineResource(new("hobby", 30));
            s.DefineAction(new("defAct", 1, "defRes", 1, 1, [new("defNeed", 30)], RetryDelay: 2));
            s.DefineAction(new("structAct", 1, "structRes", 1, 1, [new("structNeed", 40)]));
            s.DefineAction(new("maintRemote", 1, "hobby", 1, 1, [new("energy", 10)]) { Discretionary = true });
            s.SupplyTarget(new("bin-def", "defRes", 20, 1));
            s.SupplyTarget(new("bin-sb", "structRes", 20, 1));
            s.SupplyTarget(new("bin-spa", "hobby", 10, 1));
            s.SetupAutonomy(new([
                new("workhub", [], ["bin-def", "bin-sb"]),
                new("hub", ["spa"], []),
                new("spa", ["hub"], ["bin-spa"])
            ], Execution: "host"));

            s.AddNeed(new("w-def", "defNeed", 50));
            s.EnrollActor(new("w-def", "workhub", Threshold: 80));
            s.AddNeed(new("w-sb", "structNeed", 50));
            s.EnrollActor(new("w-sb", "workhub", Threshold: 80));
            s.AddNeed(new("d1", "energy", 95));
            s.EnrollActor(new("d1", "hub", Threshold: 80)
            {
                Discretionary = new DiscretionaryPolicy(Enabled: true, Cooldown: 2, DwellTicks: 1,
                    SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100, AllowExplore: true)
            });

            long batch = 0;
            // Tick 0: d1 explores spa; w-def and w-sb act locally
            var ev0 = AdvanceToTick(s, 0, ref batch).ToDictionary(e => e.ActorId, e => e.Step!);
            AdvanceToTick(s, 1, ref batch);
            // w-def uses RetryDelay = 2 when RetryAfterTicks == null -> Until = 1 + 2 = 3
            s.RespondAutonomy(new("w-def", ev0["w-def"].Token, false) { Disposition = "transient", ReasonCode = "useDefaultDelay" });
            Require(s.ReadAutonomy(new("w-def")).Actor!.Suppressions!.Single().Until == 3,
                "Transient rejection without RetryAfterTicks should fall back to ActionRule.RetryDelay.");
            // w-sb uses structural with RetryAfterTicks = 3 -> Until = 4 (expires even without SupplyTarget/ReviseHabitat!)
            s.RespondAutonomy(new("w-sb", ev0["w-sb"].Token, false) { Disposition = "structural", RetryAfterTicks = 3, ReasonCode = "boundedStruct" });
            // d1 finishes exploring spa -> Look() learns bin-spa -> returns to hub
            s.RespondAutonomy(new("d1", ev0["d1"].Token, true));
            var dRet = AdvanceToTick(s, 1, ref batch).First(e => e.ActorId == "d1" && e.Kind != "awaiting" && e.Step != null).Step!;
            AdvanceToTick(s, 2, ref batch);
            s.RespondAutonomy(new("d1", dRet.Token, true));

            // Back at hub at tick 2 -> d1 emits remote discretionary selfMaintenance walk hub->spa!
            var dWalk1 = AdvanceToTick(s, 2, ref batch).First(e => e.ActorId == "d1" && e.Kind != "awaiting" && e.Step != null).Step!;
            Require(dWalk1.ActionId == null && dWalk1.Purpose == "discretionary" && dWalk1.Destination == "spa",
                $"Expected remote discretionary walk to spa, got {dWalk1}");
            AdvanceToTick(s, 3, ref batch);
            // Reject remote selfMaintenance walk transiently (Until = 3 + 2 = 5) -> preserves Preferences & suppresses maintRemote@bin-spa!
            s.RespondAutonomy(new("d1", dWalk1.Token, false) { Disposition = "transient", RetryAfterTicks = 2, ReasonCode = "spaBusy" });
            var dMind1 = s.ReadAutonomy(new("d1")).Actor!;
            Require(dMind1.Discretionary?.Preferences == null,
                "Transient rejection of remote selfMaintenance walk must not penalize Discretionary.Preferences.");
            Require(dMind1.Suppressions?.Any(x => x.ActionId == "maintRemote" && x.TargetId == "bin-spa" && x.Until == 5) == true,
                "Transient rejection of remote selfMaintenance walk must suppress maintRemote@bin-spa.");

            // Tick 4: w-sb bounded structural RetryAfterTicks=3 expires cleanly!
            var ev4 = AdvanceToTick(s, 4, ref batch);
            Require(ev4.Any(e => e.ActorId == "w-sb" && e.Step?.ActionId == "structAct"),
                "Bounded structural RetryAfterTicks should expire naturally at Until.");
            // Tick 5: d1 retry remote discretionary walk -> cancel pre-due with structural disposition!
            var dWalk2 = AdvanceToTick(s, 5, ref batch).First(e => e.ActorId == "d1" && e.Kind != "awaiting" && e.Step != null).Step!;
            Require(dWalk2.Purpose == "discretionary" && dWalk2.Destination == "spa", "Expected second discretionary walk to spa at tick 5.");
            s.CancelStep(new("d1", dWalk2.Token, 5, "c-disc-walk", "spaClosed")
            {
                Disposition = "structural",
                ReasonCode = "roadBlocked"
            });
            var dAfterCancel = s.ReadAutonomy(new("d1")).Actor!;
            Require(dAfterCancel.Discretionary?.Active == null && dAfterCancel.Discretionary?.LastPreemptReason == "cancelled",
                "CancelStep on discretionary walk should clear Discretionary.Active.");
            Require(dAfterCancel.Suppressions?.Any(x => x.ActionId == "maintRemote" && x.TargetId == "bin-spa" && x.Disposition == "structural") == true,
                "CancelStep on remote selfMaintenance walk must record ActionSuppression.");
        }

        // B. MaxActionSuppressions (32) same-tick eviction preserves latest entry + RetireActor clears Suppressions
        string evictSlot = Path.Combine(root, "disp-evict.sim");
        var evCfg = new HostManifest(1, "disp-ev", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["rejectionDisposition"] = 1, ["stepCancellation"] = 1 }
        };
        using (var s = EngineSession.Connect(evCfg, evictSlot))
        {
            s.BindActor(new("e1", "e1", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 1));
            s.DefineResource(new("ration", 200));
            for (int i = 0; i < 32; i++)
                s.DefineAction(new($"a-{i:D2}", 1, "ration", 1, 5, [new("energy", 70 - i)]));
            s.DefineAction(new("z-last", 1, "ration", 1, 5, [new("energy", 30)]));
            s.SupplyTarget(new("bin-ev", "ration", 100, 1));
            s.SetupAutonomy(new([new("hub", [], ["bin-ev"])], Execution: "mixed"));
            s.AddNeed(new("e1", "energy", 10));
            s.EnrollActor(new("e1", "hub", Threshold: 80));

            string sid = s.ReadExecution(new()).SessionId;
            s.SetExecutor(new(sid, "e1", "host", 1, 0, 0));
            long batch = 0;
            for (int i = 0; i < 33; i++)
            {
                var step = s.AdvanceAutonomy(new(0, 8, ++batch) { SessionId = sid }).Events.Single().Step!;
                s.CancelStep(new("e1", step.Token, 0, $"c-ev-{i}", "evictTest", SessionId: sid, Revision: 1)
                {
                    Disposition = "structural",
                    ReasonCode = $"r{i}"
                });
            }
            var mEv = s.ReadAutonomy(new("e1")).Actor!;
            Require(mEv.Suppressions is { Length: 32 } && mEv.Suppressions.Any(x => x.ActionId == "z-last"),
                "33rd same-tick suppression (z-last) must be retained over oldest same-tick entries at MaxActionSuppressions=32.");

            var ex = s.ReadExecution(new("e1"));
            Require(s.SetExecutor(new(sid, "e1", "sim", 2, ex.Batch, ex.Turns!.Value)), "Return execution to sim failed.");
            s.SetExecutor(new(sid, "e1", "host", 3, ex.Batch, ex.Turns!.Value));
            Require(s.RetireActor(new("disp-ev", "ret-ev", "e1", 1, 3, 0, "done", SessionId: sid)), "RetireActor failed.");
            Require(s.ReadAutonomy(new("e1")).Actor!.Suppressions == null, "RetireActor must clear Suppressions.");
            s.Save();
        }
        using (var s = EngineSession.Connect(evCfg, evictSlot))
        {
            Require(s.ReadAutonomy(new("e1")).Actor!.Suppressions == null, "Retired Suppressions remained cleared across reload.");
        }
    }

    private static void CheckStepCancellation(string root)
    {
        // 1. Host mode: pre-due action cancel releases stock + replans + pivots; walk cancel after action cancel persists cleanly
        string hSlot = Path.Combine(root, "cancel-host.sim");
        var cfg = new HostManifest(1, "cancel-w", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["stepCancellation"] = 1 }
        };
        using (var s = EngineSession.Connect(cfg, hSlot))
        {
            s.BindActor(new("w1", "w1", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("slowEat", 1, "ration", 2, 10, [new("energy", 40)], Cost: 0));
            s.DefineAction(new("fastEat", 1, "ration", 1, 10, [new("energy", 30)], Cost: 1));
            s.SupplyTarget(new("bin-1", "ration", 5, 1));
            s.SupplyTarget(new("bin-2", "ration", 5, 1));
            s.SetupAutonomy(new([
                new("hub", ["annex"], ["bin-1"]),
                new("annex", ["hub"], ["bin-2"])
            ], Execution: "host")
            {
                AttributeCauses = true
            });
            s.AddNeed(new("w1", "energy", 30));
            s.EnrollActor(new("w1", "hub", Threshold: 80));

            // Advance at tick 0 -> picks slowEat on bin-1 with DueTick = 10, Reserved = 2
            var actStep = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single().Step!;
            Require(actStep.ActionId == "slowEat" && actStep.DueTick == 10, "Expected slowEat DueTick=10.");
            Require(s.ReadBehavior(new(TargetId: "bin-1")).Stock!.Reserved == 2, "Expected 2 units reserved.");

            // Guards on CancelStep
            Reject<ArgumentException>(() => s.CancelStep(new("missing", actStep.Token, 0, "c-0", "abort")), "Unknown autonomous actor");
            Reject<ArgumentException>(() => s.CancelStep(new("w1", actStep.Token, 0, "c-0", "abort", SessionId: "s", Revision: 1)), "Unexpected execution");
            Reject<ArgumentException>(() => s.CancelStep(new("w1", actStep.Token, 10, "c-0", "post-due")), "pre-due active step");

            var req1 = new StepCancellation("w1", actStep.Token, 0, "cancel-act-1", "threatDetected")
            {
                Disposition = "structural",
                ReasonCode = "targetHazard"
            };
            var evCancel = s.CancelStep(req1);
            Require(evCancel.Kind == "stepCancelled" && evCancel.Step?.Token == actStep.Token, "Expected stepCancelled LifeEvent.");
            // Idempotent replay
            Require(s.CancelStep(req1) == evCancel, "CancelStep replay should return exact same LifeEvent.");
            // Conflicting evidenceId rejected
            Reject<ArgumentException>(() => s.CancelStep(req1 with { EvidenceId = "cancel-other" }), "Stale or conflicting");

            // Check stock released & Behavior Decision.State == "cancelled"
            var behView = s.ReadBehavior(new("w1", "bin-1"));
            var t1 = behView.Stock!;
            Require(t1.Units == 5 && t1.Reserved == 0, $"Stock reservation was not released: {t1}");
            Require(behView.LastDecision?.State == "cancelled" && behView.LastDecision.Outcome == null,
                $"Expected Decision.State=cancelled, got {behView.LastDecision}");
            var mindNow = s.ReadAutonomy(new("w1")).Actor!;
            Require(mindNow.Step == null && mindNow.Due == 0 && mindNow.LastResult == evCancel &&
                    mindNow.Suppressions?.Any(x => x.ActionId == "slowEat" && x.TargetId == "bin-1") == true,
                "Actor state not rescheduled or suppressed properly after CancelStep.");

            // Re-advance at tick 0 -> picks fastEat OR walks; check fastEat is NOT slowEat@bin-1
            var nextStep = s.AdvanceAutonomy(new(0, 16, 2)).Events.Single().Step!;
            Require(!(nextStep.ActionId == "slowEat" && nextStep.TargetId == "bin-1"),
                "Cancelled suppressed step should not immediately repeat.");
            if (nextStep.ActionId != null)
            {
                // Cancel fastEat, reject slowEat/fastEat locally so w1 walks to annex
                s.CancelStep(new("w1", nextStep.Token, 0, "cancel-act-2", "reroute")
                {
                    Disposition = "structural",
                    ReasonCode = "hubBlocked"
                });
                nextStep = s.AdvanceAutonomy(new(0, 16, 3)).Events.Single().Step!;
            }
            Require(nextStep.ActionId == null && nextStep.Destination == "annex" && nextStep.DueTick == 1,
                $"Expected pre-due travel walk step, got {nextStep}");

            // Cancel walk step pre-due at tick 0 (overwriting stepCancellations[w1] while actors[w1].Last.State is STILL cancelled!)
            var walkCancel = s.CancelStep(new("w1", nextStep.Token, 0, "cancel-walk-1", "bridgeOut")
            {
                Disposition = "transient",
                RetryAfterTicks = 2,
                ReasonCode = "congestion"
            });
            Require(walkCancel.Kind == "stepCancelled" && walkCancel.Step?.ActionId == null, "Expected walk stepCancelled.");
            s.Save();
        }

        // Verify save/reload passes even though walk cancellation overwrote prior cancelled action's stepCancellations entry!
        using (var s = EngineSession.Connect(cfg, hSlot))
        {
            var m = s.ReadAutonomy(new("w1")).Actor!;
            Require(m.LastResult?.Kind == "stepCancelled" && m.Step == null, "Cancelled walk state mismatch after reload.");
        }

        // Verify tampered checkpoint rejecting cancelled intent without StepCancellations
        string tamperedCancel = Path.Combine(root, "cancel-tamper.sim");
        WriteTamperedCheckpoint(tamperedCancel, null, hSlot, r => r["behavior"]!["autonomy"]!.AsObject().Remove("stepCancellations"));
        Reject<InvalidDataException>(() =>
        {
            using var _ = EngineSession.Connect(cfg, tamperedCancel);
        });

        // 2. Divisible Act resuming + CancelStep -> Progress.State == "paused" & Mixed mode -> SetExecutor("sim") -> reload!
        string mSlot = Path.Combine(root, "cancel-mixed.sim");
        using (var s = EngineSession.Connect(cfg, mSlot))
        {
            s.BindActor(new("w2", "w2", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("divAct", 1, "ration", 8, 8, [new("energy", 40)]) { Divisible = true });
            s.SupplyTarget(new("bin-div", "ration", 10, 1));
            s.SetupAutonomy(new([new("hub", [], ["bin-div"])], Execution: "mixed"));
            s.DefineProcedure(new("p-w", 1, [new("op1", "raw", "done", 5, null, "ration", 1, Effects: [new("energy", -5)])]));
            s.AddNeed(new("w2", "energy", 30));
            s.EnrollActor(new("w2", "hub", Threshold: 80));

            string sid = s.ReadExecution(new()).SessionId;
            s.SetExecutor(new(sid, "w2", "host", 1, 0, 0));

            var divStep = s.AdvanceAutonomy(new(0, 16, 1) { SessionId = sid }).Events.Single().Step!;
            Require(divStep.ActionId == "divAct" && divStep.DueTick == 8, "Expected divisible act step.");
            s.AdvanceAutonomy(new(4, 16, 2) { SessionId = sid });
            // Interrupt at tick 4 -> Continue("resume") -> Advance -> starts resuming step (DueTick=8, Offset=4) -> CancelStep at tick 4!
            Require(s.InterruptActivity(new("w2", divStep.Token, 4, "pauseWork", "host", Revision: 1, SessionId: sid)),
                "InterruptActivity failed.");
            Require(s.ContinueActivity(new("w2", divStep.Token, "resume", SessionId: sid, Revision: 1)),
                "ContinueActivity failed.");
            var resumeStep = s.AdvanceAutonomy(new(4, 16, 3) { SessionId = sid }).Events.Single().Step!;
            Require(resumeStep.DueTick == 8 && s.ReadAutonomy(new("w2")).Actor!.Progress?.State == "resuming",
                "Expected resuming ActivityProgress.");

            var cRes = s.CancelStep(new("w2", resumeStep.Token, 4, "mixed-cancel-1", "abortResume", SessionId: sid, Revision: 1)
            {
                Disposition = "transient",
                RetryAfterTicks = 3,
                ReasonCode = "pauseWork"
            });
            Require(cRes.Kind == "stepCancelled", "Mixed CancelStep failed.");
            Require(s.ReadAutonomy(new("w2")).Actor!.Progress?.State == "paused",
                "Expected Progress.State == paused after cancelling resuming divisible step.");

            // Return control to sim while idle so mixed checkpoint validates when Owner.Executor == "sim" with StepCancellations
            var ex = s.ReadExecution(new("w2"));
            Require(s.SetExecutor(new(sid, "w2", "sim", 2, ex.Batch, ex.Turns!.Value)), "SetExecutor sim failed.");
            s.Save();
        }
        using (var s = EngineSession.Connect(cfg, mSlot))
        {
            var m = s.ReadAutonomy(new("w2")).Actor!;
            Require(m.Progress?.State == "paused" && m.LastResult?.Kind == "stepCancelled",
                "Paused progress / StepCancellation mismatch after mixed reload.");
        }

        // 3. Work != null must reject with cancelOperation guidance; Asset != null must reject with respondAutonomy guidance; "sim" mode must reject
        string gSlot = Path.Combine(root, "cancel-guards.sim");
        using (var s = EngineSession.Connect(cfg, gSlot))
        {
            s.BindActor(new("w3", "w3", "worker"));
            s.BindActor(new("w4", "w4", "worker"));
            s.BindActor(new("owner", "owner", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("eat", 1, "ration", 1, 5, [new("energy", 20)]));
            s.SupplyTarget(new("bin-g", "ration", 5, 1));
            s.SetupAutonomy(new([new("hub", [], ["bin-g"])], Execution: "host"));
            s.DefineProcedure(new("p-guard", 1,
                [new("op-g", "raw", "done", 5, null, "ration", 1, Effects: [new("energy", -5)])]));
            s.AddNeed(new("w3", "energy", 90));
            s.AddNeed(new("w4", "energy", 90));
            s.AddNeed(new("owner", "energy", 90));
            s.EnrollActor(new("w3", "hub", Threshold: 80));
            s.EnrollActor(new("w4", "hub", Threshold: 80));
            s.EnrollActor(new("owner", "hub", Threshold: 80));
            s.OpenOrder(new("ord-guard", "w3", "crate", 1, "raw", "p-guard", 1, "done", "hub", "ops", 20));
            s.ReportFacility(new("w3", "hub", "ops", 1, 0, true, true, []));
            s.BorrowAsset(new("ast-g", "kit", "owner", "owner", "w4", "ops", "bg-1", 0, "hub", "good", 0,
                [new AssetReturnSite("hub")], ["owner"], Importance: 95));
            s.ReportFacility(new("w4", "hub", "ops", 1, 0, true, true, []));

            var byActor = s.AdvanceAutonomy(new(0, 8, 1)).Events.Where(e => e.Step != null).ToDictionary(e => e.ActorId, e => e.Step!);
            Require(byActor["w3"].Work != null, "Expected Work step.");
            Require(byActor["w4"].Asset != null, "Expected Asset step.");
            Reject<ArgumentException>(() => s.CancelStep(new("w3", byActor["w3"].Token, 0, "cg-1", "badOp")), "cancelOperation");
            Reject<ArgumentException>(() => s.CancelStep(new("w4", byActor["w4"].Token, 0, "ca-1", "badAsset")), "respondAutonomy");
        }

        string simSlot = Path.Combine(root, "cancel-sim.sim");
        using (var s = EngineSession.Connect(cfg, simSlot))
        {
            s.BindActor(new("s1", "s1", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("eat", 1, "ration", 1, 5, [new("energy", 20)]));
            s.SupplyTarget(new("bin-s", "ration", 5, 1));
            s.SetupAutonomy(new([new("hub", [], ["bin-s"])], Execution: "sim"));
            s.AddNeed(new("s1", "energy", 40));
            s.EnrollActor(new("s1", "hub", Threshold: 80));
            // Enqueue waiting=false future step isn't exposed under sim after complete, even on immediate Reject -> host execution required
            Reject<ArgumentException>(() => s.CancelStep(new("s1", new string('0', 64), 0, "cs-1", "simDeny")),
                "host execution");
        }

        CheckExtendedStepCancellation(root);
    }

    private static void CheckExtendedStepCancellation(string root)
    {
        // A. Cancel discretionary action & shelter walk + Waiting/SessionId/Revision/stale-token/EvidenceId history & tamper checks
        string extSlot = Path.Combine(root, "cancel-ext.sim");
        var cfg = new HostManifest(1, "cancel-ext", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "network"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int>
            {
                ["stepCancellation"] = 1,
                ["rejectionDisposition"] = 1
            }
        };
        using (var s = EngineSession.Connect(cfg, extSlot))
        {
            foreach (string id in new[] { "d1", "sh1", "tr1" })
                s.BindActor(new(id, id, "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("hobbyAct", 1, "ration", 1, 5, [new("energy", 10)]) { Discretionary = true });
            s.DefineAction(new("workAct", 1, "ration", 1, 5, [new("energy", 40)]));
            s.SupplyTarget(new("bin-ext", "ration", 10, 1));
            s.SupplyTarget(new("bin-sh", "ration", 10, 1));
            s.SetupAutonomy(new([
                new("hub", [], ["bin-ext"]),
                new("hazSite", ["haven"], ["bin-sh"]),
                new("haven", ["hazSite"], []) { Sheltered = true }
            ], Execution: "mixed"));

            s.AddNeed(new("d1", "energy", 90));
            s.EnrollActor(new("d1", "hub", Threshold: 80)
            {
                Discretionary = new DiscretionaryPolicy(Enabled: true, Cooldown: 0, DwellTicks: 1,
                    SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });
            s.AddNeed(new("sh1", "energy", 100));
            s.EnrollActor(new("sh1", "hazSite", Threshold: 80));
            s.ReportHazard(new("hz-sh", "site", 80, "gale", 0, 20, 1, "sensor", SiteIds: ["hazSite"]));

            s.DefineSettlement(new("ds-1", 0, "hub"));
            s.DefineSettlement(new("ds-2", 0, "haven"));
            s.DefineRoute(new("dr-1", 0, "r-1", "hub", "haven", 1, 4));
            Require(s.DispatchCaravan(new("dc-tr", 0, "car-tr", "r-1", "hub", "haven", "tr1")), "Dispatch caravan for tr1 failed.");

            string sid = s.ReadExecution(new()).SessionId;
            s.SetExecutor(new(sid, "d1", "host", 1, 0, 0));
            s.SetExecutor(new(sid, "sh1", "host", 1, 0, 0));

            var adv0 = s.AdvanceAutonomy(new(0, 8, 1) { SessionId = sid }).Events
                .Where(e => e.Step != null).ToDictionary(e => e.ActorId, e => e.Step!);
            var dStep1 = adv0["d1"];
            var shStep = adv0["sh1"];
            Require(dStep1.ActionId == "hobbyAct" && shStep.Purpose == "shelter", "Expected discretionary act and shelter walk.");

            // Mixed guards: wrong SessionId, wrong Revision, NetworkInTransit, and pre-NetworkTick (advance to tick 1 first for pre-tick)
            Reject<ArgumentException>(() => s.CancelStep(new("d1", dStep1.Token, 0, "c-bad-s", "badSess", SessionId: "wrong", Revision: 1)),
                "mixed execution session");
            Reject<ArgumentException>(() => s.CancelStep(new("d1", dStep1.Token, 0, "c-bad-r", "badRev", SessionId: sid, Revision: 9)),
                "Stale execution owner");
            Reject<ArgumentException>(() => s.CancelStep(new("tr1", new string('0', 64), 0, "c-tr", "inTransit", SessionId: sid, Revision: 1)),
                "In-transit");

            // Cancel discretionary act at tick 0 with ev-reuse -> LastPreemptReason == "cancelled"
            s.CancelStep(new("d1", dStep1.Token, 0, "ev-reuse", "stopDisc", SessionId: sid, Revision: 1)
            {
                Disposition = "transient",
                RetryAfterTicks = 2
            });
            Require(s.ReadAutonomy(new("d1")).Actor!.Discretionary is { Active: null, LastPreemptReason: "cancelled" },
                "Cancelling discretionary action must clear Active and set LastPreemptReason=cancelled.");
            // Cancel shelter walk pre-due -> sh1 steps cleanly and overwrites after next step; leave sh1 cancelled so stepCancellations has sh1 too!
            s.CancelStep(new("sh1", shStep.Token, 0, "ev-sh-1", "holdShelter", SessionId: sid, Revision: 1));
            s.ReportHazard(new("hz-sh", "site", 0, "gale", 0, 2, "sensor", SiteIds: ["hazSite"], Active: false));

            // Advance to tick 2 -> d1 retries hobbyAct (since RetryAfterTicks=2 expired) -> cancel with ev-second (overwrites ev-reuse!)
            long batch = 1;
            var dStep2 = AdvanceToTick(s, 2, ref batch, sid).First(e => e.ActorId == "d1" && e.Step != null).Step!;
            // Cancel dStep2 at tick 2 with ev-second
            s.CancelStep(new("d1", dStep2.Token, 2, "ev-second", "stopAgain", SessionId: sid, Revision: 1));
            var dStep3 = AdvanceToTick(s, 2, ref batch, sid).First(e => e.ActorId == "d1" && e.Step != null).Step!;
            // Stale token replay (dStep1.Token) rejected while dStep3 is active!
            Reject<ArgumentException>(() => s.CancelStep(new("d1", dStep1.Token, 2, "ev-fresh", "staleToken", SessionId: sid, Revision: 1)),
                "Expected a pre-due active step token");
            // Reusing historical ev-reuse BEFORE reload (both same-actor & cross-actor!) rejected
            Reject<ArgumentException>(() => s.CancelStep(new("d1", dStep3.Token, 2, "ev-reuse", "dupHist", SessionId: sid, Revision: 1)),
                "Stale or conflicting");
            Reject<ArgumentException>(() => s.CancelStep(new("sh1", new string('0', 64), 2, "ev-reuse", "dupCross", SessionId: sid, Revision: 1)),
                "Stale or conflicting");

            // Also verify Waiting == true guard & pre-NetworkTick guard
            AdvanceToTick(s, dStep3.DueTick, ref batch, sid); // d1 now Waiting == true at DueTick=7!
            Reject<ArgumentException>(() => s.CancelStep(new("d1", dStep3.Token, dStep3.DueTick, "ev-wait", "isWaiting", SessionId: sid, Revision: 1)),
                "pre-due active step");

            // Bump NetworkTick to 7 so cancelling at tick < 7 or past fails "predates"
            s.ArriveCaravan(new("ac-ext", 7, "car-tr"));
            Reject<ArgumentException>(() => s.CancelStep(new("sh1", new string('0', 64), 5, "ev-pre", "predates", SessionId: sid, Revision: 1)),
                "predates");

            s.Save();
        }

        // Reload extSlot -> historical ev-reuse STILL rejected across reload, and tamper checks reject invalid stepCancellations
        using (var s = EngineSession.Connect(cfg, extSlot))
        {
            string sid2 = s.ReadExecution(new()).SessionId;
            var dCur = s.ReadAutonomy(new("d1")).Actor!;
            Require(dCur.Waiting && dCur.Step != null, "Expected d1 waiting at tick 7 after reload.");
            // sh1 is idle -> lower sh1 energy so sh1 picks workAct at tick 7, then try reusing historical ev-reuse -> MUST fail!
            s.ReportNeedDelta(new("cancel-ext", "nd-wake-sh", "sh1", "energy", -70, 7, "host", "wake", Wake: true));
            long batch2 = s.ReadAutonomy(new()).Batch;
            var shWork = AdvanceToTick(s, 7, ref batch2, sid2).First(e => e.ActorId == "sh1" && e.Step != null).Step!;
            Reject<ArgumentException>(() => s.CancelStep(new("sh1", shWork.Token, 7, "ev-reuse", "dupAcrossReload", SessionId: sid2, Revision: 1)),
                "Stale or conflicting");
        }

        // Verify seek-walk CancelStep with Disposition == "structural" records ActionSuppression
        string seekCancelSlot = Path.Combine(root, "cancel-seek.sim");
        using (var s = EngineSession.Connect(cfg with { World = "cancel-seek" }, seekCancelSlot))
        {
            s.BindActor(new("sk1", "sk1", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineNeed(new("focus", 100, 0, Weight: 1));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("workAct", 1, "ration", 1, 5, [new("energy", 40)]));
            s.SupplyTarget(new("bin-sk", "ration", 5, 1));
            s.SetupAutonomy(new([
                new("origin", ["far"], []),
                new("far", ["origin"], ["bin-sk"])
            ], Execution: "host"));
            s.AddNeed(new("sk1", "energy", 100));
            s.AddNeed(new("sk1", "focus", 70));
            s.EnrollActor(new("sk1", "origin", Threshold: 80));

            long batch = 0;
            // Tick 0: sk1 wants focus -> explores far; then restore focus so sk1 returns to origin with bin-sk in Sightings
            var exp = AdvanceToTick(s, 0, ref batch).Single().Step!;
            AdvanceToTick(s, 1, ref batch);
            s.RespondAutonomy(new("sk1", exp.Token, true));
            s.ReportNeedDelta(new("cancel-seek", "nd-sk-ret", "sk1", "focus", 30, 1, "host", "restored"));
            var ret = AdvanceToTick(s, 1, ref batch).Single(e => e.Kind != "awaiting" && e.Step != null).Step!;
            AdvanceToTick(s, 2, ref batch);
            s.RespondAutonomy(new("sk1", ret.Token, true));
            // Tick 2 at origin: drop energy to 70 < 80 -> emits seek walk to far (NextAction="workAct", TargetId="bin-sk")
            s.ReportNeedDelta(new("cancel-seek", "nd-sk-hunger", "sk1", "energy", -30, 2, "host", "hunger", Wake: true));
            var seekStep = AdvanceToTick(s, 2, ref batch).Single(e => e.Step != null).Step!;
            Require(seekStep.ActionId == null && seekStep.Purpose == "seek" && seekStep.NextAction == "workAct" && seekStep.TargetId == "bin-sk",
                $"Expected seek step with NextAction=workAct, got {seekStep}");
            s.CancelStep(new("sk1", seekStep.Token, 2, "c-seek-1", "routeClosed")
            {
                Disposition = "structural",
                ReasonCode = "bridgeCollapsed"
            });
            Require(s.ReadAutonomy(new("sk1")).Actor!.Suppressions!.Any(x =>
                x.ActionId == "workAct" && x.TargetId == "bin-sk" && x.Disposition == "structural" && x.ReasonCode == "bridgeCollapsed"),
                "CancelStep on seek walk with structural disposition must suppress (NextAction, TargetId).");
        }

        void ExpectCancelTamper(string tag, Action<JsonObject> mutate)
        {
            string p = Path.Combine(root, $"cancel-tamper-{tag}.sim");
            WriteTamperedCheckpoint(p, null, extSlot, mutate);
            Reject<InvalidDataException>(() =>
            {
                using var _ = EngineSession.Connect(cfg, p);
            });
        }

        ExpectCancelTamper("active-token-overlap", r =>
        {
            var dMind = r["behavior"]!["autonomy"]!["minds"]!.AsArray().OfType<JsonObject>()
                .First(m => m["profile"]!["actorId"]!.GetValue<string>() == "d1");
            var activeTok = dMind["step"]!["token"]!.GetValue<string>();
            var sc = r["behavior"]!["autonomy"]!["stepCancellations"]!.AsArray().OfType<JsonObject>()
                .First(c => c["request"]!["actorId"]!.GetValue<string>() == "d1");
            sc["request"]!.AsObject()["token"] = activeTok;
            sc["result"]!["step"]!.AsObject()["token"] = activeTok;
        });
        ExpectCancelTamper("bad-action-dest", r =>
        {
            var sc = r["behavior"]!["autonomy"]!["stepCancellations"]!.AsArray().OfType<JsonObject>()
                .First(c => c["request"]!["actorId"]!.GetValue<string>() == "d1");
            sc["result"]!["step"]!.AsObject()["destination"] = "haven";
        });
        ExpectCancelTamper("dup-evidence-hist", r =>
        {
            var arr = r["behavior"]!["autonomy"]!["stepCancellationEvidenceIds"]!.AsArray();
            arr.Add(arr[0]!.DeepClone());
        });
        ExpectCancelTamper("empty-cancellations", r =>
        {
            var aut = r["behavior"]!["autonomy"]!.AsObject();
            aut["stepCancellations"] = new JsonArray();
            aut.Remove("stepCancellationEvidenceIds");
        });
        ExpectCancelTamper("empty-cancellations-with-hist", r =>
        {
            var aut = r["behavior"]!["autonomy"]!.AsObject();
            aut["stepCancellations"] = new JsonArray();
            aut["stepCancellationEvidenceIds"] = new JsonArray("spoofed");
        });
        ExpectCancelTamper("missing-live-evidence-hist", r =>
        {
            var arr = r["behavior"]!["autonomy"]!["stepCancellationEvidenceIds"]!.AsArray();
            for (int i = arr.Count - 1; i >= 0; i--)
                if (arr[i]!.GetValue<string>() == "ev-second") arr.RemoveAt(i);
        });

        // B. FIFO eviction order for 4096-entry StepCancellationEvidenceIds survives save/reload
        string fifoSlot = Path.Combine(root, "cancel-fifo.sim");
        var fifoCfg = new HostManifest(1, "cancel-fifo", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["stepCancellation"] = 1 }
        };
        using (var s = EngineSession.Connect(fifoCfg, fifoSlot))
        {
            s.BindActor(new("f1", "f1", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("slowAct", 1, "ration", 1, 5, [new("energy", 30)]));
            s.SupplyTarget(new("bin-f", "ration", 10, 1));
            s.SetupAutonomy(new([new("hub", [], ["bin-f"])], Execution: "host"));
            s.AddNeed(new("f1", "energy", 30));
            s.EnrollActor(new("f1", "hub", Threshold: 80));

            for (int i = 0; i < 4097; i++)
            {
                var st = s.AdvanceAutonomy(new(i, 8, i + 1)).Events.Single().Step!;
                s.CancelStep(new("f1", st.Token, i, $"ev-fifo-{i}", "fifoFill"));
            }
            s.Save();
        }
        using (var s = EngineSession.Connect(fifoCfg, fifoSlot))
        {
            long nextBatch = s.ReadAutonomy(new()).Batch;
            var s1 = s.AdvanceAutonomy(new(4097, 8, ++nextBatch)).Events.Single().Step!;
            s.CancelStep(new("f1", s1.Token, 4097, "ev-fifo-4097", "evictOldestAfterReload"));
            var s2 = s.AdvanceAutonomy(new(4098, 8, ++nextBatch)).Events.Single().Step!;
            Reject<ArgumentException>(() => s.CancelStep(new("f1", s2.Token, 4098, "ev-fifo-4096", "recentOverwrittenStillHeld")),
                "Stale or conflicting");
            Reject<ArgumentException>(() => s.CancelStep(new("f1", s2.Token, 4098, "ev-fifo-1", "secondOldestStillHeld")),
                "Stale or conflicting");
            Require(s.CancelStep(new("f1", s2.Token, 4098, "ev-fifo-0", "oldestEvictedCleanly")).Kind == "stepCancelled",
                "Expected oldest FIFO evidenceId ev-fifo-0 to be evicted cleanly at 4096 capacity across reload.");
        }

        // C. Multi-actor interleaved same-tick and cross-tick FIFO order survives save/reload
        string multiFifoSlot = Path.Combine(root, "cancel-fifo-multi.sim");
        using (var s = EngineSession.Connect(fifoCfg with { World = "cancel-fifo-multi" }, multiFifoSlot))
        {
            s.BindActor(new("a1", "a1", "worker"));
            s.BindActor(new("b1", "b1", "worker"));
            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 30));
            s.DefineAction(new("slowAct", 1, "ration", 1, 9_000, [new("energy", 30)]));
            s.SupplyTarget(new("bin-mf", "ration", 20, 1));
            s.SetupAutonomy(new([new("hub", [], ["bin-mf"])], Execution: "host"));
            s.AddNeed(new("a1", "energy", 30));
            s.AddNeed(new("b1", "energy", 30));
            s.EnrollActor(new("a1", "hub", Threshold: 80));
            s.EnrollActor(new("b1", "hub", Threshold: 80));

            var initSteps = s.AdvanceAutonomy(new(0, 8, 1)).Events.ToDictionary(e => e.ActorId, e => e.Step!);
            // Cancel b1 BEFORE a1 at tick 0 -> live FIFO order is ["ev-b0", "ev-a0"]
            s.CancelStep(new("b1", initSteps["b1"].Token, 0, "ev-b0", "bFirst"));
            s.CancelStep(new("a1", initSteps["a1"].Token, 0, "ev-a0", "aSecond"));
            s.Save();
        }
        using (var s = EngineSession.Connect(fifoCfg with { World = "cancel-fifo-multi" }, multiFifoSlot))
        {
            long batch = s.ReadAutonomy(new()).Batch;
            var firstAdv = s.AdvanceAutonomy(new(0, 8, ++batch)).Events.ToDictionary(e => e.ActorId, e => e.Step!);
            s.CancelStep(new("a1", firstAdv["a1"].Token, 0, "ev-a1", "aOverwrite1"));
            for (int i = 2; i <= 4096; i++)
            {
                var st = s.AdvanceAutonomy(new(i, 8, ++batch)).Events.Single(e => e.ActorId == "a1").Step!;
                s.CancelStep(new("a1", st.Token, i, $"ev-a{i}", "fillAfterA0"));
            }
            // Now FIFO order MUST still be ["ev-b0", "ev-a0", "ev-a1", ..., "ev-a4096"], and b1 still holds firstAdv["b1"]!
            s.Save();
        }
        using (var s = EngineSession.Connect(fifoCfg with { World = "cancel-fifo-multi" }, multiFifoSlot))
        {
            var bView = s.ReadAutonomy(new("b1")).Actor!;
            Require(bView.Step != null, "Expected b1 pending step preserved across reload.");
            // Overwrite b1 -> moves ev-b0 (index 0) to historical (4097 historical > 4096 -> ev-b0 evicted while ev-a0 stays retained!)
            s.CancelStep(new("b1", bView.Step!.Token, 4096, "ev-b1", "bEvictOldest"));
            long batch = s.ReadAutonomy(new()).Batch;
            var bNext = s.AdvanceAutonomy(new(4096, 8, ++batch)).Events.Single(e => e.ActorId == "b1").Step!;
            Reject<ArgumentException>(() => s.CancelStep(new("b1", bNext.Token, 4096, "ev-a0", "a0MustStayRetained")),
                "Stale or conflicting");
            Require(s.CancelStep(new("b1", bNext.Token, 4096, "ev-b0", "b0WasOldestEvicted")).Kind == "stepCancelled",
                "Expected ev-b0 to be evicted ahead of ev-a0 via preserved multi-actor FIFO order.");
        }
    }

    private static void CheckCaravanSponsorship(string root)
    {
        string slot = Path.Combine(root, "sponsor.sim");
        HostManifest cfg = new(
            1,
            "sponsor-w",
            ["actorIds", "witnesses", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
            ["identity", "memory", "social", "deliberation", "behavior", "affect", "economy", "commerce", "network"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int>
            {
                ["caravanSponsorship"] = 1,
                ["stepCancellation"] = 1
            }
        };

        string baselineNoSponsorDigest;
        using (var s = EngineSession.Connect(cfg, slot))
        {
            foreach (string id in new[] { "patron", "lead1", "lead2", "escort1", "other", "retiredSponsor" })
                s.BindActor(new(id, id, id == "patron" || id == "retiredSponsor" ? "coordinator" : "courier",
                    Capabilities: id == "patron" ? ["witness"] : null));
            s.RegisterActor("patron");

            s.OpenAccount(new("patron", "coin", 200));
            s.OpenAccount(new("lead1", "coin", 200));
            s.Trade(new("lot-default", "stock", "patron", 0, Site: "origin", Good: "ore", Units: 6));
            s.Trade(new("lot-explicit", "stock", "patron", 0, Site: "origin", Good: "timber", Units: 4));
            s.Trade(new("lot-lead", "stock", "lead1", 0, Site: "origin", Good: "ore", Units: 3));

            s.DefineNeed(new("energy", 100, 1, Weight: 3));
            s.DefineResource(new("ration", 30));
            s.DefineAction(new("work", 1, "ration", 1, 5, [new("energy", 30)]));
            s.SupplyTarget(new("bin-sp", "ration", 20, 1));
            s.SetupAutonomy(new([new("origin", [], ["bin-sp"])], Execution: "host"));
            s.DefineProcedure(new("p-sp", 1,
                [new("op-sp", "raw", "done", 2, null, "ration", 1, Effects: [new("energy", -5)])]));
            s.AddNeed(new("patron", "energy", 60));
            s.EnrollActor(new("patron", "origin", Threshold: 80));

            s.DefineSettlement(new("ds-1", 0, "origin"));
            s.DefineSettlement(new("ds-2", 0, "dest"));
            s.DefineRoute(new("dr-1", 0, "r-1", "origin", "dest", 1, 3));

            // Validation failures on SponsorId
            Reject<ArgumentException>(() => s.DispatchCaravan(new("bad-1", 0, "c-bad", "r-1", "origin", "dest", "lead1", SponsorId: "unknown")),
                "active known identity");
            Reject<ArgumentException>(() => s.DispatchCaravan(new("bad-2", 0, "c-bad", "r-1", "origin", "dest", "lead1", SponsorId: "lead1")),
                "cannot also accompany");
            Reject<ArgumentException>(() => s.DispatchCaravan(new("bad-3", 0, "c-bad", "r-1", "origin", "dest", "lead1",
                    EscortIds: ["escort1"], SponsorId: "escort1")),
                "cannot also accompany");
            Reject<ArgumentException>(() => s.DispatchCaravan(new("bad-mig", 0, "c-bad", "r-1", "origin", "dest", "lead1",
                    MigrantIds: ["other"], SponsorId: "other")),
                "cannot also accompany");
            Require(s.RecordSocial(new("ex-ret", 0, "retiredSponsor", "exit")), "Exit social event for retiredSponsor failed.");
            Reject<ArgumentException>(() => s.DispatchCaravan(new("bad-ret", 0, "c-bad", "r-1", "origin", "dest", "lead1",
                    SponsorId: "retiredSponsor")),
                "active known identity");
            Reject<ArgumentException>(() => s.DispatchCaravan(new("bad-own", 0, "c-bad", "r-1", "origin", "dest", "lead1",
                    Cargo: [new("lot-default", "ore", 1, OwnerId: "other")], SponsorId: "patron")),
                "must be the caravan sponsor");

            // Baseline caravan without SponsorId to verify null SponsorId view & ManifestDigest opt-out format
            Require(s.DispatchCaravan(new("dc-0", 0, "car-plain", "r-1", "origin", "dest", "lead1",
                Cargo: [new("lot-lead", "ore", 3)])), "Plain caravan dispatch failed.");
            var plainView = s.NetworkStatus(new(CaravanId: "car-plain")).Caravans.Single();
            Require(plainView.SponsorId == null, "Expected null SponsorId on non-sponsored caravan.");
            baselineNoSponsorDigest = plainView.ManifestDigest;

            // Dispatch TWO simultaneous caravans with the SAME SponsorId = "patron"!
            // car-1 uses omitted Cargo.OwnerId (defaults to SponsorId "patron")!
            Require(s.DispatchCaravan(new("dc-1", 0, "car-1", "r-1", "origin", "dest", "escort1",
                Cargo: [new("lot-default", "ore", 6)], CoinEscrow: 20, CoinAccount: "patron", SponsorId: "patron")),
                "Sponsored car-1 dispatch failed.");
            // Verify an active sponsor can still receive local Affect events while sponsoring in-transit caravans
            s.Observe(new("ev-p", 0, "Supply concern at origin.", ["patron"], Site: "origin", Subject: "ore"));
            s.RecordAffect(new("af-p", 0, "patron", "hardship", "ev-p", Site: "origin", Intensity: 2));
            // car-2 uses explicit Cargo.OwnerId = "patron" while car-1 is STILL inTransit!
            Require(s.DispatchCaravan(new("dc-2", 0, "car-2", "r-1", "origin", "dest", "lead2",
                Cargo: [new("lot-explicit", "timber", 4, OwnerId: "patron")], CoinEscrow: 15, CoinAccount: "patron", SponsorId: "patron")),
                "Concurrent sponsored car-2 dispatch failed.");

            // Conflicting SponsorId on EventId replay rejected; exact replay returns false
            Require(!s.DispatchCaravan(new("dc-1", 0, "car-1", "r-1", "origin", "dest", "escort1",
                Cargo: [new("lot-default", "ore", 6)], CoinEscrow: 20, CoinAccount: "patron", SponsorId: "patron")),
                "Expected idempotent false on replay of dc-1.");
            Reject<InvalidOperationException>(() => s.DispatchCaravan(new("dc-1", 0, "car-1", "r-1", "origin", "dest", "escort1",
                Cargo: [new("lot-default", "ore", 6)], CoinEscrow: 20, CoinAccount: "patron", SponsorId: "other")),
                "different caravan dispatch");

            // In-transit escort1 CANNOT serve as SponsorId on another caravan
            Reject<InvalidOperationException>(() => s.DispatchCaravan(new("bad-in", 0, "c-bad2", "r-1", "origin", "dest", "other",
                SponsorId: "escort1")), "already in transit");
            // While lead1 IS inTransit (blocked from CancelStep), sponsor "patron" REMAINS FREE for Autonomy + Affect + Orders!
            Require(s.NetworkStatus(new(ActorId: "patron")).Caravans.Length == 2,
                "NetworkQuery.ActorId did not match both sponsored caravans.");

            var patronStep = s.AdvanceAutonomy(new(0, 8, 1)).Events.Single(e => e.ActorId == "patron").Step!;
            Require(patronStep.ActionId == "work", "Sponsor should run local Autonomy concurrently with sponsored caravans.");
            // Patron can also CancelStep cleanly (not inTransit), unlike escort1/lead1!
            s.CancelStep(new("patron", patronStep.Token, 0, "cp-1", "reallocate"));
            Require(s.OpenOrder(new("ord-p", "patron", "crate", 1, "raw", "p-sp", 1, "done", "origin", "ops", 10)),
                "Sponsor should accept local work order while caravans transit.");

            // Enroll lead1 and confirm in-transit participant is still blocked from local Autonomy/CancelStep
            Reject<ArgumentException>(() => s.EnrollActor(new("lead1", "origin")), "In-transit");
            // Active sponsor can run Deliberation (SetAmbition / SuggestAction) concurrently while caravans transit
            Require(s.SetAmbition(new("patron", "energy", 1, 10) { AdviceLimit = 10 }), "SetAmbition for sponsor failed.");
            Require(s.SuggestAction(new("patron", 1, "adv-p", "work", 10, 0)), "SuggestAction for sponsor failed.");

            // Abort car-2 -> cargo returns to "patron" at "origin"; Arrive car-1 -> cargo arrives for "patron" at "dest"
            long carBatch = 1;
            AdvanceToTick(s, 1, ref carBatch);
            Require(s.ReportCaravanEvent(new("ce-abort", 1, "car-2", "abort", Reason: "weather")), "Abort car-2 failed.");
            AdvanceToTick(s, 3, ref carBatch);
            s.ArriveCaravan(new("ac-plain", 3, "car-plain"));
            s.ArriveCaravan(new("ac-1", 3, "car-1"));

            var trade = s.ReadTrade();
            Require(trade.Lots.Any(l => l.Owner == "patron" && l.Site == "dest" && l.Good == "ore" && l.Units == 6),
                "Sponsored car-1 cargo did not deliver to SponsorId at dest.");
            Require(trade.Lots.Any(l => l.Owner == "patron" && l.Site == "origin" && l.Good == "timber" && l.Units == 4),
                "Aborted sponsored car-2 cargo did not return to SponsorId at origin.");
            Require(trade.Lots.Any(l => l.Owner == "lead1" && l.Site == "dest" && l.Good == "ore" && l.Units == 3),
                "Non-sponsored plain caravan cargo missing.");
            Require(baselineNoSponsorDigest.Length == 64, "Invalid baseline digest.");
            s.Save();
        }

        using (var s = EngineSession.Connect(cfg, slot))
        {
            var netView = s.NetworkStatus(new(ActorId: "patron", IncludeCompleted: true));
            Require(netView.Caravans.Length == 2 && netView.Caravans.All(c => c.SponsorId == "patron"),
                "Sponsored caravans lost SponsorId across reload.");
            var plainView = s.NetworkStatus(new(CaravanId: "car-plain", IncludeCompleted: true)).Caravans.Single();
            Require(plainView.SponsorId == null && plainView.ManifestDigest != "",
                "Non-sponsored caravan view changed after reload.");
        }

        // Verify Workday-scheduled actor is allowed as SponsorId while blocked as LeaderId
        string wdSlot = Path.Combine(root, "sponsor-workday.sim");
        var wdCfg = new HostManifest(1, "wd-sp",
            ["actorIds", "placeIds", "goodIds", "accountIds", "openingBalances"],
            ["identity", "economy", "workday", "network"])
        { 
            RequiresCapabilities = new Dictionary<string, int> { ["caravanSponsorship"] = 1 }
        };
        using (var s = EngineSession.Connect(wdCfg, wdSlot))
        {
            s.BindActor(new("sched1", "sched1", "worker", Capabilities: ["paidWork"]));
            s.BindActor(new("freeLead", "freeLead", "courier"));
            s.OpenAccount(new("sched1", "coin", 100));
            s.OpenAccount(new("freeLead", "coin", 100));
            s.OpenAccount(new("employer", "coin", 100));
            s.SetUpWorkday(new([new("sched1", "origin", "sched1")],
                [new("wr-1", "origin", "dest", "ore", "employer", 10, 2, 1, 2, 5, 4)]));
            s.DefineSettlement(new("ws-1", 0, "origin"));
            s.DefineSettlement(new("ws-2", 0, "dest"));
            s.DefineRoute(new("wr-1", 0, "r-wd", "origin", "dest", 1, 2));
            Reject<ArgumentException>(() => s.DispatchCaravan(new("wd-bad", 0, "c-wd-bad", "r-wd", "origin", "dest", "sched1",
                SponsorId: "freeLead")), "Workday owns");
            Require(s.DispatchCaravan(new("wd-ok", 0, "c-wd-ok", "r-wd", "origin", "dest", "freeLead",
                SponsorId: "sched1")), "Workday-scheduled actor should be allowed as SponsorId.");
        }

        // Verify settleEstate is blocked while sponsored caravanCargo (CoinEscrow=0) is in transit, and succeeds after arrival
        string estSlot = Path.Combine(root, "sponsor-estate.sim");
        var estCfg = new HostManifest(1, "est-sp",
            ["actorIds", "accountIds", "openingBalances"],
            ["identity", "social", "economy", "institutions", "commerce", "network"])
        { 
            RequiresCapabilities = new Dictionary<string, int> { ["caravanSponsorship"] = 1 }
        };
        using (var s = EngineSession.Connect(estCfg, estSlot))
        {
            foreach (string id in new[] { "patron", "heir", "m2", "m3", "lead" })
                s.BindActor(new(id, id, "citizen"));
            s.OpenAccount(new("patron", "coin", 50));
            s.OpenAccount(new("heir", "coin", 0));
            s.OpenAccount(new("m2", "coin", 0));
            s.OpenAccount(new("m3", "coin", 0));
            s.OpenAccount(new("fund", "coin", 0));
            s.RecordSocial(new("grp-e", 0, "patron", "found", Subject: "guild"));
            foreach (string mem in new[] { "heir", "m2", "m3" })
            {
                s.RecordSocial(new($"join-{mem}", 0, mem, "join", Subject: "guild"));
                s.RecordSocial(new($"vote-{mem}", 0, mem, "support", Subject: "guild", Other: "patron"));
            }
            Require(s.Govern(new("char-e", 0, "guild", "patron", "charter", Account: "fund", Site: "origin")), "Charter failed.");
            Require(s.Govern(new("dep-e", 0, "guild", "patron", "dependent", Other: "heir")), "Dependent failed.");
            Require(s.Govern(new("nom-e", 0, "guild", "patron", "nominate", Other: "heir")), "Nominate failed.");
            Require(s.Govern(new("mat-e", 0, "guild", "patron", "mature", Other: "heir")), "Mature failed.");
            Require(s.Govern(new("acc-e", 0, "guild", "heir", "acceptEstate", Other: "patron", Reference: "nom-e")), "AcceptEstate failed.");

            s.Trade(new("lot-est", "stock", "patron", 0, Site: "origin", Good: "ore", Units: 5));
            s.DefineSettlement(new("es-1", 0, "origin"));
            s.DefineSettlement(new("es-2", 0, "dest"));
            s.DefineRoute(new("er-1", 0, "r-est", "origin", "dest", 1, 2));
            Require(s.DispatchCaravan(new("dc-est", 0, "car-est", "r-est", "origin", "dest", "lead",
                Cargo: [new("lot-est", "ore", 5)], CoinEscrow: 0, SponsorId: "patron")),
                "Dispatch sponsored estate caravan failed.");

            Reject<ArgumentException>(() => s.Govern(new("settle-blocked", 0, "guild", "patron", "settleEstate",
                Other: "heir", Reference: "nom-e", Amount: 50)), "Invalid terms");

            s.ArriveCaravan(new("ac-est", 2, "car-est"));
            Require(s.Govern(new("settle-ok", 2, "guild", "patron", "settleEstate", Other: "heir", Reference: "nom-e", Amount: 50)),
                "settleEstate should succeed once sponsored caravan cargo arrives.");
            var lots = s.ReadTrade().Lots;
            Require(lots.Any(l => l.Owner == "heir" && l.Holder == "heir" && l.Site == "dest" && l.Good == "ore" && l.Units == 5),
                "Delivered sponsored cargo did not inherit cleanly to heir.");
        }

        // Verify sponsored CoinEscrow (zero cargo) blocks exit, death, migrate, and RetireActor (live, parked, and NetworkBook.Restore tamper)
        string escSlot = Path.Combine(root, "sponsor-escrow-depart.sim");
        var escCfg = new HostManifest(1, "esc-sp",
            ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
            ["identity", "social", "economy", "behavior", "network"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int>
            {
                ["caravanSponsorship"] = 1,
                ["stepCancellation"] = 1
            }
        };
        var escParkedCfg = new HostManifest(1, "esc-sp",
            ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
            ["identity", "social", "economy", "behavior"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(escCfg, escSlot))
        {
            s.BindActor(new("patron", "patron", "coordinator"));
            s.BindActor(new("escHolder", "escHolder", "coordinator"));
            s.BindActor(new("lead", "lead", "courier"));
            s.BindActor(new("lead2", "lead2", "courier"));
            s.BindActor(new("gone", "gone", "citizen"));
            s.OpenAccount(new("patron", "coin", 100));
            s.OpenAccount(new("escHolder", "coin", 100));
            s.OpenAccount(new("gone", "coin", 100));
            s.RecordLifecycle(new("lc-eh0", 0, "escHolder", "arrive", HomeSite: "origin"));
            Require(s.RecordSocial(new("ex-gone", 0, "gone", "exit")), "Initial exit for gone failed.");

            s.DefineNeed(new("energy", 100, 0, Weight: 3));
            s.DefineResource(new("ration", 20));
            s.DefineAction(new("work", 1, "ration", 1, 5, [new("energy", 30)]));
            s.SupplyTarget(new("bin-es", "ration", 10, 1));
            s.SetupAutonomy(new([new("origin", [], ["bin-es"])], Execution: "host"));
            s.AddNeed(new("patron", "energy", 100));
            s.EnrollActor(new("patron", "origin", Threshold: 80));

            s.DefineSettlement(new("es-o", 0, "origin"));
            s.DefineSettlement(new("es-d", 0, "dest"));
            s.DefineRoute(new("er-o", 0, "r-esc", "origin", "dest", 1, 2));

            Reject<ArgumentException>(() => s.DefineSettlement(new("es-bad-t", 0, "badSite", TariffAccount: "gone")),
                "departed or retired");
            Reject<ArgumentException>(() => s.DispatchCaravan(new("dc-gone-acct", 0, "c-bad-a", "r-esc", "origin", "dest", "lead",
                CoinEscrow: 10, CoinAccount: "gone")), "departed or retired");
            Require(s.DispatchCaravan(new("dc-esc", 0, "car-esc", "r-esc", "origin", "dest", "lead",
                CoinEscrow: 20, CoinAccount: "patron", SponsorId: "patron")), "Dispatch zero-cargo sponsored CoinEscrow failed.");
            Require(s.DispatchCaravan(new("dc-esc-h", 0, "car-esc-h", "r-esc", "origin", "dest", "lead2",
                CoinEscrow: 20, CoinAccount: "escHolder", SponsorId: "escHolder")), "Dispatch non-enrolled escHolder CoinEscrow failed.");
            Reject<ArgumentException>(() => s.ReportCaravanEvent(new("ce-loss-gone", 0, "car-esc", "loss", CoinLost: 5, CoinLossAccount: "gone")),
                "departed or retired");

            // Live guards against non-succession departure while CoinEscrow is in transit
            Reject<InvalidOperationException>(() => s.RetireActor(new("esc-sp", "ret-live", "patron", 1, 0, 0, "done")), "custody");
            Reject<ArgumentException>(() => s.RecordSocial(new("ex-live", 0, "patron", "exit")), "commitments");
            Reject<ArgumentException>(() => s.RecordSocial(new("ex-eh-live", 0, "escHolder", "exit")), "commitments");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("dth-eh-live", 0, "escHolder", "death")), "holdings");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("mig-eh-live", 0, "escHolder", "migrate")), "commitments");

            // Park "network" and verify parkedNetworkAccounts still blocks exit, death, and migrate!
            s.Configure(escParkedCfg);
            Reject<ArgumentException>(() => s.RecordSocial(new("ex-park", 0, "patron", "exit")), "commitments");
            Reject<ArgumentException>(() => s.RecordSocial(new("ex-eh-park", 0, "escHolder", "exit")), "commitments");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("dth-eh-park", 0, "escHolder", "death")), "holdings");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("mig-eh-park", 0, "escHolder", "migrate")), "commitments");

            s.Configure(escCfg);
            s.Save();
        }

        // Tamper checkpoint with trailing social exit for active CoinAccount "escHolder" -> NetworkBook.Restore must reject
        string badEscortExit = Path.Combine(root, "sponsor-escrow-tamper-exit.sim");
        WriteTamperedCheckpoint(badEscortExit, null, escSlot, r =>
        {
            var evs = r["social"]!["events"]!.AsArray();
            evs.Add(new JsonObject
            {
                ["eventId"] = "tamper-exit-escHolder",
                ["tick"] = 0,
                ["actorId"] = "escHolder",
                ["kind"] = "exit"
            });
        });
        Reject<InvalidDataException>(() =>
        {
            using var _ = EngineSession.Connect(escCfg, badEscortExit);
        });

        using (var s = EngineSession.Connect(escCfg, escSlot))
        {
            long batch = 0;
            AdvanceToTick(s, 2, ref batch);
            Reject<ArgumentException>(() => s.ArriveCaravan(new("ac-payout-gone", 2, "car-esc", PayoutAccount: "gone")),
                "departed or retired");
            Require(s.ArriveCaravan(new("ac-esc", 2, "car-esc")), "ArriveCaravan car-esc failed.");
            Require(s.ArriveCaravan(new("ac-esc-h", 2, "car-esc-h")), "ArriveCaravan car-esc-h failed.");
            s.Save();
        }

        // Tamper completed checkpoint with a mid-transit exit for escHolder between dc-esc-h (tick 0) and ac-esc-h (tick 2)
        string badMidExit = Path.Combine(root, "sponsor-escrow-tamper-mid-exit.sim");
        WriteTamperedCheckpoint(badMidExit, null, escSlot, r =>
        {
            var evs = r["social"]!["events"]!.AsArray();
            evs.Add(new JsonObject
            {
                ["eventId"] = "tamper-mid-exit-escHolder",
                ["tick"] = 1,
                ["actorId"] = "escHolder",
                ["kind"] = "exit"
            });
            foreach (var node in r["network"]!["events"]!.AsArray())
            {
                if (node is JsonObject row && row["arriveCaravan"] != null)
                    row["socialCount"] = 2;
            }
        });
        Reject<InvalidDataException>(() =>
        {
            using var _ = EngineSession.Connect(escCfg, badMidExit);
        });

        // Tamper restored DefineSettlement to reference departed TariffAccount "gone" -> NetworkBook.Restore must reject
        string badTariffGone = Path.Combine(root, "sponsor-escrow-tamper-tariff-gone.sim");
        WriteTamperedCheckpoint(badTariffGone, null, escSlot, r =>
        {
            r["network"]!["events"]![0]!["defineSettlement"]!["tariffAccount"] = "gone";
        });
        Reject<InvalidDataException>(() =>
        {
            using var _ = EngineSession.Connect(escCfg, badTariffGone);
        });
        // Clean session reopen with network active and verify post-arrival exit succeeds
        using (var s = EngineSession.Connect(new(1, "esc-after", ["actorIds", "accountIds", "openingBalances"], ["identity", "social", "economy", "network"]),
            Path.Combine(root, "sponsor-escrow-after.sim")))
        {
            s.BindActor(new("patron", "patron", "coordinator"));
            s.BindActor(new("lead", "lead", "courier"));
            s.OpenAccount(new("patron", "coin", 100));
            s.DefineSettlement(new("eo", 0, "origin"));
            s.DefineSettlement(new("ed", 0, "dest"));
            s.DefineRoute(new("er", 0, "r-esc2", "origin", "dest", 1, 2));
            Require(s.DispatchCaravan(new("dc-esc2", 0, "car-esc2", "r-esc2", "origin", "dest", "lead",
                CoinEscrow: 20, CoinAccount: "patron", SponsorId: "patron")), "Dispatch after setup failed.");
            Reject<ArgumentException>(() => s.RecordSocial(new("ex-mid", 0, "patron", "exit")), "commitments");
            Require(s.ArriveCaravan(new("ac-esc2", 2, "car-esc2")), "Arrive after failed.");
            Require(s.RecordSocial(new("ex-after", 2, "patron", "exit")), "Sponsor with CoinEscrow should exit cleanly once caravan arrives.");
        }
    }
}
