# Society Sim engineering handoff

**1 December 2026 · sourced NPC dialogue v1.** Recover live task state, current commit and package from [issue #3](https://github.com/KennyG1990/society-sim/issues/3). The backend release candidate cleared its preregistered tests. Its remaining integration check belongs to the host game developer.

The [research documentation](docs/research/README.md) collects the original RAG reports, semantic-retrieval and prompt-compiler specifications, the conflict study, town reading lists and runnable evidence. The documentation update leaves the tested starter at its existing release commit.

Start from the [game integration guide](docs/sourced-dialogue.md) and [question-level evidence](docs/evidence/sourced-dialogue-v1/README.md). In the extracted starter run `python sourced_dialogue.py` with .NET 10 installed. For the first game check, speak to an informed character, compare two reports, then load an earlier game save and ask again. Record the lines, citations, audience and time to first subtitle or speech.

The [conflict experiment](docs/dialogue-conflict-research.md) preserves an unresolved ambiguity about which vehicle carried a crate. Keep its original score when evaluating future changes. The provider tests use the existing private shared Joule ledger. The gameplay check can start with the packaged deterministic adapter.
