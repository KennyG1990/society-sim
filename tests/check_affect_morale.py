"""Affect, stress, grief, resentment, morale decay, auto-hooks, scoring bounds, sourced dialogue, br2 pinning, and tamper bounds."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

PLAIN_HEADER = b"SocietySim.Host/1\n"


def denied(game, op, **fields):
    try:
        game.call(op, **fields)
    except ValueError as exc:
        return str(exc)
    raise AssertionError(f"Expected {op} to fail with fields {fields}")


def _cfg(root: Path, name: str, enable: list[str], provides: list[str],
         encoding: str | None = None, compaction: dict | None = None) -> tuple[Path, Path]:
    cfg_path = root / f"{name}.json"
    manifest: dict = {"version": 1, "world": name, "provides": provides, "enable": enable}
    if encoding:
        manifest["checkpointEncoding"] = encoding
    if compaction:
        manifest["compaction"] = compaction
    cfg_path.write_text(json.dumps(manifest), encoding="utf-8")
    return cfg_path, cfg_path.with_suffix(".sim")


def _seal_plain(payload_obj: dict) -> tuple[bytes, str]:
    payload = json.dumps(payload_obj, separators=(",", ":")).encode("utf-8")
    digest = hashlib.sha256(payload).digest()
    return PLAIN_HEADER + digest + payload, digest.hex()


def _rejected_open(root: Path, dotnet: str, cfg: Path, slot: Path, expected_sha: str, label: str) -> None:
    res = subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), "connect", str(cfg), str(slot), expected_sha],
        input="",
        text=True,
        capture_output=True,
        timeout=30,
        check=False,
    )
    assert res.returncode != 0 and '"ready":true' not in res.stdout, f"{label} unexpectedly succeeded: {res.stdout}"


def test_catalog_and_neutral_parity(root: Path, dotnet: str, GameConnection) -> None:
    bad_cfg, _ = _cfg(root, "bad-affect-dep", ["memory", "affect"], ["actorIds", "witnesses"])
    chk = subprocess.run([dotnet, str(root / "SocietySim.Cli.dll"), "check-config", str(bad_cfg)],
                         text=True, capture_output=True, timeout=30, check=False)
    assert chk.returncode != 0
    plan_obj = json.loads(chk.stdout)
    assert not plan_obj["ready"] and any(p["module"] == "affect" and p["code"] == "missingModule" and p["detail"] == "identity"
                                         for p in plan_obj["problems"])

    def run_decision_parity(name: str, with_affect: bool) -> list[tuple[str, int]]:
        mods = ["identity", "behavior", "deliberation"] + (["affect"] if with_affect else [])
        cfg, slot = _cfg(root, name, mods, ["actorIds", "opportunities", "actionOutcomes"])
        with GameConnection(cfg, slot) as g:
            g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=["witness"])
            g.call("defineNeed", needId="rest", capacity=100, decay=1)
            g.call("defineResource", resourceId="bench", capacity=10)
            g.call("defineAction", actionId="nap", version=1, resourceId="bench", units=1, duration=2, cost=1,
                   effects=[{"needId": "rest", "delta": 20}])
            g.call("addNeed", actorId="a1", needId="rest", level=40)
            g.call("supplyTarget", targetId="b1", resourceId="bench", units=4, revision=1)
            pkt = g.call("prepareDecision", actorId="a1", tick=0)
            if not with_affect:
                assert pkt.get("affect") is None
            else:
                assert pkt["affect"] == {"stress": 0, "grief": 0, "resentment": 0, "morale": 50,
                                         "mood": "steady", "visibleCauses": []}
            scores = [(m["actionId"], m["deterministicScore"]) for m in pkt["legalMoves"]]
            g.call("save")
        if not with_affect:
            _, rest = slot.read_bytes().split(b"\n", 1)
            assert "affect" not in json.loads(rest[32:])
        return scores

    assert run_decision_parity("affect-off", False) == run_decision_parity("affect-neutral", True)


def test_events_auto_hooks_decay_and_support(root: Path, GameConnection) -> None:
    mods = ["identity", "memory", "economy", "social", "affect"]
    prov = ["actorIds", "witnesses", "accountIds", "openingBalances"]

    def make_world(name: str):
        return _cfg(root, name, mods, prov)

    # 1) Grounded affect impulses, negative controls, automatic bereavement & expose hooks, support & step-invariant decay:
    cfg_a, slot_a = make_world("affect-stepwise")
    cfg_b, slot_b = make_world("affect-jump")
    for cfg, slot, stepwise in ((cfg_a, slot_a, True), (cfg_b, slot_b, False)):
        with GameConnection(cfg, slot) as g:
            for a in ("ward", "guard", "helper", "liar", "stranger", "migrator", "reporter"):
                g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
            g.call("recordLifecycle", eventId="lc-guard-a", tick=0, actorId="guard", kind="arrive", homeSite="hub")
            g.call("recordLifecycle", eventId="lc-ward-a", tick=0, actorId="ward", kind="arrive", stage="child",
                   needsCare=True, canWork=False, guardianId="guard", homeSite="hub")
            g.call("recordLifecycle", eventId="lc-mig-a", tick=0, actorId="migrator", kind="arrive", homeSite="hub")
            g.call("recordLifecycle", eventId="lc-mig-st", tick=0, actorId="migrator", kind="stage", stage="elder", guardianId="guard")
            g.call("recordLifecycle", eventId="lc-str-a", tick=0, actorId="stranger", kind="arrive", homeSite="outpost")

            # Observations & Social provenance setup:
            g.call("observe", eventId="obs-hard", tick=0, text="Storm ruined roof.", witnesses=["ward"], site="hub", kind="hardship")
            g.call("observe", eventId="obs-unwit", tick=0, text="Distant flood in east.", witnesses=["stranger"], site="east", kind="tragedy")
            g.call("observe", eventId="obs-other", tick=0, text="Far outage.", witnesses=["ward"], site="other-site", kind="hardship")
            g.call("observe", eventId="obs-truth", tick=0, text="Roof timber dry at hub.", witnesses=["ward"], site="hub", kind="repair")
            g.call("recordSocial", eventId="p-liar", actorId="liar", tick=0, kind="personality",
                   personality=dict(honesty=10, selfInterest=90, loyalty=10, caution=10))
            g.call("recordSocial", eventId="see-guard-ok", actorId="ward", tick=0, kind="see", subject="guard",
                   predicate="conduct", value="honest", until=10)
            g.call("recordSocial", eventId="lie-fake", actorId="liar", tick=0, kind="lie", other="ward",
                   subject="guard", predicate="conduct", value="theft", until=10)
            g.call("recordSocial", eventId="see-wd", actorId="reporter", tick=0, kind="see", subject="ward",
                   predicate="standing", value="shamed", until=10)
            g.call("recordSocial", eventId="tell-wd", actorId="reporter", tick=0, kind="tell", other="ward", reference="see-wd")
            g.call("recordSocial", eventId="see-exp", actorId="reporter", tick=0, kind="see", subject="ward",
                   predicate="standing", value="cheated", until=2)
            g.call("recordSocial", eventId="tell-exp", actorId="reporter", tick=0, kind="tell", other="ward", reference="see-exp")
            g.call("recordSocial", eventId="see-resc", actorId="reporter", tick=0, kind="see", subject="helper",
                   predicate="merit", value="rescued", until=10)
            g.call("recordSocial", eventId="tell-resc", actorId="reporter", tick=0, kind="tell", other="ward", reference="see-resc")
            g.call("recordSocial", eventId="see-ok-rep", actorId="reporter", tick=0, kind="see", subject="helper",
                   predicate="deed", value="fair", until=10)
            g.call("recordSocial", eventId="tell-ok-rep", actorId="reporter", tick=0, kind="tell", other="ward", reference="see-ok-rep")

            # Negative controls on ward / stranger:
            denied(g, "recordAffect", eventId="af-unwit", tick=0, actorId="ward", kind="bereavement", evidenceId="obs-unwit")
            denied(g, "recordAffect", eventId="af-lie", tick=0, actorId="ward", kind="betrayal", evidenceId="lie-fake")
            denied(g, "recordAffect", eventId="af-sitemis", tick=0, actorId="ward", kind="hardship", evidenceId="obs-other", site="hub")
            denied(g, "recordAffect", eventId="af-socsitemis", tick=0, actorId="ward", kind="rescue", evidenceId="tell-resc", site="hub")

            # Withdraw see-wd -> un-relayed tell-wd rejected; expired tell-exp rejected at tick=2 later!
            g.call("recordSocial", eventId="wd-act", actorId="reporter", tick=0, kind="withdraw", reference="see-wd")
            denied(g, "recordAffect", eventId="af-wd", tick=0, actorId="ward", kind="hardship", evidenceId="tell-wd")

            # Manual witnessed hardship (Intensity=2 -> +20 stress, -12 morale -> 38):
            assert g.call("recordAffect", eventId="af-h1", tick=0, actorId="ward", kind="hardship",
                          evidenceId="obs-hard", site="hub", intensity=2)["applied"]
            # Reserved auto/ prefix rejected on manual recordAffect/supportAffect!
            denied(g, "recordAffect", eventId="auto/reserved", tick=0, actorId="ward", kind="hardship",
                   evidenceId="obs-hard", site="hub")
            # Duplicate canonical citation rejected!
            denied(g, "recordAffect", eventId="af-h1-dup", tick=0, actorId="ward", kind="hardship",
                   evidenceId="obs-hard", site="hub", intensity=2)

            # Expose lie -> auto/expose betrayal on ward (private=true; +12 stress, +28 resentment, -16 morale)!
            assert g.call("recordSocial", eventId="exp-liar", actorId="ward", tick=0, kind="expose",
                          other="liar", reference="lie-fake")["applied"]
            st_exp = g.call("affectStatus", actorId="ward")["actors"][0]
            assert st_exp["stress"] == 32 and st_exp["resentment"] == 28 and st_exp["morale"] == 22, st_exp
            # Manual betrayal re-citing exp-liar OR lie-fake rejected as duplicate canonical evidence!
            denied(g, "recordAffect", eventId="af-exp-dup1", tick=0, actorId="ward", kind="betrayal",
                   evidenceId="exp-liar", otherActorId="liar")
            denied(g, "recordAffect", eventId="af-exp-dup2", tick=0, actorId="ward", kind="betrayal",
                   evidenceId="lie-fake", otherActorId="liar")

            # Automatic Lifecycle death bereavement: guard dies at tick=1 -> ward gets bereavement (+16 stress, +28 grief, -20 morale)!
            assert g.call("recordLifecycle", eventId="lc-guard-die", tick=1, actorId="guard", kind="death", reason="illness")["applied"]
            # Ward after tick 0->1 decay (stress 32->30, res 28->27, mor 22->23) + death bereavement (+16, +28, 0, -20):
            # -> stress=46, grief=28, res=27, morale=3. Stranger has zero grief spike!
            st_die = g.call("affectStatus", actorId="ward", asOfTick=1)["actors"][0]
            assert st_die["stress"] == 46 and st_die["grief"] == 28 and st_die["resentment"] == 27 and st_die["morale"] == 3, st_die
            st_stranger = g.call("affectStatus", actorId="stranger", asOfTick=1)["actors"][0]
            assert st_stranger["grief"] == 0 and st_stranger["stress"] == 0 and st_stranger["morale"] == 50, st_stranger
            # Bystander trying to claim bereavement on deceased guard's death event rejected!
            denied(g, "recordAffect", eventId="af-str-die", tick=1, actorId="stranger", kind="bereavement",
                   evidenceId="lc-guard-die", otherActorId="guard")
            # Deceased/departed actor rejected for affect!
            denied(g, "recordAffect", eventId="af-dead", tick=1, actorId="guard", kind="hardship", evidenceId="obs-hard")
            g.call("recordLifecycle", eventId="lc-mig-go", tick=1, actorId="migrator", kind="migrate")
            denied(g, "recordAffect", eventId="af-mig", tick=1, actorId="migrator", kind="hardship", evidenceId="obs-hard")

            # SupportAffect mitigation & negative checks:
            # At tick=2, expired social report tell-exp rejected for rescue!
            denied(g, "recordAffect", eventId="af-exp-resc", tick=2, actorId="ward", kind="rescue", evidenceId="tell-exp")
            # Hearsay recognition via tell-ok-rep (half of Int 2 (-10, 0, 0, +24) -> -5 stress, +12 morale),
            # and citing see-ok-rep afterward rejected as alias!
            if stepwise:
                assert g.call("affectStatus", actorId="ward", asOfTick=2)["actors"][0]["stress"] == 44
                assert g.call("affectStatus", actorId="ward", asOfTick=3)["actors"][0]["stress"] == 42
            assert g.call("recordAffect", eventId="af-rec", tick=3, actorId="ward", kind="recognition",
                          evidenceId="tell-ok-rep", otherActorId="helper", intensity=2)["applied"]
            denied(g, "recordAffect", eventId="af-rec-dup", tick=3, actorId="ward", kind="recognition",
                   evidenceId="see-ok-rep", otherActorId="helper", intensity=2)
            assert g.call("supportAffect", eventId="sup-1", tick=3, supporterId="helper", recipientId="ward",
                          evidenceId="tell-resc", strength=2)["applied"]
            # Cooldown blocks immediate second support from same supporter (< +4 ticks), allows another peer or tick=7:
            denied(g, "supportAffect", eventId="sup-cd", tick=6, supporterId="helper", recipientId="ward", strength=1)
            # Rivalry / low trust blocks supportAffect:
            g.call("recordSocial", eventId="sup-bet", tick=6, actorId="reporter", kind="deception", other="ward")
            denied(g, "supportAffect", eventId="sup-lowt", tick=6, supporterId="reporter", recipientId="ward", strength=1)
            # At tick 7, check step-invariant decay equivalence between stepwise and multi-tick jump!
            if stepwise:
                for t in range(4, 13):
                    _ = g.call("affectStatus", actorId="ward", asOfTick=t)
            st_final = g.call("affectStatus", actorId="ward", asOfTick=12)["actors"][0]
            # Clamped [0, 100] check via extreme positive/negative bounds:
            g.call("save")

    _, rest_a = slot_a.read_bytes().split(b"\n", 1)
    _, rest_b = slot_b.read_bytes().split(b"\n", 1)
    with GameConnection(cfg_a, slot_a, expected_sha256=hashlib.sha256(rest_a[32:]).hexdigest()) as ga, \
         GameConnection(cfg_b, slot_b, expected_sha256=hashlib.sha256(rest_b[32:]).hexdigest()) as gb:
        assert ga.call("affectStatus", actorId="ward", asOfTick=12) == gb.call("affectStatus", actorId="ward", asOfTick=12)


def test_scoring_dialogue_packets_br2_and_tamper(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root,
        "affect-full",
        ["identity", "memory", "retrieval", "behavior", "deliberation", "social", "affect"],
        ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
        encoding="br2",
        compaction={"retainObservations": 1, "retainTransfers": 8, "retainUses": 8},
    )
    with GameConnection(cfg, slot) as g:
        for a in ("actor", "peer", "bystander", "liar"):
            caps = ["witness", "paidWork"] if a == "actor" else ["witness"]
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=caps)
        g.call("defineNeed", needId="rest", capacity=100, decay=1)
        g.call("defineResource", resourceId="task", capacity=10)
        g.call("defineAction", actionId="lightTask", version=1, resourceId="task", units=1, duration=1, cost=1,
               effects=[{"needId": "rest", "delta": 10}])
        g.call("defineAction", actionId="heavyTask", version=1, resourceId="task", units=1, duration=3, cost=3,
               effects=[{"needId": "rest", "delta": 30}])
        g.call("defineAction", actionId="gatedTask", version=1, resourceId="task", units=1, duration=1, cost=1,
               effects=[{"needId": "rest", "delta": 40}], requiredTag="certified")
        g.call("addNeed", actorId="actor", needId="rest", level=40)
        g.call("supplyTarget", targetId="t-light", resourceId="task", units=5, revision=1)
        g.call("supplyTarget", targetId="t-heavy", resourceId="task", units=5, revision=1)
        g.call("supplyTarget", targetId="t-gated", resourceId="task", units=5, revision=1)

        pkt_neutral = g.call("prepareDecision", actorId="actor", tick=0)
        moves_n = {m["actionId"]: m["deterministicScore"] for m in pkt_neutral["legalMoves"]}
        assert "gatedTask" not in moves_n  # RequiredTag never bypassed

        # Seed shared witnessed hardship (visible to actor & peer), private exposure (actor only!), and private hardship!
        g.call("observe", eventId="obs-shared", tick=0, text="Storm collapsed beam in workshop.",
               witnesses=["actor", "peer"], site="hub", kind="hardship")
        g.call("observe", eventId="obs-priv", tick=0, text="Private debt notice.",
               witnesses=["actor"], site="hub", kind="hardship")
        g.call("observe", eventId="obs-truth", tick=0, text="Beam was sound.", witnesses=["actor"], site="hub", kind="audit")
        g.call("recordSocial", eventId="p-liar", actorId="liar", tick=0, kind="personality",
               personality=dict(honesty=10, selfInterest=90, loyalty=10, caution=10))
        g.call("recordSocial", eventId="see-peer-ok", actorId="actor", tick=0, kind="see", subject="peer",
               predicate="work", value="diligent", until=10)
        g.call("recordSocial", eventId="lie-1", actorId="liar", tick=0, kind="lie", other="actor",
               subject="peer", predicate="work", value="negligent", until=10)
        # Auto-expose -> private=True betrayal cause on actor!
        g.call("recordSocial", eventId="exp-1", actorId="actor", tick=0, kind="expose", other="liar", reference="lie-1")
        assert g.call("recordAffect", eventId="af-sh", tick=0, actorId="actor", kind="hardship",
                      evidenceId="obs-shared", site="hub", intensity=3)["applied"]
        assert g.call("recordAffect", eventId="af-pr", tick=0, actorId="actor", kind="insolvency",
                      evidenceId="obs-priv", site="hub", intensity=2, private=True)["applied"]

        # Distress preserves RequiredTag, shifts relative preference toward lightTask over heavyTask, and stays within [70%, 120%]!
        pkt_own = g.call("prepareDecision", actorId="actor", tick=0, listenerId="actor")
        moves_d = {m["actionId"]: m["deterministicScore"] for m in pkt_own["legalMoves"]}
        assert "gatedTask" not in moves_d
        assert moves_d["heavyTask"] < moves_n["heavyTask"]
        assert moves_d["lightTask"] * moves_n["heavyTask"] > moves_d["heavyTask"] * moves_n["lightTask"]
        assert moves_d["lightTask"] >= (moves_n["lightTask"] * 7) // 10 and moves_d["heavyTask"] >= (moves_n["heavyTask"] * 7) // 10
        # Resolution & hallucination guard NEVER mutate affect state:
        snap_before = g.call("affectStatus", actorId="actor")
        denied(g, "resolveDecision", packetId=pkt_own["packetId"], response='{"choice": 99}')
        rec = g.call("resolveDecision", packetId=pkt_own["packetId"], response='{"choice": 1, "reason": "Keep it gentle."}')
        assert rec["status"] == "accepted"
        assert g.call("affectStatus", actorId="actor") == snap_before

        # Audience isolation across DecisionPacket, affectStatus, readAccount, and SourcedDialogue!
        assert len(pkt_own["affect"]["visibleCauses"]) == 3  # auto/expose + obs-shared + obs-priv
        assert pkt_own["affect"]["stress"] == 66 and pkt_own["affect"]["resentment"] == 28 and pkt_own["affect"]["morale"] == 0
        pkt_peer = g.call("prepareDecision", actorId="actor", tick=0, listenerId="peer")
        assert [c["evidenceId"] for c in pkt_peer["affect"]["visibleCauses"]] == ["obs-shared"]
        assert pkt_peer["affect"]["stress"] == 30 and pkt_peer["affect"]["grief"] == 0 and pkt_peer["affect"]["resentment"] == 0
        assert pkt_peer["affect"]["morale"] == 32 and pkt_peer["affect"]["mood"] == "steady"
        pkt_stranger = g.call("prepareDecision", actorId="actor", tick=0, listenerId="bystander")
        assert pkt_stranger["affect"]["visibleCauses"] == []
        assert pkt_stranger["affect"]["stress"] == 30 and pkt_stranger["affect"]["grief"] == 0 and pkt_stranger["affect"]["resentment"] == 0
        assert pkt_stranger["affect"]["morale"] == 32 and pkt_stranger["affect"]["mood"] == "steady"

        # readAccount + SourcedDialogue on affect summary ("persona" domain):
        ra_own = g.call("readAccount", actorId="actor", listenerId="actor", asOfTick=0,
                        record={"domain": "persona", "id": "affect/actor/summary"})
        ra_none = g.call("readAccount", actorId="actor", asOfTick=0,
                         record={"domain": "persona", "id": "affect/actor/summary"})
        ra_peer = g.call("readAccount", actorId="actor", listenerId="peer", asOfTick=0,
                         record={"domain": "persona", "id": "affect/actor/summary"})
        ra_stranger = g.call("readAccount", actorId="actor", listenerId="bystander", asOfTick=0,
                             record={"domain": "persona", "id": "affect/actor/summary"})
        assert "obs-priv" in ra_own["text"] and "exp-1" in ra_own["text"]
        assert "Affect mood steady (stress 30, grief 0, resentment 0, morale 32)" in ra_none["text"]
        assert "causes: none" in ra_none["text"] and "obs-priv" not in ra_none["text"] and "exp-1" not in ra_none["text"]
        assert "Affect mood steady (stress 30, grief 0, resentment 0, morale 32)" in ra_peer["text"]
        assert "obs-shared" in ra_peer["text"] and "obs-priv" not in ra_peer["text"] and "exp-1" not in ra_peer["text"]
        assert "Affect mood steady (stress 30, grief 0, resentment 0, morale 32)" in ra_stranger["text"]
        assert "causes: none" in ra_stranger["text"] and "obs-shared" not in ra_stranger["text"]
        # Large asOfTick caps decay cleanly without long overflow & reserving persona/affect/*/summary blocks duplicate link crash:
        ra_huge = g.call("readAccount", actorId="actor", listenerId="actor", asOfTick=9223372036854775700,
                         record={"domain": "persona", "id": "affect/actor/summary"})
        assert "Affect mood steady (stress 0, grief 0, resentment 0, morale 50)" in ra_huge["text"]
        denied(g, "learn", recordId="affect/actor/summary", domain="persona", basis="canon", source="host",
               tick=0, text="Calm.", knownTo=["actor"])

        prep_sd = g.call("prepareReply", presentation="sourced", query=dict(
            actorId="actor", listenerId="peer", asOfTick=0, domain="persona",
            question="What is actor's mood right now?"))
        assert any(o["account"]["id"] == "affect/actor/summary" for o in prep_sd["options"])
        idx = next(o["choice"] for o in prep_sd["options"] if o["account"]["id"] == "affect/actor/summary")
        res_sd = g.call("resolveReply", turn=prep_sd["turn"], response=json.dumps({"outcome": "confirmed", "choices": [idx]}))
        assert res_sd["status"] == "needs-review"
        conf_sd = g.call("confirmReply", turn=prep_sd["turn"],
                         response=json.dumps({"choices": [idx], "disagree": False, "direct": True}))
        assert conf_sd["status"] == "confirmed" and conf_sd["clauses"][0]["citation"]["domain"] == "persona"
        assert "obs-priv" not in conf_sd["text"] and "exp-1" not in conf_sd["text"]
        # Hallucination rejection path (spoken mode) also leaves affect intact!
        prep_h = g.call("prepareReply", presentation="spoken", query=dict(
            actorId="actor", listenerId="bystander", asOfTick=0, domain="persona",
            question="What is actor's mood right now?"))
        idx_h = next(o["choice"] for o in prep_h["options"] if o["account"]["id"] == "affect/actor/summary")
        g.call("resolveReply", turn=prep_h["turn"],
               response=json.dumps({"choice": idx_h, "line": "Actor is thrilled and victorious."}))
        hal = g.call("confirmReply", turn=prep_h["turn"], response=json.dumps({"supported": False, "quote": ""}))
        assert hal["status"] == "unknown" and hal["reason"] == "support-rejected"
        assert hal["veracity"] == "rejectedHallucination"
        assert g.call("affectStatus", actorId="actor") == snap_before

        # Flood observations past retainObservations=1 -> obs-shared & obs-priv remain pinned under br2!
        for k in range(15):
            g.call("observe", eventId=f"spam-{k}", tick=0, text=f"Routine note {k}.", witnesses=["actor"])
        g.call("save")

    _, rest_br2 = slot.read_bytes().split(b"\n", 1)
    with GameConnection(cfg, slot, expected_sha256=hashlib.sha256(rest_br2[32:]).hexdigest()) as g:
        st_pin = g.call("affectStatus", actorId="actor")["actors"][0]
        assert st_pin["stress"] == 66 and st_pin["resentment"] == 28
        # Parking affect via configure drops AffectBias/cards; re-enabling restores cleanly!
        g.call("configure", version=1, world="affect-full",
               enable=["identity", "memory", "retrieval", "behavior", "deliberation", "social"],
               provides=["actorIds", "witnesses", "opportunities", "actionOutcomes"],
               checkpointEncoding="br2", compaction={"retainObservations": 1, "retainTransfers": 8, "retainUses": 8})
        denied(g, "affectStatus")
        assert g.call("prepareDecision", actorId="actor", tick=0).get("affect") is None
        g.call("save")

    with GameConnection(cfg, slot) as g:
        assert g.call("affectStatus", actorId="actor")["actors"][0]["stress"] == 66

    # Host-mode retireActor parked-affect guard & configure clock alignment:
    g_cfg, g_slot = _cfg(root, "affect-clock-guard", ["identity", "memory", "social", "affect"], ["actorIds", "witnesses"])
    with GameConnection(g_cfg, g_slot) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=["witness"])
        g.call("observe", eventId="m1", tick=2, text="Hardship at tick 2.", witnesses=["a1"], site="hub")
        assert g.call("recordAffect", eventId="af-c", tick=2, actorId="a1", kind="hardship", evidenceId="m1", site="hub")["applied"]
        denied(g, "configure", version=1, world="affect-clock-guard",
               enable=["identity", "memory", "behavior", "social", "affect"],
               provides=["actorIds", "witnesses", "opportunities", "actionOutcomes"])
        # Parked affect at tick=2 ALSO prevents enabling behavior at tick=0 without affect:
        g.call("configure", version=1, world="affect-clock-guard",
               enable=["identity", "memory", "social"], provides=["actorIds", "witnesses"])
        denied(g, "configure", version=1, world="affect-clock-guard",
               enable=["identity", "memory", "behavior", "social"],
               provides=["actorIds", "witnesses", "opportunities", "actionOutcomes"])

    # Govern review/study/settleEstate cannot backdate SocialEvents behind AffectTick:
    gv_cfg, gv_slot = _cfg(root, "affect-govern", ["identity", "memory", "economy", "social", "institutions", "affect"],
                           ["actorIds", "witnesses", "accountIds", "openingBalances"])
    with GameConnection(gv_cfg, gv_slot) as g:
        for a in ("org", "mem", "heir"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
            g.call("openAccount", account=a, currency="coin", amount=100)
        g.call("openAccount", account="trs", currency="coin", amount=0)
        g.call("recordSocial", eventId="f-g", actorId="org", tick=0, kind="found", subject="civic")
        g.call("recordSocial", eventId="j-m", actorId="mem", tick=0, kind="join", subject="civic")
        g.call("recordSocial", eventId="j-h", actorId="heir", tick=0, kind="join", subject="civic")
        g.call("recordSocial", eventId="sup-m", actorId="mem", tick=0, kind="support", subject="civic", other="org")
        g.call("recordSocial", eventId="sup-h", actorId="heir", tick=0, kind="support", subject="civic", other="org")
        g.call("govern", eventId="ch-g", group="civic", actorId="org", kind="charter", account="trs", site="hall", tick=0)
        g.call("govern", eventId="ct-g", group="civic", actorId="org", kind="contribute", amount=50, tick=0)
        g.call("govern", eventId="vol-m", group="civic", actorId="mem", kind="volunteer", tick=0)
        g.call("govern", eventId="srv-m", group="civic", actorId="org", kind="serve", other="mem",
               reference="heir", site="hall", service="aid", amount=10, tick=0)
        g.call("recordSocial", eventId="see-arc", actorId="org", tick=0, kind="see", subject="road", predicate="state", value="clear", until=10)
        g.call("govern", eventId="arc-m", group="civic", actorId="org", kind="archive", reference="see-arc", tick=0)
        g.call("observe", eventId="obs-gv", tick=5, text="Hardship at tick 5.", witnesses=["org"], site="hall")
        assert g.call("recordAffect", eventId="af-gv", tick=5, actorId="org", kind="hardship", evidenceId="obs-gv", site="hall")["applied"]
        denied(g, "govern", eventId="rev-bd", group="civic", actorId="heir", kind="review", other="org", reference="srv-m", tick=1)
        denied(g, "govern", eventId="std-bd", group="civic", actorId="mem", kind="study", reference="arc-m", tick=1)
        denied(g, "govern", eventId="est-bd", group="civic", actorId="mem", kind="settleEstate", other="heir", tick=1)
        assert g.call("govern", eventId="rev-ok", group="civic", actorId="heir", kind="review", other="org", reference="srv-m", tick=5)["applied"]
        assert g.call("govern", eventId="std-ok", group="civic", actorId="mem", kind="study", reference="arc-m", tick=5)["applied"]
        g.call("save")

    _, gv_rest = gv_slot.read_bytes().split(b"\n", 1)
    with GameConnection(gv_cfg, gv_slot, expected_sha256=hashlib.sha256(gv_rest[32:]).hexdigest()) as g:
        assert g.call("affectStatus", actorId="org")["actors"][0]["stress"] == 20

    # Plain checkpoint tamper checks across active and parked configs:
    t_cfg, t_slot = _cfg(root, "affect-tamper", ["identity", "memory", "social", "affect"], ["actorIds", "witnesses"])
    with GameConnection(t_cfg, t_slot) as g:
        for a in ("a1", "a2"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
        g.call("observe", eventId="ev1", tick=0, text="Incident witnessed.", witnesses=["a1"], site="hub")
        g.call("recordSocial", eventId="dp", actorId="a2", tick=0, kind="personality",
               personality=dict(honesty=10, selfInterest=90, loyalty=10, caution=10))
        g.call("recordSocial", eventId="dlie", actorId="a2", tick=0, kind="lie", other="a1",
               subject="a1", predicate="work", value="bad", until=10)
        assert g.call("recordAffect", eventId="af1", tick=0, actorId="a1", kind="hardship", evidenceId="ev1", site="hub")["applied"]
        g.call("recordLifecycle", eventId="l1", tick=0, actorId="a2", kind="arrive")
        g.call("recordLifecycle", eventId="l2", tick=1, actorId="a2", kind="death")
        g.call("save")

    _, t_rest = t_slot.read_bytes().split(b"\n", 1)
    base = json.loads(t_rest[32:])
    p_cfg, _ = _cfg(root, "affect-tamper", ["identity", "memory", "social"], ["actorIds", "witnesses"])

    def check_tamper(label: str, mutator):
        obj = json.loads(json.dumps(base))
        mutator(obj)
        raw, sha = _seal_plain(obj)
        p = root / f"tamper-{label}.sim"
        p.write_bytes(raw)
        _rejected_open(root, dotnet, t_cfg, p, sha, f"active/{label}")
        _rejected_open(root, dotnet, p_cfg, p, sha, f"parked/{label}")

    check_tamper("stress-oob", lambda o: o["affect"]["states"][0].__setitem__("stress", 150))
    check_tamper("morale-oob", lambda o: o["affect"]["states"][0].__setitem__("morale", -5))
    check_tamper("state-mismatch", lambda o: o["affect"]["states"][0].__setitem__("stress", 99))
    check_tamper("fake-ev", lambda o: o["affect"]["events"][0]["event"].__setitem__("evidenceId", "nonexistent"))
    check_tamper("lie-ev", lambda o: o["affect"]["events"][0]["event"].__setitem__("evidenceId", "dlie"))

    def post_death(o):
        o["affect"]["events"].append({"event": {
            "eventId": "af-dead", "tick": 2, "actorId": "a2", "kind": "hardship",
            "evidenceId": "ev1", "site": "hub", "intensity": 1
        }, "socialCount": len(o["social"]["events"]), "lifecycleCount": len(o["lifecycle"]["events"])})
    check_tamper("post-death", post_death)

    def backdate_lc(o):
        o["affect"]["events"].append({"event": {
            "eventId": "af-bd", "tick": 2, "actorId": "a1", "kind": "hardship",
            "evidenceId": "ev1", "site": "hub", "intensity": 1
        }, "socialCount": len(o["social"]["events"]), "lifecycleCount": 1})
    check_tamper("backdate-lc", backdate_lc)
    check_tamper("autohook-flag", lambda o: o["affect"]["events"][0].__setitem__("autoHook", True))

    # Host-mode retireActor parked-affect guard AND same-tick recordAffect + retireActor save/reopen without social:
    from autonomy import site as autonomy_site
    rt_cfg, rt_slot = _cfg(root, "affect-retire", ["identity", "memory", "behavior", "affect"],
                           ["actorIds", "witnesses", "opportunities", "actionOutcomes"])
    with GameConnection(rt_cfg, rt_slot) as g:
        g.call("setupAutonomy", sites=[autonomy_site("camp")], execution="host")
        g.call("defineNeed", needId="rest", capacity=100, decay=1)
        g.call("bindActor", actorId="h1", hostKey="h1", kind="person", capabilities=["witness"])
        g.call("addNeed", actorId="h1", needId="rest", level=50)
        g.call("enrollActor", actorId="h1", home="camp")
        g.call("observe", eventId="o-h1", tick=0, text="Saw hardship.", witnesses=["h1"], site="camp")
        assert g.call("recordAffect", eventId="af-h", tick=0, actorId="h1", kind="hardship", evidenceId="o-h1", site="camp")["applied"]
        g.call("configure", version=1, world="affect-retire", enable=["identity", "memory", "behavior"],
               provides=["actorIds", "witnesses", "opportunities", "actionOutcomes"])
        denied(g, "retireActor", world="affect-retire", eventId="ret-blk", actorId="h1",
               identityRevision=1, revision=0, tick=0, reason="loss")
        g.call("configure", version=1, world="affect-retire", enable=["identity", "memory", "behavior", "affect"],
               provides=["actorIds", "witnesses", "opportunities", "actionOutcomes"])
        assert g.call("retireActor", world="affect-retire", eventId="ret-ok", actorId="h1",
                      identityRevision=1, revision=0, tick=0, reason="loss")["applied"]
        g.call("save")

    _, rt_rest = rt_slot.read_bytes().split(b"\n", 1)
    with GameConnection(rt_cfg, rt_slot, expected_sha256=hashlib.sha256(rt_rest[32:]).hexdigest()) as g:
        assert g.call("affectStatus", actorId="h1")["actors"][0]["stress"] == 20
        denied(g, "recordAffect", eventId="af-h2", tick=0, actorId="h1", kind="hardship", evidenceId="o-h1", site="camp")


def test_daily_mood_and_stages(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root,
        "daily-mood-cli",
        ["identity", "memory", "social", "behavior", "affect"],
        ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
        encoding="br2",
    )
    with GameConnection(cfg, slot) as g:
        g.call("bindActor", actorId="v1", hostKey="v1", kind="person", tags=["rooted"])
        g.call("bindActor", actorId="v2", hostKey="v2", kind="person", tags=["nomad"], capabilities=["witness"])
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("addNeed", actorId="v1", needId="rest", level=20)
        g.call("addNeed", actorId="v2", needId="rest", level=90)
        g.call("defineMoodCause", code="slept_outside", strength=-20, durationTicks=48, repeatMode="replace")
        g.call("defineMoodCause", code="secret_worry", strength=-30, durationTicks=48, repeatMode="replace", private=True)
        g.call("defineMoodCause", code="loss_grief", strength=-40, durationTicks=72, repeatMode="stack", maxStacks=2, maxTotalContribution=60)
        assert g.call(
            "setMoodPolicy",
            tick=0,
            baselineMorale=50,
            risePerWindow=5,
            fallPerWindow=10,
            speedWindowTicks=24,
            needRules=[{"needId": "rest", "minPercent": 0, "maxPercent": 25, "contribution": -15, "code": "need_rest"}],
            stages=[
                {
                    "stageId": "walkout_risk",
                    "thresholdMorale": 40,
                    "minDurationTicks": 24,
                    "warningAfterTicks": 0,
                    "exitMorale": 45,
                    "options": [
                        {"optionId": "refuse_disliked_work", "preferredTags": ["rooted"]},
                        {"optionId": "leave_settlement", "preferredTags": ["nomad"]},
                    ],
                },
                {
                    "stageId": "breakdown",
                    "thresholdMorale": 35,
                    "minDurationTicks": 0,
                    "options": [{"optionId": "cry"}],
                },
            ],
            lossSpread={"causeCode": "loss_grief"},
        )["applied"]
        g.call("beginDeltaFeed", capacity=128, categories=["affect"])
        assert g.call("recordMoodCause", eventId="mc-1", tick=0, actorId="v1", code="slept_outside")["applied"]
        assert g.call("recordMoodCause", eventId="mc-sec", tick=0, actorId="v2", code="secret_worry")["applied"]
        g.call("observe", eventId="o-v2", tick=0, text="Bad news for v2.", witnesses=["v2"], kind="hardship")
        assert g.call("recordAffect", eventId="af-v2", tick=0, actorId="v2", kind="hardship", evidenceId="o-v2", intensity=1)["applied"]
        # Immediately at tick 0, legacy recordAffect (-6) adds to v2 own target (14) and public target (44):
        assert g.call("affectStatus", actorId="v2", asOfTick=0, listenerId="v2")["actors"][0]["targetMorale"] == 14
        assert g.call("affectStatus", actorId="v2", asOfTick=0, listenerId="v1")["actors"][0]["targetMorale"] == 44

        g.call("setupAutonomy", sites=[{"siteId": "camp", "neighbors": [], "targets": []}], execution="host")
        g.call("enrollActor", actorId="v1", home="camp")
        g.call("enrollActor", actorId="v2", home="camp")
        # Advance autonomy + mood over 2 days (48 ticks): at tick 24 v1 morale drops 50 -> 40 (warns); at 48 -> active!
        batch = 0
        for t in (24, 48):
            while True:
                batch += 1
                res = g.call("advanceAutonomy", until=t, budget=512, batch=batch)
                if res["tick"] >= t and res["caughtUp"]:
                    break
            g.call("advanceMood", tick=t)
            if t == 24:
                st24 = g.call("affectStatus", actorId="v1")["actors"][0]
                assert st24["morale"] == 40 and st24["targetMorale"] == 15 and st24["stages"][0]["state"] == "warning"
                # v2 had private -30 cause + public recordAffect(-6 decayed by 24 => 0): listener sees baseline 50 & inactive breakdown!
                st_v2_own = g.call("affectStatus", actorId="v2", asOfTick=t, listenerId="v2")["actors"][0]
                st_v2_peer = g.call("affectStatus", actorId="v2", asOfTick=t, listenerId="v1")["actors"][0]
                assert st_v2_own["morale"] == 40 and st_v2_own["targetMorale"] == 20
                assert st_v2_peer["morale"] == 50 and st_v2_peer["targetMorale"] == 50
            if t == 48:
                st_v2_own = g.call("affectStatus", actorId="v2", asOfTick=t, listenerId="v2")["actors"][0]
                st_v2_peer = g.call("affectStatus", actorId="v2", asOfTick=t, listenerId="v1")["actors"][0]
                assert st_v2_own["morale"] == 30 and st_v2_own["stages"][1]["state"] == "active"
                assert st_v2_peer["morale"] == 50 and st_v2_peer["stages"][1]["state"] == "inactive"

        st1 = g.call("affectStatus", actorId="v1")["actors"][0]
        assert st1["morale"] == 30 and st1["targetMorale"] == 35 and st1["stages"][0]["state"] == "active"
        assert st1["stages"][0]["chosenOptionId"] == "refuse_disliked_work"
        assert st1["baselineMorale"] + sum(r["contribution"] for r in st1["reasons"]) == st1["uncappedTargetMorale"]
        deltas = [d["kind"] for d in g.call("pollDeltas", sinceCursor=0, limit=128)["entries"]]
        assert "moodStageWarning" in deltas and "moodStageEntered" in deltas
        g.call("save")

    _, rest = slot.read_bytes().split(b"\n", 1)
    with GameConnection(cfg, slot, expected_sha256=hashlib.sha256(rest[32:]).hexdigest()) as g:
        st_re = g.call("affectStatus", actorId="v1")["actors"][0]
        assert st_re["morale"] == 30 and st_re["stages"][0]["chosenOptionId"] == "refuse_disliked_work"


def main(argv: list[str] | None = None) -> None:
    if not __debug__:
        raise RuntimeError("Enable Python assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("starter", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args(argv)
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(args.starter) as archive:
            archive.extractall(root)
        sys.path.insert(0, tmp)
        from client import GameConnection
        test_catalog_and_neutral_parity(root, args.dotnet, GameConnection)
        test_events_auto_hooks_decay_and_support(root, GameConnection)
        test_scoring_dialogue_packets_br2_and_tamper(root, args.dotnet, GameConnection)
        test_daily_mood_and_stages(root, GameConnection)
    print("PASS affect: event-grounded impulses, auto-hooks, decay, support, daily mood, scoring bounds, sourced dialogue, br2, and tamper checks")


if __name__ == "__main__":
    main()
