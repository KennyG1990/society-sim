# SPEC-416 v2 — Agentic Prompt Compiler and Retrieval Fabric

Archived project document, revision `a95de230`. The [Notion catalog entry](https://app.notion.com/p/3b14618ed15b81dda904e3ed0b18313e) points to this specification. [Original at this revision](https://github.com/KennyG1990/x4_AiLive/blob/a95de23037436cfec758aad378325b63ae396520/docs/SPEC-416-v2-agentic-prompt-compiler.md) · [Society Sim research guide](../README.md)


**Status:** CANONICAL SPEC — supersedes `SPEC-416-prompt-compiler-context-routing.md`
**Date:** 2026-08-02
**Priority:** P1
**Primary consumer:** Claude Code
**Scope:** AiLive prompt construction, context retrieval, Player2 decision authority, state-transition contracts, observability, and migration

---

## 0. Correction and governing premise

The original SPEC-416 used the phrase “retrieval may not manufacture authoritative state” and framed deterministic code as deciding what is authorized and what executes. That wording was incomplete and materially misleading because it blurred three different kinds of authority.

AiLive is not a flavor layer over X4. Player2 is an **agentic decision layer**. The LLM decides what an NPC or faction says, believes, plans, attempts, negotiates, orders, and changes. Those decisions can produce real, persistent game-state transitions.

The correct model is:

1. **World-state authority** — X4 and AiLive’s persisted records state what currently exists.
2. **Decision authority** — Player2’s LLM chooses what the NPC or faction does next.
3. **Transition authority** — AiLive translates the chosen decision into valid engine operations, applies it, records receipts, and persists the result.

The transition layer is not a replacement decision-maker. It must not silently substitute its own preferred action for the LLM’s decision. It enforces engine reality and invariants, then either applies the decision or rejects it visibly.

Retrieval may absolutely provide authoritative truth when it retrieves from an authoritative source. For example, a current cargo manifest, mandate registry, relationship ledger, faction plan, or engine observation may be retrieved and placed into the prompt as ground truth. The requirement is provenance and freshness, not “never authoritative truth.”

---

## 1. Directive to Claude Code

Rewrite AiLive’s prompt architecture so that Player2 receives the smallest complete decision environment required for the current turn without reducing Player2’s agency.

Do **not** turn the LLM into a classifier, narrator, advisor, or suggestion engine.

The LLM remains responsible for:

- selecting goals and priorities;
- interpreting ambiguous human language;
- choosing whether to act or refrain;
- selecting tactics, plans, phases, targets, and resource commitments;
- deciding dialogue, deception, bargaining, refusal, persuasion, and diplomacy;
- deciding how personality, memory, doctrine, job, rank, relationships, and faction interests affect behavior;
- producing state-changing decisions through registered action and state-transition contracts;
- revising plans and doctrine after outcomes;
- initiating actions without a player request where autonomy permits it.

Deterministic code remains responsible for:

- reading current X4 state accurately;
- retrieving persisted AiLive state accurately;
- exposing real affordances and constraints;
- resolving exact IDs and game objects;
- validating that referenced assets and resources exist;
- enforcing conservation, ownership, idempotency, scope, save safety, and engine invariants;
- translating valid LLM decisions into MD/Lua engine calls;
- rejecting invalid decisions visibly rather than silently replacing them;
- recording execution receipts and outcomes for later LLM reasoning.

---

## 2. The architectural target

Replace the current accumulation of handwritten `sys = sys .. ...` prose with an **agentic prompt compiler backed by a retrieval fabric**.

```text
Authoritative world-state sources
        +
Persistent identity, memory, doctrine, authority, plans, and relationships
        +
Capability and transition registries
        +
Turn query: player message + NPC goals + active plans + current situation
        ↓
Scoped retrieval and relevance ranking
        ↓
Prompt compiler with provenance, budgets, and deduplication
        ↓
Player2 decision environment
        ↓
LLM decision packet
        ↓
Validation and engine translation
        ↓
Real game-state transition + receipt + persisted outcome
```

This architecture uses “RAG” in the broad practical sense: retrieve the relevant state, memories, procedures, affordances, and contracts instead of permanently handwriting every possible instruction into every prompt.

Not every retrieval requires embeddings. Use the cheapest reliable selector:

- exact key lookup;
- structured filtering;
- graph traversal;
- lexical matching;
- rule-based scope selection;
- embedding similarity;
- hybrid ranking.

The common abstraction is a **retrieval provider**, not necessarily a vector database.

---

## 3. Non-negotiable design laws

1. **Player2 retains decision authority.** Prompt reduction must not narrow the NPC into a scripted state machine.
2. **The router loads context; it does not decide behavior.** It selects what Player2 needs to reason, not what Player2 must choose.
3. **Retrieved engine state may be authoritative.** It must carry source, freshness, and scope.
4. **LLM decisions may become authoritative game state.** Once validated and applied, the resulting transition is real and persisted.
5. **Validators enforce reality, not taste.** They may reject impossible or unsafe transitions but must not replace a valid unpopular decision with a “better” one.
6. **No silent substitution.** An invalid action is rejected with a reason and receipt.
7. **No full-prompt fallback.** Low routing confidence broadens retrieval or triggers clarification; it does not automatically restore the entire 21k-character monolith.
8. **No independent RAG silos without shared budgeting and deduplication.** RoleRAG, JobRAG, DoctrineRAG, ActionRAG, IntelRAG, and StateRAG must participate in one compiler.
9. **One canonical declaration per capability.** Model-facing instructions, fields, validators, handlers, and tests must trace back to one capability descriptor.
10. **Built is not proven.** Live observation remains mandatory for state-changing paths.

---

## 4. What the current system does

The current dialogue lane in `AI_Influence.SendDirectChat` constructs one large system message from many concatenated fragments, then appends up to eight previous messages and the current player message.

The system prompt currently mixes:

- exact identity and location;
- persona, backstory, and quirks;
- role and authority framing;
- RoleRAG memories;
- trust, bond, debts, grudges, and commitments;
- job and trade knowledge;
- world events and secrets;
- cargo, fleet, threats, plans, and doctrine;
- D&D/check rules;
- payment, security, diplomacy, vassalage, and item contracts;
- the full captain command and mission-planning manual;
- a broad JSON response contract covering many unrelated output fields.

RoleRAG currently retrieves a bounded set of important personal memories. It is not the principal source of prompt size. The largest avoidable cost is the permanently included action and response-contract prose.

---

## 5. Retrieval fabric

Every prompt source becomes a provider with a common contract.

```lua
provider = {
    id = "state.ship",
    namespace = "state",
    scope = "npc_personal",
    source = "x4_engine",
    authoritative = true,
    freshness = "live",
    priority = 100,
    max_chars = 800,
    query = function(turn) ... end,
    retrieve = function(turn, query) ... end,
    render = function(items, turn) ... end,
}
```

Required metadata:

- provider ID;
- namespace;
- source system;
- owner or knowledge scope;
- provenance;
- whether the retrieved material is authoritative observation, persisted belief, rumor, doctrine, or instruction;
- freshness or timestamp;
- sensitivity;
- relevance score;
- priority;
- character budget;
- stable semantic keys for deduplication.

### 5.1 Proposed namespaces

| Namespace | Purpose |
|---|---|
| `identity` | exact NPC identity plus relevant biography |
| `character` | persona, backstory, quirks, culture, voice |
| `relationship` | trust, bond, debts, grudges, promises, commitments |
| `memory` | RoleRAG personal memories and episodes |
| `job` | professional knowledge, procedures, and heuristics |
| `doctrine` | standard, personal, and taught doctrine |
| `authority` | rank, post, mandate, jurisdiction, obligations, and delegation |
| `goals` | current goals, desires, pressures, mandates, and active plans |
| `state` | live X4 and AiLive state relevant to the decision |
| `world` | public events and observations |
| `intel` | restricted, uncertain, secret, or adversarial knowledge |
| `capability` | what state transitions are available in the current context |
| `contract` | detailed model-facing fields and semantics for selected transitions |
| `output` | the decision-packet schema required for this turn |

### 5.2 Authoritative retrieval is allowed

Examples of authoritative retrieved material:

- current cargo manifest from X4;
- current hull, shields, sector, threats, and fleet roster;
- a mod-owned mandate registry;
- current balances and resource reservations;
- persisted relationship values;
- an active plan stored by AiLive;
- successful execution receipts;
- real world events emitted by engine observation.

Examples of non-authoritative retrieved material:

- rumors;
- NPC beliefs;
- memories of uncertain claims;
- disputed intelligence;
- doctrine and opinions;
- predictions;
- another character’s testimony.

The compiler must preserve that distinction in the prompt. It must not flatten all retrieved text into one undifferentiated “facts” paragraph.

---

## 6. Preserve broad LLM agency while reducing prompt size

A narrow intent router can accidentally censor the LLM by exposing only the actions it already guessed. Avoid that.

Use a hierarchical affordance design:

### Tier 0 — compact universal affordance index

For an agentic NPC, include a compact list of capability families that the current role and context can potentially access.

Example:

```text
AVAILABLE DECISION FAMILIES: converse, negotiate, remember, teach/learn doctrine,
issue ship orders, organize subordinates, plan operations, trade, move resources,
share or conceal intelligence, change diplomatic posture, create or revoke mandates.
Detailed contracts are included below only for families relevant to this situation.
```

This tells Player2 that broader agency exists without sending the full manual.

### Tier 1 — retrieved detailed contracts

Retrieve detailed contracts using all of:

- player message;
- current NPC goals;
- active plan and phase;
- current threats and opportunities;
- role, authority, and owned assets;
- unresolved debts, promises, mandates, and relationships;
- recent outcomes;
- lexical cues and extracted entities;
- embedding similarity against capability summaries.

### Tier 2 — expansion on ambiguity or novel intent

When the LLM’s decision references a capability family for which no detailed contract was loaded:

- do not execute an invented payload;
- return a structured `needs_contract` or clarification outcome;
- broaden the next prompt with the requested family’s contract;
- or ask the player/NPC for clarification when the intent itself is ambiguous.

This preserves unexpected agency without permanently loading every contract.

No second LLM call is required merely to classify the original turn. A contract-expansion turn is allowed when Player2 itself chooses an unexpanded capability family.

---

## 7. Provider-specific design

### 7.1 Identity retrieval

Identity has two layers:

- exact identity record keyed by durable `npcseed`;
- optional biographical retrieval over relevant history, aliases, career, affiliations, and identity conflicts.

The exact identity may be retrieved from authoritative state. Biography may be ranked by relevance.

### 7.2 RoleRAG

Keep RoleRAG for personality-relevant memory.

Improve it by:

- excluding memories already represented in recent dialogue;
- adding a character budget as well as top-K;
- retrieving episodes relevant to the current decision, not just the player’s latest sentence;
- using NPC goals, relationship state, active plan, and current situation in the retrieval query;
- retaining provenance and trust gates;
- logging selected IDs and scores.

### 7.3 JobRAG

Use JobRAG for professional reasoning:

- station management;
- trading and logistics;
- mining;
- policing and security;
- fleet command;
- diplomacy;
- engineering and maintenance;
- faction-specific practices.

JobRAG can include real procedures and heuristics. It must be scoped to the NPC’s profession, experience, and current problem.

### 7.4 AuthorityRAG / authority context

Authority is not merely a hard permission list. Retrieve the relevant authority context:

- post and rank;
- formal jurisdiction;
- current mandates;
- assets and people delegated to the NPC;
- obligations and limits;
- who can overrule whom;
- relevant faction policy or precedent;
- consequences of exceeding authority.

Player2 decides whether the character obeys, exceeds, lies about, negotiates around, or abuses that authority. The transition layer decides whether the attempted state transition is physically and structurally valid and applies consequences.

### 7.5 StateRAG / state retrieval

Retrieve only state relevant to the decision while preserving a compact state summary.

Examples:

- combat turn: threats, hull, fleet, orders, terrain, mission, doctrine;
- trade turn: cargo, known prices, route risk, station offers, funds;
- diplomacy turn: relations, wars, promises, leverage, recent incidents;
- social turn: identity, relationship, recent memory, current location.

State retrieval may be authoritative because it reads authoritative state.

### 7.6 DoctrineRAG

Retrieve doctrine based on the current decision domain and active plan.

Sources may include:

- faction doctrine;
- professional doctrine;
- skill-rationed doctrine;
- personal beliefs;
- taught doctrine;
- lessons from observed outcomes.

Conflicts must remain visible to Player2. Do not deterministically merge them into one “correct” doctrine.

### 7.7 Goal/Plan retrieval

Always retrieve goals, mandates, plans, branches, and unresolved commitments relevant to the current decision.

The LLM must be able to revise them. Plans are not inert context; they are agent-owned persistent state.

### 7.8 World and Intel retrieval

Filter access and scope first, then rank by relevance, recency, credibility, involvement, and active goals.

The LLM decides whether to disclose, conceal, sell, distort, act on, or ignore what it knows.

### 7.9 ActionRAG / ContractRAG

This is the largest prompt-reduction opportunity.

Replace the full handwritten captain manual with canonical transition descriptors and retrieved contract fragments.

Capability families include:

- movement and positioning;
- trade, mining, cargo purchase, and sale;
- subordinate assignment and fleet organization;
- combat, engagement, boarding, and withdrawal;
- formations, policing, salvage, rescue, and resupply;
- mission planning, phases, contingencies, and standing orders;
- payments, contracts, items, and resource transfers;
- diplomacy, vassalage, intelligence, and mandates;
- doctrine learning and revision.

---

## 8. Canonical transition registry

Stop handwriting the same capability in prompt prose, schemas, validators, Lua handlers, MD branches, and tests.

Create one descriptor per state transition.

```lua
TRANSITIONS = {
    patrol = {
        family = "movement.security",
        aliases = { "patrol", "sweep", "keep watch" },
        actor_requirements = { "ship_command" },
        input_fields = {
            sector = { type = "sector_ref", optional = true },
            target = { type = "object_ref", optional = true },
            radius_km = { type = "number", optional = true, min = 1, max = 150 },
            duration_min = { type = "number", optional = true, min = 5, max = 120 },
            recipients = { type = "recipient_set", optional = true },
        },
        decision_semantics = "Choose where, who, radius, and duration. No target/radius means sector patrol.",
        invariants = { "resolved actor exists", "resolved sector exists" },
        handler = "md:aic_opord_execution/patrol",
        receipt = "order_queued",
    },
}
```

The registry generates or validates:

- compact affordance summaries;
- detailed model-facing contracts;
- decision-packet fields;
- validators;
- handler mappings;
- fixtures and gates;
- diagnostic manifests.

The registry does not choose which transition the NPC takes. Player2 does.

---

## 9. Decision packet

The LLM response is not merely a reply plus optional flavor fields. It is a **decision packet**.

Base shape:

```json
{
  "speech": "what the character says",
  "private_reasoning_summary": "brief hidden rationale",
  "decisions": [
    {
      "transition": "patrol",
      "actor": "self or resolved command scope",
      "parameters": {}
    }
  ],
  "plan_updates": [],
  "memory_updates": [],
  "doctrine_updates": [],
  "relationship_stance": {},
  "needs_contract": []
}
```

The final schema may preserve existing field names during migration, but the conceptual model must be explicit: Player2 is returning decisions that can alter world state.

The compiler describes only detailed contracts relevant to the turn, plus the compact universal affordance index.

Unknown transitions are never silently executed. They may produce `needs_contract` so the system can expand context without denying agency.

---

## 10. Validation and execution

Validation asks:

- Does the actor exist?
- Does the target exist?
- Are referenced assets available?
- Are resources sufficient or reserved?
- Is the transition within engine and mod invariants?
- Is the packet idempotent and well formed?
- Can the requested effect be represented by the current implementation?

Validation must not ask:

- Is this tactically smart?
- Is this what the player probably wanted instead?
- Would another doctrine be better?
- Is this character making a bad decision?

Bad but valid decisions are part of AiLive’s agency model.

On rejection:

- reject the exact transition;
- return a reason;
- do not substitute another action;
- expose the refusal or failure to the player when appropriate;
- persist a receipt so the NPC can reason about the outcome later.

---

## 11. Prompt compiler

Create one compiler API.

```lua
local result = AI_Influence.CompileDecisionEnvironment({
    mode = "conversation",
    ctx = ctx,
    card = card,
    text = text,
    recent_turns = card.turns,
})

-- result = {
--   system = "...",
--   included = {},
--   skipped = {},
--   retrieved = {},
--   provenance = {},
--   chars_by_provider = {},
--   affordance_families = {},
--   detailed_contracts = {},
--   decision_schema = {},
--   warnings = {},
-- }
```

`SendDirectChat` becomes transport and lifecycle orchestration. It must not remain the owner of every feature’s prompt prose.

---

## 12. Current gating defects to correct

The rewrite must explicitly address:

1. Full captain action manual sent on social turns.
2. Global player trade knowledge entering unrelated or foreign NPC prompts.
3. Vassalage instructions gated by faction but not speaker authority.
4. Station-security schema sent outside relevant station context.
5. Fleet, plan, doctrine, cargo, and threat providers coupled to a place-name gate.
6. Broad output schema sent on every turn.
7. Duplicated response-length instructions.
8. Command definitions duplicated across prose, tables, Lua, MD, and tests.
9. Retrieved memories overlapping recent dialogue.
10. No shared budget or deduplication across providers.

---

## 13. Budgeting and deduplication

The compiler budgets by provider and semantic key.

Priority order:

1. exact current state required for the decision;
2. current goals, plans, mandates, and unresolved obligations;
3. identity, character, and relationship;
4. relevant capability index and detailed contracts;
5. relevant memory, job knowledge, and doctrine;
6. relevant world events and intelligence;
7. optional flavor.

Do not drop state or contracts needed to understand a selected transition merely to hit an arbitrary character target.

Deduplicate using stable keys such as:

```text
identity.npc
state.ship.cargo
state.fleet.roster
relationship.promise.<id>
plan.<id>.phase.<id>
memory.<id>
doctrine.<id>
intel.<skey>
transition.patrol.contract
```

The same item must not arrive through RoleRAG, recent dialogue, plan state, and grievance state simultaneously unless the duplication is explicitly justified.

---

## 14. Observability

Add `sim prompt` or equivalent.

Required output:

```text
DECISION ENV total=8421 chars
  + identity.record             authoritative x4/ailive
  + character.persona
  + relationship.active
  + state.ship                  authoritative live
  + goals.active_plan
  + memory.role_rag             5 items
  + doctrine.engagement         2 items
  + capability.index            9 families
  + contract.form_up
  + contract.patrol
  + output.decision_packet
  - contract.board              not relevant
  - intel.secret                no access
WARN: none
```

Log:

- characters and tokens by provider;
- retrieval query inputs;
- selected IDs and scores;
- provenance, freshness, and knowledge scope;
- active capability families;
- loaded detailed contracts;
- deduplicated keys;
- budget drops;
- decision packet fields;
- validation result;
- execution receipt and persisted outcome.

---

## 15. Migration plan

### Phase 0 — Correct baseline census

Measure the current prompt by conceptual block for representative turns:

- civilian greeting;
- marine greeting;
- manager trade discussion;
- faction diplomacy;
- owned-captain greeting;
- simple order;
- compound order;
- doctrine argument;
- phased operation;
- autonomous NPC action;
- payment settlement;
- intel brokering.

Record model decisions and real execution outcomes.

### Phase 1 — Extract providers without changing behavior

Move every prompt fragment into a named provider or contract builder while preserving current output.

### Phase 2 — Introduce compiler, provenance, and observability

Reproduce the old prompt through the new compiler before changing inclusion.

### Phase 3 — Correct scope and gating defects

Fix knowledge ownership, role gates, station context, provider independence, and response-field relevance.

### Phase 4 — Build canonical transition registry

Map every exposed state-changing capability to its fields, invariants, handler, and receipt.

### Phase 5 — Add compact affordance index and detailed ContractRAG

Remove the full captain manual. Always preserve a compact view of broad agency, then retrieve detailed contracts from message, state, goals, plans, and opportunities.

### Phase 6 — Replace broad JSON response with decision packet compiler

Describe only active detailed transitions while preserving `needs_contract` for novel or unexpanded capability families.

### Phase 7 — Integrate RoleRAG, JobRAG, DoctrineRAG, StateRAG, GoalRAG, WorldRAG, and IntelRAG under one budget

No provider may bypass provenance, knowledge scope, or deduplication.

### Phase 8 — Live proof

Observe both conversation-driven and autonomous state changes in a running game. Verify the LLM still makes meaningful, surprising, poor, clever, and character-specific decisions.

---

## 16. Acceptance tests

1. An owned captain greeting does not receive the full command manual.
2. The same captain can still choose or discuss a broader capability through the compact affordance index.
3. A novel but supported intent can trigger contract expansion instead of being censored.
4. A simple order loads only the relevant state and contracts.
5. A phased operation loads plan, command, doctrine, and relevant state without unrelated trade or vassalage prose.
6. A valid tactically poor decision executes rather than being “corrected” by deterministic code.
7. An impossible decision is rejected visibly without silent substitution.
8. A successful LLM decision changes X4 state and produces a receipt.
9. The receipt becomes retrievable context for later LLM reasoning.
10. Autonomous NPC and faction decisions use the same authority model as player conversations.
11. Player-organization knowledge never leaks into a foreign NPC without a real information path.
12. Retrieved authoritative state is labeled and fresh.
13. Rumor, belief, doctrine, and disputed intel remain distinguishable from observed state.
14. RoleRAG does not repeat recent dialogue.
15. Every exposed transition maps to a real handler and validation path.
16. Every real transition contract has a canonical descriptor.
17. Ordinary prompts shrink materially without reducing state-changing agency.
18. Complex prompts are allowed to remain large when the decision genuinely requires the context.

---

## 17. Anti-patterns

Do not:

- describe Player2 as advisory or flavor-only;
- say the LLM merely proposes while deterministic code decides what should happen;
- use routing to pre-decide the NPC’s behavior;
- hide all unpredicted capability families from Player2;
- replace a valid bad decision with a safer or smarter one;
- flatten observed state, belief, rumor, and doctrine into one truth category;
- create separate RAG systems with no common provenance, scope, budget, or deduplication;
- let arbitrary retrieved prose create an unregistered transition;
- restore the full monolith whenever retrieval confidence is low;
- rewrite prompt compilation and engine handlers simultaneously;
- count a green static gate as proof of state-changing behavior.

---

## 18. Definition of done

SPEC-416 v2 is complete when:

1. Player2 remains the explicit decision authority for NPC and faction behavior.
2. `SendDirectChat` delegates decision-environment construction to a compiler.
3. All prompt sources are registered retrieval providers with provenance and scope.
4. Authoritative state can be retrieved and clearly identified as such.
5. The full handwritten captain manual is replaced by a compact affordance index plus detailed ContractRAG.
6. State-changing outputs use a canonical transition registry and decision packet.
7. Validators enforce engine reality without replacing valid decisions.
8. Rejections and outcomes produce visible receipts.
9. Receipts and outcomes feed later memory, doctrine, plan, and relationship reasoning.
10. RoleRAG and future RAG variants share one budget and deduplication layer.
11. Prompt size falls on ordinary turns without reducing agency.
12. Complex and autonomous behavior remains capable of changing the game.
13. Representative state-changing cases are proven in a running game.

---

## 19. First instruction to Claude Code

Read this file and the superseded SPEC-416 only for its source census. Treat this v2 file as authoritative where the two differ.

Execute **Phase 0 only**.

Produce:

- a prompt-block census with exact character counts;
- a map of every current prompt fragment to a provider namespace;
- a map of every state-changing output to its current validator and MD/Lua handler;
- a decision-authority diagram showing Player2’s role;
- an affordance-family inventory;
- a transition-registry inventory;
- a provenance and knowledge-scope report;
- a duplication report;
- representative prompt and decision-packet fixtures;
- a migration plan that changes no runtime behavior in Phase 1.
