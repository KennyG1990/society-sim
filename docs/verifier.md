# Independent Verifier and Qualification Boundary

This repository separates **builder execution** (local runs, exploratory edits, same-account AI reviews) from **protected verification** in accordance with Universal AI Task Workflow v4 (`F:\DEV_ENV\UNIVERSAL_AI_TASK_WORKFLOW.md`, SHA-256 `6f4f2064f524e55f0c59cfe514fec42ffbee69a41f204b8885dddb33570b6ac4`).

## Architecture & Policy Files

| Component | Purpose | Owner |
| --- | --- | --- |
| [tools/verifier-policy.json](../tools/verifier-policy.json) | Pinned Workflow v4 hash, full LF SHA-256 + `AT_718`/`AT_1451` oracle digests for `tests/check_district_handover.py`, provenance requirements (`requireTrustAnchorForProtected: true`), and the exhaustive 77-suite manifest (`policyVersion: 1`). | Policy owner (Ken) via [CODEOWNERS](../.github/CODEOWNERS) |
| [tools/verify_candidate.py](../tools/verify_candidate.py) | Verifies git tree cleanliness, `WORKFLOW.md`, and source oracle script digests, strips verifier secrets (`SOCIETYSIM_VERIFIER_KEY`, CI tokens) from child test/build processes, compiles Release binaries, builds a fresh starter archive, executes all 77 required suites with timeout capture and `environmentScope` recording, emits a sealed receipt, and validates receipts fail-closed (`--verify-receipt`). | Automated runner & CLI validator via [CODEOWNERS](../.github/CODEOWNERS) |
| [tests/check_verifier_boundary.py](../tests/check_verifier_boundary.py) | Disproof boundary suite proving tamper, replay, fail-closed anchor, secret isolation, and malformed-receipt rejections in isolation. | Verification suite |
| [.github/workflows/verify-candidate.yml](../.github/workflows/verify-candidate.yml) | Two-job `ubuntu-latest` CI workflow: unprivileged `verify-pr` on `pull_request` (no secret exposure) and `verify-candidate` on `push`/`workflow_dispatch` (`main`), uploading both `verification-receipt.json` and `ci-starter.zip`. | Isolated CI verifier via [CODEOWNERS](../.github/CODEOWNERS) |

## Trust Boundary & Disproof Enforcement

`tests/check_verifier_boundary.py` tests the following boundary conditions before any verdict can be accepted:

1. **Altered expected answers (`ERR_TAMPERED_EXPECTED_ANSWER`)** — Mutating `districtHandoverAt718`, `districtHandoverAt1451`, or `districtHandoverScriptSha256` in a receipt, modifying any line of `tests/check_district_handover.py`, or appending a shadowing constant triggers immediate rejection.
2. **Stale or mismatched starter digests & commits (`ERR_STALE_STARTER_DIGEST`, `ERR_COMMIT_MISMATCH`)** — Passing a receipt bound to a different starter SHA-256 or commit, mutating the archive bytes on disk, or invoking `tests/qualify_endurance.py` with a mismatched digest fails immediately.
3. **Fail-closed offline provenance & forged receipts** — Under `--require-protected`, receipts MUST carry at least one verified trust anchor (`SOCIETYSIM_VERIFIER_KEY` HMAC signature OR trusted CI metadata supplied via `--trusted-run-metadata` / Actions env). Offline `--require-protected` validation without a trust anchor fails closed with `ERR_MISSING_TRUST_ANCHOR`. Local builder receipts (`mode: "full"`, `kind: "local-builder"`) can pass `--allow-local` as `ENGINEERING_PASS` but fail `--require-protected` with `ERR_UNTRUSTED_VERIFIER`. Wrong HMAC signatures or mismatched run metadata fail with `ERR_FORGED_RECEIPT`; post-seal edits fail with `ERR_INTEGRITY_MISMATCH`; dirty working trees fail with `ERR_DIRTY_TREE`; omitted required suites fail with `ERR_INCOMPLETE_SUITE:<suite>`; failed optional suites fail with `ERR_FAILED_SUITE:<suite>`; and unreadable/invalid JSON fails with `ERR_MALFORMED_RECEIPT`.
4. **Secret isolation in child processes** — `verify_candidate.py` strips `SOCIETYSIM_VERIFIER_KEY` and GitHub/Actions tokens before invoking `dotnet build`, `build_starter.py`, `HostContract`, `check_*.py`, or `qualify_endurance.py`. Additionally, `verify-pr` runs without secrets on `pull_request`.

## Scope Transparency (`environmentScope`)

Gitignored historical pre-feature starter zips under `artifacts/` are absent in clean CI checkouts, and `check_checkpoint_errors.py` / `check_behavior.py` skip Windows-only file-lock checks when `os.name != "nt"`. Every sealed receipt records `environmentScope` explicitly (`os`, `windowsLockChecksActive`, `historicalPriorsTested`, `selfBaselinePriors`, `omittedOptionalPriors`) so clean Linux CI verdicts never masquerade as full cross-archive historical or Windows lock coverage.

## Running Locally vs. CI

Run an engineering sweep locally:

```bash
python -B tools/verify_candidate.py --mode full --starter-out artifacts/candidate.zip --receipt-out artifacts/receipt.json
```

Validate a local receipt as `ENGINEERING_PASS` (`--allow-local`) or verify a downloaded CI receipt offline with `--trusted-run-metadata` (or `SOCIETYSIM_VERIFIER_KEY` in env):

```bash
python -B tools/verify_candidate.py --verify-receipt artifacts/receipt.json --starter artifacts/candidate.zip --expected-starter-sha256 <SHA256> --allow-local
```

## Owner-Gated Controls for Formal Release

Two controls remain under Ken's explicit ownership and cannot be self-granted by a builder agent:

1. **GitHub Branch Protection, Code Owners & Signing Secret:**
   - Enable branch protection rules on `main` requiring pull requests, **requiring review from Code Owners** ([.github/CODEOWNERS](../.github/CODEOWNERS)) so builder PRs cannot alter `.github/workflows/`, `tools/verifier-policy.json`, `tools/verify_candidate.py`, `tests/check_district_handover.py`, or `WORKFLOW.md`, and requiring the pull-request status check **`verify-pr`** to pass before merge without bypasses (do not select `verify-candidate` as the PR gate, since that job runs on `push` / `workflow_dispatch` and is skipped on PRs).
   - Optionally configure the repository secret `SOCIETYSIM_VERIFIER_KEY` for HMAC-SHA256 signing on `push`/`workflow_dispatch` runs (`verify-candidate`).
2. **Ten-Hour Wall-Clock Endurance Qualification:**
   - Short CI smoke runs (`py:qualify_endurance_smoke`) and `--accelerated` stress runs (`py:qualify_endurance_accelerated`) do **not** satisfy real-time scheduling continuity.
   - On an authorized long-running worker with `>= 4 GiB` available RAM and `>= 2 GiB` free scratch disk space, download `ci-starter.zip` from `verification-bundle-<sha>` (or build a verified tagged archive) and run:

```bash
python -B tests/qualify_endurance.py <verified-starter.zip> <SHA256> --ten-hours
```

Only when both an independently protected CI verdict and an uninterrupted 10-hour (`3,600` pulse) endurance run succeed without stock drift, wall-clock gaps, or RSS breach is formal v1/v2 qualification (`#16`) eligible for protected `VERIFIED` closure.
