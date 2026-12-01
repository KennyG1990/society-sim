# A falling object distinguishes two explanations

Archived research and design for the town scenario. The measurements and plans below belong to the cited Brickward revision. [Original at bcd732d2](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/timed-drop.md) · [Society Sim research guide](../README.md)


The follow-up lets the reviewer choose the instrument and release height. [Resident 81’s experimental notebook](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/resident-experiment-choice.md)

Paper 1025 left reviewer 81 with a genuine ambiguity. Doubling the force on a support and doubling the displacement per unit force give the same bench reading. A spring's compliance does not enter the flight of a freely falling object. Version 19 gives a reviewer another way to investigate, using a marked 2,450 mm drop, a reusable plumb bob and a millisecond timer at their ward plaza. Each ward has one instrument and one retained investigation in this experiment.

## What the reviewer observed

Three player-free, seed-71 towns ran for 30 days with 384 residents and zero active detail. In all three, resident 81 tested the same 300 g support for paper 1025, later returned to ward 3, and released object 4 at minute 8385 with resident 17 present. The heavy and soft towns produced the same bench reading and the same predictions before release.

| Founding condition | Bench travel | Predicted landing times consistent with the bench | Measured from 2,450 mm | Resident 81's surviving explanation |
| --- | ---: | --- | ---: | --- |
| Standard | 6 mm | 700 or 990 ms | 700 ms | 10 m/s² and 1 mm/N |
| Stronger gravity | 12 mm | 495, 700 or 990 ms | 495 ms | 20 m/s² and 1 mm/N |
| Softer supports | 12 mm | 495, 700 or 990 ms | 700 ms | 10 m/s² and 2 mm/N |

Resident 81 filed their observation on a subsequent visit at minute 22788. The manuscript for paper 1025 then included the timed trial. Witness 17's private account records the landing time. The researcher's interpretation belongs to the researcher. [Native receipt for all three towns](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/evidence/institutions/timed-drop.json)

## What their reasoning receives

A resident who previously carried out a successful independent bench review may take a later plaza visit to run this experiment. They use their own load setting, measured displacement and source receipt. The simulation supplies the relation between force and elastic travel, the relation between constant acceleration and distance fallen from rest, and a finite arithmetic search. The resident considers accelerations in whole m/s² from 5 through 25 and compliances in whole mm/N from 1 through 4. They retain all pairs consistent with the bench and predict a timer reading for each. The instrument settles under the world's actual gravity. If exactly one pair predicts the observed time, the resident keeps that conclusion with the measurements. A visitor can file it at the library later. The research step never receives the world's preset or hidden coefficients. [Free fall from rest, OpenStax](https://openstax.org/books/university-physics-volume-1/pages/3-5-free-fall)

This tests model selection across two instruments. The drop law, spring law, instruments, candidate ranges and experimental opportunity are supplied. Inventing those models, accounting for measurement noise or drag, and designing a novel experiment remain open.

## Interrupting an experiment

The same heavy-gravity save also supports a player intervention. At 400 ms, the bob was 850 mm above the plaza. Resident 17 could reach it. Catching transferred object 4 to them, cleared its scheduled landing and left the trial without a landing time or inferred cause. Both the researcher and the witness retained the catch. After the carrier moved, the object's reported tile followed the carrier. A distant resident could neither catch this object nor retrieve the witness's personal receipt.

The city uses a minute calendar. A release records its trajectory and the first millisecond at which it would cross the ground. The host can read a position along that trajectory without changing the world. To commit time within the current minute, it submits a clock advance or a timed catch. All outstanding landings due by that offset settle in order. The backend rejects an action that would run the clock backward. On an unattended minute advance it settles any remaining flights before the next minute's appointments. Both update paths produce the same save. One designated, co-present bystander with time left at the plaza can witness a release. Some releases have no bystander.

## Reproduce the two outcomes

From the Release `backend/town` directory use fresh files. These commands recreate the two outcomes from one release. The `drop` reader exposes simulation state and trajectory data to the host. Resident dialogue uses private receipts from `why` and `voice`.

```powershell
.\town.cmd world --population 384 --seed 71 --budget 0 --industry gather --nature on --library open --academia open --physics heavy --drops on --until 8385 --save release.town
.\town.cmd drop --load release.town --ward 3 --elapsed-ms 400
.\town.cmd world --load release.town --until 8385 --action advance-drop-clock --elapsed-ms 495 --save landed.town
.\town.cmd world --load release.town --until 8385 --action catch-drop --district 3 --resident 17 --elapsed-ms 400 --save caught.town
.\town.cmd drop --load caught.town --ward 3
.\town.cmd world --load landed.town --until 43200 --save later.town
.\town.cmd library --load later.town --volume 1025
python -B check_drops.py town.cmd
```

For the two controls, found separate towns with `--physics soft` or `--physics standard` and the same remaining options. Version 18 slots and trajectories for earlier towns retain their previous meaning. The test covers save and resume before release completion, direct and bounded frame updates, catching too early or too late, an outsider, a duplicate catch, attempting to rewind the clock, and a re-signed save that invents a scientific conclusion after a catch. These checks cover the headless backend and render data. The 3D view and input feel have a separate acceptance gate.
