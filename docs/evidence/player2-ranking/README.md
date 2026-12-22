# Which memories reach the character?

**Keep hybrid as the default.** With the usual eight-document vector budget, reciprocal rank fusion (RRF) put the correct memory first twice when hybrid missed, and lost three times when hybrid got it right. The earlier nine-question development result did not hold up here.

| Compiled evidence | Hybrid, 8 | RRF, 8 | Hybrid, all | RRF, all |
|---|---:|---:|---:|---:|
| Correct first, singles | 159/240 | 158/240 | 211/240 | 205/240 |
| Direct language | 80/80 | 80/80 | 80/80 | 80/80 |
| Paraphrase | 27/80 | 24/80 | 76/80 | 67/80 |
| Similar alternative | 52/80 | 54/80 | 55/80 | 58/80 |
| Correct in first five | 180/240 | 180/240 | 239/240 | 239/240 |
| Both required facts retained | 34/80 | 33/80 | 74/80 | 73/80 |
| Mean reciprocal rank at five | .7028 | .7000 | .9309 | .9128 |
| Unrelated scene first, singles | 40/240 | 40/240 | 2/240 | 7/240 |
| Any candidate for unsupported question | 80/80 | 80/80 | 80/80 | 80/80 |
| Any candidate after removing the answer | 77/80 | 77/80 | 80/80 | 80/80 |
| Median / p95 local time, microseconds | 233 / 356 | 254 / 402 | 265 / 422 | 312 / 503 |

RRF minus hybrid at eight was **−0.42 percentage points** (paired 95% interval −2.50 to +1.25). At full coverage the difference was **−2.50 points** (−5.42 to +0.42). Neither interval establishes a clear winner. The locked rule required a gain of at least three points at eight with a positive lower bound. The observed loss at full coverage also exceeded the two-point limit. Top-five retention and paired recall stayed within tolerance. At eight, hybrid versus RRF scored 75 vs 76 of 120 for the core author, 47 vs 44 of 60 for independent, and 37 vs 38 of 60 for challenge. Subgroups are small.

## Where it went wrong

- **Candidate selection.** The correct paraphrase source got a vector only 28 times in 80 cold requests. Of the other 52, hybrid got zero first at eight and 50 first with complete coverage. For example, asking what a buyer pledged missed the memory of copper scales left as security (s00). The host at this revision chooses which memories to embed by lexical score first. The other eligible texts can still earn a lexical match, but changing the final ranker cannot give them a vector.
- **Tradeoff.** RRF correctly prioritized the infirmary's second ration over a wrongly stamped ticket (s29). Hybrid found Vessa's request for a cup she could lift with one hand. RRF preferred the earlier memory of delivering soup in a flask (s42).
- **Uncertainty.** Both methods returned at least one candidate for every unsupported question. At eight, four of those 80 questions returned only other-scene memories for both methods (s20, s60, s63 and s71). Neither can use the presence of a result as proof that the question is answerable. All truly empty-history and absent-serial controls returned no evidence.

## What the numbers measure

[Task #248](https://github.com/KennyG1990/society-sim/issues/248) and [contract #249](https://github.com/KennyG1990/society-sim/issues/249) define the decision. The engine is unchanged from `5b8ab69`. Three blind writing passes produced 40, 20 and 20 synthetic histories. Review before scoring corrected two reversed near-miss labels in [f4efdd3](https://github.com/KennyG1990/society-sim/commit/f4efdd3101b28231c55a61d272e6070068720b76). Each row contains a topic, four facts A–D, then five questions requiring A, B, C, A+B and no answer respectively. A sixth control removes B before repeating its question.

Each actor has the four facts and 28 observations from seven other situations in a fixed shuffled order. Each run adds four ineligible records covering a different witness, a restricted confidence, an expired fact and a future observation. An independent fresh request goes through `HostedContext` with the stock eight-document limit or every eligible document. A local transport injects the same measured Player2 vectors for both rankers and prevents extra network calls. Each pair must request identical inputs. A second pass checks identical compiled messages and evidence against direct retrieval with those vectors. Timings cover fresh retrieval and compilation only, excluding network, replay parsing and polling.

The primary comparison uses 240 single-source questions. Top five counts a hit only if the expected ID survived prompt compilation. Paired questions require both IDs. Mean reciprocal rank scores a miss as zero. The interval resamples 80 whole episodes with replacement 10,000 times, seed 248249. It reflects uncertainty within this bank. Reused distractors, shared question formats, pronouns separated from their antecedents and English-only text limit generalization. These aren't real player conversations. Only retrieval was measured. An unrelated candidate can reach downstream dialogue. Whether a character would repeat it remains untested.

## Reproduce

From the repository root with Python 3.12 and .NET 10. The first two commands are offline.

```sh
python -B tests/ranking/checks.py
python -B tests/ranking/report.py docs/evidence/player2-ranking/paired.csv
```

For a new **metered** run, use a clean checkout, the running desktop gateway and an authorized existing private Player2 floor ledger. Keep the private capture in ignored artifacts. Collection resumes a partial capture with the same fixture only. A fresh provider run can return different vectors. The replay takes a new output path and will refuse to overwrite an earlier result.

```sh
python -B tests/ranking/collect.py --live --ledger "<private-ledger-path>"
dotnet build tests/ranking -c Release -m:1 --disable-build-servers
dotnet tests/ranking/bin/Release/net10.0/HostContract.dll artifacts/ranking-player2.json artifacts/rerun.csv
python -B tests/ranking/report.py artifacts/rerun.csv
```

The isolated project uses the existing HostContract friend assembly name. It has a separate output directory. Standard candidate CI covers the engine regression suite. The metered benchmark and its offline checks run separately.

## Run evidence

Captured 19 December 2026 UTC on Windows, Python 3.12.10 and .NET SDK 10.0.405. The desktop gateway reported `text-embedding-3-small` at 256 dimensions. It processed 720 unique strings in 23 serial batches of up to 32, with no retry. Median and p95 embedding request times were 357 and 406 ms. These were batched collection calls. Full replay included up to 33 strings locally, including the question. No live 33-string call, warm cache, game or chat was tested.

[Paired trace](paired.csv) contains 1,920 compiled rankings. The cold and full RRF arms activated fusion in 470 and 479 of 480 requests respectively. Every pair made the same single replay request. Two clean-process passes matched on every field except time. Both passed eligibility, hidden text, exact identifier, empty history, outage fallback and compiled-message equivalence checks. Six offline harness tests passed. No runtime or settings changed.

| SHA-256 input | Value |
|---|---|
| Frozen plan | `449d1e4ff215d36153f2747308a4aa761465b13636610234923a7dc190a4518a` |
| Private capture | `c344994346cd4783f45460445ae492a7d1e65782925c5e82a61c8bc3dd55e20b` |
| Paired CSV, LF | `0129b3fcf44b67307914c5120d874f5d677c23b0e3fb6555cabb73e49d2a06bb` |
| Both traces, LF with last CSV column removed | `1bd195a9725c11185029f12348571469dc58404e03019d5fac319bc8db174f93` |
