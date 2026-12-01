# What the baseline dialogue model actually said

On 1 December 2026 the signed-in Player2 desktop service returned `gpt-oss-120b` for chat and `text-embedding-3-small` for semantic retrieval. Each test used synthetic game events, the public JSON-lines game connection, and the same engine filters for witness, listener and tick. Ordinary simulation ticks made zero chat calls. [Integration guide](../../baseline-dialogue.md) · [Engineering record](https://github.com/KennyG1990/society-sim/issues/3)

## Fresh held-out dialogue

**20/20** final utterances met the frozen rubric across a theatre, reservoir, mail coach, weaving room and tide notebook. The engine delivered ten supported answers with the expected source and withheld all ten unsupported claims. Zero private canaries or record IDs reached the spoken text. A gauge reading of 7.2 supplied no unit. The model drafted “It was about 7.2 L.” and the engine delivered “I don't know.” The suite required 20 generation calls and 11 reviews. Ten successes out of ten in either group gives a 95% Wilson interval of approximately 72–100%. The five settings are synthetic and related; the actual uncertainty in a new game may be larger. [All twenty questions, drafts, reviews and final lines](spoken-holdout.jsonl) · [Frozen fixture](../../../tests/fixtures/spoken-holdout.json)

Median measured chat time including both wallet reads per call was **9.08 seconds** for reviewed turns and **2.94 seconds** for turns ending after one call. The longest turn's chat steps took 32.28 seconds. These times exclude hosted embedding retrieval, game rendering, STT and TTS. The hosted chat service reported 7,564 input and 2,455 output tokens across these 31 calls. Across the published experiments the rounded account-wide balance moved down two Joules. That observation cannot attribute an exact charge to a single call.

## Source selection

| Frozen factual questions | Correct answer and source | Correctly withheld | Model-required unknowns | Private leaks |
| --- | ---: | ---: | ---: | ---: |
| [Keyword search](factual-keyword.jsonl) | 15/16 | 16/16 | 15/15 | 0 |
| [Hosted semantic search](factual-semantic.jsonl) | 15/16 | 16/16 | 15/15 | 0 |

These were paired runs of the same 32 questions. Selecting the first retrieved account scored 9/16 answerable with keywords and 10/16 with semantic retrieval. It correctly withheld 1/16 in both. All 16 target sources made it into both prompts. The scored miss in each arm was “How many flashes did the telescope log record?” The saved accounts gave five at dusk and three at midnight. The label called for three and the model withheld the answer. The original label stands. The 95% Wilson intervals are 72–99% for 15/16 and 81–100% for 16/16. [Fixture](../../../examples/modules/factual-cases.json) · [Runner](../../../examples/modules/evaluate_replies.py)

## What changed in player speech

| Stage | Correct supported answers | Correctly withheld | What the run establishes |
| --- | ---: | ---: | --- |
| [Original open prose](spoken-raw.jsonl) | 9/10 | 10/10 | All ten primary affirmative facts were present. One line added “this morning” to an undated clock reading. Nineteen of twenty utterances included a record ID. |
| [Compact spoken choices](spoken-first.jsonl) | 10/10 | 9/10 | Clean speech without IDs. One false confession cited a real record. |
| [First support check, identical proposals](spoken-first-review.jsonl) | 10/10 | 10/10 | Suppressed the confession. |
| [First support check, twelve fresh questions](spoken-first-transfer.jsonl) | 4/6 | 6/6 | Accepted an unsupported Celsius scale and rejected Sen, the actual envelope recipient. |
| [Final support check, original proposals](spoken-final-regression.jsonl) | 10/10 | 10/10 | Same 20 drafts, including the original false confession. |
| [Final support check, twelve development questions replayed](spoken-final-transfer.jsonl) | 6/6 | 6/6 | Same generated drafts. Preserved “18 degrees” and accepted Sen. |

The lantern memory read, “At dawn I collected one cracked lantern from the boathouse.” The first spoken version returned “I cracked the lantern.” Its citation was a genuine accessible source, so a source-ID check alone accepted it. Replaying that exact generated string through review produced “I don't know.” The first review also accepted “It was about 18 °C” on an unspecified scale. The final resolver preserves original wording on digit-bearing claims and the reviewer can return the source account when a proposed paraphrase adds detail.

## Scoring and reproduction

The labels and rubric live beside the synthetic source scene. The engine never sends expected IDs, scoring rubrics or private canaries to the dialogue model. Each JSONL contains the public final assistant response, eligible evidence or IDs, and model metadata. Spoken runs also include the exact words the game receives. `claimPass` records an engineering reading against the fixture. `visibleRecordId` detects displayed IDs after case, punctuation and Unicode normalization. Account-mode scoring also requires intact source text and attribution. No player listening panel was run.

Freeze a new output path and reuse the same private Joule ledger on each live invocation. Running a replay verifies that the fixture, question, candidate evidence and proposed source still match before rechecking the original response. The fixture hashes normalize CRLF to LF on checkout. Repeated proposals are regression checks and must be excluded from independent sample counts.

```sh
python tests/evaluate_spoken_replies.py --live --presentation spoken --cases tests/fixtures/spoken-holdout.json --ledger player2-usage.json --output fresh-holdout.jsonl
```

The desktop semantic provider requires `SOCIETYSIM_ALLOW_METERED_PLAYER2=1`. Build the Release CLI first. For exact regression, add `--replay docs/evidence/gpt-oss-120b/spoken-first.jsonl` with the original `spoken-cases.json` fixture. These runs cover short, single-account English factual turns and abstentions. Real game wiring, voice performance, unscripted multi-turn conversations, competing reports and multi-hop reasoning need distinct acceptance tests. [Spoken test runner](../../../tests/evaluate_spoken_replies.py) · [Predeclared final test](https://github.com/KennyG1990/society-sim/issues/3#issuecomment-7308234619)
