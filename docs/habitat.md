# Habitat revisions v1

After setupAutonomy, check habitatVersion 1 on behavior. Send reviseHabitat with consecutive revision numbers across the map starting at 1. Repeat the identical change safely. Save the revision with the host generation.

```jsonl
{"id":1,"op":"reviseHabitat","data":{"revision":1,"kind":"add","siteId":"new"}}
{"id":2,"op":"reviseHabitat","data":{"revision":2,"kind":"connect","siteId":"base","other":"new","cost":3}}
{"id":3,"op":"reviseHabitat","data":{"revision":3,"kind":"attach","siteId":"new","other":"store"}}
{"id":4,"op":"knownSite","data":{"actorId":"a","siteId":"new"}}
```

Supply the target first. Attach or detach by target ID. A target retains one site, its stock, commitments and history. Send connect to create, reprice or restore one directed edge, disconnect to break it. Cost is 1–10,000 ticks. Existing setPassage gates remain independent. The planner uses remembered least travel time. Travel already under way keeps its agreed duration. Disconnecting and reconnecting cannot revive that trip. Retire an empty site with retire. Move occupants first, including anyone still leaving. A retired ID is permanent.

Actors see changes when they observe the relevant place. knownSite answers here, reachable, unreachable, removed or unknown using that actor's observations and retention window. A remembered path may be wrong. A blocked trip stays at its origin. Detaching a pending target blocks success, including after reattachment. Host-owned work keeps its reservation until the owner reconciles and confirms failure. Never report a failure when an external effect already occurred. Restore the previous matched pair on conflict.

If a job already produced partial effects, confirm them with [interruptActivity](progress.md) before detaching its target. A detached token cannot claim new progress.

Bounds include historical IDs. Up to 128 sites, 16 outgoing edges and 16 targets per site and 4096 edits per save. Physical coordinates and navigation remain in the adapter.
