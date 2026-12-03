# Keeping live observations out of permanent dialogue history

Historical research summary. The original study predates the portable API.

The reference study inspected the provider’s local API, published SDKs and two dialogue implementations. A fixed character description was useful across turns. A current cargo count or private report belonged to the current turn and the current listener. Persisting those fields in an external conversation history could leak information after a rewind.

Two integration patterns were available in the study. A provider-managed character could receive current state with a turn. An application using chat completions could assemble a stable system message and a short, changing evidence packet. The second pattern lets the application scope every observation to a save generation and audit the exact input.

For this engine, ask the retriever for the speaker’s permitted sources before constructing the request. Keep actual deliveries and actions in the simulation ledger. Measure a stable prompt prefix and the time to the first displayed line in the chosen host. Provider caching and latency depend on the model and route. See the [current prompt contract](../../character-context.md) and [provider validation notes](../../rag-validation-research.md).
