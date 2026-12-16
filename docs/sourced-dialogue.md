# Let a character tell you what different people said

Enable `memory` and `retrieval` in the game's manifest. Supply stable character IDs, witnessed events, and the reports each person actually received. When an NPC answers, the host gets subtitle text plus one citation for each source-backed statement. An NPC can describe two incompatible rumors before it learns which one was accurate.

In an extracted starter, run `python sourced_dialogue.py` with .NET 10 installed. The offline example seeds Bea's east-locker report and Niko's west-locker report. The clerk relates both accounts, finds the sash, and reads the new observation directly. Its example selector is deterministic. Supply your own hosted chat adapter for unscripted player questions.

## Choose a path

| What the game knows | Call | Chat requests |
| --- | --- | ---: |
| Exact source ID, e.g. the player clicked “read this entry” | `readAccount` | 0 |
| Player asks a factual question in their own words | `prepareReply` with `presentation="sourced"`, then `resolveReply` and any requested `confirmReply` | 0–2 |
| Player wants a conversational paraphrase of one account | `presentation="spoken"` | 0–2 |
| Game wants the evidence packet and its own roleplay prompt flow | `compileContext` or `beginContext` | Host decides |

A hosted semantic search can add one embedding batch before chat. Local keyword retrieval is the default. Exact reads use the event/card index and enforce the same identity, time and disclosure rules. When `affect` (`affectVersion: 1`) is enabled, actor-scoped `persona` affect summaries (`affect/<actorId>/summary`) expose mood and audience-visible causes without leaking private or unwitnessed causes.

## Wire the game

The Python starter's `ask` calls the same public protocol available to C# and other hosts. After your game has registered the IDs and submitted the accounts:

```python
from sourced_dialogue import ask

query = dict(actorId="clerk", listenerId="visitor", asOfTick=20,
             question="What did Bea and Niko each tell you about the sash?")
reply = ask(game, hosted_chat, query=query)
show_subtitle(reply["text"])
for clause in reply.get("clauses", []):
    journal.add(clause["text"], clause["citation"])

# When the clerk opens the locker, the game records the actual witnessed event.
game.call("observe", eventId="open-west", tick=30, witnesses=["clerk"],
          text="I opened the west locker and found the sash inside.")
follow = ask(game, hosted_chat, query=dict(actorId="clerk", listenerId="visitor",
             asOfTick=30, followUpTo=reply["turn"], question="Which one did you see yourself?"))
```

`hosted_chat(messages)` returns only the provider's final assistant content string. Set a provider timeout, apply your game's spending limits, and run the helper on a worker. A provider timeout returns `unavailable` in the starter adapter. A direct stdio or .NET integration can expose the same state. Send only the final receipt's `text` to TTS. The host decides when to discard a late result after a player walks away, switches speakers, or loads a different save. It also authenticates the speaker and listener; the stdio and C# APIs are trusted host interfaces.

For semantic retrieval, send `beginContext(provider=..., query=query)` with the same query (including any `followUpTo`), poll `contextStatus`, and pass the ready ticket as `ask(game, hosted_chat, context_ticket=ticket)`. Inspect the packet method to distinguish hosted and lexical results. On a follow-up, the engine carries the original topic, the last question, and which currently eligible candidates were cited. It reruns retrieval at the new tick so an expired card can disappear and a new observation can enter. A session keeps 32 recent turn handles. Use a completed handle for the same speaker and listener at the same or a later tick. After reload, reconfiguration or eviction, begin a new conversation from saved evidence.

## JSON and C# contract

Discover support with `dotnet SocietySim.Cli.dll modules` or `ModuleCatalog.Describe()`. The retrieval module advertises `sourcedDialogueVersion: 1` and the `readAccount` operation. Older starters omit this version.

1. `prepareReply` accepts a `query` or completed `contextTicket`, `presentation="sourced"`, and optional `intent`. Use `auto` for free dialogue. Games with an explicit “compare reports” or “what is confirmed?” interaction can use `compare` or `confirm`. A compare result requires multiple sources. A confirm result requires a selected firsthand observation or game canon.
2. If `needsModel` is true, send the two supplied messages to hosted chat. Pass the final JSON string to `resolveReply` using the same turn. For no candidates use `{"outcome":"unknown","choices":[]}`. Choices are one-based and local to that turn.
3. `needs-review` withholds the final claims. Send `reviewMessages` to chat and submit its final content to `confirmReply`. The review returns an array of candidate numbers and two booleans, `disagree` and `direct`. It can narrow the candidate set or withhold the answer. Every emitted clause comes directly from an eligible account selected in the first pass. The engine enforces allowed source IDs, basis, cardinality, strict JSON, UTF-8 prompt budget and retry rules. The reviewer assesses relevance and conflicting meaning.
4. Final statuses are `accounts`, `disagreement`, `confirmed`, `unknown` and `fallback`. A successful sourced receipt contains `clauses` with `text` and a full `citation` for each. `confirmed` describes what this speaker can substantiate at the given tick. A reviewer can be wrong about the meaning of relevant-looking text. A malformed or inconsistent verdict yields a neutral line. Identical retry content is idempotent; changing content after the response was accepted is rejected.

```csharp
var query = new ContextQuery("clerk", "What did Bea and Niko each say?", 20, ListenerId: "visitor");
var turn = session.PrepareReply(new(query, Presentation: "sourced"));
string draft = turn.NeedsModel ? await Chat(turn.Messages) : """{"outcome":"unknown","choices":[]}""";
var answer = session.ResolveReply(new(turn.Turn, draft));
if (answer.Status == "needs-review")
    answer = session.ConfirmReply(new(turn.Turn, await Chat(answer.ReviewMessages!)));
```

For an exact known record send `readAccount` with `actorId`, `listenerId`, `asOfTick`, and `record={"domain":"memory","id":"open-west"}`. In C# call `session.ReadAccount(new("clerk", 30, new("memory","open-west"), "visitor"))`. A visible record yields `account`, text and citation. Missing, hidden, expired and future records yield the same `unknown` receipt. Reading a report by ID retains attribution. Use this path when the game knows which record was requested; guessing an ID from a free-text question can produce an irrelevant answer.

## Integration acceptance

Run the packaged example. In the game's test save, repeat the conflicting reports with the opposite arrival order and an uninformed bystander. Ask the clerk before the observation, after it, after reopening the save, and after rewinding to the earlier save. Check the speaker, final words, both citations, and the absence of a future observation in the rewind. A voice integration also measures player input to first subtitle/audio and verifies interrupted or stale turns on screen. [Versioned backend evidence](https://github.com/KennyG1990/society-sim/issues/3)
