# v1 qualification closure and independent protected verifier

[Society Sim v2](https://github.com/KennyG1990/society-sim/issues/111) · Scope v2 · Priority 2 of 6 · [Previous](2026-12-14-personality-deception.md) · [Next](2026-12-14-live-rendered-hosts.md)

## Outcome

Establish a separately controlled Workflow v4 acceptance verifier and close the continuous ten-hour endurance gate required to move `#16` (`#17`–`#22`) and v2 candidates from engineering `PARTIAL` to protected `VERIFIED`.

## Contract and boundaries

Under Workflow v4, same-account AI reviews provide engineering criticism only and cannot certify protected work. Implement `.github/workflows/verify-candidate.yml` so an isolated CI runner checks out the exact tagged/pinned commit, builds a clean starter archive, reconciles its SHA-256, runs `HostContract` and `check_*.py` suites, and publishes tamper-resistant run artifacts. Branch protection and required status checks remain owner-controlled by Ken. Keep the continuous ten-hour run (`qualify_endurance.py --ten-hours`) scoped to an explicitly authorized long-running worker under the agreed memory and scratch limits.

## Build order and executable checks

1. Author `.github/workflows/verify-candidate.yml` and an isolated boundary verification script that tests tamper detection before trusting any verdict.
2. Execute the Workflow v4 boundary test in isolation: submit (a) an altered expected answer, (b) a stale starter digest, and (c) a builder-forged receipt; verify the endpoint rejects all three.
3. With Ken's authorized worker window, execute `python -B tests/qualify_endurance.py artifacts/portable-p107-b.zip 91B3448A58927795735EA5A951572F47DEC4069A09988FD523976DED3BE3AEE4 --ten-hours` and capture full telemetry, exit status, and fresh-process verification.

## Acceptance and recovery

Requires both an independently controlled green CI verdict (with verified boundary rejections) and an uninterrupted 3,600-pulse / 10-hour endurance pass without scheduling gaps, stock drift, or RSS breach. Never stitch short or accelerated runs as a substitute. Retain prior manual workflow gates and `artifacts/portable-p107-b.zip` intact until formal release sign-off.

See [the verifier architecture guide](../verifier.md), [verifier-policy.json](../../tools/verifier-policy.json), [verify_candidate.py](../../tools/verify_candidate.py), [check_verifier_boundary.py](../../tests/check_verifier_boundary.py), [CODEOWNERS](../../.github/CODEOWNERS), and [.github/workflows/verify-candidate.yml](../../.github/workflows/verify-candidate.yml).
