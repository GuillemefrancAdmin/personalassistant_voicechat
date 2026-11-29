# Tasks

## 1. Name in the prompts

- [x] 1.1 Add `ASSISTANT_IDENTITY_PROMPT` (default, catalog, help, README) and `SpeakerPrompts.WithAssistantName`. Apply it at every answer prompt site in `AnswerPipeline`. Verify: a SpeakerPipelineTests case covers the default name, a renamed assistant with the relay, and an empty setting.
- [x] 1.2 Verify live: `ask_text` « Quel est ton nom ? » is answered with Georges.
