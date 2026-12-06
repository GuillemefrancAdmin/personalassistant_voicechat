## Why

The assistant answers every conversation in the same neutral voice, whether the user shares good news, a worry or a joke.
The user wants each conversation to have a fitting emotion, chosen by the model when the conversation starts and already
present in the first words spoken.

## What Changes

- New option « Émotion de la voix » (on by default, belongs to the active person like « Expressions »), for answers read aloud
  in Répondre mode.
- The model chooses the emotion of each answer from a fixed set (neutre, calme, joyeux, enthousiaste, compatissant,
  sérieux) at the start of the answer, in the same reply stream, before anything is spoken. It tunes it to how the person
  seems to feel (their words, and their voice when it hears it) and to what the answer says. It is told the conversation's
  current emotion, changes it when the mood or the content calls for it, and keeps it otherwise, so the voice does not
  jump around. The first answer starts the conversation's emotion from the first thing said.
- The emotion is heard in two ways, combined:
  - **Emotion voice variants**: when Voice Studio has a variant of the current voice recorded with that emotion (a voice
    named « <voix> - <émotion> »), the answer is spoken with it. OmniVoice copies the emotion of its reference clip. The
    variants are hidden from the voice picker.
  - **Fallback, always applied**: the emotion steers the wording and the sound tags, and sets the speaking speed (a bit
    slower when calm, compassionate or serious, a bit faster when joyful or enthusiastic).
- The marker the model writes is never shown or spoken. The emotion is saved with the conversation and shown in the
  answer's stats.
- Control: `set_options(voice_emotion)`, `get_state.emotion` (the current conversation's), an `emotion_changed` event, and
  `emotion` on each `get_history` entry.

## Capabilities

### New Capabilities
- `conversation-emotion`: choosing, keeping and rendering a conversation's emotion.

### Modified Capabilities
- `local-control`: the option, the state field, the event and the history field.

## Impact

- Core: answer prompts (text, audio, relay opener and continuation), the reading of the answer stream (the marker is taken
  off before display and speech), `SavedConversation`/`SavedEntry` (emotion), the speech request (`speed`, variant voice),
  `VoiceList` (variants hidden, resolved by emotion), `PersonalSettings`/`UserPreferences` (option).
- App: option check box next to « Expressions », the stats chip, the control adapter, ControlCoverage.
- Voice Studio: no code change. The variant clips are created once by the user in Voice Studio (documented in the README).
  The LiteLLM proxy already forwards `speed`.
- No new dependency. No extra model call, so no added latency before the first sound.
