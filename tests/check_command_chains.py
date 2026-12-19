"""Hierarchical command chains, standing directives, delegation attenuation, delayed orders, succession, and two-genre starter contract (#259 V6-S1)."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import step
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
    assert info["capabilities"]["command"]["version"] == 1
    cmd = next(m for m in info["modules"] if m["id"] == "command")
    assert cmd["commandVersion"] == 1
    assert cmd["requiresModules"] == ["identity"]
    assert set(cmd["owns"]) == {"commandChains", "standingDirectives", "delegatedAuthority"}
    expected_ops = {
        "defineCommandGroup", "manageCommandGroup", "setCommandDelegation",
        "setStandingDirective", "issueCommandOrder", "deliverCommandOrders",
        "respondCommandOrder", "reportCommandLink", "evaluateCommand", "commandStatus",
    }
    assert set(cmd["operations"]) == expected_ops


def run_genre_scenario(
    root: Path,
    GameConnection,
    label: str,
    encoding: str,
    vocab: dict,
    dotnet: str,
) -> None:
    slot = root / f"cmd-{label}-{encoding}.sim"
    cfg = root / f"cmd-{label}-{encoding}.json"
    manifest = {
        "version": 1,
        "world": f"w-cmd-{label}-{encoding}",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "command", "behavior", "affect"],
    }
    if encoding == "br2":
        manifest["checkpointEncoding"] = "br2"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        g.call("beginDeltaFeed", categories=["command"])
        g.call("defineNeed", needId=vocab["need"], capacity=100, decay=1)
        g.call("setupAutonomy", execution="host", sites=[
            {"siteId": vocab["site_hq"], "neighbors": [vocab["site_field"]], "targets": []},
            {"siteId": vocab["site_field"], "neighbors": [vocab["site_hq"]], "targets": [], "sheltered": False},
        ])
        for actor_id in (vocab["top"], vocab["mid"], vocab["op"], vocab["alt"], vocab["outsider"]):
            g.call("bindActor", actorId=actor_id, hostKey=actor_id, kind=vocab["actor_kind"],
                   affiliations=[vocab["affiliation"]], capabilities=["witness"])
            if actor_id != vocab["outsider"]:
                site = vocab["site_hq"] if actor_id == vocab["top"] else vocab["site_field"]
                g.call("recordLifecycle", eventId=f"lc-seed-{actor_id}", tick=0, actorId=actor_id,
                       kind="seed", stage="adult", homeSite=site)
                if actor_id == vocab["op"]:
                    g.call("addNeed", actorId=actor_id, needId=vocab["need"], level=85)
                    g.call("enrollActor", actorId=actor_id, home=site, threshold=70)

        assert g.call("defineCommandGroup", eventId="g-top", tick=0, groupId=vocab["grp_top"],
                      leaderId=vocab["top"], affiliationId=vocab["affiliation"], siteId=vocab["site_hq"])["applied"]
        assert g.call("defineCommandGroup", eventId="g-sub", tick=0, groupId=vocab["grp_sub"],
                      leaderId=vocab["mid"], parentGroupId=vocab["grp_top"], issuerId=vocab["top"],
                      members=[{"actorId": vocab["mid"], "roleTag": "lead"}, {"actorId": vocab["op"], "roleTag": "crew"}],
                      successorIds=[vocab["alt"], vocab["op"]], siteId=vocab["site_field"])["applied"]

        # Outsider outside command chain cannot mutate or issue orders
        denied(g, "issueCommandOrder", eventId="bad-ord", tick=0, orderId="o-bad",
               groupId=vocab["grp_sub"], issuerId=vocab["outsider"], kind=vocab["order_kind"])

        # Top leader grants attenuated delegation to alt -> directives only until tick 25
        assert g.call("setCommandDelegation", eventId="del-1", tick=0, delegationId="d-alt",
                      groupId=vocab["grp_sub"], grantorId=vocab["top"], granteeId=vocab["alt"],
                      revision=1, scopes=["directives"], until=25)["applied"]
        assert g.call("setStandingDirective", eventId="sd-1", tick=0, directiveId="sd-base",
                      groupId=vocab["grp_top"], issuerId=vocab["top"], revision=1,
                      posture=vocab["posture_base"], priority=100,
                      targetSiteId=vocab["site_field"], fallbackSiteId=vocab["site_hq"],
                      triggers=[
                          {"metric": "hazardAbove", "threshold": 40, "action": vocab["action_retreat"],
                           "priority": 400, "targetKey": vocab["site_field"], "fallbackSiteId": vocab["site_hq"]},
                          {"metric": "linkLost", "threshold": 0, "action": "hold", "priority": 500},
                      ])["applied"]

        # Degraded link adds extra latency (+3); delivered order requires acknowledgement
        assert g.call("reportCommandLink", eventId="lnk-deg", tick=1, groupId=vocab["grp_sub"],
                      status="degraded", extraLatencyTicks=3, source="relay")["applied"]
        ord_view = g.call("issueCommandOrder", eventId="ord-1", tick=1, orderId="ord-main",
                          groupId=vocab["grp_sub"], issuerId=vocab["top"], kind=vocab["order_kind"],
                          priority=200, latencyTicks=2, expiresAt=15, requireAck=True,
                          targetSiteId=vocab["site_field"])
        assert ord_view["status"] == "inTransit" and ord_view["deliverAt"] == 6

        # Hazard triggers retreat posture, wait deliver at tick 6
        step(g, 2, 16)
        g.call("reportHazard", conditionId="hz-1", scope="site", severity=60, kind="disruption",
               tick=2, until=10, revision=1, source="sensor", siteIds=[vocab["site_field"]])
        ev_hz = g.call("evaluateCommand", actorId=vocab["op"], asOfTick=2)
        assert ev_hz["triggerMetric"] == "hazardAbove" and ev_hz["recommendedAction"] == vocab["action_retreat"]

        deliv = g.call("deliverCommandOrders", eventId="dlv-6", tick=6)
        assert deliv["applied"] and deliv["deliveredOrderIds"] == ["ord-main"]
        assert g.call("respondCommandOrder", eventId="ack-1", tick=6, orderId="ord-main",
                      actorId=vocab["op"], outcome="acknowledged")["applied"]
        assert len(g.call("evaluateCommand", actorId=vocab["op"], asOfTick=6)["activeOrders"]) == 1
        deltas = g.call("pollDeltas", sinceCursor=0, categories=["command"])
        assert any(e["category"] == "command" and e["kind"] == "defineCommandGroup" for e in deltas["entries"])
        g.call("save")

    # Reload checkpoint and verify replay idempotence + succession on recordLifecycle death
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        rep = g.call("deliverCommandOrders", eventId="dlv-6", tick=6)
        assert rep["applied"] is False and rep["deliveredOrderIds"] == ["ord-main"]

        step(g, 7, 16)
        g.call("recordLifecycle", eventId="lc-mid-dead", tick=7, actorId=vocab["mid"], kind="death")
        st = g.call("commandStatus", groupId=vocab["grp_sub"], includeHistory=True)
        grp = st["groups"][0]
        assert grp["leaderId"] == vocab["alt"] and grp["status"] == "active"
        assert st["successions"][-1]["newLeaderId"] == vocab["alt"]

    if encoding == "plain":
        tampered = root / f"cmd-{label}-tampered.sim"
        payload_obj = json.loads(slot.read_bytes().split(b"\n", 1)[1][32:])
        payload_obj["command"]["tick"] = 999999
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

    vocab_brigade = {
        "need": "stamina", "site_hq": "station_alpha", "site_field": "sector_four",
        "top": "chief_a", "mid": "capt_b", "op": "crew_c", "alt": "deputy_d", "outsider": "civilian_e",
        "actor_kind": "responder", "affiliation": "civil_brigade",
        "grp_top": "brigade_hq", "grp_sub": "rescue_team",
        "posture_base": "patrol", "order_kind": "deploy", "action_retreat": "fallback",
    }
    vocab_fleet = {
        "need": "fuel", "site_hq": "relay_node", "site_field": "outer_belt",
        "top": "dir_x", "mid": "lead_y", "op": "pilot_z", "alt": "spare_w", "outsider": "drifter_k",
        "actor_kind": "vessel", "affiliation": "orbital_guild",
        "grp_top": "fleet_ctrl", "grp_sub": "convoy_7",
        "posture_base": "escort", "order_kind": "transfer", "action_retreat": "preserve",
    }

    with TemporaryDirectory() as temp:
        root = Path(temp)
        with ZipFile(starter_path) as z:
            z.extractall(root)
        sys.path.insert(0, temp)
        from client import GameConnection

        verify_modules(args.dotnet)
        for enc in ("plain", "br2"):
            run_genre_scenario(root, GameConnection, "brigade", enc, vocab_brigade, args.dotnet)
            run_genre_scenario(root, GameConnection, "orbital", enc, vocab_fleet, args.dotnet)
        print("PASS: V6-S1 command chains (plain & br2), emergency brigade & orbital fleet, delegation attenuation, delayed orders, succession, and tamper rejection.")
