# Reports, relationships and organized groups

The default is strict majority. A founder may opt into [a higher voting threshold or minimum support](institutions.md). Group views include the required supporter count.

## Competition without accusations

With `rivalryVersion: 1`, a witness may treat a competitor differently while still trusting their testimony. Both participants must already be in the same group. For a contest the host actually observed, send these payloads to `recordSocial`. Steps two and three are optional choices.

```jsonl
{"eventId":"match","actorId":"a","tick":0,"kind":"contest","subject":"guild","other":"b","private":true}
{"eventId":"choice","actorId":"a","tick":0,"kind":"rival","subject":"guild","other":"b","reference":"match"}
{"eventId":"peace","actorId":"a","tick":1,"kind":"standDown","reference":"choice"}
```

The actor needs their latest current firsthand contest record, uninterrupted membership and contact when adopting the rivalry. Each observation supports one choice. A received report cannot substitute. Inspect `socialStatus.relationships[].rivalry` from that actor's perspective. The preference for cooperating with the rival falls by 12, affecting choices such as an equal-price purchase. Trust, obligation and the rival's own preferences stay unchanged. Observation expiry limits adoption. Standing down, withdrawing the original observation or either party leaving ends the preference change. Rejoining does not revive it.

Automatic conversation skips claims contradicted by the speaker's latest firsthand check of the same subject and predicate. The check can be private. Earlier public observations that agree remain usable on their own merits. Older conflicting claims stay in history and do not resume automatic circulation when the check expires. Explicit host-directed speech remains possible under the existing permission and expiry rules. A private check cannot be forwarded.

Enable `identity` and `social`, supply `actorIds` and bind stable actors. Additional modules are optional. The adapter is the trusted event source. Status queries are administrative. Give dialogue the correct speaker and listener through the retrieval module.

Call `recordSocial` with a unique eventId, tick, actorId, kind and the applicable fields. Keep IDs stable across retries. Every ID, `subject`, `predicate` and `value` holds 1 to 256 characters and can't be blank. When behavior is enabled use its current tick. Both participants must be co-located and out of transit if either is enrolled. For two external actors the host attests the contact. A replay with identical content returns applied=false. An event receipt belongs to its module.

```jsonl
{"id":1,"op":"recordSocial","data":{"eventId":"e1","actorId":"a","tick":0,"kind":"see","subject":"east","predicate":"availability","value":"empty","until":10}}
{"id":2,"op":"recordSocial","data":{"eventId":"e2","actorId":"a","tick":0,"kind":"tell","other":"b","reference":"e1"}}
{"id":3,"op":"socialStatus","data":{"actorId":"b"}}
```

* A witness can `see` a host-attested observation. Add private=true to forbid circulation. Confidence is 1–100. Until is exclusive. Use `withdraw` on the original observation, then relay the withdrawal ID to people who heard the original. It cannot erase another actor's private history.
* `tell` uses the original event ID, including when forwarding. The receiver stores the observer, immediate speaker, parent receipt and times. Loops confer no additional support. Reports expire or stop after four relays. With `talk` and value `on` for both participants, decisions can exchange one message. A speaker offers the 16 newest messages they can still pass on, then 16 of the older ones, starting at another one each turn. Expired, withdrawn and private messages, and those relayed four times, don't take up a place. Turn it off with `off`. Reports enter retrieval as attributed intelligence. Private claims require the actor as explicit listener. These records cannot be used for witness dispatch.
* `availability` with a site as subject and `empty` as value is the first behavior binding. It can divert exploration until corrected. Single-target sites allow direct checks. A host supplies other predicates. Missing or changed supplies can reduce trust. Only an explicit `deception` incident counts as deliberate.
* `help`, `deception` and `promise` name the affected actor in other. Use `kept` or `broken` with the same participants and the promise reference. Directed trust and affinity can break ties between offers.
* `found`, `join`, `support` and `leave` use subject as group ID. A founder can reference an existing parent group. Support names another member in other, or omits it to withdraw. A strict majority of all members selects a leader. No one gets another person's private records by joining. `exit` retires an external participant after outstanding commitments have been handled. Scheduled actors cannot be forcibly retired.

## Personality dispositions, lying and veracity

With `deceptionVersion: 1`, actors adhere to host-assigned personality dispositions while keeping world truth, firsthand memory, ledgers and stock untouched. Send `recordSocial` with `kind: "personality"` and `personality: { honesty, selfInterest, loyalty, caution }` (`0`–`100` each; unset actors default to `honesty: 100`, `selfInterest: 50`, `loyalty: 50`, `caution: 50`).

* **Personality gates (`lie`):** Honest actors (`honesty >= 70`) cannot deliberately lie. Situational actors (`35 <= honesty < 70`) lie only with an active motive (`rivalry`, concealing contrary `private` firsthand knowledge, or `trust < 40` / `affinity < 0`) and `(selfInterest >= honesty || loyalty <= 40)`. Habitual liars (`honesty < 35`) can lie deliberately or emit ungrounded `fabrication` claims. Cautious actors (`caution >= 70`) refuse to contradict an active claim they already told the same listener or deceive a listener who previously exposed them.
* **No listener omniscience:** A `lie` delivers an ordinary `reported` `SocialReport` (`hops: 1`, `speaker: liar`). The listener's `socialStatus` never exposes hidden `deceptions`; `socialStatus.deceptions` shows only lies told *by* the queried speaker. When `talk` is `"on"`, `Converse` checks the speaker's personality before forwarding reports and allows deceitful actors to tell an autonomous `lie` instead of relaying truth.
* **Non-omniscient exposure and veracity:** `expose` requires the accuser (`actorId`) to already hold contradicting proof in their own inbox (firsthand evidence, the speaker's own earlier observation, or a direct self-contradiction from that speaker) and succeeds only against the lie's actual author (`-30` trust, `-25` affinity, incrementing `caughtLies` without double-counting an earlier `-8` honest-error penalty). Innocent middlemen who sincerely relayed a false claim via `tell` cannot be exposed as liars. Query `socialVeracity` with `{ eventId }` to inspect authoritative classification (`deliberateLie`, `fabrication`, `honestError`, or `sincere`).
* **Dialogue classification:** When `retrieval` is enabled, an unexposed active lie is visible in `prepareReply` only when `listenerId` matches that lie's recipient. Spoken replies preserve in-character prose without leaking meta-spoilers and report `veracity` (`deliberateLie`, `fabrication`, `truthful`, `reported`, `belief`, or `rejectedHallucination` when an unsupported model claim fails review). `"confirmed"` outcomes remain restricted to `witnessed` and `canon` evidence.

Use `socialStatus` with actorId and optional subject or predicate. Reports retain disagreements. Beliefs summarize current evidence. Disable the module to suspend propagation where no active provider depends on it. Event history is save-bound and grows with accepted events.

## Gossip-to-dialogue bridge and generic contests

* **Gossip-to-dialogue projection (`gossipDialogueVersion: 1`):** `Social.Visible` projects unexposed attributed hearsay (`hops >= 1`) directly into `retrieval` / `SourcedDialogue` as speaker-attributed statements (`"<Speaker> told me ..."` for 1 hop, `"<Speaker> told me (via N hops from <Observer>) ..."` for multi-hop relays), while muting rumors once the listener exposes them (`expose`).
* **Generic contest outcomes (`contestVersion: 1`):** `recordContest` and `contestStatus` record host-adjudicated contest winners, optional cash stakes (`economy`), lot stakes (`commerce`), optional witnesses (`memory`), and deterministic per-kind integer ratings (`1000` base, `+16` win / `-16` loss). All participant, witness, fund, and lot checks preflight before mutating any state, and conflicting replays fail atomically.
* **Informal coalitions and social norms (`coalitions`):** Opt-in cliques, guilds, unions, voting blocs, boycotts, labor strikes, and evidence-grounded norm penalties / ostracism extend social relationships cleanly when `coalitions` is enabled ([coalitions guide](coalitions.md)).
* **Inter-settlement delayed rumors (`network`):** Couriers and caravans inject delayed `"courier"` hearsay (`Observed = originTick`, `Received = deliveryTick`, `Hops = 1`) via `deliverDelayedMessages`, preserving firsthand witness precedence, recency ordering, and `Honesty < 70` gating on false claims ([network guide](network.md)).
* **Host-observable exchange events (`socialExchangeVersion: 1`):** When an active `beginDeltaFeed` listener subscribes to `category: "social"` and `kind: "socialExchange"`, co-located exchanges (`Converse` turns, completed `socialVisit` meetings with `talk: "on"`, and place-scoped `recordSocial` interactions) emit sanitized `socialExchange` `DeltaEntry` items (`actorId`, `otherActorId`, `siteId`, `exchangeKind`: `"share" | "retract" | "greet" | "contest"`, `subjectId`, public `tone`, and null `eventId`/`referenceId`). Autonomous exchanges (`Converse` and `socialVisit`) never emit when `talk` is disabled for either participant; neither autonomous nor place-scoped `recordSocial` exchanges ever emit when either participant is `NetworkInTransit`, moving, retired, or not co-located, never leak `lie`/motive/private affect (`Private = true`), and incur zero allocation or checkpoint difference when unsubscribed.
