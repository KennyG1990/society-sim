# How a town learns a rule

Archived research and design for the town scenario. The measurements and plans below belong to the cited Brickward revision. [Original at bcd732d2](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/academia-and-science.md) · [Society Sim research guide](../README.md)


The version 17 experiment asks whether a resident can turn local measurements into a reusable rule, teach it to another resident and change a civil worker's day. It runs in the unified town. Its sixteen ward shelves, existing materials benches, plaza visits, survey jobs, individual memories and simulation clock all belong to the same save. Academia is an opt-in founding profile.

## What happened to paper 1033

In seed 71, resident 188 found five measurements in ward 4. Two came from a materials paper, one from its reviewer and two from subsequent experiments. On day 2 at 18:30 they filed two equations for the amount a beam bends. Both could be evaluated before setting up the next experiment.

| Person | What the town recorded |
| --- | --- |
| Author 188 | Proposed `(flexible pieces + load) × load`. The rival was `(2 + load) × load`. |
| Reviewer 254 | Chose seven flexible pieces and load two. The two expressions predicted 18 and 8. The bench subsequently gave 18. |
| Pupil 292 | Met 254 at the ward shelf for 42 minutes. On day 16 the pupil tried six flexible pieces and load two, a setting absent from the ward's earlier readings. They predicted 16 and observed 16. |
| Survey worker 304 | Reused that tested calibration at site 605. Starting from the same save one minute before arrival, the same worker's shift was due to finish at minute 30,768 with reuse enabled and 30,773 with it disabled. |
| Pupils 246 and 156 | Tried the formula under different loads. One predicted 25 and measured 40. The other predicted 16 and measured 32. The ward stopped offering the old formula to new pupils and filed paper 1034. |

The specific calibration remained usable after the formula failed elsewhere. The reader keeps both the successful practical result and the contrary measurements. The author and reviewer are credited separately. The supplied language turns those records into a manuscript. [Full headless receipt](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/evidence/institutions/academic-science.json)

## Reasoning and instruction

Residents can vary load and flexible material in an existing eight-piece bench. They can see the control settings and the bend it measures. A fit uses only locally filed data available before publication. Residents can compose addition, subtraction and multiplication over two measurements and three small constants. A stable resident trait determines a search budget of up to one or two binary operations. The search scores the possible formulas by their errors on the filed measurements, then by simplicity. The measurement routine is separate from that search. An independent reviewer chooses an untried case on which the two forecasts disagree, writes both forecasts down, then runs it. This is a bounded instance of symbolic regression. Searching equations consistent with observations has precedent in experimental work. [Schmidt and Lipson, *Distilling Free-Form Natural Laws from Experimental Data*](https://pubmed.ncbi.nlm.nih.gov/19342586/)

A ward starts teaching when at least two residents have registered interest, a formula has passed an independent check, and a qualified teacher and a requesting pupil share the plaza long enough. The pupil must have requested instruction on a previous day. The author or reviewer can teach. A pupil can qualify by making a successful prediction of their own on a later visit. The town supplies these rules for instruction. Who becomes a teacher, what they teach, what survives another test and whether anyone uses it depend on the residents and their records.

Each ward can retain eight papers, 64 sessions and measurements over 45 local settings. This experiment uses a common language, an existing instrument, integer arithmetic and authored rules for deciding what counts as evidence. It tests one field of inquiry. Finding a fit supplies a prediction about a bench. Explaining an underlying mechanism, inventing a new mathematical operation, designing an instrument for a previously unobservable quantity and running a university all remain open.

## What a resident can tell the player

The offline `voice` command accepts a question and a speaker ID. It assembles up to six personal receipts, with time, source and basis. Paper 1033 gives the future voice for resident 292 an answer to “Who taught you?” and separately records whom 292 later taught. Questions about another person's private work require a route by which the speaker learned it. The administrative report is a separate reader. The town continues offscreen without calling a model.

AI Live's checked GitHub revision retrieves per-character history using the player's current turn. Its history module combines lexical ranking with vector ranking when embeddings are available. Brickward's initial reader uses deterministic text matching and explicit provenance. The packet provides an utterance-and-citations contract for a future adapter. Live generation, citation enforcement on returned text, embedding retrieval and spoken playback have separate acceptance gates. [AI Live turn assembly](https://github.com/KennyG1990/x4_AiLive/blob/a95de23037436cfec758aad378325b63ae396520/ui/addons/ai_influence_chat/aic_uix.lua#L8214) · [AI Live history retrieval](https://github.com/KennyG1990/x4_AiLive/blob/a95de23037436cfec758aad378325b63ae396520/ui/addons/ai_influence_chat/aic_history.lua#L159) · [Brickward conversation design](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/npc-memory-and-prompt-compiler.md)

## How to reproduce it

Use the Release build and stock town launcher from `backend/town`. Each reader opens the save without advancing its clock. A fresh save path keeps the earlier profile available.

```powershell
.\town.cmd world --population 384 --budget 0 --seed 71 --industry gather --nature on --library open --academia open --until 64800 --save academia-71.town
.\town.cmd library --load academia-71.town --volume 1033
.\town.cmd academy --load academia-71.town --ward 4
.\town.cmd voice --load academia-71.town --resident 292 --question "Who taught you about field paper 1033?"
python -B check_academy.py town.cmd
```

At zero active detail, 384 residents ran for 45 days in each of two seeds. Seed 71 produced 125 papers and 79 lessons. Reviewers rejected 112 papers on their first test. Of 43 later pupil applications, 17 matched. Sixteen lessons were taught by previously tested pupils. Seed 41 produced 122 papers, 86 lessons, 105 first-test rejections and 14 matches in 44 pupil applications. There were ten and eight survey reuses respectively. In the seed-71 control with classes closed there were still 86 papers and 86 peer checks, with zero lessons, pupil applications or survey reuses. Time spent in class competes with other plaza work, so the set of later proposals can also change.

## What changes when the physical world changes

Version 18 applies one founding gravity to the support bench, installed supports and ward waterworks. The matched towns let the same author and reviewer discover different numerical rules through the same experimental settings. [World laws, limitations and paired test](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/physical-laws.md)

## What would count as progress toward a technological civilization

| Next capability | Test through the same world |
| --- | --- |
| Cumulative mathematics | A resident defines a new derived quantity, records how to compute it and states its units. A different resident in another field borrows that definition to solve a held-out problem with a shorter or more accurate model. Withhold the source paper and compare the outcome. |
| Schools as institutions | Repeated unmet demand leads residents to secure a venue, pay a teacher out of an actual budget and reserve time for instruction. Track who can attend, who misses wages, and whether pupils still use or teach the idea after the founder leaves. A town may decline the expense. |
| Technology through production | A reviewed prediction leads to a funded civilian order for an improved instrument. A shop sources inputs, pays workers, installs it and measures the benefit on a held-out job. Interrupt a shipment and measure the actual delay. Repeat with instruments that expose previously unmeasurable phenomena. |
| Institutions with competing aims | The same rules for association, public mandates, labour, budgets and supplies can support a university, civil service or organized defense. Track votes, participation, resource costs and what an institution actually does. Cooperation, dissolution, negotiated settlement and conflict are possible branches. |
| A voice grounded in the town | Ask the pupil, the teacher and an uninvolved resident the same question. Score attribution, conflicting evidence and uncertainty against each speaker's records. The spoken answer must leave the simulation hash unchanged. Route actual requests for action back through the game's ordinary validators. |

The next experiment is cumulative mathematics. Another bench supplying more observations could improve a fit. Passing a learned concept from one field into another would test a genuinely different kind of reasoning.
