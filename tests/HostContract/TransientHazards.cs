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

internal static class TransientHazardsContract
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

    private static string ExtractJsonPayload(string checkpointPath)
    {
        byte[] raw = File.ReadAllBytes(checkpointPath);
        int nl = Array.IndexOf(raw, (byte)'\n');
        Require(nl > 0, "Invalid checkpoint framing.");
        string header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        byte[] body = raw[(nl + 1 + 32)..];
        if (header == "SocietySim.Host/1\n")
            return Encoding.UTF8.GetString(body);

        using var ms = new MemoryStream(body);
        using var br = new BrotliStream(ms, CompressionMode.Decompress);
        using var sr = new StreamReader(br, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private static void WriteTamperedPlain(string checkpointPath, Action<JsonObject> mutate)
    {
        string json = ExtractJsonPayload(checkpointPath);
        var root = JsonNode.Parse(json)!.AsObject();
        mutate(root);
        byte[] payload = Encoding.UTF8.GetBytes(root.ToJsonString());
        byte[] digest = SHA256.HashData(payload);
        byte[] header = Encoding.UTF8.GetBytes("SocietySim.Host/1\n");
        using var fs = new FileStream(checkpointPath, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(header);
        fs.Write(digest);
        fs.Write(payload);
    }

    private static void SetupBasicWorld(EngineSession s, bool withShelterSite = true, string execution = "sim",
        int retention = 100, bool divisible = true)
    {
        s.BindActor(new("hk-w1", "w1", "worker", [], [], ["permitted"], []));
        s.DefineNeed(new("energy", 100, 1));
        s.DefineResource(new("ration", 50));
        s.DefineAction(new("gather", 1, "ration", 6, 6, [new("energy", 60)], RequiredTag: "permitted")
        {
            Divisible = divisible
        });
        s.SupplyTarget(new("cache-1", "ration", 30, 1));
        s.AddNeed(new("w1", "energy", 30));

        Site[] sites = withShelterSite
            ? [
                new("field", ["shed"], ["cache-1"]),
                new("shed", ["field"], []) { Sheltered = true }
            ]
            : [
                new("park", ["alley"], ["cache-1"]),
                new("alley", ["park"], [])
            ];
        s.SetupAutonomy(new(sites, Execution: execution, Retention: retention));
        s.EnrollActor(new("w1", withShelterSite ? "field" : "park", Threshold: 80));
    }

    public static void Check(string directory)
    {
        // 1. Capabilities + zero-overhead parity when omitted
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("transientHazards", out var hzCap) && hzCap.Module == "behavior" && hzCap.Version == 1,
            "Missing transientHazards capability in ModuleCatalog.");

        var simManifest = new HostManifest(1, "v4-s4-sim", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        string zeroA = Path.Combine(directory, "v4s4-zero-a.sim");
        string zeroB = Path.Combine(directory, "v4s4-zero-b.sim");
        foreach (string slot in new[] { zeroA, zeroB })
        {
            using var s = EngineSession.Connect(simManifest, slot);
            SetupBasicWorld(s);
            s.AdvanceAutonomy(new(8, 16, 1));
            s.Save();
        }
        Require(File.ReadAllBytes(zeroA).SequenceEqual(File.ReadAllBytes(zeroB)),
            "Expected identical checkpoint bytes when hazards/shelter are unused.");

        // 2. ReportHazard validation, monotonic fence, replay, conflict, bounds
        string valSlot = Path.Combine(directory, "v4s4-val.sim");
        using (var s = EngineSession.Connect(simManifest, valSlot))
        {
            SetupBasicWorld(s);
            var h1 = new HazardReport("storm-1", "site", 40, "wind", 0, 10, 1, "sensor-a", ["shed", "field"]);
            Require(s.ReportHazard(h1), "Initial hazard report failed.");
            // Exact replay with different ordering of siteIds returns false
            Require(!s.ReportHazard(h1 with { SiteIds = ["field", "shed"] }),
                "Expected exact replay (different SiteIds ordering) to return false.");

            s.AdvanceAutonomy(new(2, 16, 1));
            // Conflicting current revision must fail BEFORE clock check (Tick=0 != clock=2)
            Reject<ArgumentException>(() => s.ReportHazard(h1 with { Severity = 50 }), "Conflicting hazard revision");
            // Stale revision must fail
            Reject<ArgumentException>(() => s.ReportHazard(h1 with { Tick = 2, Revision = 1, Severity = 50 }), "Conflicting hazard revision");
            var h2 = h1 with { Tick = 2, Revision = 2, Severity = 55 };
            Require(s.ReportHazard(h2), "Expected revision 2 hazard update to succeed.");
            Reject<ArgumentException>(() => s.ReportHazard(h2 with { Revision = 1 }), "Stale hazard revision");

            // Invalid fields
            Reject<ArgumentException>(() => s.ReportHazard(new("g-bad", "global", 20, "wind", 2, 5, 1, "sensor", ["field"])), "Global hazard");
            Reject<ArgumentException>(() => s.ReportHazard(new("s-empty", "site", 20, "wind", 2, 5, 1, "sensor", [])), "1..256");
            Reject<ArgumentException>(() => s.ReportHazard(new("s-dup", "site", 20, "wind", 2, 5, 1, "sensor", ["field", "field"])), "Duplicate siteId");
            Reject<ArgumentException>(() => s.ReportHazard(new("s-unk", "site", 20, "wind", 2, 5, 1, "sensor", ["unknown"])), "Unknown or retired");
            Reject<ArgumentException>(() => s.ReportHazard(new("t-bad", "global", 20, "wind", 1, 5, 1, "sensor")), "clock");
            Reject<ArgumentException>(() => s.ReportHazard(new("sev0", "global", 0, "wind", 2, 5, 1, "sensor")), "severity");
            Reject<ArgumentException>(() => s.ReportHazard(new("until", "global", 20, "wind", 2, 2, 1, "sensor")), "positive duration");
            Reject<ArgumentException>(() => s.ReportHazard(new("w-bad", "global", 20, "wind", 2, 5, 1, "sensor") { World = "other" }), "world mismatch");
        }

        // 3A. Sim preemption (elapsed > 0), progress preservation, mild/non-interruptible negative controls, resume after Until
        string simElapsedSlot = Path.Combine(directory, "v4s4-sim-el.sim");
        using (var s = EngineSession.Connect(simManifest, simElapsedSlot))
        {
            SetupBasicWorld(s);
            s.BeginDeltaFeed(new(Capacity: 64));
            // Actor starts 6-tick divisible gather at tick 0 -> Due=6
            var ev0 = s.AdvanceAutonomy(new(1, 16, 1)).Events.Single();
            Require(ev0.Kind == "act", $"Expected act at tick 0, got {ev0.Kind}");

            // Mild hazard (Severity=1 -> score=200 < action score) must NOT interrupt!
            Require(s.ReportHazard(new("mild-1", "global", 1, "drizzle", 1, 5, 1, "radar")),
                "Mild hazard failed to register.");
            Require(s.ReadAutonomy(new("w1")).Actor!.Step?.ActionId == "gather",
                "Mild hazard should not preempt high-value work.");

            // Escalate to high-severity at tick 2 -> elapsed=2 > 0, preempts cleanly to Progress.State="ready"
            s.AdvanceAutonomy(new(2, 16, 2));
            Require(s.ReportHazard(new("mild-1", "global", 60, "gale", 2, 9, 2, "radar")),
                "Escalated hazard failed.");
            var afterPreempt = s.ReadAutonomy(new("w1")).Actor!;
            Require(afterPreempt.Step == null && afterPreempt.Progress is { State: "ready", Completed: 2, Consumed: 2 },
                "Sim preemption did not save partial progress into 'ready' state.");

            // Advance to tick 3 -> walks shelter -> arrives sheltered at tick 3
            s.AdvanceAutonomy(new(3, 16, 3));
            var inShed = s.ReadAutonomy(new("w1")).Actor!;
            Require(inShed.Place == "shed" && inShed.Shelter is { Status: "sheltered" },
                $"Expected actor sheltered in shed at tick 3, got place={inShed.Place}, status={inShed.Shelter?.Status}.");

            // Advance past Until=9 -> expires hazard, walks back to field, resumes remaining 4 ticks (Due = 10 + 4 = 14)
            s.AdvanceAutonomy(new(15, 32, 4));
            var afterDone = s.ReadAutonomy(new("w1")).Actor!;
            Require(afterDone.Place == "field" && afterDone.Shelter == null &&
                    afterDone.Progress is { State: "finished", Completed: 2 },
                "Actor did not clear shelter and resume interrupted action after hazard expiry.");
            Require(s.ReadBehavior(new("w1", "cache-1")).Stock!.Units == 24,
                "Stock conservation failed across hazard preemption and resumption (expected 30 - 6 = 24).");

            var deltas = s.PollDeltas(new(0, 64)).Entries;
            Require(deltas.Any(e => e.Kind == "hazardReported" && e.ReferenceId == "mild-1") &&
                    deltas.Any(e => e.Kind == "hazardInterrupted" && e.ActorId == "w1" && e.ReferenceId == "mild-1") &&
                    deltas.Any(e => e.Kind == "hazardExpired" && e.ReferenceId == "mild-1"),
                "Missing causal hazard DeltaFeed entries.");
        }

        // 3B. Sim preemption when reported at elapsed == 0 -> NextHazardEventTick wakes at last.Tick + 1!
        string simZeroSlot = Path.Combine(directory, "v4s4-sim-el0.sim");
        using (var s = EngineSession.Connect(simManifest, simZeroSlot))
        {
            SetupBasicWorld(s);
            s.BeginDeltaFeed(new(Capacity: 64));
            var ev0 = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single();
            Require(ev0.Kind == "act", "Expected act at tick 0.");
            // Report at tick 0 when elapsed == 0 -> cannot interrupt at tick 0 cleanly
            s.ReportHazard(new("gale-0", "global", 60, "gale", 0, 8, 1, "radar"));
            Require(s.ReadAutonomy(new("w1")).Actor!.Step?.ActionId == "gather",
                "Zero-elapsed step must wait until next tick before interrupting.");

            // AdvanceAutonomy(Until=3) must step to tick 1 via NextHazardEventTick, interrupt with Completed=1, and shelter at shed!
            s.AdvanceAutonomy(new(3, 16, 2));
            var at3 = s.ReadAutonomy(new("w1")).Actor!;
            Require(at3.Place == "shed" && at3.Shelter is { Status: "sheltered" } &&
                    at3.Progress is { State: "ready", Completed: 1 },
                $"Expected tick-1 preemption with Completed=1 and sheltered at shed, got place={at3.Place}, status={at3.Shelter?.Status}, completed={at3.Progress?.Completed}.");
            s.AdvanceAutonomy(new(16, 32, 3));
            Require(s.ReadBehavior(new("w1", "cache-1")).Stock!.Units == 24,
                "Expected full single-action completion after tick-1 preemption.");
        }

        // 3C. Non-interruptible (divisible=false) negative control
        string nonIntSlot = Path.Combine(directory, "v4s4-nonint.sim");
        using (var s = EngineSession.Connect(simManifest, nonIntSlot))
        {
            SetupBasicWorld(s, divisible: false);
            s.AdvanceAutonomy(new(0, 16, 1));
            s.ReportHazard(new("gale-ni", "global", 90, "gale", 0, 12, 1, "radar"));
            s.AdvanceAutonomy(new(3, 16, 2));
            Require(s.ReadAutonomy(new("w1")).Actor!.Step?.ActionId == "gather",
                "Indivisible action must not be auto-preempted.");
            s.AdvanceAutonomy(new(7, 16, 3));
            Require(s.ReadAutonomy(new("w1")).Actor!.Place == "shed",
                "Actor should seek shelter once indivisible action finishes while hazard active.");
        }

        // 4. Host mode non-forgery + HostInterruptSuggested + attested InterruptActivity / ContinueActivity
        var hostManifest = new HostManifest(1, "v4-s4-host", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        string hostSlot = Path.Combine(directory, "v4s4-host.sim");
        using (var s = EngineSession.Connect(hostManifest, hostSlot))
        {
            SetupBasicWorld(s, execution: "host");
            s.BeginDeltaFeed(new(Capacity: 64));
            var step = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single().Step!;
            Require(step.Purpose == "act", "Expected host act awaiting receipt.");
            s.AdvanceAutonomy(new(2, 16, 2));
            s.ReportHazard(new("gale-h", "global", 70, "gale", 2, 20, 1, "radar"));

            // Engine NEVER forges physical interruption on host-owned actors!
            var hView = s.HazardStatus(new(ActiveOnly: true));
            Require(s.ReadAutonomy(new("w1")).Actor!.Step?.Token == step.Token &&
                    hView.ExposedActors.Single() is { ActorId: "w1", HostInterruptSuggested: true },
                "Expected host step untouched and HostInterruptSuggested=true.");

            // Host attests physical progress (Completed=2), then advances -> shelter walk requested
            Require(s.InterruptActivity(new("w1", step.Token, 2, "gale", "host")),
                "Host InterruptActivity failed.");
            var walk = s.AdvanceAutonomy(new(2, 16, 3)).Events.Single().Step!;
            Require(walk.Purpose == "shelter" && walk.Destination == "shed",
                $"Expected shelter walk step to shed, got {walk.Purpose} -> {walk.Destination}.");
            s.AdvanceAutonomy(new(3, 16, 4));
            s.RespondAutonomy(new("w1", walk.Token, true));
            Require(s.ReadAutonomy(new("w1")).Actor!.Place == "shed", "Host shelter arrival failed.");

            // Host clears hazard early (Active=false) -> ContinueActivity("resume") -> finishes remaining 4 ticks
            Require(s.ReportHazard(new("gale-h", "global", 0, "gale", 3, 3, 2, "radar", Active: false)),
                "Expected early hazard clear to succeed.");
            Require(s.HazardStatus(new(ActiveOnly: true)).Hazards.Length == 0,
                "Cleared hazard remained effective.");
            Require(s.ContinueActivity(new("w1", step.Token, "resume")), "Expected ContinueActivity resume to succeed.");
            var retWalk = s.AdvanceAutonomy(new(3, 16, 5)).Events.Single().Step!;
            Require(retWalk.Purpose == "seek" && retWalk.Destination == "field", "Expected return to cache target.");
            s.AdvanceAutonomy(new(4, 16, 6));
            s.RespondAutonomy(new("w1", retWalk.Token, true));
            var remAct = s.AdvanceAutonomy(new(4, 16, 7)).Events.Single().Step!;
            s.AdvanceAutonomy(new(8, 16, 8));
            s.RespondAutonomy(new("w1", remAct.Token, true));
            Require(s.ReadBehavior(new("w1", "cache-1")).Stock!.Units == 24, "Host resumed work stock mismatch.");
        }

        // 5. Unreachable shelter anti-ping-pong + dynamic shelter/expose recovery + site hazard targeting a sheltered site
        string pingSlot = Path.Combine(directory, "v4s4-pingpong.sim");
        using (var s = EngineSession.Connect(simManifest, pingSlot))
        {
            SetupBasicWorld(s, withShelterSite: false, retention: 4);
            s.ReportHazard(new("gale-pp", "global", 70, "gale", 0, 60, 1, "radar"));
            // Tick 0: inspects park, seeks alley; Tick 1: arrives at alley, sees unsheltered -> shelterBlocked!
            var ev = s.AdvanceAutonomy(new(25, 64, 1)).Events;
            int shelterWalks = ev.Count(e => e.Kind == "shelter");
            Require(shelterWalks == 1, $"Expected exact 1 exploration walk then shelterBlocked (no ping-pong), saw {shelterWalks} shelter walks.");
            var stBlocked = s.ReadAutonomy(new("w1")).Actor!;
            Require(stBlocked.Place == "alley" && stBlocked.Shelter is { Status: "blocked" } &&
                    stBlocked.Choice?.Reason == "shelterBlocked",
                "Expected shelterBlocked state after checking all reachable sites.");

            // Dynamic shelter construction at park wakes blocked actor cleanly at tick 25 -> moves into sheltered park!
            Require(s.ReviseHabitat(new(1, "shelter", "park")), "Expected ReviseHabitat('shelter') to succeed.");
            s.AdvanceAutonomy(new(27, 64, 2));
            var rescued = s.ReadAutonomy(new("w1")).Actor!;
            Require(rescued.Place == "park" && rescued.Shelter is { Status: "sheltered" },
                $"Expected actor sheltered at newly roofed park, got place={rescued.Place}, status={rescued.Shelter?.Status}.");

            // Site-scoped hazard INSIDE the sheltered site ('park') must still expose and evict actor to 'alley'
            s.ReportHazard(new("leak-1", "site", 80, "flood", 27, 40, 1, "sensor", ["park"]));
            s.AdvanceAutonomy(new(29, 64, 3));
            Require(s.ReadAutonomy(new("w1")).Actor!.Place == "alley",
                "Actor did not evacuate sheltered site when explicitly targeted by Scope='site' hazard.");
        }

        // 6. Stale Sighting 'expose' non-telepathy
        string teleSlot = Path.Combine(directory, "v4s4-nontele.sim");
        using (var s = EngineSession.Connect(simManifest, teleSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 1));
            s.DefineResource(new("ration", 50));
            s.SupplyTarget(new("cache-1", "ration", 30, 1));
            s.AddNeed(new("w1", "energy", 95));
            s.SetupAutonomy(new([new("shed", ["field"], []) { Sheltered = true }, new("field", ["shed"], ["cache-1"])], Execution: "host"));
            s.EnrollActor(new("w1", "shed"));
            s.DefineAction(new("gather", 1, "ration", 2, 2, [new("energy", 50)], RequiredTag: "permitted"));
            // Advance tick 0 to observe shed Sheltered=true, then drain energy via ReportNeedDelta so w1 travels out to field:
            s.AdvanceAutonomy(new(0, 16, 1));
            s.ReportNeedDelta(new(simManifest.World, "nd-1", "w1", "energy", -70, 0, "host", "drain"));
            var walkOut = s.AdvanceAutonomy(new(0, 16, 2)).Events.Single(e => e.Step != null).Step!;
            s.AdvanceAutonomy(new(1, 16, 3));
            s.RespondAutonomy(new("w1", walkOut.Token, true)); // Arrived at field!
            var eat = s.AdvanceAutonomy(new(1, 16, 4)).Events.Single(e => e.Kind == "act").Step!;
            s.AdvanceAutonomy(new(3, 16, 5));
            s.RespondAutonomy(new("w1", eat.Token, true)); // Fed at tick 3 at field!

            // Remove roof from 'shed' remotely while w1 sits at 'field'
            s.ReviseHabitat(new(1, "expose", "shed"));
            s.ReportHazard(new("gale-nt", "global", 70, "gale", 3, 20, 1, "radar"));
            // Because Sightings['shed'] still shows Sheltered=true, w1 walks to 'shed' (non-telepathy!)
            var shelterWalk = s.AdvanceAutonomy(new(3, 16, 6)).Events.Single().Step!;
            Require(shelterWalk.Purpose == "shelter" && shelterWalk.Destination == "shed",
                "Expected actor to trust stale Sighting('shed', Sheltered=true) without remote telepathy.");
            s.AdvanceAutonomy(new(4, 16, 7));
            s.RespondAutonomy(new("w1", shelterWalk.Token, true)); // Arrived at 'shed', Look updates Sheltered=null
            s.AdvanceAutonomy(new(4, 16, 8));
            Require(s.ReadAutonomy(new("w1")).Actor!.Shelter is { Status: "blocked" },
                "Upon arriving at exposed shed, actor must discover exposed roof and stop cleanly.");
        }

        // 7. Budget-exhausted determinism (Budget=1 vs Budget=16)
        string b1Slot = Path.Combine(directory, "v4s4-b1.sim");
        string b16Slot = Path.Combine(directory, "v4s4-b16.sim");
        foreach (string slot in new[] { b1Slot, b16Slot })
        {
            using var s = EngineSession.Connect(new(1, "v4-s4-bud", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
            SetupBasicWorld(s);
            s.AdvanceAutonomy(new(0, 16, 1));
            s.ReportHazard(new("gale-bud", "global", 60, "gale", 0, 5, 1, "radar"));
            if (slot == b1Slot)
            {
                long batch = 2;
                AdvanceResult res;
                do { res = s.AdvanceAutonomy(new(15, 1, batch++)); } while (!res.CaughtUp);
            }
            else
            {
                s.AdvanceAutonomy(new(15, 16, 2));
            }
            s.Save();
        }
        using (var s1 = EngineSession.Connect(new(1, "v4-s4-bud", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), b1Slot))
        using (var s16 = EngineSession.Connect(new(1, "v4-s4-bud", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), b16Slot))
        {
            var st1 = s1.ReadBehavior(new("w1", "cache-1"));
            var st16 = s16.ReadBehavior(new("w1", "cache-1"));
            var a1 = s1.ReadAutonomy(new("w1")).Actor!;
            var a16 = s16.ReadAutonomy(new("w1")).Actor!;
            Require(st1.Stock!.Units == st16.Stock!.Units && a1.Place == a16.Place &&
                    a1.Progress?.State == a16.Progress?.State &&
                    a1.Shelter == null && a16.Shelter == null,
                "Budget=1 vs Budget=16 hazard advance diverged!");
        }

        // 8. br1 / br2 + FoldedMap preservation + Tamper rejection
        var br2Manifest = new HostManifest(1, "v4-s4-br2", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new() { RetainHabitatChanges = 1 }
        };
        string br2Slot = Path.Combine(directory, "v4s4-br2.sim");
        using (var s = EngineSession.Connect(br2Manifest, br2Slot))
        {
            SetupBasicWorld(s, withShelterSite: false, execution: "host");
            s.ReviseHabitat(new(1, "shelter", "alley"));
            s.ReviseHabitat(new(2, "add", "post"));
            s.ReportHazard(new("gale-br2", "global", 70, "gale", 0, 20, 1, "radar"));
            var walk = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single(e => e.Kind == "shelter").Step!;
            s.Save();
        }
        using (var s = EngineSession.Connect(br2Manifest, br2Slot))
        {
            var actor = s.ReadAutonomy(new("w1")).Actor!;
            Require(actor.Step?.Purpose == "shelter" && actor.Shelter is { Status: "seeking", TargetSiteId: "alley" } &&
                    s.HazardStatus().Hazards.Single().Active,
                "Failed to restore br2 FoldedMap Sheltered + seeking state + active hazard.");
        }

        // Tamper probes on Saved Plain JSON
        string tamperBase = Path.Combine(directory, "v4s4-tamper.sim");
        using (var s = EngineSession.Connect(simManifest, tamperBase))
        {
            SetupBasicWorld(s);
            s.ReportHazard(new("gale-t", "site", 50, "gale", 0, 10, 1, "radar", ["field"]));
            s.AdvanceAutonomy(new(1, 16, 1)); // now seeking shelter / moving
            s.Save();
        }
        byte[] validBytes = File.ReadAllBytes(tamperBase);

        File.WriteAllBytes(tamperBase, validBytes);
        WriteTamperedPlain(tamperBase, root =>
        {
            root["behavior"]!["autonomy"]!["hazards"]![0]!["severity"] = 0;
        });
        Reject<InvalidDataException>(() => EngineSession.Connect(simManifest, tamperBase));

        File.WriteAllBytes(tamperBase, validBytes);
        WriteTamperedPlain(tamperBase, root =>
        {
            root["behavior"]!["autonomy"]!["minds"]![0]!["shelter"]!["status"] = "blocked";
        });
        Reject<InvalidDataException>(() => EngineSession.Connect(simManifest, tamperBase));

        File.WriteAllBytes(tamperBase, validBytes);
        WriteTamperedPlain(tamperBase, root =>
        {
            root["behavior"]!["autonomy"]!["setup"]!["sites"]![0]!["sheltered"] = false;
        });
        Reject<InvalidDataException>(() => EngineSession.Connect(simManifest, tamperBase));

        // 9. Challenger regression tests:
        // 9A. Safe-to-safe walk under active hazard & checkpoint save right at arrival (Finding 1)
        string s2sSlot = Path.Combine(directory, "v4s4-s2s.sim");
        using (var s = EngineSession.Connect(hostManifest, s2sSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("ration", 50));
            s.SupplyTarget(new("cache-2", "ration", 20, 1));
            s.AddNeed(new("w1", "energy", 30));
            s.DefineAction(new("gather", 1, "ration", 2, 2, [new("energy", 50)], RequiredTag: "permitted"));
            s.SetupAutonomy(new([
                new("shed1", ["shed2"], []) { Sheltered = true },
                new("shed2", ["shed1"], ["cache-2"]) { Sheltered = true }
            ], Execution: "host"));
            s.EnrollActor(new("w1", "shed1", Threshold: 80));
            // Tick 0: explore shed1 -> shed2, arrive at tick 1, eat at shed2 (tick 1..3), return home shed2 -> shed1 (tick 3..4)
            var wOut = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single().Step!;
            s.AdvanceAutonomy(new(1, 16, 2));
            s.RespondAutonomy(new("w1", wOut.Token, true));
            var act1 = s.AdvanceAutonomy(new(1, 16, 3)).Events.Single().Step!;
            s.AdvanceAutonomy(new(3, 16, 4));
            s.RespondAutonomy(new("w1", act1.Token, true)); // energy now 80 >= 80 -> returns home shed1!
            var wBack = s.AdvanceAutonomy(new(3, 16, 5)).Events.Single().Step!;
            Require(wBack.Purpose == "return" && wBack.Destination == "shed1", $"Expected return to shed1, got {wBack.Purpose} -> {wBack.Destination}");
            s.AdvanceAutonomy(new(4, 16, 6));
            s.RespondAutonomy(new("w1", wBack.Token, true)); // back at shed1 with Sighting(shed2, Sheltered=true)!

            // Start active global hazard at tick 4 (actor is sheltered at shed1!), then drain energy so actor walks safely shed1 -> shed2
            s.ReportHazard(new("gale-s2s", "global", 50, "gale", 4, 25, 1, "radar"));
            s.AdvanceAutonomy(new(4, 16, 7)); // sets Shelter.Status == "sheltered" at shed1
            Require(s.ReadAutonomy(new("w1")).Actor!.Shelter is { Status: "sheltered", TargetSiteId: "shed1" }, "Expected sheltered at shed1.");
            s.ReportNeedDelta(new(hostManifest.World, "nd-s2s", "w1", "energy", -60, 4, "host", "drain")); // energy 20 -> high score overrides none since dest sheltered!
            var s2sWalk = s.AdvanceAutonomy(new(4, 16, 8)).Events.Single().Step!;
            Require(s2sWalk.Purpose == "seek" && s2sWalk.Destination == "shed2", "Expected safe-to-safe walk to shed2.");
            s.AdvanceAutonomy(new(5, 16, 9));
            s.RespondAutonomy(new("w1", s2sWalk.Token, true)); // Arrives at shed2 BEFORE next Think -> save immediately!
            s.Save();
        }
        using (var s = EngineSession.Connect(hostManifest, s2sSlot))
        {
            Require(s.ReadAutonomy(new("w1")).Actor!.Place == "shed2", "Safe-to-safe arrival checkpoint failed to reopen.");
        }

        // 9B. MaxCheckedShelterSites=64 on 66-site linear unsheltered chain -> blocked without ping-pong (Finding 2)
        string chainSlot = Path.Combine(directory, "v4s4-chain66.sim");
        using (var s = EngineSession.Connect(simManifest, chainSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker", [], [], [], []));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("w1", "energy", 100));
            var sites66 = Enumerable.Range(0, 66).Select(i =>
            {
                var neigh = new System.Collections.Generic.List<string>();
                if (i > 0) neigh.Add($"s{i - 1:D2}");
                if (i < 65) neigh.Add($"s{i + 1:D2}");
                return new Site($"s{i:D2}", [.. neigh], []);
            }).ToArray();
            s.SetupAutonomy(new(sites66, Execution: "sim"));
            s.EnrollActor(new("w1", "s00"));
            s.ReportHazard(new("gale-66", "global", 70, "gale", 0, 200, 1, "radar"));
            var res = s.AdvanceAutonomy(new(150, 512, 1));
            int walks = res.Events.Count(e => e.Kind == "shelter");
            var actor66 = s.ReadAutonomy(new("w1")).Actor!;
            Require(walks == 63 && actor66.Shelter is { Status: "blocked", CheckedSites.Length: 64 } &&
                    actor66.Choice?.Reason == "shelterBlocked",
                $"Expected 63 walks and blocked at 64 CheckedSites (got walks={walks}, status={actor66.Shelter?.Status}, count={actor66.Shelter?.CheckedSites?.Length}).");
        }

        // 9C. ForkSession ReportHazard budget enforcement + HazardStatus query filters + Investigate lead + detachedAt (Findings 3, 4, 6)
        string miscSlot = Path.Combine(directory, "v4s4-misc.sim");
        using (var s = EngineSession.Connect(hostManifest, miscSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("ration", 50));
            s.DefineAction(new("gather", 1, "ration", 6, 6, [new("energy", 60)], RequiredTag: "permitted") { Divisible = true });
            s.SupplyTarget(new("cache-1", "ration", 30, 1));
            s.AddNeed(new("w1", "energy", 90));
            s.SetupAutonomy(new([new("shed", ["field"], []) { Sheltered = true }, new("field", ["shed"], ["cache-1"])], Execution: "host"));
            s.EnrollActor(new("w1", "shed"));
            s.SetCommitment(new("w1", "g-lead", "ops", 1, "gather", 0, 20, 50, TargetId: "cache-1", Interruptible: true));
            s.ReportDirection(new("w1", "g-lead", 1, 1, 0, 20, "field", "cache-1", "ops", "observed"));

            // Fork ReportHazard consumes ForkBudget
            using (var fork = s.Fork(new ForkOptions(MaxOperations: 2, MaxTickAdvance: 5)))
            {
                Require(fork.ReportHazard(new("fh-1", "global", 20, "gust", 0, 5, 1, "radar")), "Fork hazard 1 failed.");
                Require(!fork.ReportHazard(new("fh-1", "global", 20, "gust", 0, 5, 1, "radar")), "Fork hazard replay should return false.");
                Require(fork.ReportHazard(new("fh-2", "global", 20, "gust", 0, 5, 1, "radar")), "Fork hazard 2 failed.");
                Reject<InvalidOperationException>(() => fork.ReportHazard(new("fh-3", "global", 20, "gust", 0, 5, 1, "radar")), "budget");
            }

            // Satisfied actor with plan==null investigates lead under mild global hazard (Severity=1 -> score 200 < 5000)
            s.ReportHazard(new("mild-inv", "global", 1, "gust", 0, 20, 1, "radar"));
            var invWalk = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single().Step!;
            Require(invWalk.Destination == "field", "High-importance lead should still investigate under mild hazard when plan==null.");
            s.AdvanceAutonomy(new(1, 16, 2));
            s.RespondAutonomy(new("w1", invWalk.Token, true)); // arrives at field
            var actStep = s.AdvanceAutonomy(new(1, 16, 3)).Events.Single().Step!;
            Require(actStep.Purpose == "act", "Expected host act at field.");

            // Overlapping h1 (Sev=20, site=field) + h2 (Sev=80, global): ConditionId=h1 must find w1; unknown SiteId returns 0; detach clears HostInterruptSuggested
            s.ReportHazard(new("h1", "site", 20, "smoke", 1, 20, 1, "sensor", ["field"]));
            s.ReportHazard(new("h2", "global", 80, "gale", 1, 20, 1, "radar"));
            Require(s.HazardStatus(new(SiteId: "nonexistent")).Hazards.Length == 0, "Unknown siteId must not match global hazards.");
            var qH1 = s.HazardStatus(new(ConditionId: "h1")).ExposedActors.Single();
            Require(qH1.ActorId == "w1" && qH1.ConditionId == "h1" && qH1.Severity == 20 && qH1.HostInterruptSuggested,
                "Overlapping ConditionId='h1' filter failed to return actor or HostInterruptSuggested.");
            s.ReviseHabitat(new(1, "detach", "field", "cache-1"));
            Require(!s.HazardStatus(new(ConditionId: "h1")).ExposedActors.Single().HostInterruptSuggested,
                "HostInterruptSuggested must be false after target detachment invalidates InterruptActivity.");
        }

        Console.WriteLine("PASS: V4-S4 Contract transient hazards & shelter-seeking verified.");
    }
}
