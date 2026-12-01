# Physical laws in the persistent town

Archived research and design for the town scenario. The measurements and plans below belong to the cited Brickward revision. [Original at bcd732d2](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/physical-laws.md) · [Society Sim research guide](../README.md)


A Brickward world can have physical laws before it has a single scientist. Version 18 gives the shared town a fixed local gravity. It affects the weight on a support and the pressure at a water inlet. Those two systems feed public construction, household water service and irrigation. Residents have access to instruments, local observations and other people's filed work. Their hypotheses can be wrong even while every physical measurement is internally consistent.

## The rules the simulation executes

| Quantity | World rule and units | Where the consequence appears |
| --- | --- | --- |
| Local gravity | The founder chooses 10 or 20 m/s². The value is uniform in space and constant in time for that save. | The same value enters both the support and inlet calculations. |
| Weight and elastic displacement | A load step adds 100 g. Weight equals mass times gravity. Eight interchangeable links form an assembly with two compliant end mounts. A flexible link or mount travels 1 mm per newton; a rigid link has zero travel at the model's resolution. Elements in series carry the same load and their displacements add. | The materials bench and academic experiments read displacement. A paid builder measures the installed assembly under the third load. The resulting displacement determines the number of extra usable plaza places under the existing city rule. |
| Water pressure | Gauge pressure is water density times gravity times vertical head. The game uses 1,000 kg/m³ and fixed inlet heads of 300, 350, 400, 450 or 500 mm according to ward. A visiting surveyor can read the local head and pressure. | The same physical pressure limits the working inlet and the engineer's on-site commissioning test. |
| Metered water movement | One cycle can pass one whole service unit per 1,000 Pa of pressure difference across a fixed resistance. The device rating and the available source also cap intake. Delivered, spilled and remaining units must sum to all withdrawals. | A stronger head can supply a household or irrigate a farm only when the source, pipe and local demand allow it. The household and farm ledgers settle in the ordinary city save. |

These are local equilibrium approximations. The apparatus reports vertical movement at a guided support. Its existing public field name is `bend`. A load step is a measured mass, and rigid links still transmit force. Ward head represents a replenished upstream supply at fixed elevation. Water units measure city service, with no conversion to litres defined yet. The resistance and added-seat criteria are game design choices. The model applies at decisions and observation times, including offscreen. It adds no per-resident physics tick. [OpenStax on weight and hydrostatic pressure](https://openstax.org/books/university-physics-volume-1/pages/14-1-fluids-density-and-pressure) · [OpenStax on elastic response](https://openstax.org/books/university-physics-volume-1/pages/5-6-common-forces)

## What a resident discovered

In the two seed-71 towns, resident 113 used the same five settings measured by the same people at the same times. All five displacements doubled in the heavy world. At minute 2,591 the resident published paper 1025 in both towns. Their standard-world expression was `(2 + flexible links) × load steps`; the heavy-world expression was twice that. Both are written in gauge units. Each predicts all 45 supported settings, including settings that had never been tried when the paper was filed.

Resident 81 chose an unmeasured combination, zero flexible links and three load steps. In the standard world, the expression predicted 6 mm and its rival predicted 5. In the heavy world the forecasts were 12 and 9. The reviewer registered those forecasts at minute 2,604, then measured 6 and 12 respectively at minute 2,646. Different pupils later tested the published results. The operator can verify why the two worlds differ. The residents have established an empirical load rule; their observations alone cannot distinguish a change in gravity from a change in every spring's compliance.

The reasoning code evaluates locally filed data and generic arithmetic expressions. In both new worlds the most capable search may combine up to three binary operations over the same controls and constants. The model search takes the measurement history and a complexity budget. It has no argument for the gravity or material law. The public manuscript gives instrument units and names the trial. Private water observations give the reading at the surveyor's own inlet. Cross-instrument theory formation remains open. [Comparative measurements and manuscripts](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/evidence/institutions/physical-laws.json)

## What changes before a discovery

Both towns contained 384 people, ran for 45 days and used zero active detail. Standard gravity produced 18,900 water units withdrawn and 7,503 delivered to farms. Heavy gravity produced 28,440 units withdrawn and 7,684 delivered to farms. Some wards already hit their device limit, and the rest of the water can be delivered to homes, retained or spilled. A separate comparison removes the academy completely and checks the first opening in each gravity. Water still flows. The full run also remeasures real installed supports, checks an engineer's field reading in a controlled repair, and resumes both towns from the middle of the peer test.

## How to inspect the world

From the Release `backend/town` directory use a fresh save path for each founding. Omitting `--physics` keeps the previous profile. The saved gravity applies automatically on subsequent loads. The field paper and voice can be read offline.

```powershell
.\town.cmd world --seed 71 --population 384 --budget 0 --industry gather --nature on --library open --academia open --physics standard --until 64800 --save standard.town
.\town.cmd world --seed 71 --population 384 --budget 0 --industry gather --nature on --library open --academia open --physics heavy --until 64800 --save heavy.town
.\town.cmd library --load standard.town --volume 1025
.\town.cmd library --load heavy.town --volume 1025
.\town.cmd voice --load standard.town --resident 81 --question "What did you measure on the bench?"
python -B check_physics.py town.cmd
```

## A second instrument

Version 19 adds a timed vertical drop to distinguish the effects of stronger gravity and softer material. A real catch interrupts the trial. [Resident 81's three measurements and the catch fork](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/timed-drop.md)

## Extending the world's laws

Each addition needs a state variable, units, a rule for how that state changes, a way to observe it locally, and an independent consequence in the same world. Observations and manuscripts carry instrument scale, time and provenance. A new law version must preserve the meaning of old measurements when an earlier town is reopened.

| Proposed domain | World state to define | What would demonstrate discovery in play |
| --- | --- | --- |
| Motion and gravity | Height, velocity, elapsed time, contact, and potential and kinetic energy. Uniform city gravity covers a small region. An orbital regime would require position-dependent gravity and compatible time and distance scales. | The version 19 rig exercises timed free fall over a single marked height. Testing across heights, other motion and orbital regimes remains open. |
| Heat and phase | Material mass, thermal energy, heat capacity, exchanges across surfaces and energy inputs and losses. | The same measurement predicts cooling at a bench and whether a workshop's delivered heat can complete a batch. |
| Water and terrain | Reservoir volume, topography, variable head, inflows, withdrawals and spills. | An observer predicts when falling water levels will cut service. The predicted shortage appears at a downstream tap. |
| Electricity and power | Closed connections, potential difference, current, resistance and a source energy budget. | Independently measured component behavior predicts whether a real pump will operate and what storage it drains. |
| Material change | Finite constituents, conditions for transformation, energy costs and resulting properties. | A replicable material produced in a workshop performs differently under the same load when installed. |

Those domains are a design specification. Existing sky tracks, earthquakes, weather schedules and crop conversions still use their earlier city rules. The version 18 evidence covers gravity in local static supports and inlets. A future host can display these results and submit actions against the same authority.
