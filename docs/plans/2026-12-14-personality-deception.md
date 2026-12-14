# Personality dispositions, intentional lying and veracity detection

[Society Sim v2](https://github.com/KennyG1990/society-sim/issues/111) · Scope v2 · Priority 1 of 6 · [Next](2026-12-14-v1-qualification-verifier.md)

## Outcome

Simulants adhere to host-assigned personality dispositions (`Honesty`, `SelfInterest`, `Loyalty`, `Caution`), choose whether to tell deliberate lies or fabrications, and leave an authoritative veracity record without compromising world truth or honest-error boundaries. Optional dialogue layers distinguish intentional in-character lies (`deliberateLie`, `fabrication`) from honest relay errors (`honestError`) and rejected model hallucinations (`rejectedHallucination`).

## Contract and boundaries

Extend `social` (`deceptionVersion: 1`) and `retrieval`/`FactualReplies` while keeping all existing manifests, default actor behavior (`Honesty = 100`), and JSON-lines outputs byte-for-byte compatible when unset. Keep world truth, `AccountLedger`, stock, and the liar's own firsthand memory untouched. A listener's `socialStatus` sees an incoming lie only as an ordinary `reported` claim; `socialStatus.deceptions` exposes only lies told by the queried speaker. Exposing a lie requires contradicting evidence already held by the accuser and applies only against the actual author of the lie, never an innocent relay. `FactualReply.Veracity` classifies intent without leaking meta-spoilers into spoken character lines.

## Build order and executable checks

1. Extend `Social` with `SocialDeception.cs`: `Disposition`, `personality`, `lie`, `expose`, `socialVeracity`, `DeceptionRecord`, `VeracityReport`, caution/motive rules, non-omniscient exposure, and autonomous lying in `Converse`.
2. Wire `EngineSession.cs`, `ModuleCatalog.cs`, `ModuleCommands.cs`, `ContextRetrieval.cs`, `SourcedDialogue.cs`, and `FactualReplies.cs`; document in `docs/social.md` and `docs/module-api.md`.
3. Add `tests/check_deception.py` and update `tests/check_starter.py`; verify all 64+ regression checks and `HostContract`, plus `check_compact.py` backward compatibility against starter B (`artifacts/portable-p107-b.zip`).

## Acceptance and recovery

Disprove via negative controls: honest actor refused `lie`; situational actor refused without motive; cautious actor refused self-contradiction and repeat targets; unbacked `expose` and exposing an innocent relay refused; listener view reveals zero hidden lie metadata; unsupported LLM claim returns `rejectedHallucination`. Retain starter B (`91B3448A58927795735EA5A951572F47DEC4069A09988FD523976DED3BE3AEE4`) and pre-change `main` (`59eff090`) for rollback. Protected certification awaits the C2 independent verifier.
