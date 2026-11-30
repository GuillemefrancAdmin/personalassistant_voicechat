# Tasks

## 1. Prompts

- [x] 1.1 Add `ASSISTANT_CHARACTER_PROMPT` and `ASSISTANT_TUTOIEMENT` (defaults, catalog groups Identité and Phrases, help, README). Add `SpeakerPrompts.WithAssistant` right after each base prompt. Verify: SpeakerPipelineTests for the character, tu / vous and the groups.

## 2. Window

- [x] 2.1 Add the Assistant view (nav item, view model, the shared server-setting card) and move the voice, face, relay, reactivity, acknowledgement and greeting controls out of Réglages. Verify: the live window shows the view, and Réglages no longer shows the moved controls.

## 3. Control

- [x] 3.1 Let `side_view` accept "assistant". Verify: ControlTests, and live `set_options side_view: "assistant"`.
