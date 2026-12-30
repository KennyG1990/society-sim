# Autonomous mutual aid

Each `setCooperation` policy may include a [voting rule](institutions.md) under `mandate`. Use identical terms across willing, available participants. Unspecified terms mean strict majority. Differing terms return `procedureConflict` without electing, charging or transferring. Existing meetings first remove unavailable members and those who declined the original terms. To proceed, participants must submit compatible policy revisions or decline. The rule is fixed when the group first forms. Replacing individual policies cannot rewrite it. A proposal with insufficient support returns `noMandate`. Abstentions count toward membership.

Enable `cooperation`, `institutions`, `social`, `identity`, `economy` and `behavior` with actorIds, opportunities, actionOutcomes, accountIds and openingBalances. Start a [habitat](autonomy.md) with enrolled actors and personal accounts matching actor IDs. Define a need that the simulation can legitimately transfer between actors, such as stored charge. Never designate an emotion or physical health as a transferable resource. Each participant explicitly opts in.

```jsonl
{"id":1,"op":"setCooperation","data":{"actorId":"a","needId":"charge","revision":1,"initiative":40,"trustFloor":35,"maxContribution":3,"reserve":2,"maxShare":12,"fee":4}}
{"id":2,"op":"cooperationStatus","data":{"actorId":"a"}}
```

One current policy per actor. Use consecutive revisions, active=false to opt out. Initiative 0–100 sets willingness to lead, zero declines. The trust floor 0–100 limits support and participation. MaxContribution caps a pledge per service. Reserve protects personal cash. MaxShare caps surplus units offered in a shift at the quoted fee. Use zero for both to decline work. An identical retry is inert.

A successful decision emits `shared` for the recipient. Query cooperationStatus for the worker, vote and settlement. The worker reassesses its own needs by the next tick.

When a service falls short, the recipient withholds support from that leader while the shortage persists. A new policy resets this preference. A successful service leaves a dissenter free to keep supporting someone else. Membership and office are refreshed at meetings. A suspended module performs no transfers.

Advance the normal scheduler. A shortage unresolved on two separate decisions at the same place may call a meeting. Up to 32 people may occupy the local contact window. Larger gatherings decline to organize here. At least three available, consenting, simulation-controlled participants need compatible accounts and the same transferable need. Each voter considers initiative and directed relationships. The agreed threshold counts abstaining members. No one can vote for themselves. The same site, currency and need identify a continuing group. Meetings update the roster and mandate.

The group can exist without funds. A shift requires a trusted worker, real surplus beyond [the worker's own threshold](judgment.md) and contributions covering the entire fee. The worker may serve once per tick. A transfer raises the recipient by exactly the amount the worker loses. Members pay the worker through a dedicated treasury. An incomplete benefit can withdraw support. The recipient reports the last meeting, votes, payments and receipt through cooperationStatus. Check the resulting group through socialStatus and institutionStatus. Managed votes and spending cannot be scripted through govern or recordSocial. The adapter remains responsible for consent, economic rights and mapping the resource to its world. This module simulates instantaneous sharing and never fabricates a physical game action.
