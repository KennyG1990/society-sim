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

Call `recordSocial` with a unique eventId, tick, actorId, kind and the applicable fields. Keep IDs stable across retries. When behavior is enabled use its current tick. Both participants must be co-located and out of transit if either is enrolled. For two external actors the host attests the contact. A replay with identical content returns applied=false. An event receipt belongs to its module.

```jsonl
{"id":1,"op":"recordSocial","data":{"eventId":"e1","actorId":"a","tick":0,"kind":"see","subject":"east","predicate":"availability","value":"empty","until":10}}
{"id":2,"op":"recordSocial","data":{"eventId":"e2","actorId":"a","tick":0,"kind":"tell","other":"b","reference":"e1"}}
{"id":3,"op":"socialStatus","data":{"actorId":"b"}}
```

* A witness can `see` a host-attested observation. Add private=true to forbid circulation. Confidence is 1–100. Until is exclusive. Use `withdraw` on the original observation, then relay the withdrawal ID to people who heard the original. It cannot erase another actor's private history.
* `tell` uses the original event ID, including when forwarding. The receiver stores the observer, immediate speaker, parent receipt and times. Loops confer no additional support. Reports expire or stop after four relays. With `talk` and value `on` for both participants, decisions can exchange one message from a bounded local window. Turn it off with `off`. Reports enter retrieval as attributed intelligence. Private claims require the actor as explicit listener. These records cannot be used for witness dispatch.
* `availability` with a site as subject and `empty` as value is the first behavior binding. It can divert exploration until corrected. Single-target sites allow direct checks. A host supplies other predicates. Missing or changed supplies can reduce trust. Only an explicit `deception` incident counts as deliberate.
* `help`, `deception` and `promise` name the affected actor in other. Use `kept` or `broken` with the same participants and the promise reference. Directed trust and affinity can break ties between offers.
* `found`, `join`, `support` and `leave` use subject as group ID. A founder can reference an existing parent group. Support names another member in other, or omits it to withdraw. A strict majority of all members selects a leader. No one gets another person's private records by joining. `exit` retires an external participant after outstanding commitments have been handled. Scheduled actors cannot be forcibly retired.

Use `socialStatus` with actorId and optional subject or predicate. Reports retain disagreements. Beliefs summarize current evidence. Disable the module to suspend propagation where no active provider depends on it. Event history is save-bound and grows with accepted events.
