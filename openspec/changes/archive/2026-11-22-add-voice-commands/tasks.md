## 1. Recognition core

- [x] 1.1 Add the `Vosk` NuGet package to the App project.
  - [x] 1.1.1 Write `deploy/command-model/get-model.ps1` (downloads `vosk-model-small-fr-0.22` into `models\commands\`).
  - [x] 1.1.2 Add the `AppSettings.CommandModel` setting (`COMMAND_MODEL`).
  - [x] 1.1.3 Make the installer copy `models\commands\**`.
- [x] 1.2 Core: `VoiceCommand` (the 16 commands and their French phrases) and `VoiceCommands.Match`:
  - normalization;
  - the exact-phrase rule (no `[unk]`, confidence at or above the threshold);
  - the 3 s cap;
  - the transcript matcher.
- [x] 1.3 Core: the `ICommandRecognizer` interface (samples at 16 kHz → words with confidences) and a fake for tests. App: `VoskCommandRecognizer`:
  - the model loaded in the background;
  - the grammar JSON from the phrases plus `[unk]`;
  - a recognizer per recording;
  - availability reported with a reason.
- [x] 1.4 Check every phrase against the model's vocabulary. The small model ships no `words.txt` and Vosk logs nothing for a missing word, so this is done through the synthesis check (1.5). Natural forms the model can't hear (« arrête », « répète », « voix précédente », « réveille-toi », « réduis la page ») are kept as transcript-only phrases, out of the grammar, with in-vocabulary alternatives for the model.
- [x] 1.5 Validate recognition:
  - [x] 1.5.1 Synthesize every phrase with two Voice Studio voices and check each is recognized at 0.85 or more.
  - [x] 1.5.2 Check the 22 saved recordings of 2026-11-22: the questions and noises give no command.
  - [x] 1.5.3 Save the results in the change folder.
- [x] 1.6 Core tests for `Match`:
  - each phrase and synonym;
  - a command inside a sentence;
  - `[unk]`;
  - low confidence;
  - a trained threshold;
  - accents and punctuation in the transcript fallback;
  - the 3 s cap.

## 2. Pause, resume and barge-in

- [x] 2.1 `ScheduledMixer.Paused`: freeze the clock and render silence. `SpeechQueue` and `PlaybackEngine` get `Pause`, `Resume` and `IsPaused`. Idle detection ignores a paused mixer.
- [x] 2.2 `MainViewModel`:
  - [x] 2.2.1 `PauseAnswerCommand`, `ResumeAnswerCommand`, and the ⏸ / ▶ button next to Arrêter.
  - [x] 2.2.2 A paused answer is dropped by stop or by a new question.
  - [x] 2.2.3 A paused-by-barge-in flag, kept apart from a user pause.
- [x] 2.3 Barge-in:
  - when speech is confirmed, pause instead of stop;
  - at speech end: a command runs on it, a non-command stops it, a dropped recording resumes it.
- [x] 2.4 Core tests:
  - mixer pause and resume keep the clock and the samples' order;
  - nothing is rendered while paused;
  - resume continues mid-chunk.

## 3. Dispatch, sleep and feedback

- [x] 3.1 At `SpeechEnded` and when push-to-record stops (16 kHz samples), run the recognizer when the option is on and the model available. On a match, dispatch on the UI thread and skip `ProcessAudioAsync`.
- [x] 3.2 Transcript fallback in `ProcessAsync`: a `QuestionReady` text that is exactly a command cancels the pipeline, discards the message (no exchange, no stats, the pending search left as it was), and dispatches.
- [x] 3.3 `RunCommand(command, source)`: each command on the window's own code path:
  - stop → `StopAll`;
  - repeat → replay the last entry;
  - new conversation;
  - next / previous voice in `Voices`;
  - change avatar / male / female → `UseBuiltInFaceModel`;
  - web view → expand, shrink, hide;
  - help;
  - pause / continue.

  It returns the notice text, including « Rien en pause » and « Aucune réponse à répéter ».
- [x] 3.4 Sleep:
  - the `Asleep` flag, not remembered;
  - only wake passes while asleep, and ignored recordings are logged;
  - push-to-record still works;
  - hands-free off clears it;
  - the « En veille » banner.
- [x] 3.5 Feedback: the `CommandNotice` toast (2 s, or until closed for help) and a generated 30 ms click scheduled on the playback engine. No TTS, and nothing goes into the history.
- [x] 3.6 The « Commandes vocales » option:
  - the `UserPreferences.VoiceCommands` preference (default true);
  - the checkbox in Réglages with a tooltip that gives the model status;
  - the model check at startup, logged.

## 4. Training

- [x] 4.1 `voice-commands.json` store (thresholds and date, no audio) in Core, loaded at startup and applied by `Match`.
- [x] 4.2 Training flow in the window, following the enrolment pattern:
  - hands-free paused;
  - each command said twice with the record button;
  - the threshold rule (minimum confidence − 0.1, between 0.6 and 0.9);
  - a failed step shows what was heard and suggests synonyms;
  - stop at any time, keeping what was trained.
- [x] 4.3 Core tests: the threshold rule, the store round trip, and a failed step that keeps the default.

## 5. Local control

- [x] 5.1 `Contracts`:
  - `ControlState` gets `VoiceCommands`, `CommandModelAvailable`, `CommandModelStatus`, `Paused` and `Asleep`;
  - `ControlOptions.VoiceCommands`;
  - `IAssistantController` gets `RunCommandAsync`, `ListCommandsAsync` and `TrainCommandAsync`.
- [x] 5.2 `ControlTools`:
  - the `voice_commands` option;
  - the tools `run_command` (unknown names rejected with the list), `list_commands` and `train_command` (two WAVs, by path or base64);
  - the `voice_command` event in the `get_events` description.
- [x] 5.3 `AssistantControlAdapter`: on the same code paths as the window. Map every new command and the preference in `ControlCoverage`.
- [x] 5.4 Core tests against `FakeController`, and an update to the tool list test.

## 6. Docs and live check

- [x] 6.1 README:
  - commands and phrases;
  - pause and resume;
  - sleep;
  - training;
  - getting the model;
  - settings rows `COMMAND_MODEL`;
  - control rows;
  - project structure.

  Also update `.env.example`.
- [x] 6.2 Live check through the control MCP with WAVs played as the microphone (`ask_audio as=microphone`):
  - « pause » during an answer pauses it, and « continue » resumes it;
  - « stop » stops it;
  - « voix suivante » changes the voice;
  - a question still gets answered;
  - sleep ignores a question, and wake ends sleep;
  - the option survives a restart.

  Restore the user's settings afterwards.

  Done, all ten steps passing. Two fixes came out of it:
  - A burst under the 500 ms knock filter is still checked for a command; a synthetic « stop » lasts about 250 ms.
  - Agent microphone clips now play one at a time. A command's result came back before the clip's silent tail ended, and the next clip was then fed into the detector at the same time.
- [x] 6.3 Ask the user to run « Entraîner les commandes » once and report the thresholds. Run all tests, validate OpenSpec strictly, commit on main and push.
