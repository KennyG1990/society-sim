# How one resident’s history can change another resident’s day

Historical research, edited for host-independent terminology. [Research guide](../README.md)


**Historical design study.** A reference implementation by nicklovin99 described characters remembering individual encounters, choosing whether to share them, and scheduling later events from existing relationships. The study inspected the author's release notes and local release files. Live behavior was outside that inspection. The proposed town test below uses a worker, a clerk and a prior delivery to isolate the effect of a remembered obligation.

## First Riverside interaction

Rina, the grocery clerk, needs tomorrow’s food order filled. Two workers can do it. One previously kept a delivery commitment during a shortage. If Rina can identify that worker from a handoff or a signed receipt, she can personally tell them about the new listing. The public contract stays open to everyone, and its normal rules still decide who claims it, moves the food and gets paid. If that worker is already on a shift, they can decline. Rina’s memory changes whom she approaches, even when someone else ultimately takes the job.

The existing street makes the distinction between knowledge and world state testable. In the verified baseline, an autonomous carrier claims the first shipment at hour 19 and arrives at hour 22. The checkout shift has ended by then. A full shelf the next morning tells Rina that food arrived. To identify the driver she needs a named receipt she actually reads, a witnessed handoff, or a report attributed to a person she spoke to. Her answer to “Why did you call them?” should distinguish “I signed for it,” “Their name was on the delivery record,” and “The dispatcher told me.” Riverside jobs and evidence

**How to wire it:**

1. Keep one canonical outcome event with the worker, beneficiary, order ID, outcome and time. Refer to the existing commitment when one was made. A note can record receipt of information without overwriting someone’s current activity.
2. Give only eligible residents an observation. A relayed claim keeps its source, certainty and original event ID. Personal reliability is directional and specific to a kind of work. A clerk can trust a driver with a delivery without the driver trusting the clerk with money.
3. Update the relationship once for that outcome. Reward fulfilled commitments. If a delay was caused by a road closure, distinguish known circumstances from an unexplained missed appointment. New information can correct a mistaken judgment. Repeated retellings of the same delivery confer no extra credit.
4. Consult that evidence at a real decision, such as selecting one eligible person to notify. Check the resident’s location, availability and existing obligations. Journal the contact, refusal or accepted job and link it back to its cause. NPCs and the player use the same work-order command.
5. Keep the rules, candidate selection, basic explanation and offscreen behavior on the CPU. Store only relationships that have a reason to exist. Reevaluate the few affected residents when someone learns something or an opportunity opens. Optional dialogue can phrase the answer from the speaker’s permitted facts. Resident data model (source bcd732d2) · NPC memory and provider budget (source bcd732d2)

The resident schema already defines directed relationships, observations and commitments. The street prototype already records jobs, personal notes, scoped shop witnesses and independent case review. A successful freight event currently records the worker’s settlement. The street still needs a recipient-side handoff or readable receipt, a relationship update, and a later choice that consumes it. A private dislike or a rumor cannot satisfy the evidence rules for a stop or custody. Street jobs (source bcd732d2) · Resident database (source bcd732d2)

## Acceptance for the first implementation

- Run without player input or model calls. Keep the prior delivery, stock, wages and two eligible workers identical. In one branch Rina reads the named receipt. In the other she sees only the replenished stock. Only the first branch should send a personal invitation on the strength of that delivery. Assert the invitation’s addressee, cause and version, then check what the worker actually does.
- Let an uninformed bystander watch the new invitation. They can know whom Rina approached. They cannot infer the contents of her earlier receipt. Repeat with a sourced report, and with the same report delivered twice.
- Book the preferred worker elsewhere and verify that the public order can still be filled by someone else. Close the road and disclose the reason for the delay. Check that the clerk can revise her explanation and that the worker’s availability, funds and stock still govern settlement.
- Save after the clerk learns the name and before she chooses whom to contact. On reload, check the same contact, explanation, financial outcome and final state hash. Repeat offline and with the player taking the same legitimate job.
