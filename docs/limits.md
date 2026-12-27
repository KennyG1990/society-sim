# See how full a world is

A world can only hold so many places, orders, agreements and so on. Some of these limits are only reached after months of play. `limitStatus` shows how full each one is, so a host can see it coming.

```json
{"id":7,"op":"limitStatus"}
```

In C# it's `ReadLimits()`. Every module that is on lists its limits, always in the same order:

```json
{"limits":[
  {"limit":"exits","used":61,"allowed":64,"owner":"site","ownerId":"market"},
  {"limit":"orders","used":3120,"allowed":4096,"setting":"retainSettledOrders","settingOn":false}
]}
```

| Field | Meaning |
| --- | --- |
| `limit` | The name of the limit. The refused call gives the same name. |
| `used` | The places that are taken now. What the engine drops by itself to make room doesn't count. |
| `allowed` | The number of places. |
| `owner`, `ownerId` | For a limit per site, actor and so on: what it's for, and the ID of the fullest one. If several are equally full, it's the first by ID. While there are none, `ownerId` is left out. |
| `ownerPart` | The skill, for `skillTalentUpdates`. |
| `setting`, `settingOn` | The [compaction setting](checkpoint-encoding.md#epoch-compaction-rules-br2) that keeps this limit from filling up, and whether it's on in this session. |

- **Reading changes nothing**, and saves stay the same. It looks through the lists of the world, so ask now and then and not in every tick.
- **An entry that ends usually makes room from the next tick on.** Until then it still counts. `used` is as of the last tick that the module has seen. A call for a later tick can therefore succeed although the limit still showed full.
- **The engine never warns by itself.** Your game decides when to look and whom to tell.

## When a limit is reached

The call is refused, changes nothing, and names the limit, its owner and the number:

- `The limit 'exits' of site 'market' is reached: 64.`
- `The limit 'skillTalentUpdates' of actor 'ada' ('smithing') is reached: 256.`
- `The limit 'orders' is reached: 4096. Set compaction.retainSettledOrders below 4096 to go on.`

The last sentence only appears when a setting would help and is off. To turn it on, save the world, close it and open it with the new manifest. The settings only work with `checkpointEncoding` `br2`. An existing world in another format can [change to it](checkpoint-encoding.md#migrate-a-copy), best tried on a copy first.

## All limits

"Nothing" means that a place stays taken for the life of the world.

| Limit | Allowed | What makes room |
| --- | --- | --- |
| **Identity** | | |
| `traitDefinitions` | 256 | Remove an unassigned trait with `removeTrait`. |
| `traitCategories` | 64 | Remove the last trait in a category. |
| `traitExclusions` | 2,048 | Remove either trait in the pair. |
| `actorTraits` | 16 per actor | Replace the actor's traits with `setTraits` or `drawTraits`. |
| **Behavior** | | |
| `needDefinitions` | 1,024 | Nothing. |
| `resourceDefinitions` | 1,024 | Nothing. |
| `actionDefinitions` | 1,024 | Nothing. A new version of an action takes no new place. |
| `needs` | 32 per actor | Nothing. |
| `needDeltas` | 65,536 | `retainNeedDeltas`. While it's on, 1,065,536 are allowed, and only those of one tick have to fit. |
| `actors` | 100,000 | Nothing. Retired actors count too. |
| `sites` | 2,048 | Retire a site. |
| `exits` | 64 per site | Disconnect one, or retire the site that it leads to. |
| `attachedTargets` | 256 per site | Detach one. |
| `siteTags` | 16 per site | Remove one with `untag`. |
| `groupPlans` | 1,024 | Nothing. A group keeps its plan, but it can have an empty one. |
| `groupProjects` | 64 per group | Nothing. Offer something new under the ID of a project that's over. |
| `siteAttributes` | 32 per site | Remove one with `unmeasure`. |
| `habitatChanges` | 65,536 | `retainHabitatChanges`. |
| `procedures` | 256 | Nothing. Each version takes a place. |
| `facilityReports` | 8,192 | Nothing. Each pair of actor and site takes one. |
| `orders` | 4,096 | `retainSettledOrders`. Shortage tickets without an order count too. |
| `passiveChanges` | 8,192 | They go with their order, so a lower `retainSettledOrders` helps. |
| `depositPassiveChanges` | 64 per order | A new deposit of the order starts at 0. |
| `operationCheckpoints` | 64 per order | Nothing. |
| `capacityReports` | 4,096 | Nothing. Each pair of site and capacity takes one. |
| `releasedCapacities` | 8,192 | They go by themselves once nothing is held there any more. |
| `agreements` | 4,096 | Those that have ended [go by themselves](agreements.md). |
| `entitlements` | 4,096 | Those that have run out go by themselves unless an agreement still needs them. |
| `commitments` | 32 per actor | Those that are over [go by themselves](commitments.md). Revoke recurring ones. |
| `helpConcerns` | 16 per actor | Nothing. Use an old concern ID again with its next revision. |
| `hazards` | 256 | `retainSettledHazards`, or report an old condition ID again. |
| `sustainedActivities` | 256 | Nothing. Each version takes a place. |
| `sustainedEvents` | 32,768 | `retainSustainedEvents`. |
| `trackedAssets` | 4,096 | Those that were returned go by themselves. |
| `heldAssets` | 16 per actor | Return one or hand it on. |
| `inclinations` | 8,192 | Nothing. Each pair of actor and activity family takes one. |
| `inclinationFamilies` | 64 per actor | Nothing. |
| `experiencedFamilies` | 64 per actor | Nothing. |
| `rubrics` | 256 | Nothing. A new version of a rubric takes no new place. |
| `likings` | 64 per actor | Nothing. Use the same kinds of place again. |
| `externalObservations` | 65,536 | Permissions that have run out and the reach of retired actors go by themselves. |
| **Deliberation** | | |
| `studyReadings` | 4,096 per study | Nothing. Start a new study. |
| **Social** | | |
| `relationRules` | 100 | Nothing. The last rules stay as they are. |
| **Affect** | | |
| `moodCauses` | 256 | Nothing. |
| `activeMoodCauses` | 64 per actor | Each one goes when its time is up. |
| **Skills** | | |
| `skillRustPolicies` | 1,024 | Nothing. Each change of the policy takes a place. |
| `skillTalentUpdates` | 256 per actor and skill | Nothing. |
| **Commerce** | | |
| `supplyPolicies` | 64 | `retirePolicy`. |
| `procurementMandates` | 64 | `stopProcurement`, also for one that has expired. |
| `freightBids` | 256 | `withdrawBid`, also for one whose time is over. |
| `workApplications` | 256 | `withdrawWork`, also for one that has expired. |
| `workshops` | 64 | `shutWorkshop`. |
| **Command** | | |
| `commandGroups` | 4,096 | Dissolved ones go by themselves. |
| `commandGroupMembers` | 1,024 per group | Remove members. |
| `commandDelegations` | 8,192 | Those that were revoked or have run out go by themselves. |
| `standingDirectives` | 4,096 | Those that have ended go by themselves. |
| `commandOrders` | 16,384 | Settled ones go by themselves. |
| **Diplomacy** | | |
| `treaties` | 2,048 | Those that have ended go by themselves. |
| `postureRules` | 2,048 | Those that have ended go by themselves. |
| **Queues** | | |
| `capabilities` | 512 | Nothing. A ladder takes no place of its own. |
| `capabilityGrants` | 4,096 | Those that were revoked or have run out go by themselves. Queued work that will unlock something already takes its place. |
| `facilities` | 1,024 | Disabled ones without open work go by themselves. |
| `facilityRates` | 256 | Those that were switched off or have run out go by themselves. |
| `queueRecipes` | 1,024 | Those that were switched off and have no open work go by themselves. |
| `queueItems` | 8,192 | Finished ones go by themselves. |
| **Regions** | | |
| `regions` | 512 | Nothing. |
| `regionEdges` | 2,048 | Nothing. |
| `regionSites` | 128 per region | Unbind a site. |
| `regionAffiliations` | 256 | Report a presence of 0. The place is free once the influence is gone too. |
| **Sensors** | | |
| `sensorPolicies` | 256 | Clear the policy of an affiliation. |
| `sensorTracks` | 8,192 | Lost and disproven ones go by themselves. |
| `sensorPolicyChanges` | 128 per track | A new detection of the track starts at 0. |
| **Supply** | | |
| `supplyNodes` | 1,024 | Disabled ones without open edges and active consumers go by themselves. |
| `supplyEdges` | 4,096 | Closed ones go by themselves. |
| `supplyConsumers` | 4,096 | Those that were switched off go by themselves. |
| `supplyRegimes` | 256 | Those that were switched off or have run out go by themselves. |
| **Retrieval** | | |
| `turnAudiences` | 256 | Open the world again, or send `configure`. They belong to the session and are never saved. |
| **Saving** | | |
| `saveBytes` | 134,217,728 | `checkpointEncoding` `br1` or `br2`, and with `br2` the settings that keep less history. |
| `unpackedSaveBytes` | 268,435,456 | With `br2`, the settings that keep less history. |

- **Sizes** are those of the last save or export of this session, or of the file that was opened. Until then they are left out. `unpackedSaveBytes` only exists with `br1` and `br2`.
- **Numbers that your game sets**, such as the depth of a queue or the room of a caravan route, aren't listed. The status of the module shows them.
- **Limits within one tick or one request** aren't listed either. They never fill up over time.
