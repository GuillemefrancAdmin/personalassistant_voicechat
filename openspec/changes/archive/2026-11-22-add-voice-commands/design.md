## Context

- **The recording path.** Every recording goes through `MainViewModel.ProcessAudioAsync`, then `AnswerPipeline.RunAsync`. Gemma transcribes it in about 0.25–0.4 s, then the answer is made.
- **Barge-in.** Hands-free barge-in stops the voice (`StopVoice`) as soon as the speech is confirmed.
- **No pause.** There is no pause: `ScheduledMixer` renders scheduled chunks against a running sample clock.
- **The spike (2026-11-22, scratchpad).** Vosk's small French model ran with a grammar of about 20 command phrases plus `[unk]` over the 22 saved real recordings:
  - In-grammar speech came back exact at confidence 0.91–1.0: « oui », « un deux trois », « un deux trois allô », « est-ce que tu m'entends ».
  - The 12 phantom noises gave an empty text.
  - Questions gave fragments with `[unk]` or low confidence.
  - Decoding took 20–104 ms per recording on the CPU, and loading the model under 1 s.
- **Speaker model precedent.** `models\speaker\…onnx` is not in git (`models/` is ignored). It is fetched by a deploy script and checked at startup, with a reason shown when it is missing.

## Goals / Non-Goals

**Goals:**
- A command acts in under 200 ms from the end of the word, with no model round trip and no false command from a question or a noise.
- Commands do exactly what the window's actions do, through the same view-model code.

**Non-Goals:**
- No wake word: the assistant does not listen for « Hey … » while hands-free is off.
- No free-form voice control (« mets la voix de Marie »): only fixed phrases. Voice names are not in the grammar, because Vosk's lexicon can't take arbitrary names.
- No mood detection (see proposal).
- No English commands.

## Decisions

1. **Vosk with a grammar, in-process.**
   - Use the `Vosk` NuGet package (C# bindings, with native libvosk for win-x64) and `vosk-model-small-fr-0.22`.
   - Create one `Model` per app run, loaded in the background at startup like the speaker model. Create a new `VoskRecognizer(model, 16000, grammarJson)` per recording, since that is cheap.
   - The grammar is every command phrase plus `"[unk]"`, so out-of-grammar speech becomes `[unk]` instead of the closest command.
   - Rejected alternatives:
     - DTW templates on MFCC from the user's samples: brittle, needs samples for every command before anything works, and gives no confidence comparable across commands.
     - Matching Gemma's transcript only: keeps the model latency and the misheard-question risk. It is kept as the fallback.
     - Windows `System.Speech` grammars: they need an installed French recognizer, which is rarely present, and are deprecated.
2. **Exact-phrase rule (Core, `VoiceCommands.Match`).**
   - Normalize the recognized text (case, accents, apostrophes, spaces).
   - Require it to equal exactly one phrase, with no `[unk]` word.
   - Require every word's confidence to be at least the command's threshold (default 0.85, or the trained one).
   - Recognize only recordings with at most 3 s of speech: longer ones are never commands, which saves the decode.
   - The same matcher, minus confidences, serves the transcript fallback.
3. **Where it runs.**
   - At `SpeechEnded`, and when a push-to-record stops, the 16 kHz samples already made for the WAV go to the recognizer. That takes 20–100 ms.
   - On a match the command is dispatched on the UI thread, and the recording never reaches `ProcessAudioAsync`. No message, no exchange, no stats, no pending-search consumption.
   - On no match, `ProcessAudioAsync` runs as today.
   - For the transcript fallback, `ProcessAsync` checks the `QuestionReady` text. When it matches, it cancels the pipeline before the answer streams, discards the message, and dispatches the command.
4. **Barge-in pauses first.**
   - When speech is confirmed while the assistant speaks, call `PauseVoice()` instead of `StopVoice()`.
   - At speech end:
     - A command runs on the paused answer: pause leaves it, continue resumes, stop stops.
     - A non-command recording calls `StopVoice()`, then proceeds, which is the old outcome only a few hundred ms later. The user hears silence from the confirmation on, as before.
     - A dropped recording calls `ResumeVoice()`.
   - The paused state has a flag that tells "paused by barge-in" from "paused by the user", so that a dropped burst never resumes a user's pause.
5. **Pause = freeze the mixer clock.**
   - `ScheduledMixer.Paused`: while set, `Read` fills silence and leaves `_clock` unchanged, so every scheduled chunk keeps its place, and resuming continues mid-word.
   - The speech queue keeps synthesizing ahead, as chunks are scheduled by clock.
   - The talking face reads `HeardClock`, so it freezes too.
   - `SpeechQueue.IsSpeaking` stays true while paused, so the answer isn't treated as finished. Its idle detection ignores a paused mixer.
6. **Sleep.**
   - `Asleep` is a view-model flag, not remembered: a restart wakes up.
   - While set, hands-free recordings go to the recognizer only. Everything except wake is dropped and logged as `asleep: ignored`.
   - Push-to-record still works, because pressing the button is a clear intent.
   - Turning hands-free off clears it.
7. **Training store.**
   - `voice-commands.json` in the app data folder holds `{ "thresholds": { "pause": 0.83, … }, "trained": "2026-…" }`.
   - It is a data file like speaker profiles, not a `UserPreferences` entry. Its control route is `train_command` and `list_commands`.
   - The training dialog reuses the enrolment flow's record-step UI (`IsEnrolling` pattern). It records with push-to-record per sample, runs the recognizer with the same grammar, and applies the threshold rule.
8. **Feedback.**
   - A `CommandNotice` view-model property feeds a small toast over the record card for 2 s.
   - The click is a 30 ms tone generated in code and scheduled on the playback engine, which bypasses the speech queue. No TTS.
   - Help shows the phrase list in the same toast until it is closed.
9. **Control.**
   - `run_command(name)` maps to `MainViewModel.RunCommand(VoiceCommand, source: "control")`, the same dispatcher spoken commands use. `list_commands` and `train_command(name, wavs)` are added too.
   - The option is `voice_commands`. `get_state` gains `voiceCommands`, `commandModelAvailable`, `commandModelStatus`, `paused` and `asleep`.
   - The event `voice_command {name, heard, confidence, source}`.
   - New view-model commands (`PauseAnswerCommand`, `ResumeAnswerCommand`, `StartCommandTrainingCommand`, `CancelCommandTrainingCommand`) are mapped in `ControlCoverage` to `run_command` and `train_command`.
10. **Model distribution.**
    - `deploy/command-model/get-model.ps1` downloads and unzips the model into `models\commands\`.
    - `COMMAND_MODEL` overrides the path.
    - The installer copies `models\commands\**`.
    - The app checks the model at startup. When it is missing, the option's tooltip gives the script to run, and the transcript fallback still works.

## Risks / Trade-offs

- **A question that is exactly a command word.** A lone « Stop. » meant as a question would run stop. That is acceptable: commands are deliberately short and imperative, and the option can be turned off.
- **Shared words with the search reply.** « oui » and « non » are not commands. « vas-y » is left out on purpose, because it is a reply to a proposed search.
- **Barge-in delay for questions.** The answer is now dropped at speech end instead of at confirmation, but it is already silent from confirmation, so nothing audible changes.
- **The model's vocabulary.** It must contain every phrase word. Any phrase whose words are out of vocabulary is reported at startup and left out of the grammar. A test checks the phrase list against the model's word list.
- **Size.** About 41 MB of model and about 6 MB of native library. The model is downloaded once, outside the repo.
- **The spike was untrained and small.** It covered 22 recordings from one speaker, with no actual command words in them. Task 1 records the user saying every command and confirms recognition before the rest is built.
