# Hierarchical Command Chains, Standing Directives & Delegated Authority

The opt-in `command` module (`commandVersion: 1`, requires `identity`, owns `["commandChains", "standingDirectives", "delegatedAuthority"]`, optional integration with `behavior`, `affect`, and `network`) models domain-neutral multi-echelon formation hierarchies, scoped delegation trees, standing directives with cross-module trigger evaluation, link-aware order propagation, and automatic succession/fragmentation without encoding any domain or genre nouns. When `command` is omitted, checkpoints omit the `command` section completely and existing save digests remain byte-identical.

## Hierarchy & Delegated Authority

- **Formations (`defineCommandGroup`, `manageCommandGroup`):** Defines opaque root or nested groups up to depth `16` (`MaxGroups = 4,096`, `MaxMembersPerGroup = 1,024`, `MaxSuccessors = 64`), enforcing cycle-free hierarchy and affiliation consistency across ancestors and children. `manageCommandGroup` supports `addMember`, `removeMember`, `setSuccessors`, `appointLeader`, `vacateLeader`, `reparent`, `dissolve` (requires zero active/fragmented children), and `updateSite`.
- **Scoped Delegations (`setCommandDelegation`):** Grants one or more scopes (`*`, `orders`, `directives`, `roster`, `structure`, `delegate`) from an authorized grantor on a group (or ancestor) to a distinct living grantee, with optional `[validFrom, until)` window and `canSubdelegate`. Sub-delegations cannot widen scopes or extend expiry past their parent grant; revoking or expiring an upstream grant immediately cascades to downstream sub-delegations.

## Standing Directives & Deterministic Evaluation

- **Directives (`setStandingDirective`):** Attaches an active posture (`hold`, `advance`, `fallback`, `escort`, `preserve`, `patrol`, `standby`), priority (`1..1000`), optional `overrideParent` flag, optional `targetSiteId` / `fallbackSiteId`, and up to `16` deterministic triggers (`needBelow`, `affectAbove`, `moraleBelow`, `hazardAbove`, `linkLost`, `leaderLost`).
- **Evaluation (`evaluateCommand`):** Read-only query resolving an actor's leaf group, ancestor chain, effective link health (`connected` | `degraded` | `cutOff`), `leaderLost` status, active delivered/acknowledged orders, and winning standing directive (walking leaf to root and stopping at the closest `overrideParent: true` ceiling). When `behavior` or `affect` is enabled, triggers evaluate live need percentages, affect states, and site hazard severity at `asOfTick` without mutating state.

## Link-Aware Orders & Succession

- **Propagation (`issueCommandOrder`, `deliverCommandOrders`, `respondCommandOrder`, `reportCommandLink`):** Orders authored by an authorized leader or delegate compute link connectivity and cumulative `extraLatencyTicks` along the issuer-to-target chain added to base latency (explicit `latencyTicks`, or open `networkRouteId` latency when `network` is enabled and `latencyTicks` is omitted). Cut-off chains hold orders in `delayed` state until connectivity restores (`deliverCommandOrders`) or `expiresAt` passes (`undelivered`/`expired`). Group members acknowledge or finish orders with `acknowledged`, `completed`, `aborted`, or `refused`.
- **Succession & Fragmentation:** Upon actor loss (`retireActor`, `recordLifecycle` `death`/`migrate`, `recordSocial` `exit`, `dispatchCaravan` migrants, `settleEstate`), active delegations held by the lost actor are revoked, the actor is removed from non-dissolved rosters/successors, and led groups promote the first living candidate in `successorIds` (`leaderSucceeded` delta) or enter `fragmented` with `leaderId: null` (`groupFragmented` delta) until an ancestor leader calls `appointLeader`. `vacateLeader` transitions leadership while keeping the vacating actor in the roster and preserving delegations. While `command` is parked, retiring, exiting, dying, migrating, or settling the estate of any active command participant (leader, member, successor, or active delegation grantee) is rejected until `command` is re-enabled.

## Operations

| Operation | Fields in `data` | Effect |
| --- | --- | --- |
| `defineCommandGroup` | `eventId`, `tick`, `groupId`, `leaderId`, optional `parentGroupId`, `affiliationId`, `members[]`, `successorIds[]`, `issuerId`, `siteId` | Creates a root or child command group (cycle-free, depth `< 16`). |
| `manageCommandGroup` | `eventId`, `tick`, `groupId`, `kind` (`addMember` \| `removeMember` \| `setSuccessors` \| `appointLeader` \| `vacateLeader` \| `reparent` \| `dissolve` \| `updateSite`), `issuerId`, optional `targetActorId`, `roleTag`, `newParentGroupId`, `successorIds[]`, `siteId`, `reason` | Mutates group roster, hierarchy, leadership, site, or dissolution state under authority checks. |
| `setCommandDelegation` | `eventId`, `tick`, `delegationId`, `groupId`, `grantorId`, `granteeId`, `revision`, `scopes[]`, optional `validFrom`, `until`, `canSubdelegate`, `active`, `reason` | Grants, revises, or revokes attenuated delegated command authority. |
| `setStandingDirective` | `eventId`, `tick`, `directiveId`, `groupId`, `issuerId`, `revision`, `posture`, optional `priority`, `overrideParent`, `active`, `targetSiteId`, `fallbackSiteId`, `triggers[]`, `notes` | Declares or updates standing posture and cross-module trigger rules. |
| `issueCommandOrder` | `eventId`, `tick`, `orderId`, `groupId`, `issuerId`, `kind`, optional `priority`, `expiresAt`, `latencyTicks`, `requireAck`, `targetSiteId`, `targetId`, `networkRouteId`, `payloadTag` | Issues an order along the command path with link/route latency or `delayed` hold. |
| `deliverCommandOrders` | `eventId`, `tick`, optional `groupId` | Advances command clock, delivers ready orders across connected links, and expires overdue orders. |
| `respondCommandOrder` | `eventId`, `tick`, `orderId`, `actorId`, `outcome` (`acknowledged` \| `completed` \| `aborted` \| `refused`), optional `reason` | Acknowledges or settles an active/delivered order. |
| `reportCommandLink` | `eventId`, `tick`, `groupId`, `status` (`connected` \| `degraded` \| `cutOff`), optional `extraLatencyTicks`, `source`, `reason` | Updates host-attested command link connectivity and latency penalty. |
| `evaluateCommand` | `actorId`, optional `asOfTick`, `groupId` | Read-only deterministic evaluation of chain, winning directive, triggered action, link state, and active orders. |
| `commandStatus` | optional `groupId`, `actorId`, `affiliationId`, `includeDissolved`, `includeHistory` | Inspects groups, delegations, directives, orders, and succession history. |
