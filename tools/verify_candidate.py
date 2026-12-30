"""Independent Workflow v4 candidate verifier, receipt sealer, and boundary validator."""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import hashlib
import hmac
import json
import os
from pathlib import Path
import platform
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from time import perf_counter
from typing import Any

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_POLICY = ROOT / "tools" / "verifier-policy.json"
WORKFLOW_CORE_SHA256 = "6f4f2064f524e55f0c59cfe514fec42ffbee69a41f204b8885dddb33570b6ac4"
TRUSTED_META_KEYS = ("repository", "sha", "runId", "runAttempt", "workflowRef")
# As many suites at the same time as there are processors, and at most four. The longest ones start first, so that none of them is left alone at the end.
SUITES_AT_ONCE = max(1, min(4, os.cpu_count() or 1))
LONG_SUITES = {
    "py:check_planner_forks", "py:check_procurement", "py:check_instruction", "py:check_cooperation", "py:check_directions", "py:check_handoff", "py:check_agreements",
    "py:check_workshops", "py:check_autonomy", "py:check_social", "py:check_skills_crews", "py:check_commitments", "py:check_mandates", "py:check_long_world",
}
SENSITIVE_ENV_VARS = {
    "SOCIETYSIM_VERIFIER_KEY",
    "GITHUB_TOKEN",
    "GH_TOKEN",
    "ACTIONS_RUNTIME_TOKEN",
    "ACTIONS_ID_TOKEN_REQUEST_TOKEN",
    "ACTIONS_ID_TOKEN_REQUEST_URL",
}

NO_STARTER_DOTNET_SUITES = {
    "check_checkpoint_errors",
    "check_context",
    "check_district_handover",
    "check_factual_replies",
    "check_modules",
    "check_services",
    "check_sourced_dialogue",
}

STARTER_FLAG_DOTNET_SUITES = {
    "check_actor_identity": None,
    "check_neighborhood": None,
    "check_rag_domains": "society-sim-starter-sourced-dialogue-v1.zip",
    "check_workday": "society-sim-starter-rag-domains-v1.zip",
}

STARTER_POS_DOTNET_SUITES = {
    "check_autonomy",
    "check_autonomy_soak",
    "check_behavior",
    "check_handoff",
    "check_operator",
    "check_starter",
}

SHA256_POSITIONAL_SUITES = {
    "check_planner_forks",
    "check_world_matrix",
}

REQUIRED_PRIOR_SUITES = {
    "check_cooperation_upgrade": "portable-p6-f.zip",
    "check_work_chain": "portable-p51-i.zip",
}

OPTIONAL_PRIOR_SUITES = {
    "check_cancel_operation": ("positional", "portable-p59-c.zip"),
    "check_compact": ("positional", "portable-p107-b.zip"),
    "check_journey_stops": ("--prior", "portable-p75-f.zip"),
}

CUSTOM_ARG_SUITES = {
    "check_portability": ["1000", "limit"],
    "check_dense_history": ["1000", "--compact"],
}


def canonical_json(obj: Any) -> bytes:
    """Serialize obj deterministically as UTF-8 compact sorted JSON."""
    return json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode("utf-8")


def sha256_bytes(data: bytes) -> str:
    """Return lowercase hexadecimal SHA-256 digest of bytes."""
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    """Return lowercase hexadecimal SHA-256 digest of a file."""
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def sha256_lf_file(path: Path) -> str:
    """Return lowercase hexadecimal SHA-256 digest after normalizing CRLF line endings to LF."""
    return sha256_bytes(path.read_bytes().replace(b"\r\n", b"\n"))


def sanitized_child_env(dotnet: str) -> dict[str, str]:
    """Return a clean child-process environment without verifier secrets or CI credentials."""
    env = {k: v for k, v in os.environ.items() if k not in SENSITIVE_ENV_VARS}
    env["PYTHONUTF8"] = "1"
    dotnet_path = Path(dotnet)
    if dotnet_path.parent != Path("."):
        dotnet_dir = str(dotnet_path.resolve().parent)
        existing_path = env.get("PATH", "")
        env["PATH"] = f"{dotnet_dir}{os.pathsep}{existing_path}" if existing_path else dotnet_dir
    return env


def load_policy(policy_path: Path = DEFAULT_POLICY) -> tuple[dict[str, Any], str]:
    """Load policy JSON and compute an OS-independent canonical SHA-256 digest."""
    policy = json.loads(policy_path.read_text(encoding="utf-8"))
    if not isinstance(policy, dict) or policy.get("policyVersion") != 1:
        raise ValueError(f"Unsupported verifier policy in {policy_path}")
    return policy, sha256_bytes(canonical_json(policy))


def compute_receipt_integrity(receipt: dict[str, Any]) -> str:
    """Compute SHA-256 digest over receipt body excluding seal and signature fields."""
    payload = {k: v for k, v in receipt.items() if k not in ("receiptIntegritySha256", "verifierSignature")}
    return sha256_bytes(canonical_json(payload))


def sign_receipt(receipt: dict[str, Any], secret: str) -> str:
    """Compute HMAC-SHA256 signature over canonical receipt integrity digest."""
    if not isinstance(secret, str) or not secret:
        raise ValueError("Verifier secret must be a non-empty string")
    integrity = compute_receipt_integrity(receipt)
    return hmac.new(secret.encode("utf-8"), integrity.encode("ascii"), hashlib.sha256).hexdigest()


def seal_receipt(receipt: dict[str, Any], secret: str | None = None) -> dict[str, Any]:
    """Return a sealed copy of receipt with integrity digest and optional HMAC signature."""
    sealed = dict(receipt)
    sealed["receiptIntegritySha256"] = compute_receipt_integrity(sealed)
    if secret:
        sealed["verifierSignature"] = sign_receipt(sealed, secret)
    else:
        sealed.pop("verifierSignature", None)
    return sealed


def verify_source_expected_digests(repo_root: Path, policy: dict[str, Any]) -> tuple[bool, list[str], dict[str, str]]:
    """Verify source-level pinned oracle constants, full oracle script hash, and workflow digest."""
    errors: list[str] = []
    found: dict[str, str] = {}
    handover_path = repo_root / "tests" / "check_district_handover.py"
    if not handover_path.is_file():
        return False, ["ERR_TAMPERED_EXPECTED_ANSWER"], found

    source = handover_path.read_text(encoding="utf-8")
    expected = policy.get("protectedExpectedDigests") or {}

    actual_script_sha = sha256_lf_file(handover_path)
    found["districtHandoverScriptSha256"] = actual_script_sha
    expected_script_sha = expected.get("districtHandoverScriptSha256")
    if not isinstance(expected_script_sha, str) or actual_script_sha != expected_script_sha.lower():
        errors.append("ERR_TAMPERED_EXPECTED_ANSWER")

    mapping = (("AT_718", "districtHandoverAt718"), ("AT_1451", "districtHandoverAt1451"))
    for symbol, policy_key in mapping:
        matches = re.findall(rf'^{symbol}\s*=\s*"([0-9a-fA-F]{{64}})"', source, re.M)
        if len(matches) != 1 or policy_key not in expected:
            errors.append("ERR_TAMPERED_EXPECTED_ANSWER")
            continue
        actual = matches[0].lower()
        found[policy_key] = actual
        if actual != str(expected[policy_key]).lower():
            errors.append("ERR_TAMPERED_EXPECTED_ANSWER")

    workflow_md = repo_root / "WORKFLOW.md"
    core_hash = str(policy.get("workflowCoreSha256", "")).lower()
    if (
        not core_hash
        or core_hash != WORKFLOW_CORE_SHA256.lower()
        or not workflow_md.is_file()
        or core_hash not in workflow_md.read_text(encoding="utf-8").lower()
    ):
        errors.append("ERR_POLICY_MISMATCH")

    deduped = list(dict.fromkeys(errors))
    return not deduped, deduped, found


def _normalized_digest_map(raw: Any) -> dict[str, str] | None:
    if not isinstance(raw, dict):
        return None
    return {str(k): str(v).lower() for k, v in raw.items()}


def _has_complete_run_metadata(meta: Any) -> bool:
    return isinstance(meta, dict) and all(isinstance(meta.get(k), str) and bool(meta[k].strip()) for k in TRUSTED_META_KEYS)


def evaluate_receipt(
    receipt: Any,
    policy: dict[str, Any],
    *,
    policy_sha256: str,
    expected_starter_sha256: str,
    starter_path: Path | None = None,
    expected_commit: str | None = None,
    verifier_secret: str | None = None,
    trusted_run_metadata: dict[str, Any] | None = None,
    require_protected: bool = True,
) -> dict[str, Any]:
    """Evaluate a sealed verification receipt against policy, digest, and provenance bounds."""
    if not isinstance(receipt, dict):
        return {"accepted": False, "verdict": "REJECTED", "errors": ["ERR_INTEGRITY_MISMATCH"]}

    errors: list[str] = []

    expected_integrity = compute_receipt_integrity(receipt)
    actual_integrity = receipt.get("receiptIntegritySha256")
    if not isinstance(actual_integrity, str) or not hmac.compare_digest(actual_integrity.lower(), expected_integrity):
        errors.append("ERR_INTEGRITY_MISMATCH")

    core_hash = str(policy.get("workflowCoreSha256", "")).lower()
    if (
        receipt.get("receiptVersion") != 1
        or receipt.get("policyVersion") != policy.get("policyVersion")
        or not isinstance(receipt.get("policySha256"), str)
        or not hmac.compare_digest(receipt["policySha256"].lower(), policy_sha256.lower())
        or not isinstance(receipt.get("workflowCoreSha256"), str)
        or not core_hash
        or core_hash != WORKFLOW_CORE_SHA256.lower()
        or receipt["workflowCoreSha256"].lower() != core_hash
    ):
        errors.append("ERR_POLICY_MISMATCH")

    expected_digests = _normalized_digest_map(policy.get("protectedExpectedDigests"))
    actual_digests = _normalized_digest_map(receipt.get("expectedDigests"))
    if expected_digests is None or actual_digests != expected_digests:
        errors.append("ERR_TAMPERED_EXPECTED_ANSWER")

    if expected_commit is not None:
        actual_commit = receipt.get("commit")
        if not isinstance(actual_commit, str) or not hmac.compare_digest(actual_commit.lower(), expected_commit.strip().lower()):
            errors.append("ERR_COMMIT_MISMATCH")

    starter_sha = receipt.get("starterSha256")
    normalized_expected = expected_starter_sha256.lower()
    starter_bad = not (
        isinstance(starter_sha, str)
        and len(starter_sha) == 64
        and hmac.compare_digest(starter_sha.lower(), normalized_expected)
    )
    if starter_path is not None:
        if not starter_path.is_file() or not hmac.compare_digest(sha256_file(starter_path), normalized_expected):
            starter_bad = True
    if starter_bad:
        errors.append("ERR_STALE_STARTER_DIGEST")

    suites = receipt.get("suites")
    if not isinstance(suites, dict):
        errors.append("ERR_INCOMPLETE_SUITE:*")
    else:
        required_suites = list(policy.get("requiredSuites", []))
        required_set = set(required_suites)
        for suite_id in required_suites:
            entry = suites.get(suite_id)
            if not isinstance(entry, dict) or entry.get("status") != "passed" or entry.get("exitCode") != 0:
                errors.append(f"ERR_INCOMPLETE_SUITE:{suite_id}")
        for suite_id, entry in sorted(suites.items()):
            if suite_id in required_set:
                continue
            if not isinstance(entry, dict) or entry.get("status") != "passed" or entry.get("exitCode") != 0:
                errors.append(f"ERR_FAILED_SUITE:{suite_id}")

    provenance = policy.get("protectedProvenance") or {}
    identity = receipt.get("verifierIdentity")
    identity_dict = identity if isinstance(identity, dict) else {}

    if require_protected:
        if provenance.get("requireCleanTree", True) and receipt.get("dirtyTree") is not False:
            errors.append("ERR_DIRTY_TREE")

        allowed_kinds = provenance.get("allowedVerifierKinds") or []
        if (
            receipt.get("mode") != "ci"
            or identity_dict.get("kind") not in allowed_kinds
            or receipt.get("protectedVerdictEligible") is not True
        ):
            errors.append("ERR_UNTRUSTED_VERIFIER")

        has_secret = isinstance(verifier_secret, str) and len(verifier_secret) > 0
        has_meta = _has_complete_run_metadata(trusted_run_metadata)

        if provenance.get("requireTrustAnchorForProtected", True) and not (has_secret or has_meta):
            errors.append("ERR_MISSING_TRUST_ANCHOR")

        if has_secret:
            sig = receipt.get("verifierSignature")
            expected_sig = sign_receipt(receipt, verifier_secret)  # type: ignore[arg-type]
            if not isinstance(sig, str) or not hmac.compare_digest(sig.lower(), expected_sig):
                errors.append("ERR_FORGED_RECEIPT")

        if trusted_run_metadata is not None:
            if not has_meta:
                errors.append("ERR_FORGED_RECEIPT")
            else:
                meta_sha = trusted_run_metadata["sha"]
                if str(receipt.get("commit", "")).lower() != str(meta_sha).lower():
                    errors.append("ERR_FORGED_RECEIPT")
                else:
                    for key in TRUSTED_META_KEYS:
                        if str(identity_dict.get(key, "")) != str(trusted_run_metadata[key]):
                            errors.append("ERR_FORGED_RECEIPT")
                            break

    deduped = list(dict.fromkeys(errors))
    verdict = "REJECTED" if deduped else ("PROTECTED_VERIFIED" if require_protected else "ENGINEERING_PASS")
    return {"accepted": not deduped, "verdict": verdict, "errors": deduped}


def _run_cmd(command: list[str], cwd: Path, timeout: int, env: dict[str, str]) -> tuple[int, float, str]:
    """Execute a subprocess cleanly with timeout capture, returning exit code, seconds, and tail output."""
    start = perf_counter()
    try:
        result = subprocess.run(
            command,
            cwd=cwd,
            env=env,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=timeout,
        )
        elapsed = round(perf_counter() - start, 3)
        combined = (result.stdout or "") + (("\n" + result.stderr) if result.stderr else "")
        tail = "\n".join(combined.strip().splitlines()[-12:])
        return result.returncode, elapsed, tail
    except subprocess.TimeoutExpired as exc:
        elapsed = round(perf_counter() - start, 3)
        stdout = exc.stdout.decode("utf-8", "replace") if isinstance(exc.stdout, bytes) else (exc.stdout or "")
        stderr = exc.stderr.decode("utf-8", "replace") if isinstance(exc.stderr, bytes) else (exc.stderr or "")
        combined = stdout + (("\n" + stderr) if stderr else "")
        tail = "\n".join([*(combined.strip().splitlines()[-10:]), f"TIMEOUT after {timeout}s"])
        return -1, elapsed, tail


def _ci_run_metadata_from_env() -> dict[str, str] | None:
    """Return GitHub Actions provenance metadata when running inside an Actions worker."""
    if os.environ.get("GITHUB_ACTIONS") != "true":
        return None
    meta = {
        "repository": os.environ.get("GITHUB_REPOSITORY", ""),
        "sha": os.environ.get("GITHUB_SHA", ""),
        "runId": os.environ.get("GITHUB_RUN_ID", ""),
        "runAttempt": os.environ.get("GITHUB_RUN_ATTEMPT", ""),
        "workflowRef": os.environ.get("GITHUB_WORKFLOW_REF", ""),
        "runnerOs": os.environ.get("RUNNER_OS", platform.system()),
    }
    return meta if _has_complete_run_metadata(meta) else None


def _discover_suite_commands(
    repo_root: Path,
    starter: Path,
    starter_sha256: str,
    dotnet: str,
) -> list[tuple[str, list[str], str, int | None]]:
    """Build exact deterministic command lines for every check_*.py test script."""
    tests_dir = repo_root / "tests"
    artifacts = repo_root / "artifacts"
    scripts = sorted(tests_dir.glob("check_*.py"), key=lambda p: p.stem)
    commands: list[tuple[str, list[str], str, int | None]] = []
    starter_str = str(starter)

    for script in scripts:
        stem = script.stem
        suite_id = f"py:{stem}"
        cmd = [sys.executable, "-B", str(script)]
        prior_mode = "none"
        min_timeout: int | None = 600 if stem == "check_planner_forks" else None

        if stem in NO_STARTER_DOTNET_SUITES:
            cmd.extend(["--dotnet", dotnet])
        elif stem in STARTER_FLAG_DOTNET_SUITES:
            cmd.extend(["--starter", starter_str, "--dotnet", dotnet])
            prior_name = STARTER_FLAG_DOTNET_SUITES[stem]
            if prior_name:
                if (artifacts / prior_name).is_file():
                    cmd.extend(["--previous-starter", str(artifacts / prior_name)])
                    prior_mode = "historical"
                else:
                    prior_mode = "omitted-optional"
        elif stem in STARTER_POS_DOTNET_SUITES:
            cmd.extend([starter_str, "--dotnet", dotnet])
        elif stem in SHA256_POSITIONAL_SUITES:
            cmd.extend([starter_str, starter_sha256])
        elif stem in REQUIRED_PRIOR_SUITES:
            prior_path = artifacts / REQUIRED_PRIOR_SUITES[stem]
            if prior_path.is_file():
                cmd.extend([starter_str, str(prior_path)])
                prior_mode = "historical"
            else:
                cmd.extend([starter_str, starter_str])
                prior_mode = "self-baseline"
        elif stem in OPTIONAL_PRIOR_SUITES:
            flag, prior_name = OPTIONAL_PRIOR_SUITES[stem]
            prior_path = artifacts / prior_name
            cmd.append(starter_str)
            if prior_path.is_file():
                if flag != "positional":
                    cmd.append(flag)
                cmd.append(str(prior_path))
                prior_mode = "historical"
            else:
                prior_mode = "omitted-optional"
        elif stem in CUSTOM_ARG_SUITES:
            cmd.extend([starter_str, *CUSTOM_ARG_SUITES[stem]])
        elif stem == "check_verifier_boundary":
            cmd.extend(["--starter", starter_str, "--starter-sha256", starter_sha256])
        else:
            cmd.append(starter_str)

        commands.append((suite_id, cmd, prior_mode, min_timeout))

    return commands


def _suite_batches(
    suite_commands: list[tuple[str, list[str], str, int | None]],
) -> list[list[tuple[str, list[str], str, int | None]]]:
    """One batch per suite, longest first. Suites that build a project of their own against the sources share one batch, so no two builds write to the same folders."""
    building, single = [], []
    for suite in suite_commands:
        script = next(Path(part) for part in suite[1] if part.endswith(".py"))
        (building if '"build"' in script.read_text(encoding="utf-8") else single).append(suite)
    single.sort(key=lambda suite: suite[0] not in LONG_SUITES)
    return [[suite] for suite in single if suite[0] in LONG_SUITES] + ([building] if building else []) + [[suite] for suite in single if suite[0] not in LONG_SUITES]


def run_verification(
    *,
    repo_root: Path,
    policy_path: Path,
    dotnet: str,
    mode: str,
    expected_commit: str | None,
    starter: Path | None,
    starter_out: Path | None,
    expected_starter_sha256: str | None,
    receipt_out: Path | None,
    accelerated_endurance: bool,
    timeout_seconds: int,
) -> tuple[dict[str, Any], int]:
    """Execute build, starter preparation, full test suite, and produce sealed receipt."""
    if starter is not None and starter_out is not None:
        raise ValueError("Pass either --starter or --starter-out, not both")

    policy, policy_sha256 = load_policy(policy_path)
    secret = os.environ.get("SOCIETYSIM_VERIFIER_KEY") or None
    ci_meta = _ci_run_metadata_from_env()
    if mode == "ci" and ci_meta is None:
        raise RuntimeError("ERR_UNTRUSTED_VERIFIER: --mode ci requires complete GitHub Actions provenance env")

    child_env = sanitized_child_env(dotnet)

    head = subprocess.run(["git", "rev-parse", "HEAD"], cwd=repo_root, capture_output=True, text=True, check=True).stdout.strip().lower()
    if expected_commit and head != expected_commit.strip().lower():
        raise RuntimeError(f"ERR_COMMIT_MISMATCH: HEAD={head}, expected={expected_commit}")

    dirty_out = subprocess.run(["git", "status", "--porcelain"], cwd=repo_root, capture_output=True, text=True, check=True).stdout
    dirty_tree = bool(dirty_out.strip())

    digests_ok, digest_errors, found_digests = verify_source_expected_digests(repo_root, policy)
    if not digests_ok:
        raise RuntimeError(f"Source policy/expected-digest verification failed: {digest_errors}")

    with TemporaryDirectory() as temp_dir:
        temp_root = Path(temp_dir)
        for project in ("src/SocietySim.Cli", "examples/HeadlessHost", "tests/HostContract"):
            rc, _, tail = _run_cmd(
                [dotnet, "build", project, "-c", "Release", "--disable-build-servers", "-m:1", "-p:NuGetAudit=false"],
                repo_root,
                timeout_seconds,
                child_env,
            )
            if rc != 0:
                raise RuntimeError(f"Release build failed for {project}:\n{tail}")

        if starter is not None:
            active_starter = starter.resolve()
            if not active_starter.is_file():
                raise FileNotFoundError(f"Missing starter archive: {active_starter}")
            starter_origin = "provided"
        else:
            active_starter = starter_out.resolve() if starter_out is not None else (temp_root / "society-sim-starter.zip")
            active_starter.parent.mkdir(parents=True, exist_ok=True)
            if active_starter.exists():
                raise FileExistsError(f"Refusing to overwrite existing starter output: {active_starter}")
            rc, _, tail = _run_cmd(
                [sys.executable, "-B", str(repo_root / "tools" / "build_starter.py"), str(active_starter), "--dotnet", dotnet],
                repo_root,
                timeout_seconds,
                child_env,
            )
            if rc != 0:
                raise RuntimeError(f"Starter build failed:\n{tail}")
            starter_origin = "built-fresh"

        starter_sha256 = sha256_file(active_starter)
        if expected_starter_sha256 and starter_sha256 != expected_starter_sha256.strip().lower():
            raise RuntimeError(
                f"ERR_STALE_STARTER_DIGEST: actual={starter_sha256}, expected={expected_starter_sha256.strip().lower()}"
            )

        suite_commands = _discover_suite_commands(repo_root, active_starter, starter_sha256, dotnet)
        discovered_ids = {s[0] for s in suite_commands}
        required_py_checks = {s for s in policy["requiredSuites"] if s.startswith("py:check_")}
        missing_in_disk = sorted(required_py_checks - discovered_ids)
        unregistered = sorted(discovered_ids - required_py_checks)
        if missing_in_disk or unregistered:
            raise RuntimeError(
                f"Suite registry mismatch against verifier-policy.json: missing={missing_in_disk}, unregistered={unregistered}"
            )

        suites: dict[str, dict[str, Any]] = {}
        overall_ok = True

        def record(suite_id: str, rc: int, elapsed: float, tail: str, **extra: Any) -> None:
            nonlocal overall_ok
            status = "passed" if rc == 0 else ("timeout" if rc == -1 else "failed")
            entry: dict[str, Any] = {"status": status, "exitCode": rc, "seconds": elapsed, **extra}
            if rc != 0:
                entry["tail"] = tail
                overall_ok = False
                print(tail, file=sys.stderr, flush=True)
            suites[suite_id] = entry

        rc, elapsed, tail = _run_cmd(
            [dotnet, "run", "--project", "tests/HostContract", "-c", "Release", "--no-build", "--disable-build-servers"],
            repo_root,
            timeout_seconds,
            child_env,
        )
        print(f"[{'PASS' if rc == 0 else 'FAIL'}] csharp:HostContract ({elapsed:.2f}s)", flush=True)
        record("csharp:HostContract", rc, elapsed, tail)

        def run_suites(batch: list[tuple[str, list[str], str, int | None]]) -> list[tuple[str, int, float, str]]:
            done = []
            for suite_id, cmd, prior_mode, min_timeout in batch:
                suite_timeout = max(timeout_seconds, min_timeout) if min_timeout else timeout_seconds
                rc, elapsed, tail = _run_cmd(cmd, repo_root, suite_timeout, child_env)
                print(f"[{'PASS' if rc == 0 else 'FAIL'}] {suite_id} ({elapsed:.2f}s, prior={prior_mode})", flush=True)
                done.append((suite_id, rc, elapsed, tail))
            return done

        # Every suite has its own temporary folder, so several run at the same time. The receipt lists them in the same order as before.
        with ThreadPoolExecutor(max_workers=SUITES_AT_ONCE) as pool:
            finished = {suite[0]: suite for batch in pool.map(run_suites, _suite_batches(suite_commands)) for suite in batch}
        for suite_id, _, prior_mode, _ in suite_commands:
            _, rc, elapsed, tail = finished[suite_id]
            record(suite_id, rc, elapsed, tail, priorArchiveMode=prior_mode)

        smoke_cmd = [sys.executable, "-B", str(repo_root / "tests" / "qualify_endurance.py"), str(active_starter), starter_sha256, "--dotnet", dotnet]
        rc, elapsed, tail = _run_cmd(smoke_cmd, repo_root, timeout_seconds, child_env)
        print(f"[{'PASS' if rc == 0 else 'FAIL'}] py:qualify_endurance_smoke ({elapsed:.2f}s)", flush=True)
        record("py:qualify_endurance_smoke", rc, elapsed, tail)

        if accelerated_endurance:
            accel_cmd = [*smoke_cmd, "--accelerated"]
            rc, elapsed, tail = _run_cmd(accel_cmd, repo_root, max(timeout_seconds, 600), child_env)
            print(f"[{'PASS' if rc == 0 else 'FAIL'}] py:qualify_endurance_accelerated ({elapsed:.2f}s)", flush=True)
            record("py:qualify_endurance_accelerated", rc, elapsed, tail)

    verifier_identity: dict[str, Any] = (
        {"kind": "github-actions", **ci_meta}
        if ci_meta is not None
        else {"kind": "local-builder", "platform": platform.platform()}
    )

    allowed_kinds = (policy.get("protectedProvenance") or {}).get("allowedVerifierKinds") or []
    require_clean = (policy.get("protectedProvenance") or {}).get("requireCleanTree", True)
    all_required_passed = all(
        suites.get(req, {}).get("status") == "passed" and suites.get(req, {}).get("exitCode") == 0
        for req in policy["requiredSuites"]
    )
    protected_eligible = (
        mode == "ci"
        and overall_ok
        and all_required_passed
        and verifier_identity["kind"] in allowed_kinds
        and (not require_clean or not dirty_tree)
    )

    historical_priors = sorted(k for k, v in suites.items() if v.get("priorArchiveMode") == "historical")
    self_baseline_priors = sorted(k for k, v in suites.items() if v.get("priorArchiveMode") == "self-baseline")
    omitted_priors = sorted(k for k, v in suites.items() if v.get("priorArchiveMode") == "omitted-optional")

    raw_receipt: dict[str, Any] = {
        "receiptVersion": 1,
        "generatedAtUtc": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "mode": mode,
        "policyVersion": policy["policyVersion"],
        "policySha256": policy_sha256,
        "workflowCoreSha256": policy["workflowCoreSha256"],
        "commit": head,
        "dirtyTree": dirty_tree,
        "starterOrigin": starter_origin,
        "starterSha256": starter_sha256,
        "expectedDigests": found_digests,
        "verifierIdentity": verifier_identity,
        "signatureMode": "hmac-sha256" if secret else ("github-actions-provenance" if ci_meta else "unsigned-local"),
        "protectedVerdictEligible": protected_eligible,
        "tenHourWallClockQualified": False,
        "environmentScope": {
            "os": platform.system(),
            "windowsLockChecksActive": os.name == "nt",
            "historicalPriorsTested": historical_priors,
            "selfBaselinePriors": self_baseline_priors,
            "omittedOptionalPriors": omitted_priors,
        },
        "suites": suites,
    }
    sealed = seal_receipt(raw_receipt, secret)

    if receipt_out is not None:
        receipt_out.parent.mkdir(parents=True, exist_ok=True)
        receipt_out.write_text(json.dumps(sealed, indent=2, sort_keys=True) + "\n", encoding="utf-8")

    evaluation = evaluate_receipt(
        sealed,
        policy,
        policy_sha256=policy_sha256,
        expected_starter_sha256=starter_sha256,
        starter_path=active_starter if active_starter.is_file() else None,
        expected_commit=head,
        verifier_secret=secret,
        trusted_run_metadata=ci_meta,
        require_protected=(mode == "ci"),
    )
    print(json.dumps({"evaluation": evaluation, "commit": head, "starterSha256": starter_sha256, "dirtyTree": dirty_tree}, sort_keys=True))
    return sealed, (0 if overall_ok and evaluation["accepted"] else 1)


def _rejected_cli(error_code: str) -> int:
    print(json.dumps({"accepted": False, "verdict": "REJECTED", "errors": [error_code]}, indent=2, sort_keys=True))
    return 2


def verify_existing_receipt(args: argparse.Namespace) -> int:
    """Validate an existing receipt JSON file against policy, digest, commit, and provenance rules."""
    policy, policy_sha256 = load_policy(args.policy)
    try:
        receipt = json.loads(args.verify_receipt.read_text(encoding="utf-8"))
    except (OSError, UnicodeDecodeError, json.JSONDecodeError):
        return _rejected_cli("ERR_MALFORMED_RECEIPT")

    require_protected = True if args.require_protected is None else args.require_protected
    secret = os.environ.get("SOCIETYSIM_VERIFIER_KEY") or None
    trusted_meta: dict[str, Any] | None = None
    if args.trusted_run_metadata is not None:
        try:
            trusted_meta = json.loads(args.trusted_run_metadata.read_text(encoding="utf-8"))
        except (OSError, UnicodeDecodeError, json.JSONDecodeError):
            return _rejected_cli("ERR_FORGED_RECEIPT")
    elif require_protected:
        trusted_meta = _ci_run_metadata_from_env()

    result = evaluate_receipt(
        receipt,
        policy,
        policy_sha256=policy_sha256,
        expected_starter_sha256=args.expected_starter_sha256,
        starter_path=args.starter,
        expected_commit=args.expected_commit,
        verifier_secret=secret,
        trusted_run_metadata=trusted_meta,
        require_protected=require_protected,
    )
    print(json.dumps(result, indent=2, sort_keys=True))
    return 0 if result["accepted"] else 2


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--policy", type=Path, default=DEFAULT_POLICY)
    parser.add_argument("--repo-root", type=Path, default=ROOT)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--mode", choices=("full", "ci"), default="full")
    parser.add_argument("--expected-commit")
    parser.add_argument("--starter", type=Path)
    parser.add_argument("--starter-out", type=Path)
    parser.add_argument("--expected-starter-sha256")
    parser.add_argument("--receipt-out", type=Path)
    parser.add_argument("--accelerated-endurance", action="store_true")
    parser.add_argument("--timeout", type=int, default=300)

    parser.add_argument("--verify-receipt", type=Path)
    parser.add_argument("--trusted-run-metadata", type=Path)
    protection = parser.add_mutually_exclusive_group()
    protection.add_argument("--require-protected", dest="require_protected", action="store_true", default=None)
    protection.add_argument("--allow-local", dest="require_protected", action="store_false")

    args = parser.parse_args(argv)
    if args.verify_receipt is not None:
        if not args.expected_starter_sha256:
            parser.error("--verify-receipt requires --expected-starter-sha256")
        return verify_existing_receipt(args)

    if args.require_protected is not None:
        parser.error("--require-protected / --allow-local apply only with --verify-receipt")

    _, exit_code = run_verification(
        repo_root=args.repo_root.resolve(),
        policy_path=args.policy.resolve(),
        dotnet=args.dotnet,
        mode=args.mode,
        expected_commit=args.expected_commit,
        starter=args.starter,
        starter_out=args.starter_out,
        expected_starter_sha256=args.expected_starter_sha256,
        receipt_out=args.receipt_out,
        accelerated_endurance=args.accelerated_endurance,
        timeout_seconds=args.timeout,
    )
    return exit_code


if __name__ == "__main__":
    sys.exit(main())
