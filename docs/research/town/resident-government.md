# Resident government and the town economy

Historical research, edited for host-independent terminology. [Research guide](../README.md)


A resident government gets one specific power in this experiment. It sets which municipal service gets first claim on available workers and treasury money when housing maintenance and refuse collection compete. The current 4% wage levy, treasury, contractors, shops and households are the same accounts and residents as in the underlying town. A new administration inherits already booked wages and work. A vote can change a priority immediately. A repair or a refuse collection still requires funded work at the site.

## What residents decide

Each seven-day term has two independent questions. Who may set the town's spending priority? And what territorial relationship do people favor? A democratic republic is a coherent combination. South Africa expressly establishes both principles in its founding provisions. The authority a center exercises over other jurisdictions is a separate relationship and can change over time, as the UK Parliament's history of the Dominions illustrates. [South African Constitution, chapter 1](https://justice.gov.za/legislation/constitution/chp01.html) · [UK Parliament on territorial legislative autonomy](https://www.parliament.uk/about/living-heritage/evolutionofparliament/legislativescrutiny/parliament-and-empire/parliament-and-the-american-colonies-before-1765/the-settler-colonies-legislative-independence/)

Residents get an opportunity to vote on returning home. Fatigue can reduce participation. Each person can approve any number of the three domestic arrangements, including none. The highest approval total needs a strict majority of ballots cast and at least half the town must have participated. A tie or failure to ratify returns the preexisting caretaker service priority for the term. Everyone in the simulated census counts toward quorum. The current model does not track legal voting age. Custody and never reaching home can prevent participation. The simulation supplies the three constitutional procedures and the opportunity to vote. Residents can grant, withhold or renew consent under those rules.

| Domestic authority | Who decides how the budget prioritizes work |
|---|---|
| Direct assembly | Each participant chooses balanced service, housing or sanitation. The unique leading service receives priority. |
| Ward council | Residents choose among willing local nominees who have publicly declared their service platform. Each represented ward supplies one seat. A majority of occupied wards must return a seat; the unique leading platform among delegates carries. |
| Term executive | Residents elect a named candidate citywide. The elected officeholder's published platform sets the priority until the next count. |

Ties for an office leave it vacant. A tied or inquorate service decision leaves the caretaker priority in effect. Natural tendencies to favor voice, representation or a single officeholder differ by person. A resident's own recent experience of a refuse closure or disrupted sleep raises the priority they give the corresponding service. Experiencing that harm during the incumbent's term after it prioritized that service can reduce their approval of the governing arrangement. These weights are game assumptions. All three authorities can prioritize the same service. There is no rule linking someone's poverty to a particular constitution.

The independent territorial ballot permits home rule, federation or imperial authority. A majority can petition for one of them. The vote of the center establishes the center's preference. There is one town in the current runtime, so the petition has no outside counterparty. A functioning empire needs another governed population, a jurisdiction, actual obligations or transfers, evidence of how authority is exercised, and the subject population's distinct consent or resistance. Building those systems is a regional milestone.

## Economic feedback and public information

A funded sanitation order can pay a firm, reserve the worker's wage and send a crew to a loading area. Removal reduces the refuse backlog used to close shops. A housing repair can reduce the wear that disrupts a resident's rest. When neither service has funds or available workers, both can remain undone. The labor levy and actual completed jobs, market visits, food sales, individual hunger, funds still committed and treasury balance reveal what happened after the decision. Changes to general tax rates, bank charters, private stock management, civil rights and election law are separate authorities in this version.

The public record contains turnout, aggregate approvals, public platforms and officeholders, decisions, and fiscal and service counters at each count. Publication does not identify a resident's ballot or put it in their ordinary voice memory. Private saved markers prevent double voting and remember the timing of two firsthand service experiences. State is bounded to the current ballot and eight previous counts.

The standard world report also exposes `government.serviceOutcomes`. For each retained count, it shows the proposed and effective priority, change in treasury balance, gross municipal wages actually settled, housing repair units and refuse loads collected since the count. A closed interval ends at the next count. The open interval ends at the requested simulation minute. Inherited orders can settle under a new administration, private repairs can contribute to improved housing, and routed collection can precede payroll. These are observations during a term. Attributing an individual booking to the administration that authorized it requires the booking and wage receipts. Before the first count the interval list is empty. Reading it leaves the save format and balances unchanged.

## Running the experiment

Use `town.cmd world --load ORIGINAL --government resident --company-stock managed --until MINUTE --save NEW_SLOT`. The `advisory` control counts the same ballots and leaves the original service priority in force. Continue either slot with `world --load`. A binding town rejects an external `--policy` change, and a saved ballot cannot switch authority mode. Version 31 preserves the open ballot and all company and district accounts. Previous profiles keep their existing calendars. Restore the original save to undo the experiment.

Run `python -B backend/town/check_government.py --entry backend/town/town.cmd --out RESULT.json`. Add `--source DAY90_SEED41_5000` for the retained 5,000-person trial. In the smaller town the tester also replays a count from one minute before the deadline. The controlled ballots change only the constitutional and territorial tallies. Actual service choices, candidates, voting for officers, jobs, stock, and cash stay the same.

The comparison records the first effective policy difference and pairs daily readings of treasury-funded contracts, repairs, refuse, work, food production, deliveries, shelf and backroom inventory, sales and maximum hunger. Each first difference includes the previous matching observation and the first sample at which the towns differed. Effects within one day can fall between samples. A zero end difference can follow an earlier divergence. Final figures also compare taxes, segregated cash accounts, shop closures, disturbed sleep and households unable to afford one portion. Whole-world hashes verify replay. An economic finding requires a difference in the observed accounts or services.
