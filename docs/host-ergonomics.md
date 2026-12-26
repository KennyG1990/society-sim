# Host Ergonomics: Typed Delta Feed, Counterfactual Forking & Actor Inspector

Society Sim exposes three opt-in host ergonomics surfaces for UI adapters, planners and debugging tools without adding checkpoint bloat or per-step allocations when unused.

## Discovery & Capabilities

`modules` advertises `deltaFeed`, `forkSession` and `inspector` (each `version: 1`) in `capabilities`, alongside top-level `deltaFeedVersion`, `forkSessionVersion` and `inspectorVersion` fields and matching `sessionOperations` entries. Checkpoints written when delta feeds or forks are active remain byte-for-byte identical to sessions where they were never opened.

## 1. Typed Delta Feed

- `beginDeltaFeed` (`EngineSession.BeginDeltaFeed`): Opt-in bounded in-memory ring buffer (`capacity`: `16..65536`, default `4096`; optional `categories` filter; optional `kinds` filter; `includePrivate: false` by default). Calling again with identical normalized options is idempotent; changing options requires `endDeltaFeed` first.
- `pollDeltas` (`EngineSession.PollDeltas`): Cursor-paginated read (`sinceCursor`, `limit` `1..4096`, optional `categories`, `kinds`, `actorId`, `siteId`, `sinceTick`). Returns `nextCursor`, `oldestAvailableCursor`, `latestCursor`, `truncated`, `gapDetected` and `droppedBeforeCursor` when the ring overwrote unpolled cursors.
- `deltaFeedStatus` / `endDeltaFeed` (`EngineSession.DeltaFeedStatus`, `EngineSession.EndDeltaFeed`): Inspect cursor bounds and drop counts, or tear down the ring buffer immediately.
- **Privacy by default**: Private observations, private lessons, secret ballots (`castSecretBallot`), private chronicle entries (`visibility != "public"`) and unexposed deception records are omitted unless `includePrivate: true` is opted into. When `social` and `behavior` are active and subscribed (with `"social"` / `"socialExchange"`), co-located inter-actor exchanges emit sanitized `socialExchange` deltas (`category: "social"`, `kind: "socialExchange"`, `actorId`, `otherActorId`, `siteId`, `exchangeKind`: `"share" | "retract" | "greet" | "contest"`, `subjectId`, `tone`, with `eventId: null` and `referenceId: null`) without leaking `lie` flags, private motives, unexposed beliefs, or private affect impulses.

## 2. Counterfactual Session Forking

- `forkSession` (`EngineSession.OpenFork` / C# `EngineSession.Fork`): Deep-clones the current checkpoint image into an isolated, strictly in-memory ephemeral session guarded by resource budgets (`maxOperations`, `maxTickAdvance`, `maxMemoryBytes`, `readOnly`, max 8 concurrent open pipe forks).
- **Host isolation**: Forks never acquire `.lock` files, never accept `save`, `beginSave` or `saveStatus`, forbid nested forking (`forkSession`, `forkCall`, `forkStatus`, `closeFork`), and leave the live session and disk save completely untouched.
- `forkCall`, `forkStatus`, `closeFork`: Dispatch any non-fork CLI/pipe operation against an open fork ID, inspect live fork metadata (`snapshotSha256`, `operationsUsed`, `currentTick`), or dispose a fork (`Dispose()` in C#).

## 3. Actor Epistemic Inspector

- `inspectActor` (`EngineSession.InspectActor`): Single-call drilldown across all active modules (`identity`, `lifecycle`, `households`, `economy`, `behavior`, `commerce`, `skills`, `coalitions`, `network`, `affect`, `social`, `memory`, `chronicle`). Accepts optional `asOfTick`, `memoryLimit` (`0..512`, default `32`), `memoryOrderBy` (`"recent"` | `"weight"`), and `chronicleLimit` (`0..256`, default `32`).
- **`view: "world"`**: Rejects `observerId`. Returns public `identity`, `truth` (balance, lifecycle, household, physical custody, skills, personality, all speaker `deceptions` up to `asOfTick`, `memoryCount`), and `epistemic`.
- **`view: "actor"`**: Sets `truth` to `null`. With `observerId` omitted or equal to `actorId` (with [daily mood](affect.md), any `observerId` needs `asOfTick`), returns the actor's self perspective (`memories`, optional `routineSummaries` filtered to `lastTick <= asOfTick` when `setMemoryPolicy` is active, `beliefs`, `reports`, `affect`, self-authored `knownDeceptions`, actor-POV `chronicle`). With an external `observerId`, enforces strict recipient/listener visibility: private beliefs, private inbox reports and personal memories are empty, `routineSummaries` is omitted (`null`), shared relationships/groups are narrowed to `observerId`, `affect` filters causes through listener evidence visibility at `asOfTick`, `chronicle` queries `observerId`'s POV, and `knownDeceptions` reveals lies or false courier claims only at or after an exposure by `observerId` at `asOfTick`.
