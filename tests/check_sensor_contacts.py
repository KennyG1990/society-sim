"""Affiliation-scoped epistemic visibility & sensor contacts across two non-matching domains (#261 V6-S3)."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied

PLAIN_HEADER = b"SocietySim.Host/1\n"


def _seal_plain(payload_obj: dict) -> tuple[bytes, str]:
    payload = json.dumps(payload_obj, separators=(",", ":")).encode("utf-8")
    digest = hashlib.sha256(payload).digest()
    return PLAIN_HEADER + digest + payload, digest.hex()


def verify_modules(dotnet: str) -> None:
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["sensors"]["version"] == 1
    sen = next(m for m in info["modules"] if m["id"] == "sensors")
    assert sen["sensorsVersion"] == 1
    assert sen["requiresModules"] == ["identity"]
    assert set(sen["owns"]) == {"epistemicVisibility", "sensorContacts"}
    expected_ops = {
        "setSensorPolicy", "reportSensorDetection", "reportAreaSweep", "shareSensorTrack",
        "advanceSensors", "querySensorContacts", "evaluateSensorVisibility", "sensorStatus",
    }
    assert set(sen["operations"]) == expected_ops


def run_wildlife_dialogue_and_isolation(root: Path, GameConnection, dotnet: str) -> None:
    """Domain A: Alpine wildlife reserve tracking (stations north vs south)."""
    slot = root / "wildlife.sim"
    cfg = root / "wildlife.json"
    cfg.write_text(json.dumps({
        "version": 1,
        "world": "w-alpine-reserve",
        "provides": ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
        "enable": ["identity", "sensors", "behavior", "deliberation", "memory", "retrieval"],
    }), encoding="utf-8")

    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        g.call("beginDeltaFeed", capacity=64, categories=["sensors"], includePrivate=False)
        g.call("defineNeed", needId="sample_quota", capacity=100, decay=1, weight=10)
        g.call("defineResource", resourceId="collar_ping", capacity=100)
        g.call("defineAction", actionId="log_ping", version=1, resourceId="collar_ping", units=1, duration=1,
               effects=[{"needId": "sample_quota", "delta": 25}])

        for aid, aff in [
            ("ranger_n1", "station_north"),
            ("ranger_n2", "station_north"),
            ("ranger_s1", "station_south"),
        ]:
            g.call("bindActor", actorId=aid, hostKey="hk-" + aid, kind="ranger",
                   affiliations=[aff], capabilities=["witness"])
            g.call("addNeed", actorId=aid, needId="sample_quota", level=40)

        g.call("supplyTarget", targetId="elk_tag_14", resourceId="collar_ping", units=8, revision=1)
        g.call("setSensorPolicy", eventId="pol-1", tick=0, enforceBehaviorVisibility=True,
               staleAfterTicks=5, lostAfterTicks=12, confidenceDecayPerTick=4)

        # Before detection, station_south ranger sees no moves and no track
        pkt_s_before = g.call("prepareDecision", actorId="ranger_s1", tick=0)
        assert pkt_s_before["legalMoves"] == [] and pkt_s_before["visibleContacts"] == []

        # station_north ranger_n1 detects tagged elk at ridge_trail_2
        g.call("reportSensorDetection", eventId="det-elk-1", tick=0, trackId="trk-elk-14",
               affiliationId="station_north", fidelity="identified", confidence=90,
               siteId="ridge_trail_2", subjectId="elk_tag_14", subjectKind="target",
               category="cervid", signature="vhf-14", estimatedCount=4, observerActorId="ranger_n1",
               summary="Collared herd crossing ridge-14.")
        g.call("reportSensorDetection", eventId="det-other-1", tick=0, trackId="trk-marmot-9",
               affiliationId="station_north", fidelity="classified", confidence=80,
               siteId="ridge_trail_2", category="rodent", observerActorId="ranger_n1")

        # Private sensor deltas must stay hidden from includePrivate=false feeds
        assert g.call("pollDeltas")["entries"] == []

        # station_north teammate sees track in DecisionPacket & dialogue; outsider listener gets zero leaks
        pkt_n2 = g.call("prepareDecision", actorId="ranger_n2", tick=0, listenerId="ranger_n1")
        assert pkt_n2["legalMoves"][0]["targetId"] == "elk_tag_14"
        assert [c["trackId"] for c in pkt_n2["visibleContacts"]] == ["trk-elk-14", "trk-marmot-9"]
        assert pkt_n2["omittedContacts"] == 0

        pkt_leak_guard = g.call("prepareDecision", actorId="ranger_n1", tick=0, listenerId="ranger_s1")
        assert pkt_leak_guard["visibleContacts"] == [] and pkt_leak_guard["visibleEvidence"] == []

        # ReadAccount & SourcedDialogue epistemic checks
        assert g.call("readAccount", actorId="ranger_s1", asOfTick=0,
                      record={"domain": "intelligence", "id": "sensors/trk-elk-14"})["status"] == "unknown"
        acc_n2 = g.call("readAccount", actorId="ranger_n2", asOfTick=0,
                        record={"domain": "intelligence", "id": "sensors/trk-elk-14"})
        assert acc_n2["status"] == "account" and acc_n2["citation"]["basis"] == "reported"

        rep_ok = g.call("prepareReply", presentation="sourced",
                        query={"actorId": "ranger_n1", "listenerId": "ranger_n2", "question": "Where is ridge-14?", "asOfTick": 0})
        assert any(o["account"]["id"] == "sensors/trk-elk-14" and o["account"]["basis"] == "witnessed"
                   for o in rep_ok["options"])
        rep_out = g.call("prepareReply", presentation="sourced",
                         query={"actorId": "ranger_n1", "listenerId": "ranger_s1", "question": "Where is ridge-14?", "asOfTick": 0})
        assert rep_out["options"] == []

        # ActorInspector isolation
        insp_self = g.call("inspectActor", actorId="ranger_n1", view="actor")
        assert len(insp_self["epistemic"]["sensorContacts"]) == 2
        insp_rival = g.call("inspectActor", actorId="ranger_n1", view="actor", observerId="ranger_s1")
        assert insp_rival["epistemic"]["sensorContacts"] == []

        # Share trk-elk-14 to station_south at tick 2 (conf: 90 - 2*4 - 12 = 70), preserving original tick=0 age
        g.call("shareSensorTrack", eventId="sh-elk-1", tick=2, sourceTrackId="trk-elk-14",
               targetTrackId="trk-elk-south", fromAffiliationId="station_north", toAffiliationId="station_south",
               senderActorId="ranger_n1", recipientActorId="ranger_s1", confidencePenalty=12)
        assert g.call("querySensorContacts", actorId="ranger_s1", asOfTick=1)["contacts"] == []
        sh_view = g.call("querySensorContacts", actorId="ranger_s1", asOfTick=2)["contacts"]
        assert len(sh_view) == 1 and sh_view[0]["confidence"] == 70 and sh_view[0]["lastObservedTick"] == 0

        # Clean sweep at tick 4 preserving trk-elk-14 disproves trk-marmot-9 only, leaving station_south untouched
        sw = g.call("reportAreaSweep", eventId="sw-ridge", tick=4, affiliationId="station_north",
                    siteId="ridge_trail_2", observerActorId="ranger_n2", observedTrackIds=["trk-elk-14"],
                    source="ridge-sweep-unit")
        assert sw["disprovenTrackIds"] == ["trk-marmot-9"]
        assert g.call("evaluateSensorVisibility", actorId="ranger_s1", subjectId="elk_tag_14")["visible"] is True
        acc_marmot_n1 = g.call("readAccount", actorId="ranger_n1", asOfTick=4,
                               record={"domain": "intelligence", "id": "sensors/trk-marmot-9"})
        assert acc_marmot_n1["citation"]["basis"] == "reported" and acc_marmot_n1["citation"]["source"] == "ridge-sweep-unit"
        # Tightening policy at tick 5 does not retroactively mutate tick-2 shared track history at asOfTick=3
        g.call("setSensorPolicy", eventId="pol-s-5", tick=5, affiliationId="station_south", staleAfterTicks=3, lostAfterTicks=6, confidenceDecayPerTick=2)
        sh_hist = g.call("querySensorContacts", actorId="ranger_s1", asOfTick=3)["contacts"]
        assert len(sh_hist) == 1 and sh_hist[0]["confidence"] == 66 and sh_hist[0]["state"] == "confirmed"
        g.call("save")


def run_blocker_and_scope_checks(root: Path, GameConnection, dotnet: str) -> None:
    """Isolated #324 packet contact caps, S1 scoped sensorStatus, and #323 clean-sweep policy checks."""
    slot = root / "wildlife-blockers.sim"
    cfg = root / "wildlife-blockers.json"
    cfg.write_text(json.dumps({
        "version": 1,
        "world": "w-wildlife-blockers",
        "provides": ["actorIds", "opportunities", "actionOutcomes", "witnesses"],
        "enable": ["identity", "behavior", "deliberation", "memory", "sensors"],
    }), encoding="utf-8")

    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        g.call("defineNeed", needId="energy", capacity=100, decay=1, weight=10)
        g.call("bindActor", actorId="ranger_n1", hostKey="hk-ranger_n1", kind="ranger",
               affiliations=["station_north"], capabilities=["witness"])
        g.call("bindActor", actorId="ranger_n2", hostKey="hk-ranger_n2", kind="ranger",
               affiliations=["station_north"])
        g.call("bindActor", actorId="ranger_s1", hostKey="hk-ranger_s1", kind="ranger",
               affiliations=["station_south"])
        g.call("addNeed", actorId="ranger_n2", needId="energy", level=50)

        # #324: Bounded visibleContacts & omittedContacts
        for i in range(20):
            g.call("reportSensorDetection", eventId=f"det-cap-{i}", tick=0, trackId=f"trk-cap-{i:02d}",
                   affiliationId="station_north", fidelity="contact", confidence=30 + i,
                   siteId="ridge_trail_2", observerActorId="ranger_n1")
        pkt_def = g.call("prepareDecision", actorId="ranger_n2", tick=0)
        assert len(pkt_def["visibleContacts"]) == 16 and pkt_def["omittedContacts"] == 4
        pkt_c3 = g.call("prepareDecision", actorId="ranger_n2", tick=0, maxContacts=3)
        assert len(pkt_c3["visibleContacts"]) == 3 and pkt_c3["omittedContacts"] == 17
        pkt_c0 = g.call("prepareDecision", actorId="ranger_n2", tick=0, maxContacts=0)
        assert pkt_c0["visibleContacts"] == [] and pkt_c0["omittedContacts"] == 20
        pkt_c100 = g.call("prepareDecision", actorId="ranger_n2", tick=0, maxContacts=100)
        assert len(pkt_c100["visibleContacts"]) == 20 and pkt_c100["omittedContacts"] == 0

        # S1: actor and affiliation sensorStatus views hide rival transitions & global folded counts
        g.call("reportSensorDetection", eventId="det-riv-1", tick=0, trackId="trk-s-riv",
               affiliationId="station_south", fidelity="contact", confidence=90,
               siteId="ridge_trail_2", observerActorId="ranger_s1")
        st_s = g.call("sensorStatus", view="actor", actorId="ranger_s1", includeHistory=True)
        st_n = g.call("sensorStatus", view="affiliation", affiliationId="station_north", includeHistory=True)
        st_w = g.call("sensorStatus", includeHistory=True)
        assert st_s["transitionSequence"] == 1 and [t["sequence"] for t in st_s["recentTransitions"]] == [1]
        assert st_n["transitionSequence"] == 20 and st_w["transitionSequence"] == 21
        assert "foldedTracks" not in st_s and "foldedEvents" not in st_s and "foldedEvents" not in st_n

        # #323: Routine unfiltered sweep by default leaves untracked remembered sightings untouched, while opt-in enables it
        g.call("observe", eventId="obs-untracked-n1", tick=0, witnesses=["ranger_n1"],
               text="Observed cached supply at meadow.", site="meadow")
        g.call("reportAreaSweep", eventId="sw-meadow-def", tick=1, affiliationId="station_north",
               siteId="meadow", observerActorId="ranger_n1")
        assert g.call("evaluateSensorVisibility", actorId="ranger_n1", siteId="meadow", asOfTick=1)["visible"] is True
        g.call("setSensorPolicy", eventId="pol-n-untracked", tick=1, affiliationId="station_north",
               sweepDisprovesUntrackedSightings=True)
        assert g.call("evaluateSensorVisibility", actorId="ranger_n1", siteId="meadow", asOfTick=1)["reason"] == "disproven"
        g.call("setSensorPolicy", eventId="pol-n-reset", tick=1, affiliationId="station_north",
               sweepDisprovesUntrackedSightings=False)
        assert g.call("evaluateSensorVisibility", actorId="ranger_n1", siteId="meadow", asOfTick=1)["visible"] is True


def run_orbital_regions_and_invariance(root: Path, GameConnection, encoding: str, dotnet: str) -> None:
    """Domain B: Orbital traffic & beacon monitoring with regions integration, sparse-vs-dense, forks, and tamper."""
    slot_dense = root / f"orb-{encoding}-dense.sim"
    slot_sparse = root / f"orb-{encoding}-sparse.sim"
    cfg = root / f"orb-{encoding}.json"
    manifest = {
        "version": 1,
        "world": f"w-orb-{encoding}",
        "provides": ["actorIds"],
        "enable": ["identity", "regions", "sensors"],
    }
    if encoding == "br2":
        manifest["checkpointEncoding"] = "br2"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    def seed(g):
        g.call("bindActor", actorId="obs_a", hostKey="hk-oa", kind="probe", affiliations=["consortium_a"])
        g.call("bindActor", actorId="obs_b", hostKey="hk-ob", kind="probe", affiliations=["consortium_b"])
        g.call("defineRegion", eventId="reg-1", tick=0, regionId="belt_inner", siteIds=["buoy_1", "buoy_2"])
        g.call("setSensorPolicy", eventId="pol-a", tick=0, affiliationId="consortium_a",
               staleAfterTicks=4, lostAfterTicks=10, confidenceDecayPerTick=3,
               staleConfidenceThreshold=50, lostConfidenceThreshold=10)
        g.call("reportSensorDetection", eventId="d-1", tick=0, trackId="beacon-a1",
               affiliationId="consortium_a", fidelity="signature", confidence=62,
               siteId="buoy_1", signature="pulse-x", observerActorId="obs_a")
        g.call("reportSensorDetection", eventId="d-2", tick=0, trackId="beacon-b1",
               affiliationId="consortium_b", fidelity="contact", confidence=85,
               siteId="buoy_2", observerActorId="obs_b")

    with GameConnection(cfg, slot_dense, dotnet=dotnet) as gd:
        seed(gd)
        for t in range(1, 13):
            gd.call("advanceSensors", eventId=f"adv-{t}", tick=t)
        # Region clean sweep by consortium_b disproves beacon-b1 at bound site buoy_2
        sw_res = gd.call("reportAreaSweep", eventId="sw-b", tick=12, affiliationId="consortium_b",
                         regionId="belt_inner", observerActorId="obs_b", includeLost=True)
        assert sw_res["disprovenTrackIds"] == ["beacon-b1"]
        st_dense = gd.call("sensorStatus", includeHistory=True)
        gd.call("save")

    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as gs:
        seed(gs)
        adv_res = gs.call("advanceSensors", eventId="adv-jump", tick=12)
        assert adv_res["applied"] is True
        sw_res_s = gs.call("reportAreaSweep", eventId="sw-b", tick=12, affiliationId="consortium_b",
                           regionId="belt_inner", observerActorId="obs_b", includeLost=True)
        assert sw_res_s["disprovenTrackIds"] == ["beacon-b1"]
        st_sparse = gs.call("sensorStatus", includeHistory=True)

        # Fork isolation & budget test
        fk = gs.call("forkSession", maxOperations=6, maxTickAdvance=10)
        fk_res = gs.call("forkCall", forkId=fk["forkId"], op="advanceSensors", data={"eventId": "fk-adv", "tick": 20})
        assert fk_res["applied"] is True and fk_res["tick"] == 20
        try:
            gs.call("forkCall", forkId=fk["forkId"], op="advanceSensors", data={"eventId": "fk-over", "tick": 25})
            raise AssertionError("Expected fork tick budget rejection")
        except ValueError:
            pass
        gs.call("closeFork", forkId=fk["forkId"])
        assert gs.call("sensorStatus")["tick"] == 12
        gs.call("save")

    assert st_dense["tick"] == st_sparse["tick"] == 12
    assert st_dense["transitionSequence"] == st_sparse["transitionSequence"]
    assert st_dense["tracks"] == st_sparse["tracks"]
    assert st_dense["recentTransitions"] == st_sparse["recentTransitions"]

    # #322: >256 sweeps rollover across save & reopen
    sw_roll_cfg = root / f"orb-{encoding}-swroll.json"
    sw_roll_slot = root / f"orb-{encoding}-swroll.sim"
    sw_roll_cfg.write_text(json.dumps(manifest), encoding="utf-8")
    with GameConnection(sw_roll_cfg, sw_roll_slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="obs_a", hostKey="hk-oa", kind="probe", affiliations=["consortium_a"])
        for t in range(1, 265):
            g.call("reportAreaSweep", eventId=f"sw-r-{t}", tick=t, affiliationId="consortium_a", siteId="buoy_1", observerActorId="obs_a")
        assert g.call("sensorStatus")["foldedSweepTicks"] == 8
        g.call("save")
    with GameConnection(sw_roll_cfg, sw_roll_slot, dotnet=dotnet) as g:
        assert g.call("reportAreaSweep", eventId="sw-r-5000", tick=5000, affiliationId="consortium_a", siteId="buoy_1", observerActorId="obs_a")["applied"] is True
        assert g.call("sensorStatus")["foldedSweepTicks"] == 9

    # Park sensors via configure -> verify save -> re-enable
    cfg_parked = root / f"orb-{encoding}-parked.json"
    parked_m = dict(manifest)
    parked_m["enable"] = ["identity", "regions"]
    cfg_parked.write_text(json.dumps(parked_m), encoding="utf-8")
    with GameConnection(cfg_parked, slot_sparse, dotnet=dotnet) as gp:
        denied(gp, "sensorStatus")
        gp.call("save")
    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as gr:
        assert gr.call("sensorStatus")["tick"] == 12
        assert len(gr.call("sensorStatus")["tracks"]) == 2

    # Opt-out byte parity check + sensors/ intelligence card allowed when sensors disabled
    opt_a = root / f"orb-opt-{encoding}-a.sim"
    opt_b = root / f"orb-opt-{encoding}-b.sim"
    cfg_opt = root / f"orb-opt-{encoding}.json"
    opt_m = {"version": 1, "world": f"w-orb-opt-{encoding}", "provides": ["actorIds", "witnesses"], "enable": ["identity", "memory", "retrieval"]}
    if encoding == "br2":
        opt_m["checkpointEncoding"] = "br2"
    cfg_opt.write_text(json.dumps(opt_m), encoding="utf-8")
    for p in (opt_a, opt_b):
        with GameConnection(cfg_opt, p, dotnet=dotnet) as go:
            go.call("bindActor", actorId="obs_a", hostKey="hk-oa", kind="probe", affiliations=["consortium_a"])
            assert go.call("learn", recordId="sensors/custom-opt", domain="intelligence", basis="reported",
                           source="host", tick=0, text="Custom entry when sensors disabled.", knownTo=["obs_a"])["applied"] is True
            go.call("save")
    assert opt_a.read_bytes() == opt_b.read_bytes()

    if encoding == "plain":
        tampered = root / "orb-tampered.sim"
        payload_obj = json.loads(slot_sparse.read_bytes().split(b"\n", 1)[1][32:])
        payload_obj["sensors"]["tracks"][0]["state"] = "confirmed"
        raw, sha = _seal_plain(payload_obj)
        tampered.write_bytes(raw)
        from client import CLI
        proc = subprocess.run(
            [dotnet, CLI, "connect", str(cfg), str(tampered), sha],
            input="", text=True, capture_output=True, check=False,
        )
        assert proc.returncode != 0 and '"ready":true' not in proc.stdout


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pos_starter", nargs="?")
    parser.add_argument("--starter", dest="opt_starter")
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    starter_path = Path(args.opt_starter or args.pos_starter)

    with TemporaryDirectory() as temp:
        root = Path(temp)
        with ZipFile(starter_path) as z:
            z.extractall(root)
        sys.path.insert(0, temp)
        from client import GameConnection

        verify_modules(args.dotnet)
        run_wildlife_dialogue_and_isolation(root, GameConnection, args.dotnet)
        run_blocker_and_scope_checks(root, GameConnection, args.dotnet)
        for enc in ("plain", "br2"):
            run_orbital_regions_and_invariance(root, GameConnection, enc, args.dotnet)
        print("PASS: V6-S3 sensors (plain & br2), wildlife & orbital domains, aging, sweeps, sharing, zero-leak POV barrier, fork/park, parity & tamper rejection.")
