# #188 · Multi-Concern Help Arbitration

[Backlog Issue #188](https://github.com/KennyG1990/society-sim/issues/188) · [Help-Seeking Guide](../help-seeking.md)

## Outcome

Replace single-policy overwriting on `setHelpPolicy` with an opt-in multi-concern help arbitration system (`helpArbitrationVersion: 1`, `setHelpConcern`, `Mind.HelpConcerns`) so an actor can hold up to 16 independently revisioned help concerns spanning physiological needs, standalone missed commitments, and blocked work orders (without inventing synthetic physiological needs), arbitrate deterministically regardless of registration order, emit at most one listener-safe `HelpIntent`, and manage independent episode lifecycles, cooldowns, self-remedy checks, and contact revocations across checkpoint save/reopen.

## Contract and boundaries

- **Zero opt-out overhead and strict legacy compatibility:** `HelpVersion` stays `1`, `ExternalHelpVersion` stays `1`, `HelpIntent` retains its exact 8 public listener-safe fields (`actorId`, `episodeId`, `revision`, `recipient`, `reason`, `urgency`, `outcome`, `evidence`), and `Mind.HelpConcerns` is omitted via `WhenWritingNull` when unused. Per-actor exclusivity prevents mixing `setHelpPolicy` and `setHelpConcern` on the same actor.
- **Three clean subject modes:**
  1. Physiological need (`NeedId`, `Below`, optional linked `GoalId`)
  2. Standalone missed commitment (`GoalId` only; `NeedId == null`, `Below == null`)
  3. Blocked work order (`OrderId` only, optional `Blockers` filter; `NeedId == null`, `Below == null`, `GoalId == null`)
- **Registration-order-independent deterministic arbitration:** Candidates rank strictly by `Urgency` descending, `ListenerTrust` descending, `WaitDuration` descending, public `Reason` priority, and `ConcernId` ascending (`Ordinal`).
- **Epistemic and listener privacy boundaries:** Ephemeral `Look(m)` and `FindWork` evaluations on `HelpFor`/`ConsiderHelp`/`CheckRelief` never mutate actor sightings or leak hidden destinations, order IDs, concern IDs, or subjects into `HelpIntent`.
- **Tamper-resistant checkpoints & receipt idempotency:** Each `HelpConcernState` carries its own SHA-256 `Proof`, strictly sorted `ConcernId` invariant, unique `EpisodeId`s, valid `CooldownUntil` bounds, and at most one `"pending"` signal across the actor's concern array. Exact duplicate `RespondHelp` receipts are idempotent (`false`) and never resolve sibling concerns.

## Verification coverage

- `tests/HostContract/HelpArbitration.cs`: C# contract suite checking registration-order independence, decay/deadline urgency, independent resolution/acknowledgement/cooldowns across save/reopen, blocked-order maintenance unit without invented physiological need, missed-commitment animal self-remedy and external-contact revocation, duplicate receipt immunity, exclusivity/caps, defensive copying, and tamper rejection.
- `tests/check_help_arbitration.py`: Packaged starter CLI suite verifying all `#188` disproof controls end-to-end and wired into `tools/verifier-policy.json`.
