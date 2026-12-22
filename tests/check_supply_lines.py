"""Graph supply lines, throughput bottlenecks, regime multipliers, upkeep attrition, and sparse-vs-dense parity (#262 V6-S4)."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

PLAIN_HEADER = b"SocietySim.Host/1\n"


def _seal_plain(payload_obj: dict) -> tuple[bytes, str]:
    payload = json.dumps(payload_obj, separators=(",", ":")).encode("utf-8")
    digest = hashlib.sha256(payload).digest()
    return PLAIN_HEADER + digest + payload, digest.hex()


def verify_modules(dotnet: str) -> None:
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["supply"]["version"] == 1
    assert info["capabilities"]["supply"]["module"] == "supply"
    sup = next(m for m in info["modules"] if m["id"] == "supply")
    assert sup["supplyVersion"] == 1
    assert sup["requiresModules"] == ["identity"]
    assert set(sup["owns"]) == {"supplyLines", "upkeepBuffers"}
    expected_ops = {
        "defineSupplyNode", "defineSupplyEdge", "updateSupplyEdge",
        "registerSupplyConsumer", "setSupplyRegime", "replenishSupplyBuffer",
        "advanceSupply", "querySupplyFlow", "supplyStatus",
    }
    assert set(sup["operations"]) == expected_ops


def run_genre_scenario(
    root: Path,
    GameConnection,
    label: str,
    encoding: str,
    vocab: dict,
    dotnet: str,
) -> None:
    cfg = root / f"sup-{label}-{encoding}.json"
    manifest = {
        "version": 1,
        "world": f"w-sup-{label}-{encoding}",
        "provides": ["actorIds"],
        "enable": ["identity", "supply"],
    }
    if encoding == "br2":
        manifest["checkpointEncoding"] = "br2"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    slot_dense = root / f"sup-{label}-{encoding}-dense.sim"
    slot_sparse = root / f"sup-{label}-{encoding}-sparse.sim"

    def seed(g) -> None:
        g.call("bindActor", actorId=vocab["actor"], hostKey=vocab["actor"], kind=vocab["actor_kind"], affiliations=[vocab["aff"]])
        g.call("bindActor", actorId=vocab["rival"], hostKey=vocab["rival"], kind=vocab["actor_kind"], affiliations=[vocab["rival_aff"]])
        g.call("defineSupplyNode", eventId="dn-src", tick=0, nodeId=vocab["src"], kind="source",
               supplyKind=vocab["commodity"], capacityPerTick=20, affiliationId=vocab["aff"], siteId=vocab["site_src"])
        g.call("defineSupplyNode", eventId="dn-rel", tick=0, nodeId=vocab["relay"], kind="relay",
               supplyKind=vocab["commodity"], capacityPerTick=10, regionId=vocab["region"])
        g.call("defineSupplyNode", eventId="dn-dst", tick=0, nodeId=vocab["dst"], kind="depot",
               supplyKind=vocab["commodity"], capacityPerTick=0, affiliationId=vocab["aff"], siteId=vocab["site_dst"])
        g.call("defineSupplyNode", eventId="dn-det", tick=0, nodeId=vocab["detour"], kind="relay",
               supplyKind=vocab["commodity"], capacityPerTick=10, affiliationId=vocab["aff"])
        g.call("defineSupplyNode", eventId="dn-rsrc", tick=0, nodeId=vocab["rival_src"], kind="source",
               supplyKind=vocab["commodity"], capacityPerTick=4, affiliationId=vocab["rival_aff"])
        g.call("defineSupplyNode", eventId="dn-rdst", tick=0, nodeId=vocab["rival_dst"], kind="depot",
               supplyKind=vocab["commodity"], capacityPerTick=0, affiliationId=vocab["rival_aff"])

        g.call("defineSupplyEdge", eventId="de-1", tick=0, edgeId="e-main-1", fromNodeId=vocab["src"],
               toNodeId=vocab["relay"], supplyKind=vocab["commodity"], capacityPerTick=15, cost=1)
        g.call("defineSupplyEdge", eventId="de-2", tick=0, edgeId="e-main-2", fromNodeId=vocab["relay"],
               toNodeId=vocab["dst"], supplyKind=vocab["commodity"], capacityPerTick=15, cost=1)
        g.call("defineSupplyEdge", eventId="de-3", tick=0, edgeId="e-det-1", fromNodeId=vocab["src"],
               toNodeId=vocab["detour"], supplyKind=vocab["commodity"], capacityPerTick=15, cost=3)
        g.call("defineSupplyEdge", eventId="de-4", tick=0, edgeId="e-det-2", fromNodeId=vocab["detour"],
               toNodeId=vocab["dst"], supplyKind=vocab["commodity"], capacityPerTick=15, cost=3)
        g.call("defineSupplyEdge", eventId="de-5", tick=0, edgeId="e-riv-1", fromNodeId=vocab["rival_src"],
               toNodeId=vocab["relay"], supplyKind=vocab["commodity"], capacityPerTick=10, cost=1)
        g.call("defineSupplyEdge", eventId="de-6", tick=0, edgeId="e-riv-2", fromNodeId=vocab["relay"],
               toNodeId=vocab["rival_dst"], supplyKind=vocab["commodity"], capacityPerTick=10, cost=1)

        g.call("registerSupplyConsumer", eventId="dc-1", tick=0, consumerId=vocab["consumer"], nodeId=vocab["dst"],
               supplyKind=vocab["commodity"], baseConsumptionPerTick=4, bufferCapacity=60, initialBuffer=40,
               targetBuffer=40, refillRatePerTick=4, strainThreshold=10, priority=200,
               attritionPerShortfallUnit=4, maxReadinessPenalty=80, readinessRecoveryPerTick=2,
               actorId=vocab["actor"], affiliationId=vocab["aff"], siteId=vocab["site_dst"])
        g.call("registerSupplyConsumer", eventId="dc-r", tick=0, consumerId=vocab["rival_consumer"], nodeId=vocab["rival_dst"],
               supplyKind=vocab["commodity"], baseConsumptionPerTick=6, bufferCapacity=20, initialBuffer=20,
               priority=100, actorId=vocab["rival"], affiliationId=vocab["rival_aff"])

        # Regime increases consumption by 1.5x (4 -> 6) and target reserve by 1.5x (40 -> 60) until tick 15
        g.call("setSupplyRegime", eventId="dr-1", tick=0, regimeId=vocab["regime"], scope="site",
               scopeId=vocab["site_dst"], supplyKind=vocab["commodity"],
               consumptionMultiplierBps=15000, targetBufferMultiplierBps=15000, untilTick=15,
               reason=vocab["regime_reason"])
        g.call("setSupplyRegime", eventId="dr-riv", tick=0, regimeId="rg-rival-secret", scope="affiliation",
               scopeId=vocab["rival_aff"], supplyKind=vocab["commodity"], reason="rival_secret_reason")

    with GameConnection(cfg, slot_dense, dotnet=dotnet) as gd, GameConnection(cfg, slot_sparse, dotnet=dotnet) as gs:
        seed(gd)
        seed(gs)

        flow0 = gs.call("querySupplyFlow", affiliationId=vocab["rival_aff"])
        rc0 = next(c for c in flow0["consumers"] if c["consumerId"] == vocab["rival_consumer"])
        # Rival must never leak from main source (eff cap 4 max on rival_src)
        assert rc0["steadyDelivered"] == 4 and rc0["unmetSteadyDemand"] == 2
        assert {e["edgeId"] for e in flow0["edges"]} == {"e-riv-1", "e-riv-2"}

        st_main = gs.call("supplyStatus", affiliationId=vocab["aff"])
        assert {e["edgeId"] for e in st_main["edges"]} == {"e-main-1", "e-main-2", "e-det-1", "e-det-2"}
        assert {r["regimeId"] for r in st_main["regimes"]} == {vocab["regime"]}

        for t in range(1, 25):
            gd.call("advanceSupply", eventId=f"adv-{t}", tick=t)
        gs.call("advanceSupply", eventId="adv-s1", tick=24)

        # Interdict relay-to-dst main lane at tick 24 -> automatic reroute over detour
        for g in (gd, gs):
            g.call("updateSupplyEdge", eventId="ue-cut", tick=24, edgeId="e-main-2",
                   interdicted=True, interdictionReason=vocab["cut_reason"])

        for t in range(25, 45):
            gd.call("advanceSupply", eventId=f"adv-{t}", tick=t)
        gs.call("advanceSupply", eventId="adv-s2", tick=44)

        # Cut detour completely to exhaust buffer and test attrition + replenish recovery
        for g in (gd, gs):
            g.call("updateSupplyEdge", eventId="ue-cut2", tick=44, edgeId="e-det-2",
                   interdicted=True, interdictionReason=vocab["cut_reason"])

        for t in range(45, 70):
            gd.call("advanceSupply", eventId=f"adv-{t}", tick=t)
        gs.call("advanceSupply", eventId="adv-s3", tick=69)

        # Restore primary corridor + inject buffer
        for g in (gd, gs):
            g.call("updateSupplyEdge", eventId="ue-open", tick=69, edgeId="e-main-2",
                   interdicted=False, clearInterdictionReason=True)
            g.call("replenishSupplyBuffer", eventId="rep-1", tick=69, consumerId=vocab["consumer"], delta=10, source="emergency")

        for t in range(70, 90):
            gd.call("advanceSupply", eventId=f"adv-{t}", tick=t)
        gs.call("advanceSupply", eventId="adv-s4", tick=89)

        std = gd.call("supplyStatus", includeHistory=True)
        sts = gs.call("supplyStatus", includeHistory=True)
        assert std["tick"] == sts["tick"] == 89
        assert std["transitionSequence"] == sts["transitionSequence"]
        assert std["consumers"] == sts["consumers"]
        assert std["recentTransitions"] == sts["recentTransitions"]
        assert std["edges"] == sts["edges"]

        # Fork isolation on sparse instance
        fk = gs.call("forkSession", maxOperations=8, maxTickAdvance=20, readOnly=False)
        gs.call("forkCall", forkId=fk["forkId"], op="updateSupplyEdge",
                data={"eventId": "fk-edge", "tick": 89, "edgeId": "e-det-2", "interdicted": False, "clearInterdictionReason": True})
        gs.call("forkCall", forkId=fk["forkId"], op="advanceSupply",
                data={"eventId": "fk-adv", "tick": 92})
        fk_st = gs.call("forkCall", forkId=fk["forkId"], op="supplyStatus", data={})
        assert fk_st["tick"] == 92
        gs.call("closeFork", forkId=fk["forkId"])
        assert gs.call("supplyStatus")["tick"] == 89

        gd.call("save")
        gs.call("save")

    # Reload, replay idempotence, and configure park/unpark
    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as g:
        rep = g.call("advanceSupply", eventId="adv-s4", tick=89)
        assert rep["applied"] is False and rep["tick"] == 89 and rep["transitionsPruned"] is False
        st_reload = g.call("supplyStatus", includeHistory=True)
        assert st_reload["tick"] == 89 and len(st_reload["recentTransitions"]) > 0

        park_manifest = {
            "version": 1,
            "world": f"w-sup-{label}-{encoding}",
            "provides": ["actorIds"],
            "enable": ["identity"],
        }
        if encoding == "br2":
            park_manifest["checkpointEncoding"] = "br2"
        g.call("configure", **park_manifest)
        g.call("configure", **manifest)
        assert g.call("supplyStatus", includeHistory=True)["consumers"] == st_reload["consumers"]

    # Opt-out parity check
    opt_a = root / f"sup-opt-{label}-{encoding}-a.sim"
    opt_b = root / f"sup-opt-{label}-{encoding}-b.sim"
    opt_cfg = root / f"sup-opt-{label}-{encoding}.json"
    opt_m = {"version": 1, "world": f"w-sup-opt-{label}-{encoding}", "provides": ["actorIds"], "enable": ["identity"]}
    if encoding == "br2":
        opt_m["checkpointEncoding"] = "br2"
    opt_cfg.write_text(json.dumps(opt_m), encoding="utf-8")
    for p in (opt_a, opt_b):
        with GameConnection(opt_cfg, p, dotnet=dotnet) as g:
            g.call("bindActor", actorId=vocab["actor"], hostKey=vocab["actor"], kind=vocab["actor_kind"])
            g.call("save")
    assert opt_a.read_bytes() == opt_b.read_bytes()

    if encoding == "plain":
        tampered = root / f"sup-{label}-tampered.sim"
        payload_obj = json.loads(slot_sparse.read_bytes().split(b"\n", 1)[1][32:])
        payload_obj["supply"]["consumers"][0]["currentBuffer"] = 99999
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

    vocab_alpine = {
        "actor": "warden_1", "rival": "nomad_1", "actor_kind": "custodian",
        "aff": "vale_guild", "rival_aff": "ridge_clan",
        "src": "granary_south", "relay": "bridge_pass", "detour": "mule_track",
        "dst": "watch_hall", "rival_src": "high_cache", "rival_dst": "ridge_camp",
        "commodity": "dried_provisions", "region": "frost_pass",
        "site_src": "mill_vale", "site_dst": "summit_hold",
        "consumer": "garrison_mess", "rival_consumer": "camp_hearth",
        "regime": "cold_snap", "regime_reason": "seasonal_freeze", "cut_reason": "snowdrift",
    }
    vocab_orbital = {
        "actor": "quartermaster_7", "rival": "broker_2", "actor_kind": "logistics_frame",
        "aff": "core_transit", "rival_aff": "outer_ring",
        "src": "refinery_alpha", "relay": "transfer_node", "detour": "beacon_arc",
        "dst": "forward_berth", "rival_src": "belt_tap", "rival_dst": "ring_berth",
        "commodity": "coolant_cells", "region": "mid_sector",
        "site_src": "dock_zero", "site_dst": "station_four",
        "consumer": "cooling_array", "rival_consumer": "ring_bay",
        "regime": "solar_flare", "regime_reason": "thermal_spike", "cut_reason": "debris_field",
    }

    with TemporaryDirectory() as temp:
        root = Path(temp)
        with ZipFile(starter_path) as z:
            z.extractall(root)
        sys.path.insert(0, temp)
        from client import GameConnection

        verify_modules(args.dotnet)
        for enc in ("plain", "br2"):
            run_genre_scenario(root, GameConnection, "alpine", enc, vocab_alpine, args.dotnet)
            run_genre_scenario(root, GameConnection, "orbital", enc, vocab_orbital, args.dotnet)
        print("PASS: V6-S4 graph supply lines (plain & br2), alpine & orbital domains, bottlenecks, regime multipliers, sparse-vs-dense parity, fork/park & tamper checks.")
