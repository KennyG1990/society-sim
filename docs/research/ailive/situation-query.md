# SPEC-912 C5 - RECONCILE: the situation query, retrieval for every mode (read-only, 2026-10-28)

Archived AiLive research. Source last edited 2026-10-29. This historical document describes AiLive. [Original Notion page](https://app.notion.com/p/4084618ed15b81908505f4548c49951f) · [Society Sim research guide](../README.md)

<b>Status:</b> reconcile only, read only. Nothing is built. Ken ruled on 2026-10-28: "retrieval next". Land M5, then <b>C5</b>: the retrieval query is built from the whole situation and feeds every mode. Then Phase 3 scoping. This page is the what-exists / what-is-proposed, shown to Ken before any code (the reconcile-first rule).

<b>Binding text.</b>

- SPEC-416 v2 §5, the retrieval fabric: each provider declares a namespace, scope, source, authority, freshness, priority, character budget and dedup keys, and runs <code>query(turn)</code>, then <code>retrieve(turn, query)</code>, then <code>render(items, turn)</code>.
- §5.2: authoritative and non-authoritative material stay distinct in the prompt.
- The SPEC-912 contract §9.1: the query is planned from the whole situation, not the last line alone.

## 1. What exists today (code census, HEAD a2c416e + working tree)

| Mode (share of prompt tokens) | Compiled? | Has a query? | What is retrieved, by what |
| --- | --- | --- | --- |
| conversation (11.4%) | yes | <b>the player's line</b> (embedded once: <code>ctx._qv</code>) | memories (<code>RecallFor</code>, by meaning + words, P4a); the orders manual by meaning (R3 <code>ManualByMeaning</code>); the Code when the line is about the law; doctrine recall by the line |
| plan reviews (36.1%) | yes (M1) | <b>the situation text</b> (<code>OfficerContext</code>, #489) | memories by the situation; doctrine recall and the Code by the situation. Nothing else is selected: the plan, the receipts and the orders are fixed blocks |
| officer reports | no (part of the rest) | the situation text (<code>OfficerContext</code>) | as plan reviews |
| councils (17.3%) | yes (M2) | <b>none</b> | fixed blocks: realm, happened, grievances, intel ledger, harms, econ, battles. Everything the census holds goes in |
| governors (12.2%) | yes (M3) | <b>none</b> | fixed blocks: roster, outcomes, books. No memory of his own, no world events |
| news (9.9%) | yes (M4) | <b>none</b> | the feed after a cursor (recency), the war line, and the galaxy snapshot. <b>Live: the snapshot is 3,427 of 4,825 characters (71%)</b> |
| autonomy (6.1%) | M5 (deploying) | <b>none</b> | what the faction knows (<code>f.known</code>, its own sightings, cut at 900 characters); outcomes |

The compiler (<code>CompileDecisionEnvironment</code>) already supports async <b>fetches</b> before rendering (plan reviews use one for <code>OfficerContext</code>). The registry already carries a section and an authority per provider. Neither the budget (C2) nor the A-J order (C4) is applied yet. C2 runs in shadow only.

## 2. What C5 proposes

1. <b>One situation per compile.</b> A fetch step builds <code>T.situation</code>:
   - a short text summary: who decides, where, what is happening, what is at stake;
   - its <b>entity keys</b>: sector names, faction ids, ship idcodes, officer tokens;
   - optionally, one embedding of that text.

   <p>
   The summary is written by code from the mode's own facts (no LLM), the same way <code>OfficerContext</code>'s situation is today. The embedding is cached by a fingerprint of the situation, so an unchanged situation embeds once.
   </p>
2. <b>Retrieving providers read it.</b> They do not each re-derive a query. In order of measured value:
   - <b>world/news events by relevance</b>, for councils, news and governors. Today councils get everything and news gets recency plus a 3.4k snapshot. Selection is by entity overlap with the situation (cheap, no embedding), then by recency. Every pick and every drop is named in the briefing record;
   - <b>memories by the situation</b>, for governors (the station manager has a card) and autonomy (the AI commander, where he has one), as <code>OfficerContext</code> already does for officers;
   - <b>the faction's intel ledger by relevance</b>, for councils and autonomy, instead of the first N;
   - doctrine and the Code by the situation: already done for officers, then extended to councils (the realm's own law, #888).
3. <b>Truth labels kept</b> (§5.2 and Ken's governing principle, truth in the data and character in the reading). A retrieved item keeps its label: engine fact, report, rumour or belief. Retrieval selects; it never relabels.
4. <b>The OFF switch</b> is a SETTINGS row, "Briefings chosen by the situation": OFF / BY NAMES / BY NAMES AND MEANING. OFF is today's fixed blocks byte for byte, held by each mode's existing parity gate. BY NAMES costs no LLM calls. BY NAMES AND MEANING adds one cached embedding per changed situation (category <code>embed</code>, #906).

## 3. Measure first (the measure-the-live-state rule), before any build

- <b>Q1.</b> For each mode, how many characters each fact block spends live, and how many of its items mention an entity in the situation. This uses the briefing records already in the log (<code>[PROMPT] #n <mode> ... piece=chars</code>), plus an offline pass over the census fixtures.
- <b>Q2.</b> The newscast snapshot: of its 3,427 characters, how much concerns the cycle's own developments and war fronts.
- <b>Q3.</b> Councils: how many of the happened, intel and harms items name the realm, its enemies or its sectors.
- <b>Q4.</b> For the floor model (gpt-oss-120b), a before/after on 3 fixtures per mode. Does the decision change, and does it get worse? The memory rule: success is a spread of reactions, never a uniform rule.

### Q1 measured live (2026-10-28, the briefing records in the debuglog)

| Mode | Records | Last size | Largest pieces |
| --- | --- | --- | --- |
| councils | 8 | 9,446 chars | <code>council.moves</code> 4,094 (43%), <code>council.realm</code> 1,975 (20%), <code>council.harms</code> 971 (10%), <code>council.doctrine</code> 571 (6%) |
| governors | 7 | 3,303 chars | <code>gov.rules</code> 608 (18%), <code>gov.role</code> 527 (15%), <code>gov.outcomes</code> 460 (13%), <code>gov.output</code> 365 (11%) |
| news | 2 | 4,825 chars | <code>news.snapshot</code> 3,427 (71%), <code>news.task</code> 613 (12%) |

<b>What this changes in the plan.</b>

- <b>The newscast snapshot is the single biggest selection win.</b> It is the GALAXY SNAPSHOT: every hot pair and every short station. That is C5b's first target. Select by the cycle's developments and war fronts, and name what is left out.
- <b>The council's biggest piece is its legal moves (43%).</b> That is not a situation-retrieval problem. It is SPEC-416 v2 §6's Tier 0 / Tier 1: a compact index of every legal move, with full detail (reasons, terms, fronts) only for the moves the situation touches. C5 provides the situation, and the move detail is selected by it. The council still sees every move it may make, by name. This is a new slice, C5f.
- <b>Governors are small and mostly fixed instruction.</b> Retrieval saves little there; their value is memory (C5c).

### Q2 measured live (2026-10-29, the newscast at t=246628)

The MD cue (<code>AIC NEWSCAST cue:</code>) and the briefing record (<code>#6 news ... news.snapshot=3427</code>):

| Part of the snapshot | Characters | What it is |
| --- | --- | --- |
| hot ("active war fronts") | 3,390 | the whole galaxy hostility matrix: <b>158 faction pairs</b> (107 at war, 51 hostile) |
| econ (stations in supply crisis) | 0 | empty this cycle |
| trib (tributary tensions) | 0 | empty this cycle |

- Only <b>47 of the 158 pairs (962 characters, 28%)</b> involve a faction that lost warships this cycle (the war line: argon, pioneers, scavenger, xenon).
- The rest is standing background that never changes: the most frequent factions are xenon 24, khaak 24, yaki 23, buccaneers 21, terran 19 (the pirates and the machines against everyone).
- The same 3,427 characters went out in both measured newscasts.

### C5b proposal (news first; councils' world selection after Q3)

1. <b>The news situation names the cycle's own news.</b> Its factions come from the war line and from the actors of this cycle's developments (the fresh world events), not from the snapshot that C5b selects from. This fixes the C5a news builder, which read the snapshot pairs.
2. <b>The snapshot keeps what the situation names.</b> Every pair with a faction in the situation stays as the engine wrote it. The rest becomes one line that says it was left out: "and N other standing hostilities - most of them the X, the Y and the Z against most realms". Supply crises and tributary tensions are kept whole: they are small and each is its own news.
3. <b>Truth labels kept.</b> The snapshot is engine data and stays engine data. The briefing record names what was kept and what was left out (<code>news.snapshot=...[kept 47 | 111 left out]</code>).
4. <b>The switch.</b> SETTINGS > OTHER > CONNECTION "Briefings chosen by the situation": OFF / BY NAMES / BY NAMES AND MEANING (C5e). OFF is today's prompt byte for byte, held by newsparitygate.
5. <b>Expected:</b> about 962 + 120 characters instead of 3,427, so about 2,300 fewer per newscast (45% of the news prompt).
6. <b>Q4 before the default is chosen:</b> 3 newscast fixtures x 2 arms (OFF / BY NAMES) on the floor model (gpt-oss-120b). Count the fronts reported that the war line and developments support, the fronts invented, and whether the standing background is still acknowledged. BY NAMES becomes the default only if it is not worse; otherwise the default stays OFF and the numbers are reported.

### Q4 measured on the floor model (2026-10-29, tools/news\_floor\_probe.py, n=1 per fixture and arm, 6 calls)

The real newscast prompt (the census handler, the live 158-pair list), posted to the local Player2 app as the mod does. The server reported <code>gpt-oss-120b</code> for every call.

| Arm | Valid | War fronts reported (of the warring factions) | Factions mentioned outside the cycle's news | Prompt tokens (LIVE / ECON) |
| --- | --- | --- | --- | --- |
| OFF | 3/3 | 10 | 21 | 1,894 / 1,882 |
| BY NAMES | 3/3 | 10 | 23 | 1,106 / 1,094 |

- The snapshot in the LIVE fixture: 67 pairs kept (those naming one of the 7 factions in the news), 91 left out ("most of them involving khaak, yaki and buccaneers"); 3,390 -> 1,561 characters; the whole prompt 5,055 -> 3,190.
- The quiet fixture names no faction, so both arms got the same prompt and the same reply.
- Limits: one sample per arm. The third column is crude: most of those factions are in the kept pairs or the summary line, and the anchor's identity names every faction; it does not separate grounded from invented war claims.
- <b>Decision, by the rule Ken approved (not worse on validity or fronts covered): the default is BY NAMES.</b>

## 4. Slices (after Q1-Q4, each with its gate and probes)

1. <b>C5a:</b> <code>T.situation</code> built for every compiled mode, logged in the briefing record. No selection yet: parity holds byte for byte.
2. <b>C5b:</b> world/news selection by names for councils and news, behind the switch (BY NAMES), measured against Q2 and Q3.
3. <b>C5c:</b> memories by the situation for governors and autonomy.
4. <b>C5d:</b> the intel ledger by relevance for councils and autonomy.
5. <b>C5e:</b> BY NAMES AND MEANING, the cached embedding.

After these comes Phase 3, scoping: who is allowed to know what, starting with #112 (F26).

## 4b. C5f reconcile (draft, read-only, 2026-10-29): the council's legal moves

<b>Live:</b> council.moves = 4,822 / 3,308 / 4,218 characters in the last three councils (about 45% of each prompt).

<b>What exists (aic\_strategy.lua StratLegalActions + the plan's first step):</b> one exact JSON line per legal move, so the floor model copies it.

- Per faction at war: seek\_peace, demand\_reparations, surrender, accept\_peace (with THEIR TERMS and THEIR WORDS), and reinforce\_front once per front (THE FRONT).
- Per faction at peace: offer, accept or break alliance, and denounce.
- ultimatum: YOUR REASONS, the dated grounds, several per target.
- declare\_war: its casus belli or the ultimatum's reasons.
- Module moves (trade war, #890 demands) bring their own text.

The census fixture has 11 moves (1,401 characters). The live text is not logged, only its size, so how much of it is reasons and how much labels is <b>not measured</b>.

<b>The risk to state first:</b> the reasons and terms are what a council weighs for war or peace. Ken's rules - the LLM decides, and facts are never filters (#904) - mean any Tier 1 trim must not hide a reason that bears on a move it may choose.

<b>Proposed, in order:</b>

- <b>C5f-0 (an instrument, no prompt change).</b> The briefing record counts the moves: how many, by kind, and the characters in reasons, terms and fronts (<code>council.moves=4822[23 moves: 9 war-side, 6 ultimatum ...; reasons 2,100]</code>). Parity held byte for byte. This measures where the 45% goes.
- <b>C5f-1 (after the measurement, shown to Ken).</b> SPEC-416 v2 s6 Tier 0 / Tier 1. Every move keeps its exact JSON line. The long detail is kept for the targets the situation names and shortened to a count for the rest ("3 dated reasons on record - say the move to see them"). This is only built if the measurement shows the bulk is in detail the situation does not touch, and only if a floor test shows no change in which moves the councils choose.

## 5. D13 follow-up found during this reconcile

<code>OfficerContext</code> (plan reviews and reports) reads only the <b>substantive</b> rank (<code>RankOf</code> without the seed). After D13, an acting officer's plan review would say "Lieutenant, your own ship" while his conversation and the order gate grant his post's command. The fix makes <code>OfficerContext</code> use the acting rank only when <code>RankForCommand</code> says the seat raised it, and label it APPOINTMENT. It is in the same batch as D13; the plan parity fixtures have no seats, so they are unchanged.

## 4c. C5f-0 measured live (batch 55, deployed 2026-10-29)

The briefing record now breaks council.moves down by part. <b>Council 1</b> - Teladi, t=260005, 7,664 chars in all:

<code>council.moves=3034[moves:25 line:2839 reasons:128 terms:0 fronts:0 words:0 named:10/1236 kinds:break_alliance=2,demand_reparations=2,denounce=15,hold=1,seek_peace=2,surrender=2,ultimatum=1]</code>

- <b>94% of the moves block is the move lines themselves</b> (2,839 of 3,034). Reasons, terms, fronts and their words are 128.
- <b>15 of the 25 moves are </b><b><code>denounce</code></b>, one exact JSON line per realm at peace.
- 10 moves, 1,236 chars, are about a faction the situation names.

<b>What this changes:</b> the C5f-1 draft trimmed detail for targets the situation does not touch. On this council that saves at most 128 characters.

The bulk is repeated same-kind lines. The candidate C5f-1 instead groups the same move for many targets into ONE line: <code>"action":"denounce","target":"<one of: argon, boron, ...>"</code>. The target list is exact, and every move and target is still visible.

That has to be measured on the floor model. Does it still pick legal targets, and does the choice of move change?

Decision after 3+ councils, shown to Ken before any build.

<b>Council 2</b> - Buccaneers, t=260606, 4,483 chars in all (C5d-0 deployed in batch 56):

- <code>council.intel=1068[kept:5 named:0 left:26 named-left:0 | 26 left out]</code>. The realm holds <b>31 intel rows</b> and reads 5. <b>None</b> of the 31 is about a faction its situation names (itself, its wars, its allies). Relevance crowds nothing out here, because nothing is relevant by name.
- <code>council.moves=108[moves:1 ... kinds:hold=1]</code>: a realm with one legal move.

<b>Reading so far:</b> C5d-1 (rank intel by relevance) would change nothing for this council.

- If the 26 left-out rows matter, the question is <b>age and source</b>, not names. 26 rows piling up suggests the ledger keeps stale reports.
- Next: count rows by age across 3+ councils before proposing anything.

<b>Council 3</b> - Holy Order, t=261205, 14,137 chars in all:

- <code>council.moves=5277[moves:34 line:4338 reasons:668 terms:40 fronts:155 words:0 named:14/2171 kinds:accept_peace=1,demand_reparations=4,denounce=12,hold=1,reinforce_front=1,seek_peace=4,surrender=4,ultimatum=7]</code>
- <code>council.intel=1019[kept:5 named:0 left:1 named-left:0]</code>

<b>C5f-0 result over 3 councils:</b>

| Council | Moves block | The move lines | All detail | Most repeated kind |
| --- | --- | --- | --- | --- |
| Teladi | 3,034 | 2,839 (94%) | 128 (4%) | denounce x15 |
| Buccaneers | 108 | 65 | 0 | hold x1 |
| Holy Order | 5,277 | 4,338 (82%) | 863 (16%) | denounce x12, ultimatum x7, seek\_peace / surrender / demand\_reparations x4 each |

<b>C5f-1 proposal (for Ken - nothing built):</b> group same-kind moves into ONE exact line with the legal target list. For example:

<code>- "action":"denounce","target":"<one of: argon, boron, paranid, ...>" = denounce one realm at peace with you</code>

- Every move and every target stays visible, and the JSON form stays copyable.
- Detail is kept wherever it exists: an ultimatum keeps its dated reasons per target, peace keeps THEIR TERMS. Grouping touches only kinds whose lines differ by target alone (denounce; seek\_peace, surrender and demand\_reparations without terms).
- <b>Expected:</b> Holy Order saves about 1,000-1,500 chars (12 denounce lines plus 12 war-move lines into 4 lines); Teladi about 1,300.
- <b>Gate before the default:</b> the census fixtures byte for byte with the switch OFF. A floor-model probe (gpt-oss-120b, 3 councils x 2 arms) checks that the chosen move and target are legal and the move choice does not shift.
- <b>SETTING:</b> "Council moves listed" FULL / GROUPED.

<b>C5d (intel by relevance) over 3 councils:</b> named-left is 0 in all three. Relevance would change nothing. Not proposed. The Buccaneers' 26 left-out rows point at ledger age instead, which is a separate question.
