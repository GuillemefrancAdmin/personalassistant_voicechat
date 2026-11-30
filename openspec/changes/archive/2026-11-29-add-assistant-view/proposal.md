# Proposal

## Why

The assistant's details were scattered:
- **Serveur:** its name and phrases, among technical settings.
- **Réglages:** its voice, face and way of answering.

Nothing defined its character, and it addressed the user with « vous » while its greetings said « tu ». The user wants one menu where every detail of the assistant is set.

## What Changes

- **A new « Assistant » view** in the side bar menu, above Réglages. It has five sections:
  - **Identité:** first name, a new character text (`ASSISTANT_CHARACTER_PROMPT`), a new tu / vous choice (`ASSISTANT_TUTOIEMENT`, tu by default), and what the models are told about their name.
  - **Phrases:** the greeting at launch (on/off and its phrases) and the welcome phrases.
  - **Voix:** read aloud, the voice, the acknowledgement, expressions, chunking.
  - **Visage:** the animated face and its model.
  - **Façon de répondre:** relay, reactivity.
- **Each detail is in one place only:** what moved leaves Réglages and Serveur.
- **When settings apply:**
  - Identité and Phrases are `.env` settings. They are saved with « Enregistrer » and applied after a restart.
  - The other sections stay per person and apply at once.
- **In every answer prompt:** the character and the tu / vous instruction go into every answer prompt (opener, continuation, audio answer), right after the identity sentence.
- **For agents:** `set_options side_view: "assistant"` opens the view. The new settings are server settings, reachable through `set_server_settings`.

## Capabilities

### New Capabilities

### Modified Capabilities
- `app-window`: the Assistant view.
- `spoken-answers`: character and tu / vous in the prompts.
- `local-control`: the `assistant` side view.

## Impact

- **Core:** `DefaultPrompts`, `AppSettings`, `SettingsCatalog` (groups Identité and Phrases), `SettingsHelp`, `SpeakerPrompts.WithAssistant`, and `AnswerPipeline`.
- **App:** `MainViewModel` (the view, and the settings split between the views) and `MainWindow.xaml`.
- **Control:** `ControlTools` (side views).
- **Tests:** Core.
- **README.**
