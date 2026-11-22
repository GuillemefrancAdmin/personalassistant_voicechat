# Tasks

## 1. Conversation storage (Core)

- [x] 1.1 Add `Core/History/SavedConversation` and `SavedEntry` records (design decision 1) with JSON serialisation of every entry field, including `MessageStats`, search lines, speaker, from-control flag and audio file names, and the title rule (first question or transcript cut at 60 characters with "…", « Nouvelle conversation » when empty). Verify with unit tests: a round trip keeps every field, and the title is cut and falls back as specified.
- [x] 1.2 Add `ConversationStore` over `%LOCALAPPDATA%\PersonalAssistantVoiceChat\conversations\<id>\` (root injectable for tests): list summaries most recently used first, load one conversation, save with a temp file then replace on a single background writer queue, write a WAV once, delete a conversation folder, skip and log an unreadable folder, and report a save failure without throwing to the caller. Verify with unit tests on a temp folder: list order, reload after a new store instance, an invalid `conversation.json` skipped while the others load, concurrent saves never leave a partial file, a delete removes the folder, and a read-only folder reports the error.
- [x] 1.3 Add a lock file so a second app instance opens the store read-only and logs it. Verify with a unit test opening two stores on the same root.

## 2. Answer audio capture (Core)

- [x] 2.1 Raise `SpeechQueue.ChunkScheduled(messageId, samples, pauseS)` with the 24 kHz samples right after each successful `Schedule`, and add `AnswerRecorder` that accumulates chunks and pauses per message and produces a 24 kHz mono 16-bit WAV when the message ends or is stopped (design decision 4). Verify with unit tests on a fake scheduler: chunks and pauses in order, a stopped message keeps only the chunks scheduled before the stop, chunks of another message are not mixed in, and every existing `SpeechQueue` test passes unchanged.

## 3. Conversations in the view model (App)

- [x] 3.1 Give `MainViewModel` a `Conversations` list, a `CurrentConversation` and the store: start with an unsaved empty conversation; add each completed exchange or transcript to the conversation the question was asked in, write `q<n>.wav` from `AnswerRequest.Wav` and save; write `a<n>.wav` through `AnswerRecorder` when the voice ends and update the entry; number entries per conversation; move the conversation to the top of the list. Verify with tests on the conversation bookkeeping (ordering, numbering, an answer finishing after "Nouvelle conversation" landing in the earlier conversation) and by running the app: two questions appear under one new conversation and their files exist on disk.
- [x] 3.2 Make "Nouvelle conversation" always available and start a new conversation instead of adding a `ConversationSeparator`; keep turns when the Conversation option is turned off (no turns used or added while off); remove `ConversationSeparator` from `Exchanges`. Update the conversation-mode tests and verify the scenarios « Option turned off and on again » and « Separator » with tests on the turn bookkeeping.
- [x] 3.3 Open a conversation from the list: rebuild `Exchanges` from its entries with their stats, reload its turns into `Conversation` (bumping `Generation`), refuse while recording or processing; restore the list at startup. Verify by running the app: ask « Je m'appelle Félix. » with Conversation on, restart, reopen the conversation, ask « Comment je m'appelle ? » and get the name; and that clicking another conversation during an answer does nothing.
- [x] 3.4 Delete a conversation with a confirmation dialog, refused while it has a recording, an answer or a replay in progress; deleting the current one starts a new empty conversation. Verify by running the app: Supprimer then Annuler keeps it; Supprimer then confirm removes it from the list and its folder from disk.

## 4. Replay (App)

- [x] 4.1 Add `ReplayPlayer` over `PlaybackEngine` (design decision 5): load and resample the saved WAVs, schedule question, 0.5 s, answer for one entry and 1 s between entries for "Tout lire", expose `IsReplaying` and the entry being played, skip a missing file with the error « Audio introuvable pour cet échange » and a log line. Verify with unit tests on a fake scheduler: order and pauses for one entry and a whole conversation, a missing answer file skipped with the error, and stop clearing the schedule.
- [x] 4.2 Wire replay into the view model: play/stop command per entry (shown only when the entry has audio), "Tout lire" above the entries (shown when one has audio), switching entries, play disabled while generating, speaking or recording; stop on Arrêter / Escape, on starting a recording, on `SpeechConfirmed` while listening, and on opening or deleting the conversation; Arrêter enabled during a replay; VAD "assistant speaking" = voice or replay. Verify by running the app: replay an exchange and a conversation, stop each way listed, and with hands-free listening on, speak over a replay and see it stop and the question answered.

## 5. Two-pane window (App)

- [x] 5.1 Rebuild `MainWindow.xaml` as list pane, `GridSplitter` (left pane min 200 px) and conversation pane (design decision 6): "Nouvelle conversation" and the conversation list (title, last-used time, « N échanges », Supprimer), the "Réglages" expander holding the options, the record card, the conversation header with "Tout lire", the entries with their play/stop button and the highlight of the entry being played; window 1100 × 940, min 860 × 600. Save `ListPaneWidth` and `SettingsExpanded` in `UserPreferences`. Verify with a `UserPreferences` round-trip test for the two new fields and by running the app: the layout matches the spec, the divider and the folded "Réglages" are restored after a restart, and every existing control still works.
- [x] 5.2 Update `README.md`: the two-pane window, saved conversations and where they are stored, deleting them, replay, the disk use, and the privacy note that recordings stay on disk until the conversation is deleted. Verify that the documented folder matches where the app writes.

## 6. Control point

- [x] 6.1 Return the current conversation's id, title and entries (with `hasQuestionAudio` / `hasAnswerAudio`, no separators) from `get_history`, add `list_conversations`, and make `new_conversation` start a new saved conversation, in `IAssistantController`, `ControlTools`, `AssistantControlAdapter` and the README tool table. Verify with tests through the SDK's MCP client against the fake controller, and update the existing history test.

## 7. End-to-end checks on the real stack

- [ ] 7.1 Through the control point and the window: ask two questions by text and one by recording, start a new conversation, ask one more, restart the app, then check with `list_conversations` and `get_history` that both conversations, their entries, stats and audio flags are back; replay an exchange and the whole conversation in the window and hear question then answer. Record the results in `checks.md` in this change.
- [x] 7.2 Run `dotnet test`, `openspec validate --all --strict`, and a framework-dependent `dotnet publish`, and start the published exe from an empty folder with only `.env`. Verify all succeed and the published app creates its conversations folder on the first exchange.

## Workflow follow-up

- Archive the change after review, then verify `openspec validate --all --strict` on the merged specs.
