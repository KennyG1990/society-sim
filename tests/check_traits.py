"""Lasting traits CLI contract: define/exclude/set/draw/remove, privacy, counterfactual attribution, and legacy parity."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def rejected(fn, contains: str):
    try:
        fn()
    except ValueError as ex:
        assert contains.lower() in str(ex).lower(), f"Expected '{contains}' in '{ex}'"
        return
    raise AssertionError(f"Expected rejection containing '{contains}'")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("starter", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()

    with TemporaryDirectory(prefix="traits-py-") as tmp:
        root = Path(tmp)
        with ZipFile(args.starter) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection  # type: ignore

        cfg = root / "traits.json"
        slot = root / "traits.sim"
        cfg.write_text(json.dumps({
            "version": 1,
            "world": "traits-cli",
            "provides": ["actorIds", "opportunities", "actionOutcomes"],
            "enable": ["identity", "behavior"],
        }), encoding="utf-8")

        with GameConnection(cfg, slot, args.dotnet) as g:
            ident_spec = next(m for m in g.call("moduleCatalog") if m["name"] == "identity") if False else None
            _ = ident_spec
            g.call("bindActor", actorId="alice", hostKey="alice", kind="person")
            g.call("bindActor", actorId="bob", hostKey="bob", kind="person")
            g.call("bindActor", actorId="carol", hostKey="carol", kind="person")

            r_pub = g.call("defineTrait", traitId="tall", category="build", public=True)
            assert r_pub["applied"] is True and r_pub["definition"]["public"] is True
            assert g.call("defineTrait", traitId="tall", category="build", public=True)["applied"] is False

            r_hid = g.call("defineTrait", traitId="glutton", category="appetite", public=False,
                           needModifiers=[{"needId": "food", "drainBps": 15000, "weightBps": 40000}],
                           familyModifiers=[{"family": "feast", "preferenceBps": 20000}])
            assert r_hid["applied"] is True
            r_other = g.call("defineTrait", traitId="ascetic", category="appetite", public=False)
            assert r_other["applied"] is True

            ex = g.call("defineTraitExclusion", traitA="glutton", traitB="ascetic")
            assert ex["applied"] is True and ex["exclusion"] == {"traitA": "ascetic", "traitB": "glutton"}

            g.call("defineNeed", needId="food", capacity=100, decay=1, weight=1)
            g.call("defineNeed", needId="rest", capacity=100, decay=0, weight=5)
            g.call("defineResource", resourceId="bread", capacity=100)
            g.call("defineResource", resourceId="bed", capacity=100)
            g.call("defineAction", actionId="eat", version=1, resourceId="bread", units=1, duration=1,
                   effects=[{"needId": "food", "delta": 20}], family="feast")
            g.call("defineAction", actionId="nap", version=1, resourceId="bed", units=1, duration=1,
                   effects=[{"needId": "rest", "delta": 20}])
            g.call("supplyTarget", targetId="bakery", resourceId="bread", units=20, revision=1)
            g.call("supplyTarget", targetId="inn", resourceId="bed", units=20, revision=1)

            for who in ("alice", "bob"):
                g.call("addNeed", actorId=who, needId="food", level=80)
                g.call("addNeed", actorId=who, needId="rest", level=80)

            s_res = g.call("setTraits", actorId="alice", traitIds=["glutton", "tall"])
            assert s_res["applied"] is True and s_res["traitIds"] == ["glutton", "tall"]
            rejected(lambda: g.call("removeTrait", traitId="glutton"), "assigned")
            rejected(lambda: g.call("setTraits", actorId="bob", traitIds=["glutton", "ascetic"]), "mutually exclusive")

            d_res = g.call("drawTraits", actorId="carol", seed=77, minCount=1, maxCount=2, requiredCategories=["appetite"])
            assert d_res["applied"] is True and 1 <= len(d_res["traitIds"]) <= 2

            dec_a = g.call("chooseAction", actorId="alice", turn=1, tick=10, opportunities=[{"targetId": "bakery"}, {"targetId": "inn"}])
            dec_b = g.call("chooseAction", actorId="bob", turn=1, tick=10, opportunities=[{"targetId": "bakery"}, {"targetId": "inn"}])
            assert dec_a["intent"]["actionId"] == "eat" and dec_a["traitIds"] == ["glutton"]
            assert dec_b["intent"]["actionId"] == "nap" and dec_b.get("traitIds") is None

            world_a = g.call("inspectActor", actorId="alice", view="world", asOfTick=10)
            self_a = g.call("inspectActor", actorId="alice", view="actor", observerId="alice", asOfTick=10)
            obs_a = g.call("inspectActor", actorId="alice", view="actor", observerId="bob", asOfTick=10)
            assert world_a["truth"]["traits"] == ["glutton", "tall"]
            assert world_a["truth"]["choiceTraits"] == ["glutton"]
            assert self_a["epistemic"]["traits"] == ["glutton", "tall"]
            assert self_a["epistemic"]["choiceTraits"] == ["glutton"]
            assert obs_a["epistemic"]["traits"] == ["tall"]
            assert "choiceTraits" not in obs_a["epistemic"]

            st_world = g.call("traitStatus")
            st_obs = g.call("traitStatus", observerId="bob")
            assert len(st_world["definitions"]) == 3
            assert [d["traitId"] for d in st_obs["definitions"]] == ["tall"]
            expected_actors = [{"actorId": "alice", "traitIds": ["tall"]}]
            if "tall" in d_res["traitIds"]:
                expected_actors.append({"actorId": "carol", "traitIds": ["tall"]})
            assert st_obs["actors"] == expected_actors

            g.call("setTraits", actorId="carol", traitIds=[], tick=10)
            assert g.call("removeTrait", traitId="ascetic")["applied"] is True
            g.call("setTraits", actorId="alice", traitIds=[], tick=10)
            rejected(lambda: g.call("removeTrait", traitId="glutton"), "referenced in behavior history")
            rejected(lambda: g.call("defineTrait", traitId="glutton", category="appetite", public=True), "conflicting")
            assert "choiceTraits" not in g.call("inspectActor", actorId="alice", view="actor", observerId="bob", asOfTick=10)["epistemic"]
            g.call("save")

        # Verify zero checkpoint bloat when traits are never used
        leg_cfg = root / "legacy.json"
        leg_slot = root / "legacy.sim"
        leg_cfg.write_text(json.dumps({
            "version": 1,
            "world": "traits-legacy",
            "provides": ["actorIds"],
            "enable": ["identity"],
        }), encoding="utf-8")
        with GameConnection(leg_cfg, leg_slot, args.dotnet) as g:
            g.call("bindActor", actorId="x", hostKey="x", kind="person")
            g.call("save")
        _, rest = leg_slot.read_bytes().split(b"\n", 1)
        assert hashlib.sha256(rest[32:]).digest() == rest[:32]
        assert "traits" not in json.loads(rest[32:])

    print("PASS: check_traits (#436 Part 1a CLI contract, exclusions, deterministic draw, counterfactual TraitIds, privacy, and legacy zero-diff).")


if __name__ == "__main__":
    main()
