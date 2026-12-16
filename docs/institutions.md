# Collective decisions

## Set a voting rule at formation

With an explicit mandate, a `support` vote may include `until` as an exclusive expiry tick. An expired supporter remains a member and counts toward the denominator. A new vote replaces the old term. A default-rule group rejects new timed votes. Previously stored default votes keep their legacy interpretation.

When social advertises `mandateVersion: 1`, attach a mandate to a founding event. The following group needs at least two supporters and at least two thirds of all members.

```json
{"actorId":"f","kind":"found","eventId":"begin","tick":1,"subject":"circle",
 "mandate":{"numerator":2,"denominator":3,"minSupport":2}}
```

The required count is the larger of minSupport and the share multiplied by membership rounded up. The numerator must be more than half the denominator and less than the denominator. The denominator is 3–10,000. MinSupport defaults to 1 and cannot exceed 100,000. Omit mandate for the legacy strict majority. Members can abstain. Self-votes are forbidden. Five members need four supporters under two thirds. Three members need two. A small group can have no possible winner.

Check `socialStatus.groups[].requiredSupport`, mandate and leader before attempting service. A mandate belongs to one group for its lifetime. Members may change their support or leave. Loss of office stops further spending by that actor. A departed voter can change the denominator too. An already paid service keeps its worker, benefit and original authority on reload. The same rule governs every participant. See [mutual aid](cooperation.md) for formation without a designated leader.

For autonomous formation see [mutual aid](cooperation.md). For a family or community supplied by the host, check `successionVersion` 1 on institutions. A host may attest a generational transition through `govern`. Every event has a new eventId, current tick and the same group.

1. A leader marks a member dependent. An adult owner in the group can `nominate` that dependent in other. Both need individual accounts in the same currency. One nomination per owner. Use `revokeEstate` with the same actors and nomination ID in reference to cancel.
2. After the leader records `mature`, the successor can `acceptEstate`, naming the owner in other and nomination eventId in reference. Maturity and the timing of the exit are host facts.
3. At the exit the host submits `settleEstate` with the owner as actorId, heir as other, nomination ID as reference and exact remaining personal balance as amount. Settle outstanding work, listings, custody and financial commitments first. Restore simulation execution for the predecessor. A scheduled workday assignment blocks retirement.
4. Cash and all wholly owned free lots transfer together, preserving lot IDs, condition and site. The old account closes, the actor retires from autonomous scheduling and loses membership and votes. The successor receives neither office nor private testimony. They can study accessible records in the ordinary way. A retry of the same settlement is inert.

Resolve outstanding promises in both directions and withdraw supplier mandates before settlement. Keep the scheduler active to advance the common clock. A former actor can no longer witness, report or teach. Historical retries remain safe. Restore checks the social exit, transfer receipt and any retired scheduler entry together.

This first succession contract handles one consenting heir and a host-attested life transition. It includes no automatic aging, division among heirs, probate or debt write-off.

Enable institutions, identity, social and economy. Supply the [social](social.md) membership and support events first. A dedicated empty account with no matching actor is required for the treasury. Open personal accounts under actor IDs. Use one monotonic event sequence across the active modules.

Send `govern` with actorId, group, eventId, tick and kind. Query `institutionStatus` with group and actorId for a member's view.

* A majority-backed leader can `charter` a group at site with account. Members `contribute` amount from their own funds and `volunteer` or `resign`. Ordinary transfers cannot spend the treasury.
* The leader can `serve` using site, service, worker ID in other, beneficiary ID in reference and wage in amount. An available volunteer can be paid once per tick. The adapter attests the delivered service. A police or fire reimbursement requires account to identify a closed dispatch with an actual witness event at that site and the named unit. Existing independent dispatch remains a separate provider.
* The recipient can `review` the service by reference. Name the incumbent in other to support them or omit other to withdraw. This uses the same group votes as membership. Decisions are host inputs, including whether a recipient is satisfied.
* A leader marks a member in other as `dependent` or `mature`. Dependents cannot volunteer. A member can `archive` their own shareable observation by reference. Another member can `study` the archive entry ID. This transfers an attributed report, never direct witness authority. An archive can outlive its author. Leaving and retirement revoke membership. A leader can `dissolve` an empty treasury.
* Retain providers for institution records. To revert, restore the previous complete paired generation. Group acts are validated simulation primitives. Hosts still supply events for lifecycle, school attendance, service completion and political participation.

## Paid instruction

Check for `instructionVersion: 1` on `institutions`. The adapter sends one `govern` event when both members actually attend. Never count a registration, an offer or a missed visit as attendance. If attendance is uncertain, reconcile the host record first. Ordinary `serve` continues to pay for a service without transferring knowledge.

```jsonl
{"id":1,"op":"govern","data":{"eventId":"lesson-12","kind":"instruct","tick":12,"group":"circle","actorId":"chair","other":"guide","reference":"apprentice","origin":"observation-7","site":"hub","service":"orientation","amount":4}}
{"id":2,"op":"socialStatus","data":{"actorId":"apprentice"}}
{"id":3,"op":"institutionStatus","data":{"actorId":"apprentice","group":"circle"}}
```

* `actorId` holds the mandate. `other` is an adult volunteer. `reference` names a different member who attends as learner. Use the chartered site, an ordinary service name and a positive wage. Both participants use their time slot. The group needs the full wage in its existing treasury.
* `origin` is the original observation ID in the teacher's reports. It may have reached them by contact, study or an earlier lesson. The teacher must still hold active, shareable evidence with fewer than four hops. A private, expired, locally withdrawn, unknown or already learned report cannot fund a lesson. The engine can only check corrections that reached the teacher.
* Enrolled actors must be together, free and on site. For two externally positioned people the adapter attests their presence and availability. A workday roster owns its own schedule. It cannot overlap instruction or be started retroactively over attendance. Scheduled decisions resume on the next tick. No host pathfinding or simulated school attendance is assumed.
* On success the teacher receives the wage and the learner gains an attributed report with its original observer, immediate speaker, parent receipt, source, expiry and reduced confidence. The group member's `lessons` shows that learner's copy. Other members learn nothing automatically. The report grants no witness capability or authority. A member who later volunteers can teach the same origin, even after the first observer leaves. A disagreement remains a belief that new evidence can change.
* Reuse the exact event for a lost reply. Even after reopen, the retry returns `applied: false` with no second payment. A conflicting payload is rejected. To roll back, pair the previous host with its manifest and pre-lesson save.

Run `python tests/check_instruction.py starter.zip` in the source checkout. It compares relevant information, equally paid unrelated information, and no lesson from the same checkpoint. The vocabulary is host data. Site availability is the existing decision rule used by this example. For paid multi-shift master–apprentice contracts with tool custody and schedule conflict checks across modules, enable opt-in `skills` ([skills-crews](skills-crews.md), `apprenticeshipVersion: 1`).

## Funded dispatch, secret ballots, multi-heir estates and adjudication

* **Multi-heir estates (`multiHeirEstateVersion: 1`):** `nominate` accepts `allocations: [{ heirId, shareBps, careForDependent? }]` summing to `10000` bps (`2..16` member heirs). Every heir accepts independently via `acceptEstate`, and `settleEstate` distributes exact integer cash shares, splits free `commerce` lots deterministically, and records guardian assignments in `institutionStatus.guardians`.
* **Funded civic dispatch (`fundedDispatchVersion: 1`):** Mandated leaders `appropriate` municipal funds (`service`, `amount`, `perCallCost`) via `govern`. When an appropriation exists for a site and service, `requestResponse` verifies and reserves funds before accepting a dispatch (`unfunded civic dispatch` fails atomically), and `serve` settles and reconciles spend.
* **Un-leakable secret ballots (`secretBallotVersion: 1`):** `openBallot`, `castSecretBallot`, and `closeBallot` run majority/supermajority votes where per-voter choices are stripped from history logs and checkpoints before save; only voter participation sets, total vote counts, and post-close tallies/winner are persisted (`institutionStatus.ballots`).
* **Admissible evidence adjudication & appeals (`adjudicationVersion: 1` on `law`):** `adjudicate`, `appeal`, and `caseStatus` validate that adverse rulings (`upheld`, `sanctioned`) cite at least one verified firsthand observation or `canon` record in `admissibleEvidenceIds`, while separating hearsay/testimony into `excludedHearsayIds` and rejecting deception or multi-hop rumors as proof.
* **Municipal utilities (`utilityVersion: 1`), public facilities (`facilityVersion: 1`) & market site zoning (`marketZoneVersion: 1`):** Mandated leaders `defineUtility`, log `recordOutage`, and dispatch paid volunteer repairs via `maintainUtility` honoring `GroupReserved`; manage staffed clinics/schools/halls (`openFacility`, `staffFacility`, `relieveFacility`, `enrollFacility`, `releaseFacility`, `serveFacility`, `missFacility` tracking `reliefNeeded`); and configure multi-concession market lease caps per site via `zoneMarket` and `unzoneMarket`.
