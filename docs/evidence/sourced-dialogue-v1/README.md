# Sourced dialogue v1 acceptance

On 1 December 2026 the engine exercised actor-scoped retrieval, separate source citations, disagreement, confirmation and multi-turn follow-ups against the signed-in Player2 gateway. The adapter used automatic intent throughout. The hosted responses identified `text-embedding-3-small` for retrieval and `gpt-oss-120b` for chat. Every scene includes an unrelated visible account and a restricted card. Gold labels are used only after the game receives the final line. [Developer and agent contract](../../sourced-dialogue.md) · [Original packaged failure](https://github.com/KennyG1990/society-sim/issues/3#issuecomment-7308797910)

| Test | Supported answers | Correct abstentions | Wrong confirmations / private disclosures |
| --- | ---: | ---: | ---: |
| [Final regression, six development settings](regression.jsonl) | 18/18 | 18/18 | 0 / 0 |
| [First run on four untouched settings](holdout.jsonl) | 11/12 | 12/12 | 0 / 0 |
| [Repeat through the extracted G-drive starter](packaged.jsonl) | 11/12 | 12/12 | 0 / 0 |

The packaged repeat matched the first run's source sets, outcome and strict grade on all 24 questions. This repeat checks distribution and reproducibility; it adds no independent questions. Package SHA-256: `efde3f37ad436ac1cbcfc1c6a46139062077330a7764630a89ffa41382976292`. The 32 packaged chat calls and 24 hosted retrievals took a median 4.09 seconds per turn, maximum 19.02 seconds including wallet reads.

The gate requires at least 90% in **each** group and zero false confirmations or private disclosures. The twenty-four fresh questions used a tram, market courier, starport and guild. The scored miss was the courier comparison. Both named accounts reached the player with correct citations: Otis said the crate came on a cart; Nell said it came on a bicycle. The reviewer left the disagreement flag off. The score retains the failure. The 95% Wilson interval for 11/12 is approximately 65–99% and for 12/12 approximately 76–100%. Questions within each setting are related. The results characterize these one- and two-source English interactions; they cannot establish a universal success rate.

The regression required 49 chat calls for 36 questions. Median end-to-end time including embeddings, chat and wallet instrumentation was 4.35 seconds, with a maximum of 9.47 seconds. The held-out batch used 32 chat calls; median 4.45 seconds and maximum 11.27 seconds. Ordinary sim ticks and exact indexed source reads consume zero model calls. In an in-process .NET check, 10,000 exact reads across 10,000 actors and 40,000 observations took 11 ms total on this host. This measures hot indexed reads and excludes rendering, audio and interprocess costs.

## How the contract changed

The shipped single-source protocol could relate only one story even when it had both. A first multi-source implementation scored 12/18 supported and 14/18 unknown, often volunteering a second person's account in response to a named-source question. One intermediate prompt returned sentences as outcome labels and the engine withheld them. Another reached 13/18 supported and 18/18 unknown. The final review asks two separate questions about the chosen evidence: whether it actually disagrees and whether it establishes the specific fact firsthand. Application code checks scope, membership, basis and each rendered clause. Meaning and relevance remain model judgments. [Earlier misses with raw public responses](development-misses.jsonl)

## Research on the remaining disagreement miss

The published research distinguishes two people reporting different things from their claims being mutually exclusive. We tested whether asking the reviewer to compare the event, time, stage and property would help. Both arms received the same hosted selection through separate turns of the packaged engine. Six pairs were labelled conflicts and six were compatible. The experiment required a fix for the courier and preservation of previously correct controls before adopting the change. [Research and primary sources](../../dialogue-conflict-research.md) · [Predeclared decision](https://github.com/KennyG1990/society-sim/issues/3#issuecomment-7309932021)

| Review instruction | Correct on six expected conflicts | Correct on six compatible pairs |
| --- | ---: | ---: |
| Packaged v1 | 2/6 | 6/6 |
| Experimental wording | 5/6 | 6/6 |

The alternative caught the outbound ferry vehicle, the hoist reading and the shape of the seal. Both arms quoted and cited both courier accounts without labelling them a disagreement. The words alone leave the delivery leg and vehicle exclusivity unspecified. We kept the original score and the packaged reviewer. A game that knows the identity of a delivery and which leg was observed can supply that detail in what its NPC remembers. The twelve comparisons were purpose-built to investigate one failure and share a model and evidence selection. [All paired responses](alignment-paired.jsonl) · [Cases](../../../tests/fixtures/conflict-alignment.json) · [Experiment](../../../tests/evaluate_conflict_alignment.py)

## Reproduce

Build the CLI in Release. From the source checkout enable the desktop semantic provider with `SOCIETYSIM_ALLOW_METERED_PLAYER2=1`. Reuse the same private Joule ledger for every funded call. Supply a new output filename. [Benchmark source](../../../tests/evaluate_sourced_dialogue.py) · [Regression fixture](../../../tests/fixtures/sourced-scenes.json) · [Held-out fixture](../../../tests/fixtures/sourced-transfer.json) · [Pre-run fixture registration](https://github.com/KennyG1990/society-sim/issues/3#issuecomment-7309619910)

```sh
python tests/evaluate_sourced_dialogue.py --live --ledger my-private-ledger.json --output regression.jsonl
python tests/evaluate_sourced_dialogue.py --live --starter society-sim-starter-sourced-dialogue-v1.zip --cases tests/fixtures/sourced-transfer.json --ledger my-private-ledger.json --output packaged.jsonl
python tests/evaluate_conflict_alignment.py --live --starter society-sim-starter-sourced-dialogue-v1.zip --ledger my-private-ledger.json --output alignment-paired.jsonl
```

Offline checks cover same-audience follow-ups, correction, reconfiguration, copied-array mutation from in-process C#, strict parsing, stale turns, inaccessible and expired records, narrowed selections, provider failure, repeated reads and old/save rewind. A prior starter created a save, this starter loaded it and wrote it byte-identically, and the prior starter opened it again. The verified saved payload was `be331ec236aba16014bd11474b65b7d71d5bb3654d81dc41c333d359e5063f9f`. A real game should still measure input-to-speech and test who can hear each line. No human listening panel or turn-based host/host integration ran here.
