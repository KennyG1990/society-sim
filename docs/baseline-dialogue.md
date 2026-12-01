# Build NPC dialogue for the baseline model

Society Sim targets hosted OpenAI GPT-OSS-120B as a low-cost generation baseline. A game's renderer, full city tick and save writer never need a chat completion. Use a factual turn for a question about an event, a person or something the NPC learned. Use the existing conversation packet for dialogue where the exact words, uncertainty, preferences or a character's personality matter. Both paths read the same evidence in the same save.

The [measured results and transcripts](https://github.com/KennyG1990/society-sim/tree/main/docs/evidence/gpt-oss-120b) cover the factual gate and spoken dialogue on 1 December 2026.

Use the [multi-source dialogue contract](sourced-dialogue.md) when the player asks about different people's accounts or follows up after learning new evidence.

## Why this design

In AiLive, Laya Arek promised to transmit patrol routes even though the engine had recorded that she held no eligible secret. Replaying her precise briefing through GPT-OSS-120B produced four promises in four replies. A specific sentence about what was unavailable produced four replies acknowledging that limit. This is strong evidence about that one briefing. It also supplies a testable design rule: put the current authority and evidence beside the player's question, keep the standing instructions short, and give the model a valid way to decline. [AiLive handoff](https://github.com/KennyG1990/x4_AiLive/blob/dc630826833ec1d654640bc03fec793c8ea1d056/docs/HANDOFF-CODEX-2026-10-29.md#L62-L70) · [AiLive message-placement research](https://github.com/KennyG1990/x4_AiLive/blob/dc630826833ec1d654640bc03fec793c8ea1d056/docs/RESEARCH-player2-embedded-messages-2026-10-26.md) · [RAG research and controls](https://github.com/KennyG1990/society-sim/blob/main/docs/rag-validation-research.md)

The generator and the embedding model perform separate jobs. If retrieval drops the correct memory, improving the dialogue model cannot recover its source. If retrieval finds a record describing a badge display, the model must still recognize that it cannot name the opponent who awarded it. Track evidence coverage, model choice and the final spoken claim separately.

## Wire a factual turn

Enable `memory` and `retrieval`. The game registers actors and submits witnessed observations or attributed knowledge as in the [context guide](character-context.md). These commands are available on both the JSON-lines interface and `EngineSession`.

```python
# Register both the speaker and listener once for this world.
game.call("registerActor", actorId="ivo")
game.call("registerActor", actorId="visitor")
query = dict(actorId="ivo", listenerId="visitor", asOfTick=40,
             question="Who gave Ena the badge?")
turn = game.call("prepareReply", query=query)
if turn["needsModel"]:
    # Your existing hosted Player2 or OpenRouter chat adapter returns final assistant content.
    content = await chat(turn["messages"])
else:
    content = '{"choice":0}'
result = game.call("resolveReply", turn=turn["turn"], response=content)
display(result["text"])
```

For live semantic recall, start `beginContext` with the same query and provider, poll `contextStatus` until ready, then pass the completed ticket to `prepareReply(contextTicket=...)` in place of `query`. Read `method` and `retrievalDetail` for the actual result. This uses the captured snapshot and its existing embedding results. A model or network failure can fall back to lexical retrieval. A semantic acceptance test must record this as a failed or unavailable semantic path.

For a host-known event such as a witnessed award to Ena, add `kind="award", subject="ena", basis="witnessed", matchFields=True`. This searches the host's exact event metadata even when the question uses different words. For an exact catalog record, pass `recordId` and its `domain`. The free-text question alone does not supply those fields. An adapter should set them only when its game knows what interaction the player initiated. An opaque ID belongs to that game's world.

**Turn contract.** The engine filters by world, tick, speaker, listener and disclosures before gathering candidate accounts. Persona anchors stay out of the factual choices. It fits up to five complete accounts in the caller's UTF-8 message budget. The input carries short choice numbers, text, basis, source and tick. The model can pick a single account or zero. The engine checks strict JSON against the original turn and renders the recorded account with the proper attribution. It omits arbitrary extra model prose from this factual path. An unknown result leaves the world unchanged. A malformed reply produces a visible `fallback` status and a neutral line and counts as an evaluation failure.

A session retains the latest 32 turn handles. Resolving an identical response twice returns the same receipt. A conflicting retry, evicted turn, reconfiguration or restored session rejects an old handle. Keep the original turn associated with the UI conversation and speaker. For generated natural language, send `compileContext` or a completed hosted packet's `messages` to the same chat provider and review claim support in the resulting line. Selecting a valid account can still be a relevance mistake. Quoting a report preserves its speaker's account of events; the truth of that report is a separate question. World-changing dialogue requires a game action and its own authority/receipt checks.

## Speak the line and keep citations in the game UI

Request `presentation="spoken"` for natural wording. Resolve the model's draft against the turn. If the result says `needs-review`, send the supplied review messages to the hosted model and confirm the final content on the same turn. Only pass the final text to the subtitle or voice system. A timeout during review leaves the neutral line available.

```python
turn = game.call("prepareReply", query=query, presentation="spoken")
draft = await chat(turn["messages"]) if turn["needsModel"] else '{"choice":0,"line":"I don\'t know."}'
result = game.call("resolveReply", turn=turn["turn"], response=draft)
if result["status"] == "needs-review":
    verdict = await chat(result["reviewMessages"])
    result = game.call("confirmReply", turn=turn["turn"], response=verdict)
speak(result["text"])
show_journal_source(result.get("citation"))
```

The reviewer first decides whether the account answers the question. It can keep the conversational line, substitute the full account when the wording adds detail, or withhold the claim. Approval requires a verbatim supporting passage. A rejected claim, invalid quote or insufficient review budget yields the neutral line. For digit-bearing answers or source accounts, the engine uses the recorded wording to preserve units and precision. Reports retain a named source and beliefs retain a belief label. The engine enforces source identity, quote matching and disclosure. Whether the passage answers the question remains a model judgment. The same model can repeat a mistake on both passes. A factual spoken turn costs zero chat calls with no accounts, one for a model abstention and up to two for a proposed claim. Account presentation uses at most one chat call and returns the source text.

## Measure nine in ten

The short engineering gate requires **at least 90% correct on answerable questions and 90% on questions without support**, plus zero private disclosures. Score the actual selected source, attribution and player-visible result. An invalid reply, truncation or an unrelated citation fails. Report the model-required subset separately so a deterministic empty result cannot inflate model quality. Treat a provider error or an incomplete run as an unverified gate. Include the model named by the response, prompt version, corpus hash, token usage, latency and observed spend. Use a different frozen world, natural question wording and a separate prose review before making a cross-game claim. A 16-question stratum can demonstrate an engineering gate on its examples; it gives a wide confidence interval for broader play.

Run `python evaluate_replies.py` in the extracted starter for the deterministic control. The oracle uses the expected labels exclusively in offline mode. For a live run on an authorized Player2 desktop account:

```sh
python evaluate_replies.py --live --search lexical --max-calls 32 --ledger player2-usage.json --output lexical-run.jsonl
python evaluate_replies.py --live --search semantic --max-calls 32 --ledger player2-usage.json --output semantic-run.jsonl
```

For semantic mode set `SOCIETYSIM_ALLOW_METERED_PLAYER2=1` in the host process. Use a fresh output name per run. The test requests `openai/gpt-oss-120b` and checks each response's model ID. Its desktop chat endpoint is `http://127.0.0.1:4315/v1/chat/completions`. In the verified route Player2 supplied the model; the engine has no loader for local model weights. The MCP endpoint serves coding tools. The benchmark does not use an MCP credential. A game can also pipe its own hosted model's final choice into the identical reply contract.

Reuse one private ledger across funded tests. The test reads the desktop `/v1/joules` wallet before and after each metered operation, serializes access, and persists the pending read before sending. A rolling decline of 1,000 Joules triggers a 24-hour hold. Later downward corrections during the window count conservatively; concurrent account use or delayed billing can affect the figure. Wallet output is account-wide and has limited precision. A zero change does not establish zero cost. Source checkout additionally includes `tests/check_factual_replies.py` for guards and `tests/evaluate_spoken_replies.py` for a separate, rubric-scored test of actual NPC prose. [Player2 API](https://player2.game/api/api.yaml) · [Engineering record and results](https://github.com/KennyG1990/society-sim/issues/3)
