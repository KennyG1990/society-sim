# Map game actors to Society Sim

Give each individual a stable identity within one saved world. The host chooses the vocabulary. Two members of the same species can belong to different groups, have different experiences and participate in different simulation systems.

| Field | Meaning | Example |
| --- | --- | --- |
| `hostKey` | Persistent identity of this individual in the game's save. A generated spawn needs a saved key or generation number. Display names, species, scene handles and recycled entity slots can collide. | `reserve/spawn/41` |
| `actorId` | Stable key used by Society Sim operations. Both keys belong to this individual for the lifetime of the binding. | `field-41` |
| `kind` | The host's classification. A transformation can change it while the individual retains its history. | `grazer` |
| `roles`, `affiliations`, `tags` | Independent lists for what it does, which groups it belongs to, and additional host descriptions. All accept host-defined strings. | `trail carrier`, `valley herd`, `tame` |
| `capabilities` | Supported operations this individual may participate in while identity is enabled. The host selects them explicitly. | `witness`, `paidWork` |
| `displayName` | Optional single-line human-readable label (1–256 chars, no control or line-separator characters; `displayNameVersion: 1`). Updating only `displayName` does **not** raise `revision`, so active help contacts and offers referencing `identityRevision` remain valid. | `North Scout` |

## Bind and look up an individual

A manifest with `{"version":1,"world":"reserve","provides":["actorIds"],"enable":["identity"]}` is sufficient to bind and resolve identities. Invoke these requests on the same session. Each line is one command.

```jsonl
{"id":1,"op":"bindActor","data":{"hostKey":"reserve/spawn/41","actorId":"field-41","kind":"grazer","roles":["trail carrier"],"affiliations":["valley herd"],"tags":["tame"],"capabilities":["witness","paidWork"]}}
{"id":2,"op":"resolveActor","data":{"hostKey":"reserve/spawn/41"}}
{"id":3,"op":"bindActor","data":{"hostKey":"reserve/spawn/41","actorId":"field-41","kind":"grazer","roles":["trail carrier"],"affiliations":["north herd"],"tags":["tame"],"capabilities":["witness","paidWork"],"expectedRevision":1}}
{"id":4,"op":"resolveActor","data":{"actorId":"field-41"}}
```

A new binding starts at revision 1. A lookup accepts either key and returns `found` plus the identity when present. An update is a full replacement of the descriptor. Supply the revision you read and repeat the lists you want to retain (including `displayName` if set). An omitted list becomes empty and an omitted `displayName` clears it. Updating only `displayName` leaves `revision` unchanged so existing contracts bound to `identityRevision` stay active; stale or ambiguous display names (duplicates in one dialogue packet or names matching another actor's `actorId`) are refused for speaker attribution and fall back to `actorId`. The engine rejects key reassignment and stale edits. Replaying the latest accepted request returns `applied: false`. Roles, affiliations, tags and capabilities are case-sensitive sets. In-process hosts use `EngineSession.BindActor` and `ResolveActor`.

With `householdVersion: 1`, `identity` also provides `recordHousehold` and `householdStatus` (`form`, `join`, `leave`, `relocate`, `coverCare`, `releaseCare`, `missCare`, `dissolve`) to group bound individuals into households with bounded cross-household care coverage and non-overlapping caregiver shifts across save/reopen.

## How identity affects behavior

| Capability | Engine checks | Host or module still supplies |
| --- | --- | --- |
| `witness` | Permits an actor in a direct observation's witness list. With both memory and workday enabled, permits personal meal observations. A mixed invalid witness list is rejected before anyone receives the event. | The host determines who actually perceived an event. Recall reads that actor's experiences. |
| `paidWork` | Permits inclusion in a workday worker roster. | The workday defines the job, route, goods, schedule and account receiving pay. |
| `shopMeals` | Permits inclusion in a workday meal schedule. | The workday defines when to buy, the account, the shop and the good. |

A description such as `intangible` can be useful to the host's collision system. The identity module stores it. New movement, feeding, hunting, supernatural powers, combat or faction relations need a host implementation or an engine module with rules for that behavior. Even a host-designated witness only receives a direct event when the adapter includes it. Administrative lookups reveal the host's classification. A character's knowledge about someone else's allegiance needs its own witnessed or attributed evidence.

## Scene changes, saves and existing worlds

Resolve the saved host key when an individual reappears after scene unload. Give a genuinely new individual its own key even if the game recycled a handle. Save the simulation alongside the corresponding host save and resume the pair. Loading an earlier slot restores the identity, affiliations and memories recorded at that point. Disabling the module retains its records for later reactivation.

Existing adapters can keep their current module selections. To adopt identity in a world with an existing workday roster, configure the session with identity on and workday temporarily off, bind existing worker and buyer IDs with the relevant capabilities, then re-enable workday. The engine validates the roster on reactivation. Revoking a capability required by an active roster fails. Keep a copy of the prior slot for older engine builds before saving new identity data.

## Run a headless example

Run `python actor_identity.py` in the extracted starter or `python examples/modules/actor_identity.py` in the built source checkout. One grazer records a bell and changes herds. Another delivers goods to a real shelf for pay directed to its keeper. An apparition is present in the same world. Inspect the returned actors, account, stock and personal evidence after reload. A real adapter must provide persistent individual IDs and observations from its host.

[Workday API](portable-workday.md) · [Engineering record](https://github.com/KennyG1990/society-sim/issues/2)
