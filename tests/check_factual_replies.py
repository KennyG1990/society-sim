"""Factual dialogue contract. Uses synthetic inputs, no inference or external wallet."""
import argparse
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic, sleep
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "examples/modules"))
from client import GameConnection
import player2_floor as floor

PROFILE = ROOT / "examples/modules/context.json"


def expect_error(call):
    try:
        call()
    except ValueError:
        return
    raise AssertionError("Invalid operation succeeded")


def main(dotnet, root):
    slot = root / "world.sim"
    config = json.loads(PROFILE.read_text())
    with GameConnection(PROFILE, slot, dotnet) as game:
        for name in ("ivo", "lin"):
            game.call("registerActor", actorId=name)
        game.call("observe", eventId="show", tick=4, text="Ari displayed the badge. I did not see it awarded.",
                  witnesses=["ivo"], kind="display", subject="ari")
        game.call("learn", recordId="gossip", domain="gossip", basis="reported", source="Ivo", tick=6,
                  text="Ari carried a badge.", knownTo=["lin"])
        game.call("learn", recordId="bio", domain="persona", basis="belief", source="lin", tick=0,
                  text="I suspect the badge is silver.", knownTo=["lin"])
        base = dict(actorId="ivo", question="Who won the match?", asOfTick=7)
        def prep(**fields):
            return game.call("prepareReply", query=base | fields)
        def resolve(turn, response):
            return game.call("resolveReply", turn=turn["turn"], response=response)

        strict = prep(matchFields=True, kind="award", subject="ari", basis="witnessed")
        assert not strict["needsModel"] and resolve(strict, '{"choice":0}')["reason"] == "no-account"
        actual = prep(matchFields=True, kind="display", subject="ari", question="Describe the encounter.")
        assert actual["options"][0]["account"]["id"] == "show"
        assert actual["bytes"] == sum(len(m["content"].encode()) for m in actual["messages"])
        receipt = resolve(actual, '{"choice":1}')
        assert receipt["citation"]["id"] == "show" and receipt["text"].endswith("I did not see it awarded.")
        assert resolve(actual, '{"choice":1}') == receipt
        expect_error(lambda: resolve(actual, '{"choice":0}'))
        expect_error(lambda: prep(matchFields=True))
        expect_error(lambda: prep(basis="invented"))
        expect_error(lambda: prep(question="x"*1024, maxBytes=384))
        lin = prep(actorId="lin", question="badge", basis="reported", anchors=[dict(domain="persona",id="bio")])
        assert len(lin["options"]) == 1 and "silver" not in json.dumps(lin["messages"])
        assert resolve(lin, '{"choice":1}')["text"] == "My source was Ivo: Ari carried a badge."
        assert not prep(actorId="lin", question="badge", asOfTick=5, basis="reported")["needsModel"]
        for response in ('{}','{"choice":"1"}','{"choice":1,"action":"pay"}','{"choice":1,"choice":0}',
                         '{"choice":99}', '{"choice":-1}', 'The answer is 1', '{"choice":1.5}'):
            ticket = prep(question="badge")
            outcome = resolve(ticket, response)
            assert outcome["status"] == "fallback" and "citation" not in outcome and outcome["text"] == "I don't know."
        def voiced():
            return game.call("prepareReply", presentation="spoken", query=base | dict(actorId="lin",basis="reported",question="badge"))
        approval = '{"supported":true,"quote":"Ari carried a badge."}'
        def confirm(ticket, response):
            return game.call("confirmReply", turn=ticket["turn"], response=response)
        def pending(ticket, response):
            result = resolve(ticket, response)
            assert result["text"] == "I don't know." and result["status"] == "needs-review" and "citation" not in result
            assert len(result["reviewMessages"]) == 2
            return result
        replaced = voiced()
        pending(replaced, '{"line":"Nora said it was gold.","choice":1}')
        assert confirm(replaced, approval)["text"] == "My source was Ivo: Ari carried a badge."
        ticket = voiced()
        draft = '{"choice":1,"line":"Ivo told me Ari had it."}'
        expect_error(lambda: confirm(ticket, approval))
        assert pending(ticket, draft) == resolve(ticket, draft)
        good = confirm(ticket, approval)
        assert good["text"] == "Ivo told me Ari had it." and good["reason"] == "model-wording-reviewed"
        assert good["citation"]["source"] == "Ivo" and good == confirm(ticket, approval) == resolve(ticket, draft)
        expect_error(lambda: confirm(ticket, '{"supported":false,"quote":""}'))
        original = voiced()
        pending(original, draft)
        anchored = confirm(original, '{"supported":true,"useAccount":true,"quote":"Ari carried a badge."}')
        assert anchored["reason"] == "review-selected-account" and anchored["text"] == "My source was Ivo: Ari carried a badge."
        game.call("observe", eventId="meter", tick=5, text="The meter read 14 degrees.", witnesses=["ivo"])
        numeric = game.call("prepareReply", presentation="spoken", query=base | dict(question="Meter reading?", recordId="meter"))
        check = pending(numeric, '{"choice":1,"line":"It was 14°C."}')
        assert json.loads(check["reviewMessages"][1]["content"])["proposed"] == "The meter read 14 degrees."
        assert confirm(numeric, '{"supported":true,"quote":"The meter read 14 degrees."}')["text"] == "The meter read 14 degrees."
        for raw, status in [('{"supported":false,"quote":""}', "unknown"), ('{}', "fallback"),
                            ('{"supported":true,"quote":"Ari stole a badge."}', "fallback"),
                            ('{"supported":true,"quote":"Ari"}', "fallback"),
                            ('{"supported":true,"quote":"Ari carried a badge.","quote":""}', "fallback")]:
            ticket = voiced()
            pending(ticket, draft)
            denied = confirm(ticket, raw)
            assert denied["status"] == status and denied["text"] == "I don't know." and "citation" not in denied
        assert resolve(voiced(),'{"choice":0,"line":"The captain did it."}')["text"] == "I don't know."
        assert resolve(voiced(),'{"choice":1,"line":"a","line":"b"}')["status"] == "fallback"
        expect_error(lambda: game.call("prepareReply", presentation="unknown-format", query=base))
        bad = prep(question="badge")
        expect_error(lambda: resolve(bad, "x"*4097))
        assert resolve(bad, '{"choice":1}')["status"] == "account"
        # The hosted exact-field path takes zero network calls and exercises the same ticket handoff.
        t = game.call("beginContext", provider="player2-desktop", query=base | dict(matchFields=True,kind="display",subject="ari"))["ticket"]
        deadline = monotonic()+3
        while game.call("contextStatus", ticket=t)["state"] == "working":
            assert monotonic() < deadline
            sleep(.005)
        from_hosted = game.call("prepareReply", contextTicket=t)
        assert from_hosted["retrievalDetail"] == "exact-or-empty" and resolve(from_hosted,'{"choice":1}')["citation"]["id"] == "show"
        expect_error(lambda: game.call("prepareReply", contextTicket=t, query=base))
        stale = prep(question="badge")
        for _ in range(32):
            prep(question="badge")
        expect_error(lambda: resolve(stale, '{"choice":1}'))
        stale = prep(question="badge")
        game.call("save")
        game.call("configure", **config)
        expect_error(lambda: resolve(stale, '{"choice":1}'))
        stale = prep(question="badge")
    with GameConnection(PROFILE, slot, dotnet) as game:
        expect_error(lambda: game.call("resolveReply", turn=stale["turn"], response='{"choice":1}'))


def budget_checks(root):
    ledger = root / "wallet.json"
    # Test clock and balances are local in-memory fixtures.
    with patch.object(floor, "balance", side_effect=[2000, 1400, 1400, 995]), patch.object(floor, "time", return_value=100000):
        assert floor.metered(ledger,lambda: "first") == ("first", 600)
        assert floor.metered(ledger,lambda: "second") == ("second", 405)
        try:
            floor.metered(ledger,lambda: (_ for _ in ()).throw(AssertionError("Called during hold")))
        except RuntimeError as e:
            assert "24-hour" in str(e)
        else:
            raise AssertionError("Budget hold missing")
    with patch.object(floor, "balance", side_effect=[1100,1098]), patch.object(floor, "time", return_value=186401):
        assert floor.metered(ledger,lambda: "next day")[1] == 2
    ledger.write_text(json.dumps(dict(entries=[], pausedUntil=0,lastRead=dict(balance=2500,at=200000))))
    with patch.object(floor,"balance",return_value=1000), patch.object(floor,"time",return_value=200005):
        try:
            floor.metered(ledger,lambda: (_ for _ in ()).throw(AssertionError("Delayed charge ignored")))
        except RuntimeError as e:
            assert "budget hold" in str(e)
        else:
            raise AssertionError("A delayed wallet drop escaped the 24-hour hold")
    ledger.write_text(json.dumps(dict(entries=[], pausedUntil=0,pending=dict(before=2500,at=200000))))
    with patch.object(floor,"balance",return_value=1200), patch.object(floor,"time",return_value=200010):
        try:
            floor.metered(ledger,lambda: (_ for _ in ()).throw(AssertionError("Unsettled charge ignored")))
        except RuntimeError as e:
            assert "budget hold" in str(e)
        else:
            raise AssertionError("Interrupted-call charge did not activate hold")


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--dotnet", default="dotnet")
    with TemporaryDirectory() as temp:
        main(p.parse_args().dotnet, Path(temp))
        budget_checks(Path(temp))
    print("PASS: direct factual turn, evidence class, exact predicate, grounded text, malformed choices, replay, expiry, restore, hosted ticket, rolling Joule hold and crash recovery.")
