# How one resident’s history can change another resident’s day

Archived research and design for the town scenario. The measurements and plans below belong to the cited Brickward revision. [Original at bcd732d2](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/resident-relationships.md) · [Society Sim research guide](../README.md)


**Status:** enRAGE reference research complete. Riverside interactions below are specified for a future implementation. [Owning issue](https://github.com/KennyG1990/brickward-city/issues/6)

## What enRAGE demonstrates

*enRAGE – Living World and Nemesis System* is an RDR2 Story Mode mod by nicklovin99. This review used the author’s public description, release notes and the locally retained 0.9.5 release documents. The installed `scripts/NemesisMod.dll` reports file version 0.9.5.0 and matches the 0.9.5 package, SHA-256 `619DD4F3C628A11EA6C8BCA23B409F9E2B984671C5487DDC81D36AC5AC476D71`. Behavior described here is author-documented. Validation of the installation was limited to the files. [Author’s mod page](https://www.nexusmods.com/reddeadredemption2/mods/10967?tab=description) · [Release notes](https://www.nexusmods.com/reddeadredemption2/mods/10967?tab=logs)

| Mechanism | Evidence and interpretation |
| --- | --- |
| Someone remembers **who** acted | The installed release describes an epilogue transition. A character can have a history with Arthur and still meet John as a stranger. The public description also ties grudges to personal encounters. The subject of a memory matters when choosing a future response. |
| Seeing something and speaking about it are separate choices | The author’s public 0.9.7 notes describe witnesses who later mention a recognized encounter. Their temperament and relationship to the player influence whether they bring it up. This example comes from a later release than the local DLL. |
| An existing NPC relationship can schedule a new event | In the matching 0.9.5 notes, even someone outside an outfit can receive a funeral if someone in the roster will mourn them. The funeral has a time and place, and a notice can appear in the newspaper. A private attachment produces an observable change to the world. |
| Groups maintain history across individual encounters | The author describes outfits feuding, making peace and changing leaders while the player is elsewhere. The installed release also describes group jobs with outcomes specific to their circumstances. |

The sources establish specific relationships among named people and organizations. The breadth of ordinary civilian-to-civilian decision-making in enRAGE remains unknown. Its visible patterns are enough to frame an original city simulation test. [Author’s description](https://www.nexusmods.com/reddeadredemption2/mods/10967?tab=description) · [Author’s changelog](https://www.nexusmods.com/reddeadredemption2/mods/10967?tab=logs)

## First Riverside interaction

Rina, the grocery clerk, needs tomorrow’s food order filled. Two workers can do it. One previously kept a delivery commitment during a shortage. If Rina can identify that worker from a handoff or a signed receipt, she can personally tell them about the new listing. The public contract stays open to everyone, and its normal rules still decide who claims it, moves the food and gets paid. If that worker is already on a shift, they can decline. Rina’s memory changes whom she approaches, even when someone else ultimately takes the job.

The existing street makes the distinction between knowledge and world state testable. In the verified baseline, an autonomous carrier claims the first shipment at hour 19 and arrives at hour 22. The checkout shift has ended by then. A full shelf the next morning tells Rina that food arrived. To identify the driver she needs a named receipt she actually reads, a witnessed handoff, or a report attributed to a person she spoke to. Her answer to “Why did you call them?” should distinguish “I signed for it,” “Their name was on the delivery record,” and “The dispatcher told me.” [Riverside jobs and evidence](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/riverside-street-jobs.md)

**How to wire it:**

1. Keep one canonical outcome event with the worker, beneficiary, order ID, outcome and time. Refer to the existing commitment when one was made. A note can record receipt of information without overwriting someone’s current activity.
2. Give only eligible residents an observation. A relayed claim keeps its source, certainty and original event ID. Personal reliability is directional and specific to a kind of work. A clerk can trust a driver with a delivery without the driver trusting the clerk with money.
3. Update the relationship once for that outcome. Reward fulfilled commitments. If a delay was caused by a road closure, distinguish known circumstances from an unexplained missed appointment. New information can correct a mistaken judgment. Repeated retellings of the same delivery confer no extra credit.
4. Consult that evidence at a real decision, such as selecting one eligible person to notify. Check the resident’s location, availability and existing obligations. Journal the contact, refusal or accepted job and link it back to its cause. NPCs and the player use the same work-order command.
5. Keep the rules, candidate selection, basic explanation and offscreen behavior on the CPU. Store only relationships that have a reason to exist. Reevaluate the few affected residents when someone learns something or an opportunity opens. Optional dialogue can phrase the answer from the speaker’s permitted facts. [Resident data model](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/resident-database.md) · [NPC memory and provider budget](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/npc-memory-and-prompt-compiler.md)

The resident schema already defines directed relationships, observations and commitments. The street prototype already records jobs, personal notes, scoped shop witnesses and independent case review. A successful freight event currently records the worker’s settlement. The street still needs a recipient-side handoff or readable receipt, a relationship update, and a later choice that consumes it. A private dislike or a rumor cannot satisfy the evidence rules for a stop or custody. [Street jobs](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/riverside-street-jobs.md) · [Resident database](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/resident-database.md)

## Acceptance for the first implementation

- Run without player input or model calls. Keep the prior delivery, stock, wages and two eligible workers identical. In one branch Rina reads the named receipt. In the other she sees only the replenished stock. Only the first branch should send a personal invitation on the strength of that delivery. Assert the invitation’s addressee, cause and version, then check what the worker actually does.
- Let an uninformed bystander watch the new invitation. They can know whom Rina approached. They cannot infer the contents of her earlier receipt. Repeat with a sourced report, and with the same report delivered twice.
- Book the preferred worker elsewhere and verify that the public order can still be filled by someone else. Close the road and disclose the reason for the delay. Check that the clerk can revise her explanation and that the worker’s availability, funds and stock still govern settlement.
- Save after the clerk learns the name and before she chooses whom to contact. On reload, check the same contact, explanation, financial outcome and final state hash. Repeat offline and with the player taking the same legitimate job.
