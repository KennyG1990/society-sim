# Compare semantic rank fusion against the existing hybrid

[Stage 5 of 6](https://github.com/KennyG1990/society-sim/issues/201) · [Contract v1](https://github.com/KennyG1990/society-sim/issues/203) · [Engineering evidence](https://github.com/KennyG1990/society-sim/issues/204)

## Outcome

Evaluate reciprocal rank fusion against lexical and current hybrid scoring on the same authorized inputs. Preserve exact identifiers, an absolute relevance floor, deterministic ties and empty answers. Use fixed local vectors and paraphrase fixtures. No paid or local model calls. Keep existing default unless measurements warrant a change.

## Acceptance

Report hit rate, reciprocal rank, abstentions, timings, dataset size and failures. Cover irrelevant and missing vectors, paraphrases, near identifiers and hidden distractors. Expose a bounded optional strategy only if it passes the safety and relevance cases. Synthetic vectors do not prove hosted embedding quality.
