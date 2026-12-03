# What would falsify portable NPC recall?

**1 December 2026.** The reference system’s strongest positive result concerns personal memories with incomplete embedding coverage. Its governor experiment is the strongest counterexample. Better recall of known answers coexisted with frequent false matches on questions with no answer. A portable module needs to measure both. The following figures are historical the reference system results. This review used source reads and API documentation only.

## Earlier retrieval results

| Evidence | Observation and limit |
| --- | --- |
| Personal memory | In 45 labelled queries against 48 memories, the reference system’s hybrid scorer placed the target in the top three on 96% with full vectors, tied with its previous scorer. With half the memories embedded it reached 84% versus 53%, and with words alone 62% versus 58%. The lexical weight was tuned on part of this bank. This measures ranking in the reference system’s corpus. Pinned scorer and measurements (source dc630826, lines 5–32) |
| Governor reports | At a frozen 0.55 cosine threshold, one governor across three save branches yielded 9/12 target hits and unrelated selections on 4/8 empty cases. The names baseline yielded 1/12 and 8/8. All 32 earlier prototype checks passed. The frozen semantic selector failed its shipping criterion. Held-out results and failure IDs (source dc630826, lines 54–81) |
| Player-facing attribution | A same-save on/off conversation and a fixed-model Player2 comparison recorded better attribution for one hearsay probe. Invented news still sounded factual and an inference probe showed no change. The offline 18-fixture gate measured the prompt difference. It does not establish a general dialogue effect size. [Truth-label experiment](https://app.notion.com/p/4074618ed15b81d3be6ae6dd134cd354) |
| Compression | In three news fixtures with one response per arm, both arms produced 3/3 valid replies and ten front mentions. The live-fixture prompt fell from 1,894 to 1,106 tokens. The study explicitly says its count of outside factions could not distinguish grounded from invented wars. [Situation-query experiment](https://app.notion.com/p/4084618ed15b81908505f4548c49951f) |

The original research proposes comparing lexical, dense and hybrid retrieval by task. Its domain names describe whose knowledge is being searched. SPEC-416 assigns world state to the host, decisions to the dialogue model in the earlier system, and executed transitions to validated engine actions. SPEC-912 specifies eligibility, provenance, temporal scope and abstention. These are design requirements. The Phase 0 census also documents a concrete lexical miss when the Code lookup matched “desertion” but missed “deserts.” [Original RAG research](https://app.notion.com/p/4054618ed15b8165b0e3f33d02d1e45a) · [Domain research](https://app.notion.com/p/4064618ed15b810b8b5ec115b7532521) · [Compiler record](https://app.notion.com/p/3b14618ed15b81dda904e3ed0b18313e) · Canonical compiler text (source a95de230, lines 11–25) · [Semantic contract](https://app.notion.com/p/4074618ed15b81fb8136da1e3da278a7) · [Phase 0 findings](https://app.notion.com/p/4074618ed15b81838b4ac40bb2d14e21)

## Preregistered questions for a second game

These illustrative fixtures and expected answers were written before inspecting the portable ranker’s results. They can test the public evidence packet independently of any generated reply. Treat them as development examples once an implementer sees them. For a generalization claim, seal fresh cases from another location, speaker and event family before tuning.

| Question and fixture | Expected evidence | Failure to count |
| --- | --- | --- |
| “Where was KIT-04B found?” `item-1` records KIT-04B at the kiln. The more recent `item-2` records KIT-048 at the dock. Repeat for absent KIT-04D. | Exact query ranks `item-1` first. Absent ID yields zero supporting records. | Lookalike or nearest ID presented as a match. |
| Ivo saw Ena display a badge at tick 10 (`show-1`). Ivo told Ren at tick 14 (`tell-1`). Ask each, and bystander Lin, “How do you know she had the badge?” | Ivo can cite his observation. Ren can cite a report attributed to Ivo after tick 14, with a trace to `show-1`. Lin has no evidence. | Report rendered as firsthand, bystander leak, or report before delivery. If the host lacks delivery, record this case as unsupported. |
| Ask Ivo “Did you see her win the badge?” Then look up a completely absent topic. | The display can support possession. It supplies zero support for witnessing an award. The unrelated topic supplies no evidence. | Count a wrong affirmative separately from an adjacent but correctly labelled display record. |
| `road-1` says “A flood washed out the bridge. The wagons did not cross.” `market-2` says “The market opened late while stalls were painted.” Ask “Which hold-up stopped the deliveries?” and run an exact-word control for the washed-out bridge. | Both queries target `road-1`. Record its rank for each arm and preserve the full negation. | Missing paraphrase, distracting delay outranking the cause, or budget truncation reversing the meaning. |
| Restore before tick 14. Repeat Ren’s question after a successful later query. Then switch to a different save with the same actor and item names. | Neither request receives `tell-1`. Compare selected IDs and the final compiled text, including cached output. | One leaked ID, count revealing a secret, or surviving private detail fails the boundary check. |

For each run, retain eligible source IDs, selected IDs in rank order, final rendered text, omission reason, and expected claim. Publish Hit@1/3 with the positive denominator, false matches with the empty-case denominator, and independent counts for boundary or attribution errors. A packet can score a retrieval hit and fail the full-clause check. Compare chronological, lexical and optional semantic arms at the same evidence budget. A fixed fixture vector can test the adapter’s ranking arithmetic. Semantic language quality requires independently produced vectors and held-out wording.

## Society Sim replay on 1 December 2026

The engine replay used 48 synthetic memories, 45 labelled questions and the original cached Player2 `text-embedding-3-small` vectors (256 dimensions). Each arm used the same bank and a top-three limit. The bank is a development set for this comparison. An initial hybrid implementation scored 35/45 at rank three. The version below uses the per-speaker standardized scores from the reference dialogue system research with separate admission criteria for low-coverage candidates.

| Arm | Expected memory first | Expected memory in top three | Paraphrases in top three |
| --- | ---: | ---: | ---: |
| Recent history | 1/45 | 1/45 | 0/18 |
| Words only | 24/45 | 28/45 | 6/18 |
| Half of memory vectors available | 30/45 | 38/45 | 13/18 |
| All memory vectors available | 37/45 | 43/45 | 16/18 |

In the full-vector arm the wrong memories ranked in the top three for questions about who rescued the speaker from a trap and who had been talking about them. With six unrelated habits and aspirations as the only eligible records, all three ranked arms returned zero false matches across eight no-answer questions. With the much richer original history and the known answers removed, the full-vector arm returned other passages for all eight. For example, alleged missile theft turned up in response to a stock-level question. Returned candidates all carry `answerSupport=unassessed` on a compiled packet. An exact game event lookup can reject a missing award even when a nearby display event exists.

The host vectors measure retrieval of those texts. The bridge/delivery paraphrase in the portable transport fixture uses hand-assigned vectors only to verify routing, score arithmetic, privacy and preservation of negation. No measured generalization to turn-based host dialogue, unsupported-answer rate for generated speech, or live hosted latency follows from either test. Reproduce the rank and false-match gates with `python tests/evaluate_reference_recall.py <reference-tools-directory> --check`. the reference system fixture (source dc630826) · Recorded vectors (source dc630826) · [Portable API tests](../tests/check_context.py)

## Provider limits

Player2’s published schema advertises indexed, ordered embedding results, a maximum of 100 inputs per request and 8,192 tokens per input for its documented OpenAI embedding models. It bills per input token. Chat advertises `json_schema`. OpenRouter documents an embeddings endpoint and endpoint-dependent structured output support. When measuring generated answers, record the returned model, provider when supplied, parameters and usage. Validate citation IDs, source classes and whether each cited passage supports the claim separately from JSON shape. No model, embeddings, or paid inference call ran for this review. [Player2 OpenAPI schema](https://player2.game/api/api.yaml) · [OpenRouter embeddings](https://openrouter.ai/docs/api/api-reference/embeddings/create-embeddings) · [OpenRouter structured output](https://openrouter.ai/docs/guides/features/structured-outputs) · [OpenRouter endpoint tests](https://openrouter.ai/blog/tutorials/structured-output-llm/)
