# Portable LLM Decision-Packet Contract (`decisionPacketVersion: 1`)

This specification defines the host-independent wire contract between **Society Sim** and an optional host-operated LLM or heuristic policy layer (**"system proposes, model disposes, engine validates"**). Society Sim never embeds model weights, network calls, or prompt-side game rules.

## Epistemic and authority boundaries

1. **Bounded legal candidate set:** The engine constructs every `DecisionCandidate` (`1 .. N`) from current deterministic behavior state (targets, stock availability, reachability, costs, duration, tags, and valid need effects).
2. **Evidence & disposition isolation:** `VisibleEvidence` contains only records visible to the queried `actorId` (witnessed observations, non-private attributed hearsay, and actor-held knowledge). Private records, hidden third-party deceptions, and secret ballots are excluded.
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

Output (`DecisionPacket`):

* `packetId` — single-turn handle bound to the live session (capacity `64`, cleared on `configure`).
* `world`, `actorId`, `tick`, `goalRevision` — exact world context and ambition revision.
* `legalMoves[]` — deterministic list of `{ choice, actionId, targetId, site, cost, duration, deterministicScore }` (`choice` starts at `1`).
* `visibleEvidence[]` — up to `maxEvidence` non-private evidence rows visible to `actorId`.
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
