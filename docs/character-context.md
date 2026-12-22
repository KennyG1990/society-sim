# Give a character a memory it can speak from

A game tells Society Sim what happened, who witnessed it, when a character learned something and who may hear it. Society Sim selects eligible evidence and compiles messages for the game's dialogue provider. Enable `memory` and `retrieval` in the manifest. Run `python ask_character.py` in the extracted starter for a complete two-process example using one durable save. It needs the .NET 10 runtime. Recording events, keyword search and prompt assembly run without credentials.

## First conversation

After registering Ivo, Ren and Lin with `registerActor`, send these commands through the starter's `GameConnection`. The same operations are public methods on `SocietySim.Hosting.EngineSession`.

```python
game.call("observe", eventId="show-1", tick=10, witnesses=["ivo"],
          text="Ena displayed a brass badge.", kind="display", subject="ena")
game.call("learn", recordId="tell-1", domain="gossip", basis="reported", source="ivo",
          originId="show-1", tick=14, knownTo=["ren"], text="Ivo said Ena had a brass badge.")
packet = game.call("compileContext", actorId="ren", question="Who had the badge?", asOfTick=20)
```

Ren gets a report sourced to Ivo. Ivo can retrieve his observation. Lin gets an empty packet. The adapter records delivery of the report. `originId` is a provenance reference and grants no access to the original account. A display proves the badge was present. If the game wants a witnessed award, it can pass its own `kind="award"` and `subject="ena"` constraints. On these two records that query returns no award. The host must authenticate the actor and listener before exposing this trusted game-server API to a player.

Pass `packet["messages"]` to the host's configured conversation provider when dialogue is needed. An ordinary simulation tick never triggers a model request. The returned messages identify the speaker, question, tick and evidence. Game-specific persona, faction, relationship, quest or lore can be supplied through the same `learn` call. For example, to include a character's biography regardless of question wording, submit a persona card and add `anchors=[{"domain":"persona","id":"ivo-bio"}]` when compiling. Up to four anchors are still subject to time, audience, disclosure and message budgets. A host with scripted dialogue can use the structured evidence directly.

## Evidence contract

| Operation | Behavior |
| --- | --- |
| `learn` | Immutable card keyed by `recordId`. Supply domain, basis (`canon`, `reported` or `belief`), source, tick, text and explicit registered `knownTo` IDs. For public knowledge, set `public=true` and `knownTo=[]`. `memory` is reserved for first-hand observations. Exact replay is idempotent. Conflicting reuse fails. |
| `searchContext` | Ranked or chronological records with exact IDs, sources, source ticks, BM25 scores and available cosine scores. Local keyword operation. Always scopes to the current session, registered actor, tick and listener first. Search covers that actor's eligible history beyond the chronological recall limit. Optional `domain`, `recordId`, `site`, `kind` and `subject` restrict the search. Optional `order` (`"newest"` or `"oldest"`) bypasses lexical/vector ranking and orders filtered records by tick, ID and domain (`method` equals `"newest"` or `"oldest"`). Ordered queries ignore `ranking`, keep repeated identical records rather than collapsing duplicates, and count `linkDepth` expansions toward `limit`. Named serials such as KIT-04B retain exact identity when unordered. |
| `compileContext` | Produces two messages, selected evidence, search coverage, outcome and budget omissions. `limit` defaults to five ranked hits (1–32). `maxBytes` defaults to 4,096 (384–32,768) for the combined UTF-8 message contents. This excludes transport framing and provider tokenization. Keeps complete records. If the question and mandatory envelope exceed the budget, the request fails. |
| `beginContext` and `contextStatus` | Optional hosted embedding search and compilation. Begin captures an authorized query snapshot and returns a ticket. Poll until ready. One request per session at a time. Replacing the session or disabling retrieval invalidates its ticket. Confirm the game is still showing the same conversation and generation when applying an asynchronous result. |

`asOfTick` is the latest knowledge the speaker can use. For a report, its tick is when that person learned it. Optional `untilTick` on a knowledge card is an exclusive expiry. `discloseTo` on a card restricts listeners. When a restriction exists, an omitted listener fails closed; for internal reflection supply the speaker as listener. A normal observed account can be retold. Record a confidential source as a restricted card and keep sensitive text out of ordinary observation accounts. Host-supplied lore and beliefs remain labelled. Mapping who heard something or which text is canon is a host responsibility.

`outcome=evidence` means a record qualified for retrieval. `answerSupport=unassessed` means the text could still fail to answer the specific question. When the packet is empty, `answerSupport=none`; `outcome` distinguishes no match from evidence that did not fit. A chat response or retrieval score cannot change a balance, award an item, or attest that a rumor is true.

For factual dialogue, `prepareReply` and `resolveReply` validate one evidence choice or an explicit abstention. In `presentation="spoken"` mode, a proposed claim returns `needs-review`. Submit the supplied review messages to the hosted model and pass its verdict to `confirmReply`. Use the final text for speech and the separate citation for the journal. The [baseline-model contract and integration example](baseline-dialogue.md) covers both modes.

For questions spanning several accounts, the [sourced dialogue API](sourced-dialogue.md) preserves each account's citation and supports corrections and follow-ups. A direct `readAccount` needs no provider.

## Hosted semantic search

Set the chosen provider credential in the server environment. Society Sim uses a fixed HTTPS endpoint, one bounded batch, a twelve-second request deadline, and no automatic retry. There is no model to install or run on the player's computer.

| Provider | Host configuration |
| --- | --- |
| OpenRouter | `OPENROUTER_API_KEY`. The default embedding route is `nvidia/nemotron-3.5-embed-1b:free`. Override with `SOCIETYSIM_OPENROUTER_EMBED_MODEL` ending in `:free`. The free catalog can change. [Embedding API](https://openrouter.ai/docs/api/api-reference/embeddings/create-embeddings) |
| Player2 cloud | `PLAYER2_API_KEY` and `SOCIETYSIM_ALLOW_METERED_PLAYER2=1` for explicit opt-in to per-token charges. An integrating game can set its own `SOCIETYSIM_PLAYER2_GAME_KEY` for attribution. Uses the published HTTPS service and requests 256 dimensions. [Player2 API](https://player2.game/api/api.yaml) |

```python
from time import monotonic, sleep

query = dict(actorId="ren", listenerId="ivo", question="What did Ena bring?", asOfTick=20)
ticket = game.call("beginContext", provider="openrouter", query=query, maxDocuments=8)["ticket"]
deadline = monotonic() + 15
while monotonic() < deadline:
    receipt = game.call("contextStatus", ticket=ticket)
    if receipt["state"] == "ready":
        packet = receipt["packet"]
        break
    sleep(.02)  # In a game, poll on a later update.
else:
    packet = game.call("compileContext", **query)
```

The batch contains the question and at most `maxDocuments` distinct eligible, uncached texts (default eight, maximum 64). No inference runs in the recorder or save writer. Hidden sources are filtered before scoring, batching and prompt assembly. Explicit record IDs, serial lookups, chronological `order` queries and empty candidate sets skip the hosted call. On missing credentials, timeout, malformed data or provider rejection, the receipt carries a diagnostic and a lexical packet. Check `method`, `withVectors` and `eligible` to distinguish a remote result and its coverage. Cached vectors are scoped to the session, speaker/listener pair and returned model/dimensions. They are disposable and excluded from saves. A cold query may miss a paraphrase in a document outside the batch. A new session starts cold; old game saves retain their original meaning.

The engine uses BM25 across eligible accounts, cosine on comparable normalized vectors, and standardized scores when combining them. A match needs lexical evidence or sufficient absolute semantic similarity. Recency and stable source identity resolve ties. Relative semantic ranking alone cannot establish answerability. The optional `player2-desktop` provider sends its batch to the signed-in Player2 gateway at `127.0.0.1:4315/v1/embeddings`. It requires `SOCIETYSIM_ALLOW_METERED_PLAYER2=1`, sends no cloud bearer to loopback, and requires no locally installed inference model. The thresholds were exercised against Player2 vectors; comparable quality for other embedding models requires its own labelled evaluation.

Once the server has an authorized credential, run `python ask_character.py --provider openrouter` or `--provider player2` in the extracted starter. It prints the returned model, actual coverage and evidence IDs for the bridge question. It exits unsuccessfully on a lexical fallback or a top-three miss. Supplying `--provider` sends synthetic fixture text to that hosted service.

## Verification

From the repository, build the CLI and HostContract in Release, then run `python tests/check_context.py`, the HostContract executable, and `python tests/check_starter.py <archive>`. The package includes `ask_character.py`. To reproduce the archived-vector comparison from a pinned the reference system checkout, run `python tests/evaluate_reference_recall.py <the reference system-tools-directory>`. It reads two fixture files and never calls a model. The [research review](https://github.com/KennyG1990/society-sim/blob/main/docs/rag-validation-research.md) describes the independent challenges and original studies. [Implementation and evidence](https://github.com/KennyG1990/society-sim/issues/3)
