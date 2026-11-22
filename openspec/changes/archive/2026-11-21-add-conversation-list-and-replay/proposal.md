# Proposal

## Why

The window is a single column: options, the record card, then one history list that mixes every exchange of the session and is lost when the app closes. A user who talks with the assistant over several sessions cannot find an earlier conversation, pick it up again, or hear how a dialog actually sounded (their question and the spoken answer) once it is over. Now that conversation mode makes multi-turn dialogs the normal use, the history needs to be organised by conversation, kept between runs, and replayable.

## What Changes

- **Two-pane window**: a left pane lists the saved conversations (newest first, with a title taken from the first question, the date and the number of exchanges) and a "Nouvelle conversation" button. The right pane shows the selected conversation: the record card and status at the top, then every question the user asked with the assistant's answer as text (and transcripts in Transcrire mode). The options move into a collapsible "Réglages" panel at the top of the right pane.
- **Conversations saved to disk**: each conversation, its exchanges (question, answer as shown, search lines, turn, speaker, stats) and their audio are saved per user and restored at the next start. **BREAKING** (behaviour): the history and the conversation context are no longer session-only.
- **Continue an earlier conversation**: selecting a conversation in the list makes it the current one; new questions are added to it, and with the Conversation option on, its saved turns are sent as context as if the app had never closed.
- **Delete a conversation** (with confirmation), removing its text and audio from disk.
- **Replay**: a play button on each exchange plays the user's recorded question, then the assistant's spoken answer, from saved audio. A play button on the conversation plays all its exchanges in order. Replay can be stopped with the same button, Arrêter or Escape, and is stopped by a new recording or by speech while listening.
- **Audio kept with each exchange**: the recording sent to the model (16 kHz mono) and the answer's voice as it was synthesised. Text questions from the control point have no recording; answers not read aloud have no answer audio; replay plays what exists.
- **Control point**: `get_history` returns the current conversation; a new `list_conversations` tool lists the saved conversations; `new_conversation` starts a new saved conversation.

## Capabilities

### New Capabilities
- `conversation-library`: the two-pane window, the saved conversation list, selecting, continuing and deleting a conversation, and how conversations and their audio are stored.
- `dialog-replay`: replaying an exchange or a whole conversation from its saved audio, and how replay interacts with stopping, recording and hands-free listening.

### Modified Capabilities
- `exchange-history`: entries belong to a conversation and are saved between runs instead of lasting for the session only; the list shows the selected conversation.
- `conversation-mode`: the conversation is saved and restored instead of session-only; "Nouvelle conversation" creates a new entry in the conversation list instead of adding a separator to the history; the Conversation option decides only whether earlier turns are sent as context.
- `interaction-control`: Arrêter is enabled during a replay and Stop everything also stops it.
- `local-control`: `get_history` reads the current conversation, `list_conversations` is added, and `new_conversation` starts a new saved conversation.

## Impact

- **App (WPF)**: `MainWindow.xaml` rebuilt as two panes (list + conversation) with a "Réglages" expander; `MainViewModel` gains a conversation list, the current conversation and replay state; `ExchangeViewModel` gains audio references and a play command.
- **Core**: a conversation store (JSON + WAV files under `%LOCALAPPDATA%\PersonalAssistantVoiceChat\conversations\`), conversation and exchange records, and a tap in `SpeechQueue` to capture each answer's synthesised audio.
- **Audio**: replay goes through the existing `PlaybackEngine`.
- **Control**: `ControlTools` / `IAssistantController` get `list_conversations` and conversation fields in `get_history`.
- **Disk**: about 32 KB/s of question audio and 48 KB/s of answer audio; nothing is deleted automatically.
- **Privacy**: voice recordings are now kept on disk until the conversation is deleted (documented in the README).
