#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class DiscretionaryContract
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

    private static HostManifest FullManifest(string world, string? encoding = null, CompactionPolicy? compaction = null) =>
        new(1, world, ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social", "coalitions", "affect", "memory"])
        {
            CheckpointEncoding = encoding,
            Compaction = compaction,
            RequiresCapabilities = new() { ["discretionaryIntents"] = 1 }
        };

    public static void Check(string directory)
    {
        // 1. Capability check + opt-out zero-diff parity
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("discretionaryIntents", out var discCap) && discCap.Module == "behavior" && discCap.Version == 1,
            "Missing discretionaryIntents capability in ModuleCatalog.");

        var minManifest = new HostManifest(1, "v4-s5-parity", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        string optA = Path.Combine(directory, "v4s5-opt-a.sim");
        string optB = Path.Combine(directory, "v4s5-opt-b.sim");
        using (var s = EngineSession.Connect(minManifest, optA))
        {
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 1));
            s.DefineResource(new("ration", 50));
            s.DefineAction(new("rest", 1, "ration", 2, 2, [new("energy", 30)], RequiredTag: "permitted"));
            s.SupplyTarget(new("c1", "ration", 20, 1));
            s.AddNeed(new("a1", "energy", 85));
            s.SetupAutonomy(new([new("hub", ["plaza"], ["c1"]), new("plaza", ["hub"], [])]));
            s.EnrollActor(new("a1", "hub", Threshold: 75));
            s.AdvanceAutonomy(new(6, 16, 1));
            s.Save();
        }
        using (var s = EngineSession.Connect(minManifest, optB))
        {
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 1));
            s.DefineResource(new("ration", 50));
            s.DefineAction(new("rest", 1, "ration", 2, 2, [new("energy", 30)], RequiredTag: "permitted"));
            s.SupplyTarget(new("c1", "ration", 20, 1));
            s.AddNeed(new("a1", "energy", 85));
            s.SetupAutonomy(new([new("hub", ["plaza"], ["c1"]), new("plaza", ["hub"], [])]));
            s.EnrollActor(new("a1", "hub", Threshold: 75));
            s.AdvanceAutonomy(new(6, 16, 1));
            s.Save();
        }
        Require(File.ReadAllBytes(optA).SequenceEqual(File.ReadAllBytes(optB)),
            "Opt-out worlds must remain byte-identical.");

        // 2. Policy/ActionRule validation + ReviseHabitat tag/untag + FoldedMap compaction (br2)
        string valSlot = Path.Combine(directory, "v4s5-validation.sim");
        var br2Policy = new CompactionPolicy { RetainHabitatChanges = 1 };
        using (var s = EngineSession.Connect(FullManifest("v4-s5-val", "br2", br2Policy), valSlot))
        {
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], ["witness"]));
            s.DefineNeed(new("energy", 100, 1));
            s.DefineResource(new("tonic", 20));
            Reject<ArgumentException>(() => s.DefineAction(new("bad-agreed", 1, "tonic", 1, 1, [new("energy", 5)])
            { AgreementOnly = true, Discretionary = true }), "agreement-only");
            Reject<ArgumentException>(() => s.DefineAction(new("bad-floor", 1, "tonic", 1, 1, [new("energy", 5)])
            { ReserveFloor = 5 }), "discretionary");
            Reject<ArgumentException>(() => s.DefineAction(new("too-high-floor", 1, "tonic", 1, 1, [new("energy", 5)])
            { Discretionary = true, ReserveFloor = 21 }), "capacity");
            Require(s.DefineAction(new("hobby", 1, "tonic", 2, 2, [new("energy", 10)], RequiredTag: "permitted")
            { Discretionary = true, ReserveFloor = 5, Divisible = true }).Applied, "Valid discretionary action failed.");
            s.SupplyTarget(new("t1", "tonic", 12, 1));
            s.AddNeed(new("a1", "energy", 95));
            s.SetupAutonomy(new([
                new("hub", ["hall"], ["t1"]),
                new("hall", ["hub"], []) { Tags = ["lounge", "commons", "lounge"] }
            ], Execution: "sim"));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            {
                Discretionary = new(Enabled: true, Cooldown: 3, DwellTicks: 2, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["lounge"])
            });
            // Canonical sorting of Setup Site tags & GatheringTags
            var a1View = s.DiscretionaryStatus(new("a1")).Actors.Single();
            Require(a1View.Policy.GatheringTags!.SequenceEqual(["lounge"]), "Expected normalized GatheringTags.");
            // Cannot create a commitment targeting a discretionary action
            Reject<ArgumentException>(() => s.SetCommitment(new("a1", "g-bad", "mgr", 1, "hobby", 0, 5, 50)),
                "action");
            // Bounds/revision errors on SetDiscretionaryPolicy
            Reject<ArgumentException>(() => s.SetDiscretionaryPolicy(new("a1", 0, new(Enabled: false))), "revision");
            Reject<ArgumentException>(() => s.SetDiscretionaryPolicy(new("a1", 2, new(Enabled: false))), "next discretionary");
            Reject<ArgumentException>(() => s.SetDiscretionaryPolicy(new("a1", 1, new(Enabled: true, DwellTicks: 0))), "bounds");
            Reject<ArgumentException>(() => s.SetDiscretionaryPolicy(new("a1", 1, new(Enabled: true, MaxPeerResentment: 0))), "bounds");
            // Valid policy update and exact replay
            var p1 = new DiscretionaryPolicy(Enabled: true, Cooldown: 2, DwellTicks: 2, SocialWeight: 0,
                GatheringWeight: 100, SelfMaintenanceWeight: 0, AllowExplore: true, GatheringTags: ["commons", "quiet"]);
            Require(s.SetDiscretionaryPolicy(new("a1", 1, p1)), "Expected policy revision 1 applied.");
            Require(!s.SetDiscretionaryPolicy(new("a1", 1, new DiscretionaryPolicy(Enabled: true, Cooldown: 2, DwellTicks: 2, SocialWeight: 0,
                GatheringWeight: 100, SelfMaintenanceWeight: 0, AllowExplore: true, GatheringTags: ["quiet", "commons"]))),
                "Expected canonical tag replay to be idempotent.");
            // Habitat tag/untag: make rev 1 (tag hall quiet) fold below RetainHabitatChanges=1 so FoldedMap is non-vacuously tested.
            Require(s.ReviseHabitat(new(1, "tag", "hall", "quiet")), "tag hall failed.");
            Require(s.ReviseHabitat(new(2, "tag", "hub", "rest")), "tag hub failed.");
            Reject<ArgumentException>(() => s.ReviseHabitat(new(3, "tag", "hub", "rest")), "Duplicate");
            Reject<ArgumentException>(() => s.ReviseHabitat(new(3, "untag", "hub", "nope")), "Missing");
            Require(s.ReviseHabitat(new(3, "untag", "hub", "rest")), "untag hub failed.");
            s.AdvanceAutonomy(new(4, 16, 1));
            s.Save();
        }
        using (var s = EngineSession.Connect(FullManifest("v4-s5-val", "br2", br2Policy), valSlot))
        {
            var d = s.DiscretionaryStatus(new("a1")).Actors.Single();
            Require(d.Revision == 1 && d.Policy.GatheringTags!.SequenceEqual(["commons", "quiet"]),
                "br2 restore lost policy or tags.");
            var hallSight = s.ReadAutonomy(new("a1")).Actor!.Sightings.FirstOrDefault(x => x.SiteId == "hall");
            Require(hallSight != null && hallSight.Tags!.SequenceEqual(["commons", "lounge", "quiet"]),
                $"FoldedMap lost updated sorted site tags on hallSight={hallSight}.");
        }

        // 3. All 3 Discretionary kinds + Social/Affect/PersonalMemory weighting + seen peers & learned preferences
        string liveSlot = Path.Combine(directory, "v4s5-live.sim");
        using (var s = EngineSession.Connect(FullManifest("v4-s5-live"), liveSlot))
        {
            s.BeginDeltaFeed(new(Capacity: 128));
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], ["witness"]));
            s.BindActor(new("hk-f1", "f1", "resident", [], [], [], ["witness"]));
            s.BindActor(new("hk-f2", "f2", "resident", [], [], [], ["witness"]));
            s.DefineNeed(new("energy", 100, 1));
            s.DefineNeed(new("calm", 100, 1));
            s.DefineResource(new("tea", 20));
            s.DefineAction(new("brewTea", 1, "tea", 2, 2, [new("calm", 16)], RequiredTag: "permitted")
            {
                Discretionary = true,
                ReserveFloor = 4,
                Divisible = true
            });
            s.SupplyTarget(new("kettle", "tea", 10, 1));
            s.AddNeed(new("a1", "energy", 95));
            s.AddNeed(new("a1", "calm", 90));
            s.AddNeed(new("f1", "energy", 95));
            s.AddNeed(new("f2", "energy", 95));

            // Hub (with kettle) connects to lounge (where f1 lives, has tag plaza) and east (where f2 lives)
            s.SetupAutonomy(new([
                new("hub", ["east", "lounge"], ["kettle"]),
                new("east", ["hub"], []),
                new("lounge", ["hub"], []) { Tags = ["plaza"] }
            ]));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            {
                Discretionary = new(Enabled: true, Cooldown: 2, DwellTicks: 2, SocialWeight: 120,
                    GatheringWeight: 60, SelfMaintenanceWeight: 40, GatheringTags: ["plaza"])
            });
            s.EnrollActor(new("f1", "lounge", Threshold: 75));
            s.EnrollActor(new("f2", "east", Threshold: 75));

            // Boost trust/affinity with f1 while both are moved or at t=0 establish friendship at same site:
            // f1 & a1 meet briefly via Observe or move? Let's just use Social "help" after moving f1 or Observe memory!
            // Actually record positive PersonalMemory for f1/lounge and adverse for east, plus visit east/lounge via Advance
            s.Observe(new("mem-f1", 0, "Shared a pleasant tea with f1 at lounge.", ["a1"], Site: "lounge", Kind: "social", Subject: "f1"));
            s.Observe(new("mem-f2", 0, "Witnessed a sour argument near east.", ["a1"], Site: "east", Kind: "conflict", Subject: "f2"));

            // Step through until a1 chooses socialVisit to f1 at lounge (0->1 walk, 1..3 dwell, 3->4 return to hub)
            s.AdvanceAutonomy(new(4, 32, 1));
            var st1 = s.DiscretionaryStatus(new("a1")).Actors.Single();
            var deltas = s.PollDeltas(new(0, 128)).Entries;
            Require(deltas.Any(e => e.Kind == "discretionaryStarted" && e.ActorId == "a1" && e.SubjectId == "socialVisit" && e.ReferenceId == "f1") &&
                    deltas.Any(e => e.Kind == "discretionaryCompleted" && e.ActorId == "a1" && e.SubjectId == "socialVisit" && e.ReferenceId == "f1"),
                "Expected socialVisit start and completion toward positively remembered f1.");
            Require(st1.Preferences.Any(p => p.Kind == "peer" && p.Key == "f1" && p.Wins >= 1),
                "Expected learned win preference for peer f1.");

            // At tick 4 (cooldown 3+2=5): switch to selfMaintenance with MinStockReserve=5; kettle goes 10->8 over ticks 5..7!
            s.Observe(new("mem-hardship", 4, "Endured a dreary day at hub.", ["a1"], Site: "hub", Kind: "hardship"));
            s.RecordAffect(new("aff-stress", 4, "a1", "hardship", "mem-hardship", Site: "hub", Intensity: 2));
            s.SetDiscretionaryPolicy(new("a1", 1, new(Enabled: true, Cooldown: 2, DwellTicks: 1, SocialWeight: 0,
                GatheringWeight: 0, SelfMaintenanceWeight: 120, MinStockReserve: 5)));
            s.AdvanceAutonomy(new(8, 32, 2));
            var dAfterSm = s.PollDeltas(new(deltas[^1].Cursor + 1, 128)).Entries;
            Require(dAfterSm.Any(e => e.Kind == "discretionaryCompleted" && e.ActorId == "a1" && e.SubjectId == "selfMaintenance" && e.ReferenceId == "brewTea"),
                "Expected selfMaintenance brewTea completion.");
            Require(s.ReadBehavior(new("a1", "kettle")).Stock!.Units == 8, "Expected 2 units consumed by selfMaintenance.");

            // Before next cooldown (7+2=9), raise MinStockReserve=8 -> brewTea blocked, gathering at lounge runs instead!
            s.SetDiscretionaryPolicy(new("a1", 2, new(Enabled: true, Cooldown: 1, DwellTicks: 1, SocialWeight: 0,
                GatheringWeight: 100, SelfMaintenanceWeight: 120, MinStockReserve: 8, GatheringTags: ["plaza"])));
            s.AdvanceAutonomy(new(13, 32, 3));
            Require(s.ReadBehavior(new("a1", "kettle")).Stock!.Units == 8,
                "Negative control: MinStockReserve must protect remaining stock from selfMaintenance.");
            var dGather = s.PollDeltas(new(dAfterSm.Length > 0 ? dAfterSm[^1].Cursor + 1 : deltas[^1].Cursor + 1, 128)).Entries;
            Require(dGather.Any(e => e.Kind == "discretionaryCompleted" && e.SubjectId == "gathering" && e.ReferenceId == "lounge"),
                "Expected gathering fallback when stock reserved.");
            s.Save();
        }
        using (var s = EngineSession.Connect(FullManifest("v4-s5-live"), liveSlot))
        {
            var reopened = s.DiscretionaryStatus(new("a1")).Actors.Single();
            Require(reopened.Revision == 2 &&
                    reopened.SeenPeers.Any(p => p.ActorId == "f1") &&
                    reopened.Preferences.Any(p => p.Kind == "peer" && p.Key == "f1") &&
                    reopened.Preferences.Any(p => p.Kind == "site" && p.Key == "lounge"),
                "Expected reopened discretionary state to preserve SeenPeers and learned Preferences.");
        }

        // 4. Negative controls:
        // 4A. Ostracism, Rivalry, High-Resentment, Coalition Site Boycott, Embargo Belief, Site-Hazard Routing Exclusion
        string exclSlot = Path.Combine(directory, "v4s5-exclusions.sim");
        using (var s = EngineSession.Connect(FullManifest("v4-s5-excl"), exclSlot))
        {
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], ["witness"]));
            s.BindActor(new("hk-bad", "bad", "resident", [], [], [], ["witness"]));
            s.BindActor(new("hk-bad2", "bad2", "resident", [], [], [], ["witness"]));
            s.BindActor(new("hk-riv", "riv", "resident", [], [], [], ["witness"]));
            s.BindActor(new("hk-ally", "ally", "resident", [], [], [], ["witness"]));
            s.BindActor(new("hk-good", "good", "resident", [], [], [], ["witness"]));
            s.DefineNeed(new("energy", 100, 0));
            foreach (var actor in new[] { "a1", "bad", "bad2", "riv", "ally", "good" })
                s.AddNeed(new(actor, "energy", 95));

            // hub -> [badSite(ostracized), boycottSite -> behindBoycott(plaza), hazSite -> behindHaz(plaza), embargoSite(plaza), resentSite(betrayal), rivSite(rival), goodSite(good+plaza)]
            s.SetupAutonomy(new([
                new("hub", ["badSite", "boycottSite", "embargoSite", "goodSite", "hazSite", "resentSite", "rivSite"], []),
                new("badSite", ["hub"], []) { Tags = ["plaza"] },
                new("boycottSite", ["hub", "behindBoycott"], []) { Tags = ["plaza"] },
                new("behindBoycott", ["boycottSite"], []) { Tags = ["plaza"] },
                new("hazSite", ["hub", "behindHaz"], []) { Tags = ["plaza"] },
                new("behindHaz", ["hazSite"], []) { Tags = ["plaza"] },
                new("embargoSite", ["hub"], []) { Tags = ["plaza"] },
                new("resentSite", ["hub"], []),
                new("rivSite", ["hub"], []),
                new("goodSite", ["hub"], []) { Tags = ["plaza"] }
            ]));
            // Relax MinPeerTrust/MinPeerAffinity to 0/-100 so MaxPeerResentment ALONE must exclude 'bad2' after betrayal!
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            {
                Discretionary = new(Enabled: true, Cooldown: 1, DwellTicks: 1, SocialWeight: 100, GatheringWeight: 100,
                    MinPeerTrust: 0, MinPeerAffinity: -100, MaxPeerResentment: 20, GatheringTags: ["plaza"])
            });
            s.EnrollActor(new("bad", "hub", Threshold: 75));
            s.EnrollActor(new("bad2", "hub", Threshold: 75));
            s.EnrollActor(new("riv", "hub", Threshold: 75));
            s.EnrollActor(new("ally", "hub", Threshold: 75));
            s.EnrollActor(new("good", "goodSite", Threshold: 75));

            // Establish norm breach & ostracism against 'bad', coalition boycott against 'boycottSite', embargo belief on 'embargoSite', site hazard on 'hazSite'
            s.Observe(new("see-emb", 0, "Embargo notice", ["a1"], Site: "embargoSite"));
            s.RecordSocial(new("ev-emb", 0, "a1", "see", Subject: "embargoSite", Predicate: "access", Value: "embargo"));
            s.RecordSocial(new("ev-breach", 0, "a1", "see", Subject: "bad", Predicate: "conduct", Value: "breach"));
            s.DefineNorm(new("n-ev", 0, "norm1", "conduct", 10, 10, 1, "No breaches."));
            s.ReportNormBreach(new("nb1", 0, "norm1", "a1", "bad", "ev-breach"));
            s.FormCoalition(new("cf1", 0, "col1", "a1", "guild"));
            s.DeclareCoalitionAction(new("ca1", 0, "col1", "a1", "boycott-site", "boycott", TargetActor: "ally", Site: "boycottSite"));
            // Rivalry against 'riv'
            s.RecordSocial(new("f-riv", 0, "a1", "found", Subject: "circ"));
            s.RecordSocial(new("j-riv", 0, "riv", "join", Subject: "circ"));
            s.RecordSocial(new("c-riv", 0, "a1", "contest", Other: "riv", Subject: "circ"));
            s.RecordSocial(new("r-riv", 0, "a1", "rival", Other: "riv", Subject: "circ", Reference: "c-riv"));
            // Betrayal at co-located tick 0 against 'bad2' -> PeerResentment = 28 >= 20
            s.RecordSocial(new("ev-betray", 0, "bad2", "deception", Other: "a1"));
            s.RecordAffect(new("aff-betray", 0, "a1", "betrayal", "ev-betray", OtherActorId: "bad2", Intensity: 2));
            // Site hazard blocking 'hazSite' and 'behindHaz'
            s.ReportHazard(new("hz-block", "site", 5, "smoke", 0, 20, 1, "sensor", ["hazSite"]));

            // Memories placing bad @ badSite, bad2 @ resentSite, riv @ rivSite, good @ goodSite
            s.Observe(new("m-bad", 0, "bad is at badSite", ["a1"], Site: "badSite", Kind: "social", Subject: "bad"));
            s.Observe(new("m-b2", 0, "bad2 is at resentSite", ["a1"], Site: "resentSite", Kind: "social", Subject: "bad2"));
            s.Observe(new("m-riv", 0, "riv is at rivSite", ["a1"], Site: "rivSite", Kind: "social", Subject: "riv"));
            s.Observe(new("m-good", 0, "good is at goodSite", ["a1"], Site: "goodSite", Kind: "social", Subject: "good"));

            s.BeginDeltaFeed(new(Capacity: 64));
            s.AdvanceAutonomy(new(6, 32, 1));
            var evs = s.PollDeltas(new(0, 64)).Entries;
            Require(!evs.Any(e => e.SiteId is "badSite" or "boycottSite" or "behindBoycott" or "hazSite" or "behindHaz" or "embargoSite" or "resentSite" or "rivSite") &&
                    !evs.Any(e => e.ReferenceId is "bad" or "bad2" or "riv"),
                "Negative control: ostracized/rival/resented peers, boycotted/embargoed/hazardous sites, and paths through them must be excluded.");
            Require(evs.Any(e => e.Kind == "discretionaryCompleted" && e.ReferenceId == "good"),
                "Expected discretionary choice to route cleanly to eligible peer 'good' at 'goodSite'.");
        }

        // 4B. Priority preemption & Budget=1 vs Budget=16 determinism (need decay + commitment start + shortage)
        string detA = Path.Combine(directory, "v4s5-det-b1.sim");
        string detB = Path.Combine(directory, "v4s5-det-b16.sim");
        var detEvents = new System.Collections.Generic.List<LifeEvent>[2];
        var detDeltas = new DeltaEntry[2][];
        int detIdx = 0;
        foreach (var (slot, budget) in new[] { (detA, 1), (detB, 16) })
        {
            using var s = EngineSession.Connect(FullManifest("v4-s5-det"), slot);
            s.BeginDeltaFeed(new(Capacity: 64));
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 5));
            s.DefineNeed(new("calm", 100, 1));
            s.DefineResource(new("ration", 50));
            s.DefineResource(new("tonic", 20));
            s.DefineAction(new("eat", 1, "ration", 2, 1, [new("energy", 30)], RequiredTag: "permitted"));
            s.DefineAction(new("relax", 1, "tonic", 6, 6, [new("calm", 18)], RequiredTag: "permitted")
            {
                Discretionary = true,
                ReserveFloor = 4,
                Divisible = true
            });
            s.SupplyTarget(new("food", "ration", 20, 1));
            s.SupplyTarget(new("spa", "tonic", 20, 1));
            // energy=87 decays 5/tick -> at tick 3 drops to 72 < 75! While relax runs ticks 0..6, tick 3 MUST preempt at exact tick 3!
            s.AddNeed(new("a1", "energy", 87));
            s.AddNeed(new("a1", "calm", 80));
            s.SetupAutonomy(new([new("hub", [], ["food", "spa"])]));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            {
                Discretionary = new(Enabled: true, Cooldown: 10, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });

            var log = new System.Collections.Generic.List<LifeEvent>();
            long batch = 0;
            for (long target = 1; target <= 8; target++)
            {
                bool caught = false;
                while (!caught)
                {
                    var res = s.AdvanceAutonomy(new(target, budget, ++batch));
                    log.AddRange(res.Events);
                    caught = res.CaughtUp;
                }
            }
            var deltas = s.PollDeltas(new(0, 64)).Entries;
            Require(deltas.Any(e => e.Kind == "discretionaryPreempted" && e.Tick == 3 && e.ReferenceId == "need"),
                $"Budget={budget}: expected natural need decay preemption at exact tick 3.");
            Require(s.ReadBehavior(new("a1", "spa")).Stock!.Units == 17,
                $"Budget={budget}: expected exactly 3/6 partial tonic units consumed before tick-3 need preemption.");
            Require(s.ReadBehavior(new("a1", "food")).Stock!.Units == 18,
                $"Budget={budget}: expected urgent eat action completed after preemption.");
            detEvents[detIdx] = log;
            detDeltas[detIdx] = deltas;
            detIdx++;
            s.Save();
        }
        Require(detEvents[0].SequenceEqual(detEvents[1]),
            $"Budget=1 vs Budget=16 events differed:\nB1=[{string.Join(", ", detEvents[0].Select(e => $"{e.Kind}@{e.Tick}"))}]\nB16=[{string.Join(", ", detEvents[1].Select(e => $"{e.Kind}@{e.Tick}"))}]");
        static (long Tick, string Category, string Kind, string? ActorId, string? SiteId, string? SubjectId, string? ReferenceId, long? Amount)[] CausalDeltas(DeltaEntry[] rows) =>
            rows.Where(d => d.Kind != "advanceAutonomy")
                .Select(d => (d.Tick, d.Category, d.Kind, d.ActorId, d.SiteId, d.SubjectId, d.ReferenceId, d.Amount))
                .ToArray();
        Require(CausalDeltas(detDeltas[0]).SequenceEqual(CausalDeltas(detDeltas[1])),
            $"Budget=1 vs Budget=16 causal deltas differed:\nB1=[{string.Join(", ", detDeltas[0].Where(d => d.Kind != "advanceAutonomy").Select(d => $"{d.Kind}@{d.Tick}:{d.ReferenceId}"))}]\nB16=[{string.Join(", ", detDeltas[1].Where(d => d.Kind != "advanceAutonomy").Select(d => $"{d.Kind}@{d.Tick}:{d.ReferenceId}"))}]");
        var j1 = JsonNode.Parse(ExtractJsonPayload(detA))!.AsObject();
        var j16 = JsonNode.Parse(ExtractJsonPayload(detB))!.AsObject();
        j1["behavior"]!["autonomy"]!.AsObject().Remove("lastRequest");
        j1["behavior"]!["autonomy"]!.AsObject().Remove("lastBatch");
        j16["behavior"]!["autonomy"]!.AsObject().Remove("lastRequest");
        j16["behavior"]!["autonomy"]!.AsObject().Remove("lastBatch");
        Require(j1.ToJsonString() == j16.ToJsonString(),
            "Budget=1 vs Budget=16 produced divergent world states under discretionary decay preemption.");

        // 4C. Mixed/Host non-forgery + Shortage threshold protection + ReportNeedDelta + Hazard preemption + ForkSession
        string mixedSlot = Path.Combine(directory, "v4s5-mixed.sim");
        var hostManifest = new HostManifest(1, "v4-s5-mixed", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior"])
        {
            RequiresCapabilities = new() { ["discretionaryIntents"] = 1 }
        };
        using (var s = EngineSession.Connect(hostManifest, mixedSlot))
        {
            s.BindActor(new("hk-w1", "w1", "worker", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("tonic", 20));
            s.DefineAction(new("loungeAct", 1, "tonic", 4, 4, [new("energy", 12)], RequiredTag: "permitted")
            {
                Discretionary = true,
                Divisible = true
            });
            s.SupplyTarget(new("tea-urn", "tonic", 10, 1));
            s.AddNeed(new("w1", "energy", 90));
            s.SetupAutonomy(new([
                new("hub", ["shed"], ["tea-urn"]),
                new("shed", ["hub"], []) { Sheltered = true }
            ], Execution: "mixed"));
            s.DefineProcedure(new("p1", 1, [new("make", "raw", "done", 1)]));
            s.EnrollActor(new("w1", "hub", Threshold: 75)
            {
                Discretionary = new(Enabled: true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });

            // Transfer mixed execution ownership of w1 to host before advancing so w1 is host-executed
            string sid = s.ReadExecution(new()).SessionId!;
            Require(s.SetExecutor(new(sid, "w1", "host", 1, 0, 0)), "Mixed executor transfer failed.");
            var ev1 = s.AdvanceAutonomy(new(0, 16, 1) { SessionId = sid }).Events.Single();
            Require(ev1.Kind == "act" && ev1.Step?.ActionId == "loungeAct", $"Expected host-owned discretionary 'act', got {ev1.Kind}.");
            s.AdvanceAutonomy(new(1, 16, 2) { SessionId = sid });
            // Open shortage ticket -> w1 still pending in host mode -> DiscretionaryStatus surfaces HostInterruptSuggested=true, PreemptReason="shortage"
            s.PostShortageOrder(new("st-1", "ord-1", "sub-1", 1, "raw", "p1", 1, "done", "hub", "auth", 20, Importance: 20));
            var dv = s.DiscretionaryStatus(new("w1", ActiveOnly: true)).Actors.Single();
            Require(dv.HostInterruptSuggested && dv.PreemptReason == "shortage",
                $"Expected HostInterruptSuggested=true & PreemptReason='shortage', got {dv}.");
            Require(s.ReadAutonomy(new("w1")).Actor!.Step?.Token == ev1.Step!.Token,
                "Engine must not forge physical interruption on host-owned discretionary step.");

            // Test ForkSession budget & isolation on SetDiscretionaryPolicy
            using (var fork = s.Fork(new ForkOptions(MaxOperations: 2, MaxTickAdvance: 5)))
            {
                Require(fork.SetDiscretionaryPolicy(new("w1", 1, new(Enabled: false))), "Fork SetDiscretionaryPolicy rev 1 failed.");
                Require(!fork.SetDiscretionaryPolicy(new("w1", 1, new(Enabled: false))), "Fork SetDiscretionaryPolicy replay should return false.");
                Require(fork.SetDiscretionaryPolicy(new("w1", 2, new(Enabled: true))), "Fork SetDiscretionaryPolicy rev 2 failed.");
                Reject<InvalidOperationException>(() => fork.SetDiscretionaryPolicy(new("w1", 3, new(Enabled: false))), "budget");
            }
            // Parent session unaffected after fork disposed
            Require(s.DiscretionaryStatus(new("w1")).Actors.Single().Revision == 0,
                "Disposing un-committed fork altered parent discretionary revision.");
            s.Save();
        }

        // 5. Tamper rejections on Plain checkpoint
        string tamperBase = Path.Combine(directory, "v4s5-tamper-base.sim");
        using (var s = EngineSession.Connect(FullManifest("v4-s5-tamper"), tamperBase))
        {
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("tonic", 20));
            s.DefineAction(new("rest", 1, "tonic", 1, 1, [new("energy", 10)], RequiredTag: "permitted")
            {
                Discretionary = true
            });
            s.SupplyTarget(new("t1", "tonic", 10, 1));
            s.AddNeed(new("a1", "energy", 95));
            s.SetupAutonomy(new([
                new("hub", ["plaza"], ["t1"]) { Tags = ["commons", "quiet"] },
                new("plaza", ["hub"], []) { Tags = ["commons", "quiet"] }
            ]));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            {
                Discretionary = new(Enabled: true, DwellTicks: 3, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["commons", "quiet"])
            });
            s.AdvanceAutonomy(new(1, 16, 1));
            Require(s.DiscretionaryStatus(new("a1", ActiveOnly: true)).Actors.Single().Active is { Kind: "gathering", DwellUntil: 3 },
                "Expected active dwelling state in tamperBase checkpoint.");
            s.Save();
        }

        // Tamper 1: unsorted Site.Tags
        string tUnsorted = Path.Combine(directory, "v4s5-tamper-tags.sim");
        File.Copy(tamperBase, tUnsorted, true);
        WriteTamperedPlain(tUnsorted, root =>
        {
            var plaza = root["behavior"]!["autonomy"]!["setup"]!["sites"]![1]!.AsObject();
            plaza["tags"] = new JsonArray("quiet", "commons");
        });
        Reject<InvalidDataException>(() => EngineSession.Connect(FullManifest("v4-s5-tamper"), tUnsorted));

        // Tamper 2: explicit ActionRule.Discretionary = false
        string tFalseRule = Path.Combine(directory, "v4s5-tamper-rule.sim");
        File.Copy(tamperBase, tFalseRule, true);
        WriteTamperedPlain(tFalseRule, root =>
        {
            root["behavior"]!["definitions"]!["actions"]![0]!.AsObject()["discretionary"] = false;
        });
        Reject<InvalidDataException>(() => EngineSession.Connect(FullManifest("v4-s5-tamper"), tFalseRule));

        // Tamper 3: orphan active DwellUntil > 64 ticks beyond StartedTick
        string tDwell = Path.Combine(directory, "v4s5-tamper-dwell.sim");
        File.Copy(tamperBase, tDwell, true);
        WriteTamperedPlain(tDwell, root =>
        {
            root["behavior"]!["autonomy"]!["minds"]![0]!["discretionary"]!["active"]!.AsObject()["dwellUntil"] = 9999;
        });
        Reject<InvalidDataException>(() => EngineSession.Connect(FullManifest("v4-s5-tamper"), tDwell));

        // Tamper 4: empty SeenPeers array
        string tEmptySeen = Path.Combine(directory, "v4s5-tamper-seen.sim");
        File.Copy(tamperBase, tEmptySeen, true);
        WriteTamperedPlain(tEmptySeen, root =>
        {
            root["behavior"]!["autonomy"]!["minds"]![0]!["discretionary"]!.AsObject()["seenPeers"] = new JsonArray();
        });
        Reject<InvalidDataException>(() => EngineSession.Connect(FullManifest("v4-s5-tamper"), tEmptySeen));

        // 6. Post-review edge regressions:
        // 6A. Host InterruptActivity + checkpoint reload + ContinueActivity("resume") + reload + completion
        string resumeSlot = Path.Combine(directory, "v4s5-host-resume.sim");
        string stepToken;
        string resumedToken;
        using (var s = EngineSession.Connect(FullManifest("v4-s5-resume"), resumeSlot))
        {
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("tea", 20));
            s.DefineAction(new("brewTea", 1, "tea", 4, 4, [new("energy", 16)], RequiredTag: "permitted")
            { Discretionary = true, Divisible = true });
            s.SupplyTarget(new("kettle", "tea", 10, 1));
            s.AddNeed(new("a1", "energy", 95));
            s.SetupAutonomy(new([new("hub", [], ["kettle"])], Execution: "host"));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            { Discretionary = new(Enabled: true, Cooldown: 4, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100) });

            var evStart = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single();
            Require(evStart.Kind == "act" && evStart.Step?.ActionId == "brewTea", "Expected brewTea start.");
            stepToken = evStart.Step!.Token;
            s.AdvanceAutonomy(new(2, 16, 2));
            Require(s.InterruptActivity(new("a1", stepToken, 2, "pause-check", "host")), "Expected InterruptActivity applied.");
            s.Save();
        }
        using (var s = EngineSession.Connect(FullManifest("v4-s5-resume"), resumeSlot))
        {
            var r0 = s.ReadAutonomy(new("a1")).Actor!;
            Require(r0.Progress?.State == "paused" && r0.Progress.Completed == 2, "Expected paused progress on reload.");
            Require(s.ContinueActivity(new("a1", stepToken, "resume")), "Expected ContinueActivity resume applied.");
            var resEv = s.AdvanceAutonomy(new(3, 16, 3)).Events.Single();
            Require(resEv.Kind == "act" && resEv.Step?.ActionId == "brewTea", $"Expected immediate resume past cooldown, got {resEv.Kind}.");
            resumedToken = resEv.Step!.Token;
            s.Save();
        }
        using (var s = EngineSession.Connect(FullManifest("v4-s5-resume"), resumeSlot))
        {
            var resView = s.ReadAutonomy(new("a1")).Actor!;
            var resBeh = s.ReadBehavior(new("a1", "kettle"));
            Require(resView.Progress?.State == "resuming" && resBeh.LastDecision?.Intent?.Units == 2 && resBeh.LastDecision.Intent.Offset == 2,
                $"Expected valid remaining intent on resuming checkpoint reload, got {resBeh.LastDecision?.Intent}.");
            s.AdvanceAutonomy(new(4, 16, 4));
            var doneEv = s.RespondAutonomy(new("a1", resumedToken, true));
            Require(doneEv.Kind == "completed", $"Expected host completion after resume, got {doneEv.Kind}.");
            Require(s.ReadAutonomy(new("a1")).Actor!.Progress?.State == "finished", "Expected finished progress after completion.");
            Require(s.ReadBehavior(new("a1", "kettle")).Stock!.Units == 6, "Expected 2 + 2 = 4 total units consumed across pause/resume.");
        }

        // 6B-1. Fulfilled periodic commitment Start=0,End=4,Period=8 caps planning at tick 8 (Budget=1 vs Budget=16)
        string per1A = Path.Combine(directory, "v4s5-per1-b16.sim");
        string per1B = Path.Combine(directory, "v4s5-per1-b1.sim");
        void SetupPeriodic1(string path)
        {
            using var s = EngineSession.Connect(FullManifest("v4-s5-per1"), path);
            s.BeginDeltaFeed(new(128));
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("work", 50));
            s.DefineResource(new("craft", 50));
            s.DefineAction(new("shift", 1, "work", 1, 1, [new("energy", 5)], RequiredTag: "permitted"));
            s.DefineAction(new("longHobby", 1, "craft", 10, 10, [new("energy", 20)], RequiredTag: "permitted")
            { Discretionary = true, Divisible = true });
            s.SupplyTarget(new("w1", "work", 20, 1));
            s.SupplyTarget(new("c1", "craft", 20, 1));
            s.AddNeed(new("a1", "energy", 90));
            s.SetupAutonomy(new([new("hub", [], ["w1", "c1"]) { Tags = ["plaza"] }], Execution: "sim"));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            { Discretionary = new(Enabled: true, Cooldown: 1, DwellTicks: 10, SocialWeight: 0, GatheringWeight: 60, SelfMaintenanceWeight: 100, GatheringTags: ["plaza"]) });
            s.SetCommitment(new("a1", "g1", "mgr", 1, "shift", 0, 4, 80, Period: 8));
            s.AdvanceAutonomy(new(1, 16, 1)); // fulfills g1 at tick 0->1, then starts gathering capped at DwellUntil=8
            s.Save();
        }
        SetupPeriodic1(per1A);
        SetupPeriodic1(per1B);
        using (var sA = EngineSession.Connect(FullManifest("v4-s5-per1"), per1A))
        using (var sB = EngineSession.Connect(FullManifest("v4-s5-per1"), per1B))
        {
            sA.BeginDeltaFeed(new(128));
            sB.BeginDeltaFeed(new(128));
            sA.AdvanceAutonomy(new(10, 16, 2));
            long batchB = 2;
            for (long t = 2; t <= 10; t++)
                while (sB.AdvanceAutonomy(new(t, 1, batchB++)).Events.Length > 0) { }
            var dA = sA.DiscretionaryStatus(new("a1")).Actors.Single();
            var dB = sB.DiscretionaryStatus(new("a1")).Actors.Single();
            Require(sA.ReadBehavior(new("a1", "w1")).Stock!.Units == 18 && sA.ReadBehavior(new("a1", "c1")).Stock!.Units == 20,
                $"Expected second shift fulfilled and longHobby capped before tick 8, w1={sA.ReadBehavior(new("a1", "w1")).Stock!.Units}, c1={sA.ReadBehavior(new("a1", "c1")).Stock!.Units}.");
            Require(Equals(dA.Active, dB.Active) && dA.LastPreemptReason == dB.LastPreemptReason &&
                    dA.LastDiscretionaryTick == dB.LastDiscretionaryTick &&
                    sB.ReadBehavior(new("a1", "w1")).Stock!.Units == 18 && sB.ReadBehavior(new("a1", "c1")).Stock!.Units == 20,
                "Periodic cap Budget=1 vs Budget=16 diverged.");
            var deltasA = sA.PollDeltas(new(0, 128)).Entries.Where(e => e.Kind?.StartsWith("discretionary", StringComparison.Ordinal) == true).Select(e => (e.Tick, e.Kind, e.SubjectId, e.ReferenceId));
            var deltasB = sB.PollDeltas(new(0, 128)).Entries.Where(e => e.Kind?.StartsWith("discretionary", StringComparison.Ordinal) == true).Select(e => (e.Tick, e.Kind, e.SubjectId, e.ReferenceId));
            Require(deltasA.SequenceEqual(deltasB), "Periodic cap discretionary deltas diverged across Budget=1/16.");
        }

        // 6B-2. Future periodic commitment added mid-longHobby preempts deterministically at tick 8 (Budget=1 vs Budget=16)
        string per2A = Path.Combine(directory, "v4s5-per2-b16.sim");
        string per2B = Path.Combine(directory, "v4s5-per2-b1.sim");
        void SetupPeriodic2(string path)
        {
            using var s = EngineSession.Connect(FullManifest("v4-s5-per2"), path);
            s.BeginDeltaFeed(new(128));
            s.BindActor(new("hk-a1", "a1", "resident", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("work", 50));
            s.DefineResource(new("craft", 50));
            s.DefineAction(new("shift", 1, "work", 1, 1, [new("energy", 5)], RequiredTag: "permitted"));
            s.DefineAction(new("longHobby", 1, "craft", 10, 10, [new("energy", 20)], RequiredTag: "permitted")
            { Discretionary = true, Divisible = true });
            s.SupplyTarget(new("w1", "work", 20, 1));
            s.SupplyTarget(new("c1", "craft", 20, 1));
            s.AddNeed(new("a1", "energy", 90));
            s.SetupAutonomy(new([new("hub", [], ["w1", "c1"])], Execution: "sim"));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            { Discretionary = new(Enabled: true, Cooldown: 4, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100) });
            var ev0 = s.AdvanceAutonomy(new(0, 16, 1)).Events.Single(); // starts longHobby (Due=10)
            Require(ev0.Kind == "act" && ev0.Step?.ActionId == "longHobby", "Expected longHobby start before periodic commitment.");
            s.SetCommitment(new("a1", "g2", "mgr", 1, "shift", 8, 12, 80, Period: 8));
            s.Save();
        }
        SetupPeriodic2(per2A);
        SetupPeriodic2(per2B);
        using (var sA = EngineSession.Connect(FullManifest("v4-s5-per2"), per2A))
        using (var sB = EngineSession.Connect(FullManifest("v4-s5-per2"), per2B))
        {
            sA.BeginDeltaFeed(new(128));
            sB.BeginDeltaFeed(new(128));
            sA.AdvanceAutonomy(new(10, 16, 2));
            long batchB = 2;
            for (long t = 1; t <= 10; t++)
                while (sB.AdvanceAutonomy(new(t, 1, batchB++)).Events.Length > 0) { }
            var dA = sA.DiscretionaryStatus(new("a1")).Actors.Single();
            var dB = sB.DiscretionaryStatus(new("a1")).Actors.Single();
            Require(dA.Active == null && dA.LastPreemptReason == "commitment" && dA.LastDiscretionaryTick == 8 &&
                    sA.ReadBehavior(new("a1", "c1")).Stock!.Units == 12 && sA.ReadBehavior(new("a1", "w1")).Stock!.Units == 19,
                $"Expected tick-8 periodic commitment preemption (8 hobby + 1 shift), got dA={dA}, c1={sA.ReadBehavior(new("a1", "c1")).Stock!.Units}, w1={sA.ReadBehavior(new("a1", "w1")).Stock!.Units}.");
            Require(Equals(dA.Active, dB.Active) && dA.LastPreemptReason == dB.LastPreemptReason &&
                    dA.LastDiscretionaryTick == dB.LastDiscretionaryTick &&
                    sB.ReadBehavior(new("a1", "c1")).Stock!.Units == 12 && sB.ReadBehavior(new("a1", "w1")).Stock!.Units == 19,
                "Mid-step periodic commitment preemption Budget=1 vs Budget=16 diverged.");
            var deltasA = sA.PollDeltas(new(0, 128)).Entries.Where(e => e.Kind?.StartsWith("discretionary", StringComparison.Ordinal) == true).Select(e => (e.Tick, e.Kind, e.SubjectId, e.ReferenceId));
            var deltasB = sB.PollDeltas(new(0, 128)).Entries.Where(e => e.Kind?.StartsWith("discretionary", StringComparison.Ordinal) == true).Select(e => (e.Tick, e.Kind, e.SubjectId, e.ReferenceId));
            Require(deltasA.SequenceEqual(deltasB), "Mid-step periodic preemption discretionary deltas diverged across Budget=1/16.");
        }

        // 6C. Retiring unoccupied target site mid-walk saves/reloads cleanly & settles discretionaryMissed
        string retSlot = Path.Combine(directory, "v4s5-retire-midwalk.sim");
        using (var s = EngineSession.Connect(FullManifest("v4-s5-retire"), retSlot))
        {
            s.BeginDeltaFeed(new(64));
            s.BindActor(new("hk-a1", "a1", "resident", [], [], [], []));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("a1", "energy", 95));
            s.SetupAutonomy(new([new("hub", ["glade"], []), new("glade", ["hub"], []) { Tags = ["plaza"] }], Execution: "sim"));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            { Discretionary = new(Enabled: true, Cooldown: 0, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0, AllowExplore: true) });
            s.AdvanceAutonomy(new(3, 16, 1)); // explores glade (learns Tags=["plaza"]) and returns to hub by tick 2
            Require(s.SetDiscretionaryPolicy(new("a1", 1, new(Enabled: true, Cooldown: 0, DwellTicks: 2, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]))),
                "Expected gathering policy rev 1 applied.");
            var walkEv = s.AdvanceAutonomy(new(3, 1, 2)).Events.Single();
            Require(walkEv.Kind == "discretionary" && walkEv.Step?.Purpose == "discretionary", $"Expected discretionary walk to glade, got {walkEv}.");
            Require(s.ReviseHabitat(new(1, "retire", "glade")), "Expected unoccupied glade retired.");
            s.Save();
        }
        using (var s = EngineSession.Connect(FullManifest("v4-s5-retire"), retSlot))
        {
            s.BeginDeltaFeed(new(64));
            var stBefore = s.DiscretionaryStatus(new("a1", ActiveOnly: true)).Actors.Single();
            Require(stBefore.Active?.TargetSiteId == "glade", "Expected reloaded active walk to retired glade.");
            s.AdvanceAutonomy(new(5, 16, 3));
            Require(s.DiscretionaryStatus(new("a1")).Actors.Single().Active == null, "Expected missed retired walk cleared after arrival attempt.");
            var deltas = s.PollDeltas(new(0, 64)).Entries;
            Require(deltas.Any(e => e.Kind == "discretionaryMissed" && e.SubjectId == "gathering" && e.ReferenceId == "glade"),
                "Expected discretionaryMissed delta for retired gathering site.");
        }

        // 6D. Disabling discretionary policy mid-walk clears Active with reason "policy" after arrival
        string offSlot = Path.Combine(directory, "v4s5-policy-off-midwalk.sim");
        using (var s = EngineSession.Connect(FullManifest("v4-s5-off"), offSlot))
        {
            s.BeginDeltaFeed(new(64));
            s.BindActor(new("hk-a1", "a1", "resident", [], [], [], []));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("a1", "energy", 95));
            s.SetupAutonomy(new([new("hub", ["plaza"], []), new("plaza", ["hub"], []) { Tags = ["plaza"] }], Execution: "sim"));
            s.EnrollActor(new("a1", "hub", Threshold: 75)
            { Discretionary = new(Enabled: true, Cooldown: 0, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0, AllowExplore: true) });
            s.AdvanceAutonomy(new(3, 16, 1)); // explores plaza and returns to hub
            Require(s.SetDiscretionaryPolicy(new("a1", 1, new(Enabled: true, Cooldown: 0, DwellTicks: 2, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]))),
                "Expected gathering policy rev 1 applied.");
            var walkEv = s.AdvanceAutonomy(new(3, 1, 2)).Events.Single();
            Require(walkEv.Kind == "discretionary" && walkEv.Step?.Purpose == "discretionary", $"Expected discretionary walk before policy off, got {walkEv}.");
            Require(s.SetDiscretionaryPolicy(new("a1", 2, new(Enabled: false))), "Expected policy disable mid-walk.");
            Require(s.DiscretionaryStatus(new("a1", ActiveOnly: true)).Actors.Single().Active != null, "Active preserved while walk in flight.");
            s.AdvanceAutonomy(new(5, 16, 3));
            var dAfter = s.DiscretionaryStatus(new("a1")).Actors.Single();
            Require(dAfter.Active == null && dAfter.LastPreemptReason == "policy",
                $"Expected Active cleared with reason 'policy' upon arrival, got {dAfter}.");
        }

        Console.WriteLine("PASS: V4-S5 discretionary intents, Social/Affect/Memory weighting, exclusions, stock floor, Budget=1/16 determinism, mixed HostInterruptSuggested, FoldedMap/ForkSession, and tamper rejection.");
    }
}
