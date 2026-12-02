# Research documentation

This is the reading and evidence guide for Society Sim. To understand how an NPC can answer “How do you know?”, start with the three design sources below. To see how often the implementation gave the right answer, go straight to the [held-out dialogue results](../evidence/sourced-dialogue-v1/README.md). To wire it into a game, use the [current API guide](../sourced-dialogue.md).

The [RAG domain spec sheet](../rag-domains.md) maps the thirteen research categories and the procedural skill extension to the public API and executable tests.

## Memory, semantic retrieval and prompt compilation

| Question | Research to read | What it contributed |
| --- | --- | --- |
| How should the game find an older memory when the player uses different words? | [RAG and RoleRAG engineering reference](ailive/rag-and-rolerag.md) and [RAG types for role-playing games](ailive/rag-types-for-games.md) | The first report covers retrieval math, lexical and vector search, reranking and evaluation. The second explains whose knowledge is being searched, including personal memory, faction intelligence and public lore. Both include their original bibliographies. |
| Which evidence can this NPC share with this listener at this time? | [AiLive semantic retrieval and knowledge boundaries, SPEC-912](ailive/semantic-retrieval-spec-912.md) and [Phase 0 implementation census](ailive/semantic-retrieval-phase-0.md) | Scope, provenance, time, disclosure and an explicit empty result. The census records concrete misses, including a rule lookup that recognized “desertion” and missed “deserts.” |
| What goes into the model’s limited context? | [Canonical agentic prompt compiler, SPEC-416 v2](ailive/canonical-prompt-compiler.md) and [Brickward’s NPC memory and prompt compiler](brickward/brickward-memory.md) | Where world facts, model decisions and executed changes get their authority. The Brickward note follows a resident’s explanation back to evidence and budgets the work. |
| Which upstream ideas held up in practice? | [Society Sim’s audit of AiLive](../ailive-memory-research.md) and [portable retrieval validation](../rag-validation-research.md) | The audit links to the exact scorer, archive, compiler and fixture revisions. On the 45-question replay the intended memory appeared in the top three on 28 questions with words alone, 38 with half the vectors and 43 with all vectors. The validation note also records false matches after the correct answers were removed. |
| What can go wrong even when retrieval returns something? | [Governor evaluation](ailive/governor-retrieval.md), [truth-label experiment](ailive/truth-labels.md) and [situation-query experiment](ailive/situation-query.md) | The governor study found unrelated reports on four of eight empty queries. The other studies examine attribution and prompt compression. Each records the scenario and the limits of its test. |
| How can a weak model speak for a character without inventing an action? | [Player2 message-placement research](ailive/player2-message-placement.md), [Laya Arek briefing and replay](ailive/ailive-factual-briefing.md) and [Society Sim’s baseline-model design](../baseline-dialogue.md) | One AiLive character promised to transmit information she did not possess. The same briefing, replayed with an explicit statement about her evidence, changed what the model said. Society Sim tests the actual line and its citation. |

## When two accounts disagree

Nell said a crate arrived by bicycle. Otis said it arrived by cart. Both accounts reached the player with correct citations, but the reviewer missed the expected disagreement label. The wording leaves open whether they saw the same leg of the delivery. [Original analysis and worked examples](../dialogue-conflict-research.md)

| Primary research | How it informed this investigation |
| --- | --- |
| [de Marneffe, Rafferty and Manning, *Finding Contradictions in Text*](https://aclanthology.org/P08-1118/) | Compare the claims inside two reports. Two people can truthfully report that they heard incompatible things. |
| [Pratapa and colleagues, *Cross-document Event Identity via Dense Annotation*](https://aclanthology.org/2021.conll-1.39/) | Check whether the reports describe the same occurrence, time and part of an event. |
| [Thorne and colleagues, *FEVER*](https://aclanthology.org/N18-1074/) | Score the verdict together with its evidence and allow insufficient information as an outcome. |
| [Ribeiro and colleagues, *CheckList*](https://aclanthology.org/2020.acl-main.442/) | Use controlled variations such as changing the day, object or delivery leg to see when the expected result changes. |
| [Kamoi and colleagues, *WiCE*](https://aclanthology.org/2023.emnlp-main.470/) | Background reading on checking each part of a claim against its supporting evidence. The released engine makes no claim to implement WiCE’s evaluation method. |

The experimental reviewer identified **5/6** expected conflicts and **6/6** compatible pairs. The packaged reviewer scored **2/6** and **6/6** on the same comparisons. Both missed the courier, so the experimental wording failed the condition for adoption. [Paired responses](../evidence/sourced-dialogue-v1/alignment-paired.jsonl) · [Frozen cases](../../tests/fixtures/conflict-alignment.json) · [Predeclared decision](https://github.com/KennyG1990/society-sim/issues/3#issuecomment-7309932021)

## Studies run on Society Sim

| Study | What the record contains |
| --- | --- |
| [Single-account dialogue on GPT-OSS-120B](../evidence/gpt-oss-120b/README.md) | Source selection and spoken paraphrases, corrected errors, actual model responses and the 20-question fresh test. |
| [Multi-source dialogue and follow-ups](../evidence/sourced-dialogue-v1/README.md) | 36/36 development questions and 23/24 fresh questions. The extracted package repeated the same 23/24. Includes raw responses, scoring rules, timing and earlier misses. |
| [RAM and language choice](../performance/process-memory.md) | Measured working set, private commit and managed heap for the .NET implementation, plus Microsoft, Rust and Android engineering references. A matched Rust implementation has yet to be measured. |
| [Long-session latency](../performance/session-latency.md) | 10,000 active identities, accelerated histories, population turnover, background saves and restore measurements. The report gives the actual wall-clock duration. |
| [Game-host integration research](../connect-your-game.md) | The Pokémon, X4 and GTA adapter designs link to the game data, mod interfaces and emulator documentation used to identify the available hooks. |
| [Provider contracts](../rag-validation-research.md#provider-limits) | Player2 and OpenRouter documentation for embeddings and structured responses. The live dialogue results above identify the provider and model actually tested. |

## Research behind the inherited town simulation

The optional town scenario came from Brickward City. These first-party notes preserve its reading lists, study designs and reported observations. Some describe experiments outside the town runtime or mechanics proposed for a future game. The [engine roadmap](../engine-roadmap.md) tracks what is available through the portable API.

| Subject | Original project research in this repository |
| --- | --- |
| A life in a city | [Life and society](brickward/life-and-society.md) draws on time-use surveys, household data, transport, utility and municipal sources. [Resident database and personas](brickward/resident-database.md) records the first representation of a resident. |
| Learning, personality and personal history | [Culture, cognition and family roles](brickward/culture-cognition-and-roles.md), [survival and learning](brickward/survival-and-learning.md), [needs and exploration](brickward/needs-and-exploration.md), and [resident relationships](brickward/resident-relationships.md). |
| Purpose, philosophy, art and institutions | [Purpose and art](brickward/purpose-and-art.md) covers the Calhoun experiments, boredom, motivation and creative work. [Inner life and neighborhood economics](brickward/inner-life-and-economics.md) records Jung, Watts, Marcus Aurelius, Socrates through Plato, early Buddhist texts and economics. [Household and institution books](brickward/household-and-institution-books.md) covers care, commons governance, culture and agent-based simulation. |
| Capital and government | [Private capital and credit](brickward/private-capital.md) and [resident government](brickward/resident-government.md) distinguish real-world reference material from the rules authored for the town. |
| Science and discovery | [Academia and independent replication](brickward/academia-and-science.md), [simple physical laws](brickward/physical-laws.md) and [the measured drop experiment](brickward/timed-drop.md). |
| Scaling the original town | [Combined 5,000-resident workload](brickward/combined-resident-load.md) and [background autosave comparison](brickward/background-autosave.md) record what ran together and how save durability was checked. |

The archived project notes identify their upstream page, issue comment or exact Git revision. Their original bibliographies link to the papers, official documentation and book editions consulted. The academic papers and commercial books remain at their publishers. Historical AiLive work instructions and deployment reports apply to the upstream project. [Current Society Sim engineering record](https://github.com/KennyG1990/society-sim/issues/3)
