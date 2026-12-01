# Resident needs, public voice and exploration

Archived research and design for the town scenario. The measurements and plans below belong to the cited Brickward revision. [Original at bcd732d2](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/needs-and-exploration.md) · [Society Sim research guide](../README.md)


The town now supports primary care, different routes into work, voluntary time away, public petitions and material experiments on its existing calendar. Select `--resident-needs standard` or `--resident-needs supported` on `world` or `world-pump`. Both settings activate the same needs and institutions. Supported access supplies a usable transport connection, publicly paid primary care and means-tested income support from uncommitted municipal funds. The established population benchmark omits this option. To upgrade a saved mixed town, write to a fresh version-10 slot. The save supplies the policy on subsequent loads. [Operating instructions](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/backend/README.md) · [Owning issue](https://github.com/KennyG1990/brickward-city/issues/21)

## A resident deciding how to spend a day

Each resident has individual curiosity, willingness to explore further afield, a preference for discretionary time, access to a car, a walking range and a sustainable shift length. The same resident can manage a local 20-minute paid repair and be unable to manage an ordinary seven-hour shift. Existing funded promises and household care obligations take priority. These authored game parameters distinguish a person's capabilities from what their surroundings make possible. The WHO ICF framework includes environmental factors in its account of functioning. The frequencies, prices and wellbeing score in this game are design choices. [WHO ICF](https://www.who.int/standards/classifications/international-classification-of-functioning-disability-and-health)

Temporary illness raises a need for care and can take a resident out of ordinary work for several days. A clinic visit occupies the patient's calendar, a named clinician's time and a desk at the ward venue. A completed consultation costs 120 simulation cents and enables a return to ordinary activity the next day. The payer is fixed when the trip is booked. A sick clinician can leave a ward uncovered. Staff absence, a full desk, an unreachable clinic and lack of funds produce different receipts. If an eligible resident has under six grocery portions' worth of cash, a funded benefit can cover up to two portions, once per day. A public payer can spend only money above the treasury's reserved public-works wages.

Wellbeing is a current reading of hunger, fatigue and illness. Choosing discretionary time also requires a grocery cushion and an individual preference. A resident can rest or undertake a field visit. A resident without a car can still reach nearby work on foot. The supported connection is a service availability assumption. Bus timetables, actual vehicles, fares, acute hospital beds, referral queues and emergency transport are future work. A single functional limit represents one aspect of disability. It is possible to expand supported work, including a wider set of accommodations, without changing resident identities.

## How a complaint becomes collective action

A denial records the reason for the resident. A second day with the same category of unmet need within seven days can prompt a signature. Three distinct signers in a ward within the same calendar week trigger a collective petition. A clinic petition extends upcoming desk hours for two days. A work-access petition calls a public meeting for the next morning. Signers may attend or stay away, depending on other obligations, their needs and the journey. Two signers must actually overlap at the venue to count as a public assembly. The rule supplies a way to organize. Who meets, when, and whether a meeting occurs depend on the town. It is a peaceful protest and is separate from elections and law enforcement.

## What is discovered

A curious resident can forgo a shift to visit an unsurveyed site. Adventurousness affects the choice between the home ward and a more distant ward. The trip consumes real time. Local field notes preserve the actual metered household water allowance and who measured it. Later visitors can compare their readings to an earlier resident's. A changed allowance creates a disagreement rather than erasing the earlier observation.

At the same site, a bench holds eight reusable pieces. The resident chooses the proportions of two materials and records how far the sample bends under two loads. Another resident can retrieve the trial, extrapolate a linear prediction and test it at a third load. Both the test result and any disagreement stay in the ward's bounded catalogue. The bench's mechanical response, available materials, instruments and linear hypothesis family are authored. The residents supply the composition, evidence and independent check. There is no automatic conversion from a verified reading to a mass-produced building material.

The separate stone experiment let actors discover effective contact actions without item labels. More exploratory actors made a discovery on 60 of 64 seeds, compared with 40 of 64 in the cautious group. The infrastructure lab let researchers fit numerical relationships, publish independently tested manuscripts, and let later workers use those manuscripts to build working water infrastructure. The present town starts with roads, firms and a reviewed waterworks design. A continuous Stone Age to space run remains a design objective. [Stone experiment](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/experiments/resident-development/stone-results.json) · [Infrastructure lab](https://github.com/KennyG1990/brickward-city/issues/20#issuecomment-7264178598)

For a continuous civilization run, the next scientific steps are to let producers adopt a surviving material claim in an actual town contract, let a new cohort retrieve and teach it, and vary the environment so established claims can fail. Ocean exploration adds pressure, navigation, energy and return trips. Space exploration adds propulsion, navigation, life support and a finite launch supply chain. New instruments must expose observations the resident can measure before they can propose and distinguish competing mathematical or physical explanations. Using this in another game requires that game's adapter to supply its actual sites, routes, stock, measurements and effects. Swapping names alone cannot supply those capabilities.

## Headless evidence

The check starts from the same day-three version-9 town for each access policy and runs to day 21. Each town has 192 residents. Results count events over the following 18 days. [Reproducible operator check](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/backend/town/check_resident_needs.py) · [Results and named observations](https://github.com/KennyG1990/brickward-city/blob/bcd732d28bcc98b45d40bf5a45358388ef697f81/docs/simulation/evidence/resident-needs-192.json)

| Outcome | Seed 71 standard / supported | Seed 20261129 standard / supported |
|---|---:|---:|
| Days when residents encountered a work-access barrier | 676 / 222 | 898 / 234 |
| Completed primary-care visits | 102 / 105 | 113 / 110 |
| Denied care | 96 / 91 | 87 / 95 |
| Short home repairs taken by workers with a shift limit | 36 / 46 | 112 / 82 |
| Voluntary days away from seeking paid work | 164 / 196 | 107 / 176 |
| Public meetings with at least two signers present | 16 / 2 | 27 / 8 |
| Field observations | 65 / 78 | 35 / 61 |
| Material predictions confirmed / disputed, standard | 21 / 8 | 12 / 2 |
| Material predictions confirmed / disputed, supported | 25 / 11 | 23 / 3 |

The same saved resident 125 chose personal time when fed and did not make that choice when hungry. A separate control transferred resident 31's wallet to a neighbor just before the same illness decision. Standard access paid 0 cents in support and supported access paid 460 cents. The unmodified small towns made no income-support transfers during the measured interval. Publicly funded clinic fees did settle. At this size and duration supported access reduced work barriers on both seeds, while completed care changed in opposite directions. Neither permanent satisfaction nor an automatic relationship between happiness and laziness is a rule in this model.

Both settings conserved money and food. Restoring active appointments reproduced the uninterrupted outcomes and both final hashes. The five-minute publisher matched direct advancement on the same day. The checker rejects a forged clinical ledger, a dropped appointment, historical water testimony assigned to a later address, a reviewer attesting to their own mix, and an attempted overwrite of the original version-9 save. The pre-existing 384-resident first-day reference reproduced its historical hashes. The extended profile still needs its own 5,000- and 10,000-resident tests.
