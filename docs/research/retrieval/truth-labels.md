# Distinguishing observed facts from attributed reports

Historical research summary. The original study predates the portable API.

A reference implementation compared prompts with and without labels for the source of a claim. Across 18 fixtures, enabling the labels added the same 298 characters to each prompt. Four deliberately broken variants were detected by the check.

In the interactive comparison a character used report language when asked about news. In the provider probe the character attributed a claim to a trader and acknowledged having no firsthand observation. A separate probe checked the current cargo count against an old conversation. These were narrow tests of attribution. The engine’s own [source-backed dialogue tests](../../evidence/sourced-dialogue-v1/README.md) retain their independent scores.
