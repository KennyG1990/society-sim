# Causal Chronicle & Epistemic POV Explain API

The opt-in `chronicle` module (`chronicleVersion: 1`) records a bounded acyclic causal graph of salient simulation events and answers `"Why did this happen?"` under two strict epistemic modes: `world` (omniscient scenario truth) and `actor` (restricted strictly to what that actor observed, heard through active non-retracted hearsay, exposed, or learned from public notices).

## Prerequisites and Pay-For-What-You-Enable

- `chronicle` has zero required module dependencies and zero required host providers.
- Worlds that do not enable `chronicle` never pay chronicle indexing cost or emit `"chronicle"` in checkpoints.
- When `identity` is enabled, every ID in `actors` and `witnesses` must already be bound via `bindActor`. When `identity` is disabled and `memory` is enabled, `witnesses` must be registered via `registerActor`.
- Disabling `chronicle` via `configure` preserves recorded chronicle entries cleanly in the checkpoint until re-enabled, and `OpenVerified` still validates stored causal integrity on restore.

## Operations

| Operation | Request Fields (`data`) | Effect |
| --- | --- | --- |
| `recordChronicle` | `entryId`, `tick`, `kind`, `salience` (`1`–`100`), `summary` (`<= 512` chars), optional `site`, `actors[]`, `causeIds[]`, `evidenceIds[]`, `witnesses[]`, `visibility` (`"witnessed"` or `"public"`) | Records an immutable chronicle node (`applied: true`). Exact idempotent replay returns `applied: false`; conflicting content raises an error. All `causeIds` must already exist with `parent.Tick <= child.Tick`. |
| `explainChronicle` | `entryId`, optional `view` (`"world"` or `"actor"`), `actorId`, `asOfTick`, `maxDepth` (`0`–`64`, default `16`) | Traces causal ancestry backward from `entryId`. Returns `{ found, view, rootEntryId, nodes, edges }`. |
| `chronicleStatus` | optional `view`, `actorId`, `asOfTick`, `site`, `kind`, `involvingActor`, `minSalience`, `sinceTick`, `untilTick`, `limit` (`1`–`256`, default `64`) | Queries matching chronicle entries ordered by `(tick, entryId)` and returns `{ view, totalEntries, entries }`. `totalEntries` counts all of them; if there are more than `limit`, the latest are shown. |

Without `asOfTick`, both answer for now: the latest tick at which anything has happened in the session. A report that ends later still counts then. Taught lessons count. Other knowledge cards don't, because they can say what will only be known later.

## Telling an entry

With `chronicleTellVersion: 1`, whoever knows an entry can tell it. Name the entry as the `reference` of a [`tell`](social.md):

```jsonl
{"id":1,"op":"recordChronicle","data":{"entryId":"fire","tick":3,"kind":"fire","salience":80,"summary":"The mill burned down.","witnesses":["ann"]}}
{"id":2,"op":"recordSocial","data":{"eventId":"t1","tick":4,"actorId":"ann","kind":"tell","other":"bob","reference":"fire"}}
{"id":3,"op":"chronicleStatus","data":{"view":"actor","actorId":"bob"}}
```

From tick 4 on, Bob sees the entry with `basis: "hearsay"`, and can tell it in the same way.

- **If the speaker has a report about it,** one that's named in `evidenceIds` or that somebody has told them, that report is passed on, with its observer, end and number of relays. If they can't pass on any of them, the call is refused and says why. So a private report keeps the entry from being told, too.
- **If they have none but were there,** or have [exposed](social.md) a lie that the entry is about, they tell it as their own account. The listener gets a report whose `origin` is the ID of the `tell`, with the entry in `subject` and `entryId`, `chronicle` as `predicate`, the entry's `kind` as `value`, and the `summary` as `text`. A `summary` of several lines is left out. The account has no end and can't be withdrawn. If the listener already knows the entry, nothing changes and `applied` is false.
- **An entry the speaker doesn't know of** is refused with the same sentence as one that isn't there.
- **A public entry** that they only know because it's public can't be told. Everybody can see it already.
- If a report has the same ID as an entry, `tell` means the report.

People who [talk to each other](social.md) by themselves pass on such reports as well. A save with a told entry can't be opened by an engine without `chronicleTellVersion`.

## Epistemic Isolation Rules (`view: "actor"`)

1. **Zero omniscient oracle:** If `entryId` does not exist OR is not visible to `actorId` at `asOfTick`, `explainChronicle` returns `found: false` with empty `nodes` and `edges` — indistinguishable from an unknown ID. `chronicleStatus` sets `totalEntries` strictly to the count of visible matching entries.
2. **Visible basis hierarchy:** An entry is visible at `tick <= asOfTick` if:
   - `actorId` is listed in `witnesses`, OR any cited `evidenceIds` (or `entryId`) is witnessed firsthand (`memory.observe`, `social` observation/expose) -> `basis: "witnessed"`;
   - Else any cited `evidenceIds` (or `entryId`) is active, unexpired, non-retracted hearsay (`social` `tell` / `reading`) -> `basis: "hearsay"`;
   - Else `visibility == "public"` -> `basis: "public"`.
3. **No transitive leaks across hidden causes:** If an actor knows `C` (caused by hidden `B`, which was caused by known `A`), `explainChronicle` on `C` stops at `C` (`causeIds: []`) and never hops across invisible `B` to reveal the link from `A`.
4. **Deception isolation & stripping:** Under `view: "actor"`, `witnesses` and `visibility` are omitted (`null`), `evidenceIds` includes only evidence known to that actor, and an unexposed `SocialDeception` lie never grants hearsay visibility to its deceived listener or bystander; only the lie's speaker (and an accuser who has exposed it by `asOfTick`) sees cited deception proof as `"witnessed"`.

## `br2` Epoch Compaction Protection

Under `checkpointEncoding: "br2"`, every observation ID matching a chronicle entry's `evidenceIds` or `entryId` (whether `chronicle` is active or parked) is pinned alongside `law` citations so epoch compaction never folds away chronicle-referenced evidence.
