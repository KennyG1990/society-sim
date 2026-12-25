# Portable LLM Decision-Packet Contract (`decisionPacketVersion: 1`, `decisionRetrievalVersion: 1`)

This specification defines the host-independent wire contract between **Society Sim** and an optional host-operated LLM or heuristic policy layer (**"system proposes, model disposes, engine validates"**). Society Sim never embeds model weights, network calls, or prompt-side game rules.

## Epistemic and authority boundaries

1. **Bounded legal candidate set:** The engine constructs every `DecisionCandidate` (`1 .. N`) from current deterministic behavior state (targets, stock availability, reachability, costs, duration, tags, and valid need effects).
2. **Evidence & disposition isolation:** `VisibleEvidence` contains only records visible to the queried `actorId` (witnessed observations, non-private attributed hearsay, and actor-held knowledge). Restricted accounts require the corresponding listener. Hidden third-party deceptions and secret ballots are excluded.
3. **Advisory selection only:** The external model can only pick a candidate index (`1 .. N`) or abstain (`0`). It can never mint actors, items, currency, witness attestations, locations, or actions absent from `LegalMoves`.
4. **Atomic fail-closed validation:** Invalid JSON, unknown fields, non-integer `choice`, out-of-range indices (`< 0` or `> N`), stale ticks (when the simulation clock advanced between prepare and resolve), departed/deceased actors, or conflicting responses on the same `PacketId` throw atomically with zero world state mutation.

## Operations

### `prepareDecision` (`deliberation`)

Input (`DecisionRequest`):

```json
{
  "actorId": "a1",
  "tick": 0,
  "maxCandidates": 8,
  "maxEvidence": 5,
  "listenerId": null,
  "maxContacts": 16
}
```

Optional `question` requests the same lexical retrieval as `compileContext`. Without it (`question`, `practice`, and `episodeId` omitted), the engine derives search terms from current commitments, ambition and legal moves, placing relevant rows first and filling any remaining `maxEvidence` slots with the newest visible evidence; those derived search terms never consume `maxBytes`. Set `maxEvidence: 0` to omit evidence. `domains` narrows the enabled domains, `excludeDomains` leaves some out, and `reportFields: true` gives social reports their separate fields, all as described in [RAG domains](rag-domains.md). `maxBytes` (384–32768, default 4096) budgets the shared context messages, including complete evidence records. The host budgets the legal menu, tool schema and response separately.

Use `listenerId` set to the actor for private recall. For a shared reply use the intended primary listener and up to 15 distinct `additionalListeners` on both calls. Only identical accounts disclosable to all survive. Pair conversation snapshots and affect snapshots are omitted for groups. Hosted group searches use local ranking. A packet is private advisory input. Compile speech separately for the actual listeners. Re-prepare if the live menu or evidence changes before first resolution. A changed actor binding, commitment or action definition also invalidates a pending decision. The same response on an already resolved packet still returns its original receipt.

Output (`DecisionPacket`):

* `packetId` — single-turn handle bound to the live session (capacity `64`, cleared on `configure`).
* `world`, `actorId`, `tick`, `goalRevision` — exact world context and ambition revision.
* `legalMoves[]` — deterministic list of `{ choice, actionId, targetId, site, cost, duration, deterministicScore }` (`choice` starts at `1`). The score is the one autonomy uses, before experience: need relief by what is missing now, less cost and travel. A move that wouldn't be possible on arrival isn't listed.
* `visibleEvidence[]` — up to `maxEvidence` audience-filtered evidence rows. `practice` and `episodeId` select guidance and causal episodes as described in [RAG domains](rag-domains.md). Turning retrieval off excludes learned cards. Direct memory and social observations can still be available through their own modules.
* `personality` — actor's `Disposition` when `social` is enabled, otherwise `null`.
* `affect` — audience-scoped `AffectSnapshot` (`stress`, `grief`, `resentment`, `morale`, `mood`, `visibleCauses`) when `affect` is enabled, otherwise `null`.
* `visibleContacts[]`, `omittedContacts` — when `sensors` is enabled, up to `maxContacts` (`0..128`, default `16`) best-ranked live affiliation sensor tracks visible to the audience (`actorId` / `listenerId`), plus the count of excluded live tracks; both are `null` / omitted when `sensors` is disabled.
* `responseSchema` — JSON Schema string enforcing exact `choice` integer and optional short `reason` (`<= 256` chars), with `additionalProperties: false`.

```json
{
  "type": "object",
  "additionalProperties": false,
  "required": ["choice"],
  "properties": {
    "choice": { "type": "integer" },
    "reason": { "type": "string", "maxLength": 256 }
  }
}
```

### `resolveDecision` (`deliberation`)

Input (`DecisionProposal`):

```json
{
  "packetId": "<packetId>",
  "response": "{\"choice\":1,\"reason\":\"Rest before next shift.\"}"
}
```

Outcomes (`DecisionReceipt`):

* `choice == 0` -> `{"packetId": "...", "status": "abstained", "reason": "..."}`
* `choice in 1..N` -> `{"packetId": "...", "status": "accepted", "selected": <DecisionCandidate>, "reason": "..."}`
* Re-submitting the identical `response` string for the same `packetId` returns the original receipt idempotently. Any different `response` for the same `packetId` fails atomically.
* Submitting the chosen `actionId` / execution step still goes through the engine's ordinary physical/tick/custody validation when executed.

### Carry out an accepted choice

`resolveDecision` records the choice and starts nothing. The actor goes on with what its needs and duties say. To have it act on the choice, use a [commitment](commitments.md) with an `importance` that beats the needs it should beat.

- **Don't commit to the chosen `actionId` itself.** A commitment takes its action and target out of the actor's ordinary planning and out of later `prepareDecision` menus, even when it's over or revoked. The actor would never be offered that move again.
- **Define a second action for it,** for example `play-wish` next to `play`, with the same duration, cost and effects, and map the accepted move to that one.
- **Give each actor one standing commitment per second action,** with a `period`, and revoke it right away. That keeps the second action off the menu. To carry out a choice, send the next revision with `active` true. Afterwards revoke it again. It counts once per `period`.
- `setAmbition` with `suggestAction` is not a substitute. It is weighed by how much of its need is missing, so a full need ignores the suggestion, and a nearly full one usually loses to any other.
- **An actor holds 32 commitments, so don't make a new one per choice.** In a full list, a revoked one [makes room for a new one](commitments.md#a-full-list). Then the actor may choose that second action by itself, and the next revision fails until you start again at revision 1. A revision can change `importance`, `urgency`, `estimatedCost`, `interruptible` and `active`, but never the action, `targetId`, `family` or window. Leave out `targetId` if any place will do. Otherwise you need one standing commitment per place.
