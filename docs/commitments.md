# Competing commitments v1

Enable identity and behavior and check commitmentVersion 1. After [enrollment](autonomy.md), use setCommitment to give the scheduler optional windows for specific actions. No date units are assumed.

```json
{"actorId":"a","goalId":"route","authority":"dispatch","revision":1,"actionId":"carry","targetId":"bin","start":2,"end":10,"period":20,"importance":40,"urgency":10,"estimatedCost":5,"interruptible":true}
```

Start is inclusive. Finish by end, with travel included. Period zero means once. A positive period must cover the full window. Target is optional. Use consecutive revisions by the same authority. The trusted adapter authenticates who can use each authority. Keep the actor, authority, goal ID, action, target and window fixed. Use active=false to revoke future starts. Keep pending physical outcomes under their current executor. At most 32 goal IDs per actor, including revoked IDs. Enabling a goal takes its matching action and target out of unrestricted planning for this actor. Use a separate action ID for unrelated discretionary work.

Inspect autonomyStatus.actor.choice and goals. A feasible commitment adds 100 times importance (1–100) and 100 times urgency (0–100) divided by one plus slack, minus estimatedCost, to the normal weighted improvement. Experience adjusts the result. A stronger ordinary need wins ties. Compatible goals fulfilled by the same action share its one reservation and effect. The fulfilled value is the start tick of the last credited window. Timely success is required. The legacy workday roster and these timelines are mutually exclusive for the same actor, even while parked. Map shift work to a timed action if the actor must weigh it against other needs. It does not create wages automatically.
