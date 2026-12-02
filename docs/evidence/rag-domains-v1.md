# RAG domain contract v1 verification

The acceptance criteria were recorded before implementation. This run used synthetic game events, isolated checkpoints, one below-normal-priority worker and the public C# and JSON-lines APIs. [Original gates on issue #3](https://github.com/KennyG1990/society-sim/issues/3#issuecomment-7338313532) · [Domain spec](../rag-domains.md)

| Gate | Observation |
| --- | --- |
| Exact comparisons | With identical museum records and the question “What colors are GLY-17 and GLY-42?”, the previous starter returned zero sources. The new one returned `entry-17` (turquoise) and `entry-42` (violet). Additional cases included GLY-420, seven duplicate observations, insufficient bytes, limit one, and a third serial that was missing, private or in the future. |
| One resident's reason | Jo's park question retrieved the visit, her promise to watch Mara's child, Mara taking her shift and Jo's belief that she owes Mara a favor. A scripted selection/review produced two cited clauses from the visit and promise. The bystander and the earlier save yielded zero records. |
| Teaching and use | The example measured four fold counts with strengths 3, 4, 3 and 0. After the inventor's recorded departure, the reader taught the two-fold procedure to the apprentice. Retrying the lesson made no second record. The apprentice reopened the save, traced the lesson to the notebook and used one reed to make one band. A second attempt with no reed failed. The adapter supplies material behavior and checks inventory. |
| Host selection and authority | All fourteen domains were individually selected and checked against another actor. A profile change invalidated the prior turn and hid disabled domains without erasing saved learning. An inventory account recorded the earlier balance of 12. After a transfer of 3, the ledger returned 9. |
| Boundaries | An inaccessible or expired intermediate, an excluded domain and an over-budget parent each blocked the linked-only record. Cycles terminated. Mutating a C# caller's arrays failed to change the captured domain profile, links or hosted result. |
| Compatibility | A previous starter wrote a legacy unlinked checkpoint. The new starter read and saved it, and the previous starter reopened and saved it. All preserved file SHA-256 `6914529321eed33954eb34ce0a7c8285dbfa005d661954e288d2d6e4a3588db9`. |

The old starter used for the comparison has SHA-256 `efde3f37ad436ac1cbcfc1c6a46139062077330a7764630a89ffa41382976292`. The private issue carries the new package digest and delivery evidence.

## Reproduce

With a .NET 10 SDK and Python installed, run from the repo root

```sh
dotnet build src/SocietySim.Cli -c Release
dotnet run --project tests/HostContract -c Release
python tests/check_rag_domains.py
python tools/build_starter.py new-starter.zip
python tests/check_starter.py new-starter.zip
python tests/check_rag_domains.py --starter new-starter.zip --previous-starter previous-sourced-starter.zip
```

The existing regression suite covered disabled modules, civic services, checkpoint errors, scoped context, factual and sourced dialogue, and the 384-resident handover ending at minute 1451. Its final checkpoint retained SHA-256 `fb5a70992299524b80a1e37a132aae2807d261a66caf5e134be6b7a0eda29514`. The 10,000-actor, 40,000-observation check read every exact account in 6 ms in this run. It measures the existing indexed read path. It is not a timing for whole-town linked search.

This evidence does not measure live model judgment, player-rated dialogue, or game-frame latency. The new domain scenarios used zero model calls. The [earlier model results](sourced-dialogue-v1/README.md) retain their original date, sample size and limitations.
