# RAG domains for game hosts

**Contract v1 · 2 December 2026.** Society Sim maintains one retrieval service over a game's saved knowledge. Each game selects the domains it uses. A retrieved statement describes what a particular speaker may know or disclose at a particular time. The host owns perception, live inventory, physical actions and their outcomes. The LLM can express a recorded reason. It cannot create that reason. [Research taxonomy](https://github.com/KennyG1990/society-sim/blob/main/docs/research/retrieval/rag-types-for-games.md#2-rp-specific-rag-logics-definitions-and-comparisons) · [Owning issue](https://github.com/KennyG1990/society-sim/issues/3)

## Recall an exact episode

For enabled memory, retrieval and chronicle, pass `episodeId` to `compileContext`, `prepareReply.query` or `prepareDecision`. Use `listenerId` equal to the speaker for private recollection. An unspecified listener permits only public entries. Otherwise every participant must have witnessed a nonpublic entry. Private inspector reports never authorize disclosure.

The event domain returns the named entry and its recorded causes, never later effects. Each record has a `chronicleId` and each retained ancestor gives the immediate `causeOf`. This is a bounded path sample (eight hops, 128 inspected links, 32 entries before request limits). Hidden or missing roots return nothing. No lexical fallback or external embedding. To ask about delivery, supply the actual delivery entry. An acceptance alone cannot establish it.

## Guidance for a particular job or institution

Attach the same `practice` object to `learn` and to the question or decision that needs it. For example, `{"actionId":"carry","institutionId":"north"}` selects guidance for that procedure at that institution. Either ID can stand alone. Omitted fields must also be absent on the card. An unscoped search skips scoped guidance. Exact `readAccount` remains available to an authorized holder.

Use a fresh record ID for each edition and nonoverlapping `tick` and `untilTick` ranges. Overlapping accounts can disagree. Supply `knownTo` and `discloseTo` for access control. A scope describes applicability and never grants membership, skill, a legal move or permission. Explicit practice selection narrows the entire evidence set, including linked records and anchors.

## Optional hybrid ranking

For a hosted single-audience search, set `query.ranking` to `"rrf"` in `beginContext`. The default remains `"hybrid"`. Reciprocal rank fusion gives each supported lexical or vector rank a vote of `1/(60+rank)`. Ties prefer complete multi-term coverage, then the existing hybrid score. Exact selectors and lexical-only requests retain their existing behavior. No new provider request is required. Test transport is in-memory.

Run `dotnet run --project tests/HostContract -c Release` to compare the three rankings. The fixture uses nine answerable and three unanswerable queries, fixed artificial similarities, close IDs and a hidden distractor. It is a regression fixture tuned during development. It cannot establish performance on unseen questions or real embedding models.

## Domain sheet

| Research domain | API name | What the host supplies |
| --- | --- | --- |
| Memory | `memory` | Actual observations and registered witnesses through `observe`. |
| Role / persona | `persona` | Biography, preferences and the character's own priorities. |
| Faction | `faction` | Dated doctrine or institutional knowledge delivered to particular members. |
| Lore | `lore` | An accessible edition of a book, finding or setting reference. |
| World | `world` | Discovered or public facts about the wider setting. |
| Location | `location` | Local events, places and a resident's recorded reason for being there. |
| Relationship | `relationship` | Who owes whom, what was promised, or what changed a relationship. |
| Quest | `quest` | A task or contract, its participants and reported history. |
| Conversation | `conversation` | What was said and who heard it. The host supplies proximity or STT delivery. |
| Event / temporal | `event` | A dated change. Every domain enforces the speaker's knowledge time and card expiry. |
| Intelligence / secret | `intelligence` | A report with named knowers and an explicit disclosure policy. |
| Rules / mechanics | `rules` | An explanation of a rule. The owning subsystem adjudicates the action. |
| Inventory / state | `inventory` | Historical state receipts. Query the authoritative owner for current quantities. |
| Procedural knowledge | `skill` | A published or taught technique. The host checks capability, materials and actual use. This is an additional selectable domain from the project's discussion. |

## Implementation order and gates

1. **Exact cross-record comparisons.** Retrieve separate eligible records for multiple named serials and keep each identity attached to its own citation. Require coverage of all requested identifiers through ranking, budget and final selection. Missing, hidden or future identifiers must never produce a complete answer.
2. **A resident's reason.** Allow a host to link a recorded park visit to the promise, relationship and shift behind it. A question about the park must find its evidence from the initial question, without passing the answer IDs. Each linked record must independently satisfy actor, listener, time and enabled-domain checks. Rewind to before the promise and repeat. Another resident cannot use the first resident's history.
3. **Learned and preserved skills.** Show a notebook surviving its author's departure, a reader sharing a technique with a learner, a save/reopen, and a learner using the instruction in a host-validated task. Source attribution survives. Replayed teaching produces one learned record. Hidden or expired sources cannot teach, and a learner cannot grant wider disclosure of restricted material.
4. **Host selection and current state.** Advertise the domains in the module catalog. Accept an optional manifest allowlist and a narrower per-query list. Existing manifests and custom domain names stay supported. Demonstrate two host configurations, reconfiguration with the same save, and history versus an authoritative live balance or quantity. Run the same API from the framework-dependent starter.

## Contract boundaries

Use the existing actor IDs, knowledge cards, event records, session clock and checkpoint writer. Connections between records are supplied by the host and reveal eligible supporting material. They do not establish causation beyond what the individual records say. Expand at most two links deep and respect the requested result and prompt budgets. Retrieval during an ordinary simulation tick requires no LLM call.

## Wire it into a game

1. Run `dotnet SocietySim.Cli.dll modules`. The `retrieval` entry advertises `domainVersion: 1`, `practiceScopeVersion: 1`, `episodeRecallVersion: 1`, `groupAudienceVersion: 1`, `rankFusionVersion: 1`, `lessonLineageVersion: 1`, `reportFieldsVersion: 1`, the standard domain names and supported operations (`deliberation` also advertises `decisionPacketVersion: 1` and `decisionRetrievalVersion: 1`). Register the game's stable actors. Deliver witnessed events through `observe` and other accounts through `learn`.
2. Optionally set `retrievalDomains` in the host manifest. Omitting it permits standard and host-defined domain names. An empty array disables all retrieval domains. Reconfiguring the same world preserves saved records, discards pending dialogue turns and applies the new permissions immediately. Direct chronological `recall` is an independent operation of the memory module.
3. For a question, send its speaker, listener if applicable, and the game tick. Use `domains` to narrow the manifest selection. Use either `domains` or the original single `domain` filter. To leave some domains out instead, name them in `excludeDomains` (up to 64, without `domain` or `domains`). `["intelligence"]` leaves out the sentences the engine writes for social reports, along with sensor contacts and your own cards in that domain. `see`, `tell` and `socialStatus` go on as before. The `visibleContacts` of a [decision packet](decision-packet.md) aren't evidence, so set `maxContacts: 0` to leave them out. An engine that has `excludeDomains` advertises `reportFieldsVersion`. Set `linkDepth` to 1 or 2 to follow associated records. Its default is 0. Each card can supply up to eight distinct ordered links. A forward reference begins working when its target exists and the audience can access it. Cycles terminate. A private intermediate record cannot lead the listener to the next record.

   A game that writes its own sentences for social reports sets `reportFields: true`. Every social report among the evidence then also has a `report` with `predicate`, `value`, `confidence` and `hops`, plus `speaker` (who told them, from one hop on), `observer` (who it started with, from two hops on) and `text` (the host's own wording), each left out when there is none. A report heard directly from an announcement has neither `speaker` nor `observer`. The place is the `site` of the evidence. Once somebody tells it further, `observer` is that place. What the speaker once told this listener as a lie (`basis: "deception"`) has `hops: 0`. The subject, the tick and the place are fields of the evidence itself. All names are IDs. Only the returned evidence has these fields. The messages for a language model stay the same, and the fields don't count towards `maxBytes`.
4. Use `compileContext` to inspect the evidence and its links. Use `prepareReply`, `resolveReply` and, when requested, `confirmReply` for a cited line. The packet budget is measured in UTF-8 bytes. A supporting record reached only through a link needs its parent to fit. Queries with exact serials such as GLY-17 use literal matching. Multi-serial questions require all requested IDs to survive the evidence and reply budgets. When a question names one or more exact serials and no visible record covers them, retrieval returns no evidence (`outcome: "no-match"`) and drops pinned anchors as well so unrelated scene context cannot back an answer about an unknown serial. Whether the selected records answer the *question* still needs semantic review.
5. Send `teach` when a teaching interaction actually takes place. Both actors must be registered. The source must be visible and shareable at that tick. `lore` and `skill` produce `skill` reports. `rules` and `faction` stay in their original domains. The learner receives the source words as a report attributed to their teacher, with the source's expiry, disclosure restrictions and the same practice scope and a link to the preceding record. New lessons carry `lessonDepth` and `originId` through later teachers. The teacher is the immediate source. Repetitions from one origin are dependent reports. An origin is an identifier, never permission to read the source. A legacy lesson without this metadata remains unchanged and starts a new trace when passed on. **One-way save note:** once `teach` records a lesson with lineage metadata (`lessonDepth`, `originId`, `links`), the saved checkpoint cannot be opened by an older v6 engine without `lessonLineageVersion: 1` (it fails with `Invalid checkpoint content or encoding`), while saves without lessons remain openable by older engines. The host validates materials, prerequisites, time and success when the learner uses it.

For a settlement game that wants teaching and witnessed practice, a minimal manifest is

```json
{"version":1,"world":"workshop","provides":["actorIds","witnesses"],"enable":["memory","retrieval"],"retrievalDomains":["memory","lore","skill"]}
```

After registering `reader` and `apprentice`, send these JSON lines to the connected process. The third reply includes both the lesson and its public notebook.

```jsonl
{"id":1,"op":"learn","data":{"recordId":"notebook","domain":"lore","basis":"canon","source":"inventor","tick":8,"text":"Fold the reed strip 2 times.","public":true,"knownTo":[]}}
{"id":2,"op":"teach","data":{"lessonId":"reed-lesson","teacherId":"reader","learnerId":"apprentice","tick":11,"from":{"domain":"lore","id":"notebook"}}}
{"id":3,"op":"compileContext","data":{"actorId":"apprentice","asOfTick":12,"question":"How do I fold a reed strip?","domains":["skill","lore"],"linkDepth":1}}
```

Run `python domain_journey.py` in the extracted starter, or `python examples/modules/domain_journey.py` in a built checkout. The game adapter records Jo's promise and tests four folds against an authored material response. It reopens the save, checks the apprentice's account and spends the last reed on a band. An informed resident can cite the promise. A bystander at the same tick has no such account.

The [test observations and reproduction commands](https://github.com/KennyG1990/society-sim/blob/main/docs/evidence/rag-domains-v1.md) document the old and new behavior for all four gates.

## Compatibility and evidence

Existing manifests and unlinked checkpoints keep their previous wire format. Keep the old binary with its original save for rollback. A checkpoint containing new link fields requires a reader that understands them. The scoped regression runs the old and new binaries on the same legacy checkpoint and exact-comparison inputs.

From a built checkout, run `python tests/check_rag_domains.py`. Supply `--starter NEW.zip --previous-starter OLD.zip` to compare distributable builds using isolated saves. The tests exercise all fourteen domains, disclosure, missing evidence, exact comparisons, teaching, replay, a host-validated action and rewinding. The compiled prompt and scripted reply checks establish which facts a game can offer and cite. Live model phrasing, a specific game's perception hooks and autonomous discovery are separate measurements. [Verification record](https://github.com/KennyG1990/society-sim/issues/3)
