## Why

Every spoken word now goes through Gemma, then usually the relay model. Short orders like « pause » or « arrête » take about a second and can be misheard as questions. A spoken answer can't be paused at all: speaking over it stops it for good. The user wants basic orders understood directly, without model transcription, and tuned to their own voice.

A spike on the user's 22 real recordings of 2026-11-22 showed this works locally. Vosk's small French model (41 MB, offline), limited to a fixed list of phrases, recognized « oui » and « un deux trois » with full confidence in 20–50 ms. It returned nothing for the 12 invented-phrase noises. Long questions came out as fragments with « [unk] », so an exact-phrase rule rejects them.

## What Changes

- **Voice commands**, option « Commandes vocales » (on by default, remembered, disabled with a reason when the command model is missing).
  - Every recording, hands-free or push-to-record, is first checked locally against a fixed list of French command phrases.
  - When the whole recording is one command, said confidently, the app runs it at once. Nothing is sent to Gemma, and no exchange is added to the conversation.
  - Anything else goes to Gemma as today.
  - As a fallback without the model, a transcription that is exactly a command phrase also runs the command.
- **Commands** (French phrases, with synonyms). The small model's vocabulary lacks some natural forms (« arrête », « répète », « précédente », « réduis », « réveille »). Each command therefore has phrases the model hears, checked by synthesis (see `recognition-check.md`). The natural forms are kept as transcript-only phrases, run from Gemma's transcript:
  - **Pause** (« pause », « attends ») and **continue** (« continue », « reprends »): pause and resume the spoken answer.
  - **Stop** (« stop », « silence », « assez », « tais-toi »; transcript « arrête »): stop the voice and the answer. Unlike Arrêter, hands-free listening stays on.
  - **Repeat** (« redis », « encore une fois », « rejoue »; transcript « répète »): replay the last answer.
  - **New conversation** (« nouvelle conversation »).
  - **Voice** (« change de voix », « voix suivante », « ancienne voix »).
  - **Avatar** (« change de visage », « visage homme », « visage femme »).
  - **Sleep** (« mets-toi en veille ») and **wake** (« reviens »): while asleep, hands-free listening keeps running but ignores everything except « reviens ».
  - **Web view** (« agrandis la page », « petite page », « ferme la page »).
  - **Help** (« quelles sont les commandes »): lists the commands on screen.
- **Barge-in pauses first.** When the user starts speaking over an answer, the voice is paused (no longer stopped) until the recording is understood. A command acts on it: « pause » keeps it paused, « continue » resumes it. A question stops it as before. A dropped burst resumes it.
- **Pause and resume in the window.** A ⏸ / ▶ button next to Arrêter while an answer plays.
- **Training on the user's voice.** « Entraîner les commandes » steps through the commands: the user says each one twice.
  - A command recognized both times gets its own confidence threshold from the user's samples.
  - A command not recognized shows what was heard and offers its synonyms.
  - Results are stored in `voice-commands.json`. No audio is kept.
- **Feedback.** A command shows a short notice (« Commande : pause ») and plays a soft click. It is never spoken aloud, so it can't talk over anything.
- **Local control**:
  - Option `voice_commands`.
  - Tools `run_command` (runs any command by name, the window's actions included), `list_commands`, and `train_command` (WAVs, like `enroll_speaker`).
  - `get_state` reports `paused`, `asleep` and whether the command model is available.
  - Event `voice_command`.
- **Speaker mood** is not part of this change. A test with the same recordings asked Gemma 4 E4B for the mood from the voice. It answered « calme » or « neutre » every time, and said « pas de voix détectée » on two clear sentences. It isn't reliable enough to act on; a later change could evaluate a dedicated emotion model.

## Capabilities

### New Capabilities
- `voice-commands`: the command list, local recognition, the exact-phrase rule, running commands, sleep and wake, feedback, training, and the option and model availability.

### Modified Capabilities
- `voice-capture`: barge-in pauses the answer until the recording is understood, instead of stopping it at once.
- `local-control`: the `voice_commands` option, the `run_command`, `list_commands` and `train_command` tools, the new state fields and the `voice_command` event.

## Impact

- **Dependency:** the `Vosk` NuGet package, with native libvosk for win-x64.
- **Model:** the French model `vosk-model-small-fr-0.22` (41 MB) goes in `models\commands\`. Like the speaker model, it is not in git. A `deploy/command-model/get-model.ps1` script downloads it, and the installer ships it.
- **Core:**
  - `VoiceCommands` (phrases, matching rule, per-command thresholds).
  - `ICommandRecognizer`.
  - The `ScheduledMixer` pause, which freezes the clock.
  - `AppSettings.CommandModel`.
  - `UserPreferences.VoiceCommands`.
- **App:**
  - `VoskCommandRecognizer`.
  - `MainViewModel`: command dispatch before `ProcessAudioAsync`, barge-in pause, sleep state, `PauseAnswerCommand` / `ResumeAnswerCommand` / `NextVoiceCommand`.
  - The training dialog.
  - `MainWindow.xaml`: the ⏸ / ▶ button, the notice, the option and the training entry.
  - The control adapter and `ControlCoverage`.
- **Control:** `ControlTools` and `Contracts`.
- **Tests:** Core tests for matching, dispatch and pause. A real-model test runs on recordings, gated like the browser test.
- **Docs:** README and `.env.example`.
