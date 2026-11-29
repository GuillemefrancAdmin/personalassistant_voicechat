# Proposal

## Why

The assistant introduces itself as Georges at launch, but the models answering questions are never told that name. Asked « Quel est ton nom ? » or « Comment tu t'appelles ? », they answered « Je n'ai pas de nom personnel » or « Je suis un assistant vocal développé par Google ».

## What Changes

- Every answer prompt gets one sentence that gives the models the assistant's name: the opener (Gemma, from text or from audio), the relay continuation, and the speculative continuation. The sentence comes from a new prompt setting, `ASSISTANT_IDENTITY_PROMPT`, where {nom} becomes `ASSISTANT_NAME`. An empty setting adds nothing.

## Capabilities

### New Capabilities

### Modified Capabilities
- `spoken-answers`: the answer knows the assistant's name.

## Impact

- **Core:** `DefaultPrompts`, `AppSettings`, `SettingsCatalog`, `SettingsHelp`, `SpeakerPrompts.WithAssistantName`, and the four prompt sites in `AnswerPipeline`.
- **Tests:** Core. The prompt tests that pin exact payloads now expect the sentence.
- **README.**
- **No new control route:** the setting goes through `set_server_settings` like the other prompts.
