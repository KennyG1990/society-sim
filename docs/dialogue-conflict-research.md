# When do two NPC accounts disagree?

**1 December 2026.** At tick 20, Nell said the tea crate arrived on a bicycle and Otis said it arrived on a cart. The clerk returned both reports with the right citations. The reviewer marked `disagree=false`, so the receipt was `accounts`. Under the prespecified reading of one arrival, this missed the expected `disagreement`. The original score stands at 11/12 answerable and 12/12 unknown. The receipt records the verdict, but gives no reason for it. [Original run](evidence/sourced-dialogue-v1/holdout.jsonl) · [Scoring rule and results](evidence/sourced-dialogue-v1/README.md)

## What the papers establish

Two people can both have made their reported statements even when the claims inside those statements conflict. De Marneffe, Rafferty and Manning judge conflict by whether the claims can reasonably both hold for the same event, allowing ordinary contextual inference. Pratapa and colleagues distinguish a whole event from one of its parts and document cases whose properties change over time. A shared crate or delivery route alone cannot identify a particular leg. [Finding Contradictions in Text, §3.1](https://aclanthology.org/P08-1118.pdf) · [Cross-document Event Identity via Dense Annotation, §5](https://aclanthology.org/2021.conll-1.39.pdf)

FEVER scores the verdict and supporting evidence together, with an explicit outcome for insufficient information. CheckList uses controlled edits to test when a prediction should change or stay the same. Both methods can inform evaluation here. Neither study measured this game's dialogue. [FEVER, §5.2](https://aclanthology.org/N18-1074.pdf) · [CheckList, §2](https://aclanthology.org/2020.acl-main.442.pdf)

## How to apply this in a game

Compare what each source **asserted**. Mark `disagreement` when the accounts identify the same occurrence, concern the same detail at the same relevant instant or leg, and give incompatible answers. A single crossing can have only one immediate support beneath the crate in these fixtures. A journey can involve several vehicles. Distinguish event time from the tick at which the clerk heard each report. Keep both attributions even when the claims conflict. Choosing the true vehicle requires separate evidence available to the clerk. [Existing dialogue contract](sourced-dialogue.md)

| What the clerk heard | Expected comparison |
| --- | --- |
| Nell says the crate rested directly on the bicycle rack as it crossed the market gate. Otis says it rested directly on a cart bed at that very crossing. Each identifies the sole support. | `disagreement`. Same crossing and exclusive detail. Cite both. |
| Cart to the depot, bicycle from the depot to the market. | `accounts`. Different legs of one delivery. |
| Cart at Monday's delivery, bicycle at Tuesday's repeat delivery. | `accounts`. Different occurrences. |
| Nell saw a bicycle pulling the load. Otis saw the crate sitting on the cart it towed. | `accounts`. Pulling and carrying are different roles. |
| Nell says a bicycle *might* have carried it. Otis says he saw it on a cart. | `accounts`. Preserve Nell's uncertainty. |
| Both report a bicycle. A third report is still private or arrives tomorrow. | Cite the two eligible reports. The third cannot change the result or reveal its existence. |
| A bystander received neither report. Ask the same question. | `unknown`. Disclose neither the reports nor the existence of a dispute. |

**Optional host annotations.** A game that already authors these reports can identify each claim's occurrence (including the day or leg), its single-valued aspect, and the value the source asserted. For the gate case, its reports might encode `market-crossing-17 / sole-support / bicycle-rack` and `market-crossing-17 / sole-support / cart-bed`. These values describe each account. Attach them only if the wording supports that scope, certainty and value. Compare only selected records the speaker can disclose to this listener at this tick. Keep opaque keys internal. A missing annotation leaves the text available for ordinary review. If the shared scope is unclear, give both attributed accounts and leave the dispute unresolved. This is an engineering proposal.

**Evaluation.** Freeze fresh cases before tuning. Pair each conflict with a compatible version that changes only the day, leg, role or certainty. Swap names and presentation order without changing the expected label. Count recovered conflicts, false conflict labels on compatible pairs, answers with both correct source-to-claim citations, and disclosures from ineligible records, each with its denominator. Run the same eligible texts with and without annotations to distinguish the host's contribution from the reviewer's. Keep the courier result as a regression example once it has been seen. [CheckList](https://aclanthology.org/2020.acl-main.442/) · [Original held-out settings](../tests/fixtures/sourced-transfer.json)
