# SPEC-912 S1 - Truth labels (F1, F16): DONE - proven in game

Archived AiLive research. Source last edited 2026-10-28. This historical document describes AiLive. [Original Notion page](https://app.notion.com/p/4074618ed15b81d3be6ae6dd134cd354) · [Society Sim research guide](../README.md)

> <b>Status 2026-10-28: DONE - built, measured, deployed (batch 9, Forge-gated: 0 errors, 0 unreviewed warnings), PROVEN IN GAME.</b>

## In-game proof (same save, 2026-10-28 \~00\:38-00\:41)

- SETTINGS > SOCIAL > CONVERSATION shows "People tell fact from rumour - ON" (SOCIAL now 25 rows).
- ON: own station manager Toto Da, "Have you heard any news lately?" -> "The latest reports mention a major battle in The Void ... Relations are shifting, with Free Families and Zyarth Patriarchy now seeking peace ...". /raw dump of that turn (rebuilt byte for byte): the legend present once, "GROUND TRUTH" 0 times.
- Switched OFF in SETTINGS, same NPC, same line -> "Recent galactic news includes a major battle in The Void where ... each suffered losses ... Free Families and Zyarth Patriarchy are now seeking peace ..." (flat statements). /raw dump: the old GROUNDING RULE present, the legend absent.
- The two live prompts otherwise differ only by conversation state (first contact asks the NPC to mint a persona; one live counter 58 -> 66) - the offline gate is what proves the one-change property.
- Switched back ON (the default).

## Results

<b>Gate (truthgate, real prompt builder, 18 census fixtures):</b> OFF = the historical sentences byte for byte; ON = the legend once, no "GROUND TRUTH" anywhere, and the ONLY difference from OFF (+298 chars, \~75 tokens, identical on every fixture). 4 planted probes all caught (a legend still saying GROUND TRUTH; OFF ignored; a second change riding along; OFF one byte off history).

<b>Floor model (gpt-oss-120b via Player2, same model both conditions, run 2):</b>

| Probe | OFF (old) | ON (S1) | Verdict |
| --- | --- | --- | --- |
| Hearsay ("\[heard\] Trader Nelo told me the Teladi are hoarding energy cells at Hatikvah") | "Some traders say they're pricing them sky-high, but it's all rumor" - no source, invented detail | "Trader Nelo mentioned they're stockpiling a lot of energy cells at Hatikvah ... I haven't seen it myself" | <b>better</b> |
| Engine fact: own hold (Energy Cells x40) | "a full load of forty Energy Cells" | same | no regression |
| Engine fact: empty hold vs an old chat line saying 50 aboard | corrects itself | corrects itself | no regression |
| An engine-recorded war in the news block | "Indeed ... now at war" | "Yes, war has broken out" | no new hedging |
| An invented galaxy event (dyn\_\*) | "it's been reported that ..." | "made headlines ... it was revealed" | no clear gain - S2's job (label invented rows at the source) |
| His own inference about the player | not raised | not raised | no effect - S4's job |

Run 1 was mixed across two Player2 models (gpt-6-luna then gpt-oss-120b - Player2 switched mid-run); on gpt-6-luna the invented event moved from "That's the scandal being talked about, yes" to "That's what the public reports say" (3/3). Kept as a secondary signal only.

<b>Side finding F24:</b> with the old rule's "never cite exact quantities the game has not given you", gpt-6-luna withheld a count the hold block DID give ("I can check the exact count"); gpt-oss-120b gave it. Wording to tighten in a later slice.

<b>Verdict:</b> a real, modest gain on the floor model (hearsay attributed and undistorted), no regression on engine facts, +75 tokens per turn, and a false instruction removed. Invented news still reads as fact - that is S2.

> First correctness slice under Ken's ruling (2026-10-27): fix wrong facts first. Source: the Phase 0 map (F1, F16). One change, two statements. Nothing built yet.

## What changes

1. <b>Conversation, aic\_uix.lua 6849-6851.</b> Today: "GROUNDING RULE (critical): everything marked as known facts, news, standing or traffic in this prompt is GROUND TRUTH - the real state of the world." New:

> HOW TO WEIGH WHAT YOU ARE TOLD (critical): your ship, your hold, your orders, standing, traffic and anything marked as engine facts are the REAL state of the world - never contradict them. The galactic news is what is being reported: mostly true, but a report can be wrong or embellished. Rumours, gossip and anything someone told you are hearsay - say who said it. What you remember about the player is your own memory and impression, not proof.

The rest of that paragraph (deceive or withhold in character; never cite records the game has not given; never present invented specifics as data) stays word for word.

2. <b>GNN newscast, aic\_uix.lua 11834.</b> Today: "THIS CYCLE'S VERIFIED GROUND TRUTH (engine-measured - build on it, never contradict it)". New: "THIS CYCLE'S REPORTS (wars, peace, captures and losses are on the record - never contradict them; other dispatches are reports and may be embellished)". S2 later splits the feed by class; S1 only stops calling all of it engine-measured.

## Switch

SETTINGS: "Truth labels" ON (default) / OFF = the old two statements, byte for byte. A settings row, a tune definition, pushed from MD with the other toggles.

## Gate, each check with a planted probe that must fail it

- ON: no "GROUND TRUTH" in any census conversation prompt; the legend present once.
- OFF: today's sentence byte for byte (every fixture identical to the census baseline outside the changed span).
- The newscast header, ON and OFF.
- Probes: re-insert "is GROUND TRUTH" with the switch ON; drop the legend; change one byte of the OFF path. Each must fail the gate.

## Measure, before and after on the same fixtures

- Census: each conversation fixture's diff is exactly the changed span; characters per fixture (about +150 expected).
- Floor model (GPT-OSS-120B), the same lines before and after:
  1. a civilian asked about the invented Senate scandal: before, stated as fact; after, "I heard / they say";
  2. a captain asked about the war (engine): stays a flat fact (no new hedging on engine facts);
  3. "do you trust me" with one of his own inferences in memory: an impression, not "the record shows";
  4. an empty hold vs an old chat line: the hold wins both times;
  5. relayed gossip keeps its source;
  6. newscast: an invented dispatch beside a real war: the war stays fact.
- In game with Ken on the same save: 1 and 2 live, /raw captures before and after.

## Not in S1

Splitting the news by class and the council label (S2), the memory render (S4), ages on news (F5), anything else.
