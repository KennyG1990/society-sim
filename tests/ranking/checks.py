"""Offline failure-path tests for #248. Run directly, no accounts or credentials."""
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import collect
import report
from bank import bank


class MeterChecks(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.path = Path(scratch.name) / "capture.json"
        self.ledger = Path(scratch.name) / "ledger.json"
        self.ledger.write_text('{"entries":[],"pausedUntil":0}')
        self.enterContext(patch.object(collect, "CACHE", self.path))
        self.send = self.enterContext(patch.object(collect.meter, "exchange", side_effect=self.response))
        self.balance = self.enterContext(patch.object(collect.meter, "balance", return_value=2000))

    def response(self, path, body):
        self.assertEqual(path, "/embeddings")
        self.assertLessEqual(len(body["input"]), 32)
        self.assertEqual(body["dimensions"], 256)
        return {"model": "fake", "data": [{"index": i, "embedding": [1] * 256}
                                          for i in reversed(range(len(body["input"])))]}

    def test_resume_after_interruption(self):
        self.send.side_effect = OSError()
        with self.assertRaises(OSError):
            collect.collect(self.ledger, 32)
        self.assertEqual(json.loads(self.path.read_text())["attempts"], 1)
        self.assertNotIn("pending", json.loads(self.ledger.read_text()))
        self.send.side_effect = self.response
        self.balance.side_effect = [2000, 1949, 1949, 1949]
        with self.assertRaisesRegex(RuntimeError, "spend limit"):
            collect.collect(self.ledger, 32)
        self.assertEqual(self.send.call_count, 2)
        self.assertEqual(len(json.loads(self.path.read_text())["vectors"]), 32)

    def test_delayed_charge(self):
        self.balance.side_effect = [2000, 2000, 1950, 1950]
        with self.assertRaisesRegex(RuntimeError, "spend limit"):
            collect.collect(self.ledger, 32)
        self.assertEqual(self.send.call_count, 1)

    def test_attempt_limit_and_stale_plan(self):
        self.send.side_effect = OSError()
        with self.assertRaises(OSError):
            collect.collect(self.ledger, 32)
        run = json.loads(self.path.read_text())
        run["attempts"] = 100
        self.path.write_text(json.dumps(run))
        with self.assertRaisesRegex(RuntimeError, "Attempt"):
            collect.collect(self.ledger, 32)
        run["plan"]["episodes"].reverse()
        self.path.write_text(json.dumps(run))
        with self.assertRaisesRegex(ValueError, "Inconsistent"):
            collect.collect(self.ledger, 32)
        self.assertEqual(self.send.call_count, 1)

    def test_bad_embeddings(self):
        for index, vector in ((1, [1]*256), (0, [1]*255), (0, [0]*256), (0, [float("nan")]*256)):
            with self.assertRaises(ValueError):
                collect.validated({"model": "fake", "data": [{"index": index, "embedding": vector}]}, 1, "fake")
        with self.assertRaises(ValueError):
            collect.validated({"model": "changed", "data": []}, 0, "original")

    def test_stale_or_incomplete_trace(self):
        for digest, expected in (("old", "Stale"), (bank()[1], "Missing")):
            self.path.write_text("# bank " + digest + "\n")
            with self.assertRaisesRegex(ValueError, expected):
                report.read(self.path)

    def test_current_bank(self):
        self.assertEqual(bank()[1], collect.FROZEN)
        self.assertEqual(report.bootstrap([1] * 80), (100 / 3, 100 / 3))


if __name__ == "__main__":
    unittest.main()
