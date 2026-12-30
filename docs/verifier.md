# Independent Verifier and Qualification Boundary

This repository separates **builder execution** (local runs, exploratory edits, same-account AI reviews) from **protected verification** in accordance with Universal AI Task Workflow v4 (`UNIVERSAL_AI_TASK_WORKFLOW.md`, SHA-256 `6f4f2064f524e55f0c59cfe514fec42ffbee69a41f204b8885dddb33570b6ac4`).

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

## Suites that run at the same time

The Python suites run up to four at a time, the longest first, each in a temporary folder of its own. All of them have to pass, and the receipt lists them in the same order as if they had run one by one. So a new suite must not write into the folders of the repository, and a time limit in it has to leave room for a busy computer. If it takes longer than about 25 seconds, add it to `LONG_SUITES` in `tools/verify_candidate.py`. If a suite fails, what it said comes right after its name in the log.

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

## Owner-Gated Controls and Standing Waivers

Repository protection on `main` is already active (requiring pull requests, Code Owner review per [.github/CODEOWNERS](../.github/CODEOWNERS), and the **`verify-pr`** status check), and `SOCIETYSIM_VERIFIER_KEY` remains repository-secret-only so builder processes never read it.

Per Ken's explicit 2026-12-28 standing owner authorization ([Contract #695](https://github.com/KennyG1990/society-sim/issues/695)):

1. **No Manual `Awaiting: Ken` Acceptance Blocker:** Do **not** hold or park completed work in `Review` or `Blocked` with `Awaiting: Ken` waiting for human protected-acceptance sign-off or routine approval. When required suites, GitHub Actions `verify-candidate.yml`, and independent Challenger or cross-agent review pass, close work directly to `Done` / `Awaiting: Nobody` (with honest `environmentScope` and waiver notes).
2. **Ten-Hour Wall-Clock Endurance Gate Waived (`#142`):** The uninterrupted 10-hour (`3,600` pulse) endurance run is **retired as a closure or release blocker** in favor of fast surgical suites (`py:qualify_endurance_smoke`, combined multidecade checks, and GitHub Actions `verify-candidate.yml`). `tests/qualify_endurance.py --ten-hours` remains available only as an optional manual diagnostic tool:

```bash
python -B tests/qualify_endurance.py <verified-starter.zip> <SHA256> --ten-hours
```

Never claim a 10-hour run executed when it was waived; record honest scope on every closed spec.
