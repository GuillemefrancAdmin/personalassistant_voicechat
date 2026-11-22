# Design

## Context

See proposal.md - Why. What this change plugs into today:

- `MainWindow.xaml` is one centred 540 px `StackPanel` (window 760 × 940, min 560): options, the record card (waveform, round button, status, Arrêter), then the history `ItemsControl` bound to `MainViewModel.Exchanges` (`ExchangeViewModel` and `ConversationSeparator` items, newest first).
- `MainViewModel` keeps an in-memory `Conversation` (`Core/Llm/Conversation.cs`: turns, `Generation`, `Window(turns, maxChars)`). `RunAnswerAsync` snapshots the turns as `AnswerRequest.History`, and when the answer completes, inserts an `ExchangeViewModel` (around line 1132) and adds a `ConversationTurn` if the conversation's `Generation` is unchanged. "Nouvelle conversation" inserts a `ConversationSeparator` and clears the turns.
- The exchange card is created when the **text** completes; the voice keeps playing after that. `SpeechQueue` synthesises chunks (24 kHz PCM from Voice Studio), resamples them and calls `IAudioScheduler.Schedule(samples, pauseS, messageId)` on `PlaybackEngine`. `StopVoice` / `Stop` cut it.
- The 16 kHz mono WAV sent to Gemma (`AnswerRequest.Wav`) already exists per question; `AppLog.SaveRecording` writes it as `last-recording.wav`.
- Preferences are a JSON file in `%APPDATA%\PersonalAssistantVoiceChat\preferences.json`; logs and the last recording are in `%LOCALAPPDATA%\PersonalAssistantVoiceChat\`.
- The control point reads `Exchanges` through `AssistantControlAdapter` (`get_history`) and has `new_conversation`.

## Goals / Non-Goals

**Goals:**
- One source of truth per conversation (a Core record), from which the cards, the turns sent as context and the file on disk are all built, so they cannot drift apart.
- Saving never blocks the UI thread or the answer path; a save failure never loses the on-screen exchange.
- Replay reuses `PlaybackEngine`, so it uses the same device, levels and stop path as the voice.

**Non-Goals:**
- Renaming conversations, search or filters in the list, folders, export or sync between PCs.
- Automatic retention or size limits (deletion is manual).
- Replay speed control, seeking inside an exchange, or a waveform per entry.
- Reconstructing audio for exchanges made before this change (there are none on disk: history was session-only).

## Decisions

### 1. A conversation record in Core, a store per conversation folder
New `Core/History/` types: `SavedConversation` (id, created and last-used times, title, entries, turns) and `SavedEntry` (kind exchange/transcript, number, question, answer as shown, transcript text, search lines, turn, speaker, from-control flag, `MessageStats`, `QuestionAudio`, `AnswerAudio` file names). `ConversationStore` writes each conversation to `%LOCALAPPDATA%\PersonalAssistantVoiceChat\conversations\<id>\conversation.json` with its audio next to it (`q<number>.wav`, `a<number>.wav`). The store loads the list (id, title, last-used time, counts) at startup; entries load when a conversation is opened.

*Why local app data, not roaming:* audio files are large and machine-specific; preferences stay in `%APPDATA%`.
*Alternative:* SQLite. Rejected: one more dependency for a few hundred small documents; a folder per conversation makes deletion atomic enough (delete the folder) and is easy to inspect.

### 2. Atomic, serialised writes off the UI thread
Each save writes `conversation.json.tmp` then replaces `conversation.json` (`File.Replace` / move), on a single background writer queue per store so writes never interleave. WAV files are written once and never rewritten (answer audio is written when its voice finishes, see 4). Load tolerates a missing or invalid JSON by skipping the folder and logging it.

### 3. `Conversation` keeps turns; `MainViewModel` keeps a current `SavedConversation`
`Conversation` stays the turn list used for context (unchanged `Window`). `MainViewModel` gains `Conversations` (list items for the left pane), `CurrentConversation`, and `Exchanges` becomes the entries of the current conversation (separators removed). Opening a conversation rebuilds `Exchanges` from its entries and reloads its turns into `Conversation` (bumping `Generation`, so an answer still in flight for the previous one is not added as a turn). An answer is added to the conversation it was **asked** in: `RunAnswerAsync` captures the conversation id with the turns snapshot. Opening is refused while recording or processing (same guard as the mode lock).

The app starts with an unsaved empty conversation; the store creates its folder on the first entry, which is when it appears in the list.

### 4. Capturing the answer audio from `SpeechQueue`
`SpeechQueue` raises a new `ChunkScheduled(messageId, samples24k, pauseS)` event with the chunk as received from Voice Studio (before resampling), right after a successful `Schedule`. The view model accumulates these per message id into an `AnswerRecorder` (samples + silence for each pause). When the message's voice ends (`SpeakingChanged(false)` with no more chunks for that id) or is stopped/replaced, the recorder writes `a<number>.wav` (24 kHz mono 16-bit) and updates the entry. Only scheduled chunks are kept, so a stopped answer keeps what was synthesised up to the stop (spec: Audio kept with each exchange).

*Why the 24 kHz pre-resample samples:* half the size of the 48 kHz device rate, and it is exactly what Voice Studio produced.
*Alternative:* record the mixer's output. Rejected: it would also capture replays and needs a tap inside NAudio's pipeline.

Question audio: the existing `AnswerRequest.Wav` (16 kHz mono) is written as `q<number>.wav` when the entry is added; text questions have none.

### 5. Replay through `PlaybackEngine` with its own message id
`ReplayPlayer` (Core, over `IAudioScheduler`, so it is tested with a fake scheduler; the app gives it `PlaybackEngine`) loads the WAVs, resamples them to `PlaybackEngine.SampleRate`, and schedules question, a 0.5 s pause, answer, and 1 s between entries for "Tout lire", under a message id `replay:<entry>`. It exposes `IsReplaying` and the entry being played (for highlight and the play/stop toggle). It is stopped by: its own button, `StopAll` (Arrêter / Escape), starting a recording, `SpeechConfirmed` while listening, and opening or deleting the conversation. A new answer cannot start a replay overlap because play buttons are disabled while generating or speaking (spec: Replay never overlaps the assistant).

The VAD's "assistant speaking" input becomes `SpeechQueue.IsSpeaking || ReplayPlayer.IsReplaying`, so the raised 22 dB threshold and confirmed barge-in apply during replay.

*Alternative:* a second NAudio output for replay. Rejected: two outputs could play over each other and the VAD would not know about it.

### 6. Window layout
`MainWindow` root becomes a `Grid` with three columns: the list (default 260 px, min 200), a `GridSplitter`, and the conversation pane (`*`). The left column holds "Nouvelle conversation" and a `ListBox` of conversation items (title, last-used time, "N échanges", a "Supprimer" item in a context menu and a hover button). The right column is a `ScrollViewer` with the existing content: a "Réglages" `Expander` (options, voice list, speaker profiles, active configuration), the record card, a header with the conversation title and "Tout lire", then the entries. Default window size grows to 1100 × 940, min 860 × 600. The divider position and the expander state are saved in `UserPreferences` (`ListPaneWidth`, `SettingsExpanded`).

### 7. Control point
`get_history` maps the current conversation's entries plus `conversationId` / `title` and `hasQuestionAudio` / `hasAnswerAudio` per entry; separators are no longer returned. New `list_conversations` tool reads the store's list. `new_conversation` calls the same command as the button. No tool selects, deletes or replays (spec: List conversations).

## Risks / Trade-offs

- [Voice recordings are kept on disk indefinitely] → Stored only under the user's local profile, deletable per conversation; the README states it. A retention setting can follow if needed.
- [Disk use grows with long sessions: ~80 KB/s of audio] → An hour of dialog is about 290 MB; deletion is the control. Logged size per conversation helps spot it.
- [A crash between an exchange and its answer audio leaves an entry without answer audio] → The entry is saved first; replay plays what exists, so the only loss is that answer's voice.
- [Two app instances writing the same folder] → Not supported today either (preferences); a lock file per store makes the second instance read-only and logs it.
- [Replay picked up by the microphone in hands-free mode] → Raised threshold during replay, as for the voice; on speakers without echo cancellation it can still self-interrupt, as the assistant's own voice can today.
- [`Exchanges` no longer holds separators] → The XAML template and `get_history` drop `ConversationSeparator`; covered by updated tests.

## Migration Plan

Nothing to migrate: there is no saved history today. On first start after the update, the conversations folder is created with its lock file; each conversation's own folder is created when its first exchange is added. Rollback: an older build ignores the folder; deleting `%LOCALAPPDATA%\PersonalAssistantVoiceChat\conversations\` removes all saved conversations.
