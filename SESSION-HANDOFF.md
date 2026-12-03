# Society Sim engineering handoff

**3 December 2026 · Integration documentation.** The [README](README.md) describes the modular engine and the optional town profile. The [adapter guide](docs/connect-your-game.md) covers identity, time, event ownership and paired saves. [Issue #2](https://github.com/KennyG1990/society-sim/issues/2) holds the publication checkpoint. Existing checkpoint signatures, public type identities and historical evidence remain compatibility references.

**Portable workday v1.** [Issue #2](https://github.com/KennyG1990/society-sim/issues/2) owns the portable simulation milestone. Read the [host integration contract](docs/portable-workday.md). Reproduce from an extracted starter with `python workday.py workday-market.json --until 10` and repeat with `workday-station.json`. The same engine and adapter handle both domains. Check the issue's latest checkpoint for the tested revision, artifact digest, limits and next actor. The earlier dialogue work is tracked in #3.

**2 December 2026 · RAG domain contract v1.** The [spec sheet](docs/rag-domains.md) is the implementation contract. Recover the current source commit, starter hash, baseline comparison and test evidence from [issue #3](https://github.com/KennyG1990/society-sim/issues/3). For a headless reproduction, run the extracted starter's `python domain_journey.py`. The host integration owner can next wire one real observation, a related account, teaching and an earlier save through their game's adapter. Measure the player's actual line, citations and latency.

The [research documentation](docs/research/README.md) collects the original RAG reports, semantic-retrieval and prompt-compiler specifications, the conflict study, town reading lists and runnable evidence. The earlier sourced-dialogue starter remains the independent comparison binary.

Start from the [game integration guide](docs/sourced-dialogue.md) and [question-level evidence](docs/evidence/sourced-dialogue-v1/README.md). In the extracted starter run `python sourced_dialogue.py` with .NET 10 installed. For the first game check, speak to an informed character, compare two reports, then load an earlier game save and ask again. Record the lines, citations, audience and time to first subtitle or speech.

The [conflict experiment](docs/dialogue-conflict-research.md) preserves an unresolved ambiguity about which vehicle carried a crate. Keep its original score when evaluating future changes. The provider tests use the existing private shared Joule ledger. The gameplay check can start with the packaged deterministic adapter.
