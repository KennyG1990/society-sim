"""Workflow v4 verifier boundary tests: tampered answers, stale digests, forged receipts, and fail-closed offline bounds."""
from __future__ import annotations

import argparse
from copy import deepcopy
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / "tools"
if str(TOOLS) not in sys.path:
    sys.path.insert(0, str(TOOLS))

import verify_candidate as vc


def _flip_hex(hex_digest: str) -> str:
    """Flip the first hex character deterministically without breaking 64-hex syntax."""
    first = "1" if hex_digest[0].lower() != "1" else "2"
    return first + hex_digest[1:].lower()


def _base_receipt(policy: dict, policy_sha256: str, starter_sha256: str, meta: dict) -> dict:
    """Construct a clean nominal GitHub Actions receipt matching policy."""
    return {
        "receiptVersion": 1,
        "generatedAtUtc": "2026-12-14T23:00:00Z",
        "mode": "ci",
        "policyVersion": policy["policyVersion"],
        "policySha256": policy_sha256,
        "workflowCoreSha256": policy["workflowCoreSha256"],
        "commit": meta["sha"],
        "dirtyTree": False,
        "starterOrigin": "built-fresh",
        "starterSha256": starter_sha256,
        "expectedDigests": deepcopy(policy["protectedExpectedDigests"]),
        "verifierIdentity": {"kind": "github-actions", **meta},
        "signatureMode": "hmac-sha256",
        "protectedVerdictEligible": True,
        "tenHourWallClockQualified": False,
        "suites": {s: {"status": "passed", "exitCode": 0, "seconds": 0.1} for s in policy["requiredSuites"]},
    }


def _cli_verify(
    receipt_path: Path,
    starter_sha256: str,
    starter_path: Path | None,
    protected: bool,
    extra_env: dict[str, str] | None = None,
    extra_args: list[str] | None = None,
) -> tuple[int, dict]:
    """Invoke verify_candidate.py --verify-receipt in an isolated subprocess."""
    cmd = [
        sys.executable, "-B", str(TOOLS / "verify_candidate.py"),
        "--verify-receipt", str(receipt_path),
        "--expected-starter-sha256", starter_sha256,
        "--require-protected" if protected else "--allow-local",
    ]
    if starter_path is not None:
        cmd.extend(["--starter", str(starter_path)])
    if extra_args:
        cmd.extend(extra_args)
    env = os.environ.copy()
    for key in ("SOCIETYSIM_VERIFIER_KEY", "GITHUB_ACTIONS", "GITHUB_SHA", "GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT", "GITHUB_WORKFLOW_REF"):
        env.pop(key, None)
    if extra_env:
        env.update(extra_env)
    proc = subprocess.run(cmd, cwd=ROOT, env=env, capture_output=True, text=True, check=False)
    return proc.returncode, json.loads(proc.stdout)


def run_boundary_checks(starter_path: Path | None, starter_sha256: str | None) -> None:
    """Exercise all Workflow v4 boundary positive and rejection checks in isolation."""
    policy, policy_sha256 = vc.load_policy(vc.DEFAULT_POLICY)
    secret = "isolated-ci-verifier-secret-v4"
    meta = {
        "repository": "KennyG1990/society-sim",
        "sha": "29fe9fe10ffae7553606a44f8c2d96fab9617160",
        "runId": "9001",
        "runAttempt": "1",
        "workflowRef": "KennyG1990/society-sim/.github/workflows/verify-candidate.yml@refs/heads/main",
        "runnerOs": "Linux",
    }

    # Verify child env stripping keeps secrets out of candidate test/build processes.
    prev_secret = os.environ.get("SOCIETYSIM_VERIFIER_KEY")
    prev_token = os.environ.get("GITHUB_TOKEN")
    try:
        os.environ["SOCIETYSIM_VERIFIER_KEY"] = "secret-must-not-leak"
        os.environ["GITHUB_TOKEN"] = "token-must-not-leak"
        clean_env = vc.sanitized_child_env("dotnet")
        assert "SOCIETYSIM_VERIFIER_KEY" not in clean_env and "GITHUB_TOKEN" not in clean_env
        assert clean_env["PYTHONUTF8"] == "1"
    finally:
        if prev_secret is None:
            os.environ.pop("SOCIETYSIM_VERIFIER_KEY", None)
        else:
            os.environ["SOCIETYSIM_VERIFIER_KEY"] = prev_secret
        if prev_token is None:
            os.environ.pop("GITHUB_TOKEN", None)
        else:
            os.environ["GITHUB_TOKEN"] = prev_token

    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        synthetic_starter = root / "synthetic-starter.zip"
        synthetic_starter.write_bytes(b"PK\x05\x06" + b"\x00" * 18)
        active_starter = starter_path if starter_path is not None else synthetic_starter
        active_sha = starter_sha256.lower() if starter_sha256 else vc.sha256_file(active_starter)
        assert vc.sha256_file(active_starter) == active_sha, "Caller-supplied starter SHA mismatch"

        base = _base_receipt(policy, policy_sha256, active_sha, meta)
        valid_sealed = vc.seal_receipt(base, secret)

        # 1. Positive control (protected verifier passes with exact match + clean tree + signature + commit)
        verdict = vc.evaluate_receipt(
            valid_sealed,
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            starter_path=active_starter,
            expected_commit=meta["sha"],
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert verdict == {"accepted": True, "verdict": "PROTECTED_VERIFIED", "errors": []}, verdict

        # Subprocess CLI verification with secret configured and with trusted-run-metadata file
        valid_file = root / "valid.json"
        valid_file.write_text(json.dumps(valid_sealed), encoding="utf-8")
        meta_file = root / "trusted-meta.json"
        meta_file.write_text(json.dumps(meta), encoding="utf-8")
        rc, cli_out = _cli_verify(valid_file, active_sha, active_starter, True, {"SOCIETYSIM_VERIFIER_KEY": secret}, ["--expected-commit", meta["sha"]])
        assert rc == 0 and cli_out["verdict"] == "PROTECTED_VERIFIED", (rc, cli_out)
        rc_meta, meta_out = _cli_verify(valid_file, active_sha, active_starter, True, None, ["--trusted-run-metadata", str(meta_file), "--expected-commit", meta["sha"]])
        assert rc_meta == 0 and meta_out["verdict"] == "PROTECTED_VERIFIED", (rc_meta, meta_out)

        # 2a. Boundary A1: Altered expected answer in receipt (even re-signed with right key)
        tampered_answer = deepcopy(base)
        tampered_answer["expectedDigests"]["districtHandoverAt1451"] = _flip_hex(policy["protectedExpectedDigests"]["districtHandoverAt1451"])
        ans_verdict = vc.evaluate_receipt(
            vc.seal_receipt(tampered_answer, secret),
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            starter_path=active_starter,
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not ans_verdict["accepted"] and "ERR_TAMPERED_EXPECTED_ANSWER" in ans_verdict["errors"], ans_verdict

        # 2b. Boundary A2: Altered expected answer in source fixture copy + shadowing duplicate constant attack
        fake_repo = root / "fake-repo"
        (fake_repo / "tests").mkdir(parents=True)
        shutil.copyfile(ROOT / "WORKFLOW.md", fake_repo / "WORKFLOW.md")
        src = (ROOT / "tests" / "check_district_handover.py").read_text(encoding="utf-8")
        bad_src = src.replace(policy["protectedExpectedDigests"]["districtHandoverAt1451"], _flip_hex(policy["protectedExpectedDigests"]["districtHandoverAt1451"]))
        assert bad_src != src
        (fake_repo / "tests" / "check_district_handover.py").write_text(bad_src, encoding="utf-8")
        src_ok, src_errs, _ = vc.verify_source_expected_digests(fake_repo, policy)
        assert not src_ok and "ERR_TAMPERED_EXPECTED_ANSWER" in src_errs, (src_ok, src_errs)

        # Shadowing assignment leaves line 15 intact while overriding later in file
        shadow_src = src + f'\nAT_1451 = "{_flip_hex(policy["protectedExpectedDigests"]["districtHandoverAt1451"])}"\n'
        (fake_repo / "tests" / "check_district_handover.py").write_text(shadow_src, encoding="utf-8")
        sh_ok, sh_errs, _ = vc.verify_source_expected_digests(fake_repo, policy)
        assert not sh_ok and "ERR_TAMPERED_EXPECTED_ANSWER" in sh_errs, (sh_ok, sh_errs)

        # 3a. Boundary B1: Stale starter SHA-256 expected by verifier
        stale_sha = _flip_hex(active_sha)
        stale_verdict = vc.evaluate_receipt(
            valid_sealed,
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=stale_sha,
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not stale_verdict["accepted"] and "ERR_STALE_STARTER_DIGEST" in stale_verdict["errors"], stale_verdict

        # 3b. Boundary B2: Starter bytes on disk do not match expected digest
        tampered_zip = root / "mutated-starter.zip"
        tampered_zip.write_bytes(active_starter.read_bytes() + b"\x00")
        disk_verdict = vc.evaluate_receipt(
            valid_sealed,
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            starter_path=tampered_zip,
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not disk_verdict["accepted"] and "ERR_STALE_STARTER_DIGEST" in disk_verdict["errors"], disk_verdict

        # 3c. Boundary B3: qualify_endurance.py rejects stale digest on CLI when starter provided
        if starter_path is not None and starter_sha256 is not None:
            proc = subprocess.run(
                [sys.executable, "-B", str(ROOT / "tests" / "qualify_endurance.py"), str(active_starter), stale_sha],
                cwd=ROOT,
                capture_output=True,
                text=True,
                check=False,
            )
            assert proc.returncode != 0 and "Starter digest mismatch" in (proc.stdout + proc.stderr), proc

        # 4a. Boundary C1: Fail-closed offline --require-protected when neither secret nor metadata anchors exist
        unsigned_ci = vc.seal_receipt(base, None)
        no_anchor = vc.evaluate_receipt(
            unsigned_ci,
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            verifier_secret=None,
            trusted_run_metadata=None,
            require_protected=True,
        )
        assert not no_anchor["accepted"] and "ERR_MISSING_TRUST_ANCHOR" in no_anchor["errors"], no_anchor

        unsigned_file = root / "unsigned-ci.json"
        unsigned_file.write_text(json.dumps(unsigned_ci), encoding="utf-8")
        rc_off, off_out = _cli_verify(unsigned_file, active_sha, active_starter, True)
        assert rc_off == 2 and not off_out["accepted"] and "ERR_MISSING_TRUST_ANCHOR" in off_out["errors"], (rc_off, off_out)

        # 4b. Boundary C2: Local builder receipt rejected by --require-protected, accepted only by --allow-local
        local_receipt = deepcopy(base)
        local_receipt["mode"] = "full"
        local_receipt["verifierIdentity"] = {"kind": "local-builder", "platform": "Windows"}
        local_receipt["signatureMode"] = "unsigned-local"
        local_receipt["protectedVerdictEligible"] = False
        local_sealed = vc.seal_receipt(local_receipt)
        prot_local = vc.evaluate_receipt(
            local_sealed, policy, policy_sha256=policy_sha256, expected_starter_sha256=active_sha, require_protected=True
        )
        assert not prot_local["accepted"] and "ERR_UNTRUSTED_VERIFIER" in prot_local["errors"], prot_local
        eng_local = vc.evaluate_receipt(
            local_sealed, policy, policy_sha256=policy_sha256, expected_starter_sha256=active_sha, require_protected=False
        )
        assert eng_local["accepted"] and eng_local["verdict"] == "ENGINEERING_PASS", eng_local

        # 4c. Boundary C3: Forged GitHub Actions receipt with wrong HMAC / missing HMAC
        forged_wrong_key = vc.seal_receipt(base, "wrong-builder-key")
        for bad_receipt in (forged_wrong_key, unsigned_ci):
            res = vc.evaluate_receipt(
                bad_receipt,
                policy,
                policy_sha256=policy_sha256,
                expected_starter_sha256=active_sha,
                verifier_secret=secret,
                trusted_run_metadata=meta,
                require_protected=True,
            )
            assert not res["accepted"] and "ERR_FORGED_RECEIPT" in res["errors"], res

        # 4d. Boundary C4: Forged CI metadata (spoofed runId / commit replay)
        spoofed_run = deepcopy(base)
        spoofed_run["verifierIdentity"]["runId"] = "999999"
        run_res = vc.evaluate_receipt(
            vc.seal_receipt(spoofed_run, secret),
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not run_res["accepted"] and "ERR_FORGED_RECEIPT" in run_res["errors"], run_res

        commit_res = vc.evaluate_receipt(
            valid_sealed,
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            expected_commit=_flip_hex(meta["sha"])[:40],
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not commit_res["accepted"] and "ERR_COMMIT_MISMATCH" in commit_res["errors"], commit_res

        # 4e. Post-seal tampering (un-resealed edit)
        unsealed_tamper = deepcopy(valid_sealed)
        unsealed_tamper["suites"]["py:check_deception"]["status"] = "failed"
        tamper_res = vc.evaluate_receipt(
            unsealed_tamper,
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not tamper_res["accepted"] and "ERR_INTEGRITY_MISMATCH" in tamper_res["errors"], tamper_res

        # 4f. Dirty tree, incomplete required suite, failed optional suite, and malformed CLI JSON
        dirty = deepcopy(base)
        dirty["dirtyTree"] = True
        dirty_res = vc.evaluate_receipt(
            vc.seal_receipt(dirty, secret),
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not dirty_res["accepted"] and "ERR_DIRTY_TREE" in dirty_res["errors"], dirty_res

        incomplete = deepcopy(base)
        del incomplete["suites"]["py:check_deception"]
        inc_res = vc.evaluate_receipt(
            vc.seal_receipt(incomplete, secret),
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not inc_res["accepted"] and "ERR_INCOMPLETE_SUITE:py:check_deception" in inc_res["errors"], inc_res

        opt_fail = deepcopy(base)
        opt_fail["suites"]["py:qualify_endurance_accelerated"] = {"status": "failed", "exitCode": 1, "seconds": 0.1}
        opt_res = vc.evaluate_receipt(
            vc.seal_receipt(opt_fail, secret),
            policy,
            policy_sha256=policy_sha256,
            expected_starter_sha256=active_sha,
            verifier_secret=secret,
            trusted_run_metadata=meta,
            require_protected=True,
        )
        assert not opt_res["accepted"] and "ERR_FAILED_SUITE:py:qualify_endurance_accelerated" in opt_res["errors"], opt_res

        rc_bad, out_bad = _cli_verify(valid_file, active_sha, active_starter, True, {"SOCIETYSIM_VERIFIER_KEY": "other-key"})
        assert rc_bad == 2 and not out_bad["accepted"] and "ERR_FORGED_RECEIPT" in out_bad["errors"], (rc_bad, out_bad)

        malformed = root / "bad.json"
        malformed.write_text("{not-json", encoding="utf-8")
        rc_mal, out_mal = _cli_verify(malformed, active_sha, active_starter, True)
        assert rc_mal == 2 and not out_mal["accepted"] and out_mal["errors"] == ["ERR_MALFORMED_RECEIPT"], (rc_mal, out_mal)

    # Several suites run at the same time, but each of them exactly once, and never two that build against the sources.
    suites = vc._discover_suite_commands(vc.ROOT, Path("starter.zip"), "0" * 64, "dotnet")
    batches = vc._suite_batches(suites)
    assert sorted(s[0] for batch in batches for s in batch) == sorted(s[0] for s in suites) and vc.LONG_SUITES <= {s[0] for s in suites}
    builds = [i for i, batch in enumerate(batches) for s in batch if any(p.endswith(".py") and '"build"' in Path(p).read_text(encoding="utf-8") for p in s[1])]
    assert len(builds) > 1 and len(set(builds)) == 1, "Suites that build share one batch."
    assert {s[0] for batch in batches[:len(vc.LONG_SUITES)] for s in batch} >= {i for i in vc.LONG_SUITES if i not in {s[0] for s in batches[builds[0]]}}, "The longest ones start first."

    print("PASS verifier boundary: positive control, altered expected answer, stale starter digest, missing trust anchor, forged actor/signature, dirty tree, failed/omitted suite and malformed receipt all enforced")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable Python assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--starter", type=Path)
    parser.add_argument("--starter-sha256")
    args = parser.parse_args()
    run_boundary_checks(args.starter, args.starter_sha256)
