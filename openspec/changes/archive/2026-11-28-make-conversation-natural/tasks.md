# Tasks

## 1. Echo rejection

- [x] 1.1 **Output-level history.** Make `ScheduledMixer` publish output block levels: 10 ms RMS in dBFS with timestamps, covering the last 1 s. Expose them through `PlaybackEngine`. Verify with a Core test: render a scheduled tone and silence, and check that the reported levels follow the scheduled samples.
- [x] 1.2 **`EchoEstimator`.** Add it in Core:
  - It learns only while the assistant speaks and no speech is in progress.
  - It uses the 90th percentile of mic − max(output, last 300 ms) over a rolling 10 s.
  - It counts as known after 2 s, and `Reset()` clears it on a device change.

  Verify with Core tests: loud-speaker frames give a gain within 2 dB of the scripted coupling; a headset (mic silent) gives a very low gain; user speech frames are ignored.
- [x] 1.3 **Echo threshold in the VAD.** Feed `VoiceActivityDetector` an optional echo threshold (output level + gain + `ECHO_MARGIN_DB`) and take the higher of it and today's start threshold while the assistant speaks. Add `ECHO_MARGIN_DB` (10, 0 = off) to `AppSettings`. Verify with Core tests:
  - Echo 25 dB above the floor doesn't start speech.
  - A voice 12 dB over the echo does.
  - Today's 22 dB scenarios still pass.
- [x] 1.4 **`EchoText.Matches`.** Add it in Core: at least 70 % of the words, and at least 3, in order inside the spoken window; an empty transcript after `WhisperText.Clean` also counts. Verify with Core tests using the spec's examples: own words heard back, an empty transcript, and « Non, je voulais dire le Canada anglais » not counted as echo.
- [x] 1.5 **Hands-free wiring.** In `MainViewModel`:
  - Feed the estimator and the echo threshold from the capture path.
  - For a recording that started while the assistant spoke: transcribe it with Whisper first. On echo or empty, resume the voice, report `speech_rejected_echo` with the text, and send nothing. Never answer it from the audio.
  - Reset the estimator on a device change.

  Verify by running the app on speakers: ask a question and let the answer play. The app keeps talking, and `app.log` shows any rejected echo lines.
- [x] 1.6 **Docs.** Document `ECHO_MARGIN_DB` in the README settings table and `.env.example` (all copies), plus a short hands-free note on speakers. Verify the README renders the new row.

## 2. Smarter end of turn

- [x] 2.1 **`TurnEnding.Classify`.** Add it in Core (`Finished` / `Continues` / `Unknown`, with the French connector list from design.md). Verify with Core tests: « Quelle est la capitale du Japon ? » is Finished; « Je voudrais savoir si euh » and « …le prix de la » are Continues; « Bonjour » is Unknown.
- [x] 2.2 **VAD signals.** Add a `PauseStarted` signal to `VoiceActivityDetector` once a pause passes `EARLY_TRANSCRIPT_AFTER_MS` (150, 0 = off), carrying the frames so far. Add a caller-set `PauseOverrideMs`, cleared when speech resumes. Add `EARLY_TRANSCRIPT_AFTER_MS` and `TURN_CONTINUES_PAUSE_MS` (1500) to `AppSettings`. Verify with Core tests: the signal fires once per pause; the override shortens or extends the required pause; resumed speech clears it; 0 disables the signal.
- [x] 2.3 **Early transcript in the view model.**
  - On `PauseStarted` with Whisper selected, start one early transcription, cancelling the previous one on resumed speech.
  - Apply `TurnEnding` to the pause and report `pause_adjusted` (reason, ms).
  - At `SpeechEnded`, hand the transcript task to `ProcessAudioAsync` when no speech followed it, and fall back to a full transcription on failure.

  Verify with a Core test of the reuse rule (a fake STT counts calls: one call when the pause ends cleanly, two when speech resumed after it), plus a manual hands-free run where `app.log` shows `question_ms` near 0 for a finished question.
- [x] 2.4 **Docs.** Document `EARLY_TRANSCRIPT_AFTER_MS` and `TURN_CONTINUES_PAUSE_MS` in the README and `.env.example`. Verify the table rows exist.

## 3. Instant acknowledgement

- [x] 3.1 **`Acknowledgements` in Core.** Add the phrase list and a picker that never repeats the last phrase. Add `Acknowledge` (default true) to `UserPreferences`, saved and loaded. Verify with Core tests: 20 picks never repeat back to back; the preference round-trips and defaults to true.
- [x] 3.2 **Preparing clips per voice.** On TTS warm-up and on a voice change, synthesize the phrases in the background with the selected voice, keeping the PCM per voice and skipping failures. This replaces the « Bonjour. » warm-up. Verify with a Core test using a fake synthesizer (one request per phrase; a failed phrase is left out), and check that `app.log` shows the clips prepared at start.
- [x] 3.3 **Playing the clip.**
  - On a hands-free submission that will be answered (after the command check, not echo, not asleep, with reading aloud on and Répondre mode), schedule the clip at once with a 0.15 s pause after it.
  - The answer's chunks follow it; `StopVoice` clears it.
  - Report `acknowledged` with the phrase.

  Verify with a Core test on `SpeechQueue` with a fake scheduler (the answer's first chunk is scheduled after the clip). Also run it live: the reaction starts within 150 ms of submission, and none plays for « pause » or `ask_text`.
- [x] 3.4 **The window toggle.** Add the « Accusé de réception » toggle to the Réglages view, bound to a `MainViewModel` property saved in `UserPreferences`. Verify that the toggle persists across a restart.
- [x] 3.5 **Control.** Add the `acknowledge` option to `ControlTools.OptionNames` and `set_options`, refusing non-boolean values by name. Add `acknowledge` to `get_state`, implemented in `AssistantControlAdapter` on the window's path, and map it in `ControlCoverage.cs`. Verify with Core.Tests against `FakeController` (set, read, bad value refused), `ControlCoverageTests` passing, and a live `set_options acknowledge=false` through the control MCP followed by a hands-free question with no reaction.
- [x] 3.6 **Docs.** Document « Accusé de réception » in the README (Réglages section and the `set_options` list). Verify the README mentions `acknowledge`.

## 4. Interrupted turns

- [x] 4.1 **Played-text tracking.** Record each scheduled chunk's text and absolute start in `SpeechQueue`, and add `PlayedText(messageId, at)`. Verify with a Core test using a fake scheduler with known `StartInS`: only chunks started by `at` are returned.
- [x] 4.2 **Keeping the turn.** On a barge-in that replaces an answer, add `ConversationTurn(question, played + " … (interrompu)")` when the played text isn't empty, saved like any turn. Add nothing when no audio had played, and nothing for echo. Verify with a Core test of the turn text rule, and a live run: interrupt an answer, then check that `get_history` shows the interrupted turn and the follow-up answer uses it.

## 5. Conversational answers

- [x] 5.1 **Prompt wording.** Update `DefaultPrompts.AnswerText`, `Continue` and `ContinueSpeculative`: a spoken turn of two to four sentences for simple or conversational questions with a natural ending, long content in full, and no « what should I develop » on a clear question. Keep the `.env` overrides working. Verify with a Core test that the defaults contain the new sentences and an override replaces them.
- [x] 5.2 **Recent openers.** Keep the last 3 openers in `AnswerPipeline` and add « don't reuse » with them to the opener system prompt in `ChatPayloads`. Verify with a Core test: the third answer's opener request lists the first two openers, and a new pipeline starts with none.
- [x] 5.3 **Live check.** Ask the five evaluation questions through the control MCP (`ask_text`). Verify: answers to simple questions stay within four sentences; no opening repeats « bonne question » back to back; no « je ne suis pas sûre de comprendre ». Note the results in this change.
  - Result 2026-11-28 (relay `relay-gemma-26b`, Qualité, the five evaluation questions through `ask_text`): 2–3 sentences each (the first run of the prompt, with « a brief offer to say more is fine », gave 3–5 and ended **4 of 5** answers with « Souhaitez-vous… ? »; reworded to « just stop once the question is answered », now **0 of 5** end with an offer or question). Openings varied (« …, vous voulez savoir », « …, c'est ça », « …, c'est le mystère »), none with « bonne question », none with « je ne suis pas sûre de comprendre ». A story request was still written in full (16 sentences, 2,234 characters).

## 6. Integration check

- [x] 6.1 Run the full suite (`dotnet test -c Release`, Core and App) with the app closed. Verify all tests pass.
- [x] 6.2 Hands-free session through the control MCP (audio injected as microphone input), watching events:
  - The assistant's own voice gets `speech_rejected_echo` and the answer resumes (status `echo`, `speaking` still true, nothing sent); a real question over the voice interrupts it.
  - A finished question is held for its early transcript and submitted with the question already written (`questionMs` about 0), and its acknowledgement starts 60–110 ms after the end of speech.
  - A mid-sentence « euh » waits (`pause_adjusted continues`, one question).
  - An interruption leaves an interrupted turn the next answer follows.

  Record end-of-speech to first-sound times before and after in this change.
  - **Measured 2026-11-28** (relay `relay-gemma-26b`, Qualité, the same question injected 5 times per configuration; times from the real end of speech, medians; the answer's first sound is the app's own « tts: first sound of the answer » measure):
    - Before (`EARLY_TRANSCRIPT_AFTER_MS=0`, no acknowledgement): question ready 1,697 ms, first sound of the answer **2,964 ms** (2,628–3,342), question transcription 0.60 s.
    - Early transcript: question ready 1,091 ms (**−0.6 s**), first sound of the answer **2,464 ms** (**−0.5 s**), question transcription about 0 ms.
    - Early transcript + acknowledgement: the reaction is the first sound at **976 ms**, 1.4 s before the answer's own first sound, which is unchanged (2,380 ms): the relay and the voice need about 2.4 s to produce the answer's first sound, so a reaction of up to a second ends before the answer is ready.
  - **Not verifiable on this PC:** the real microphone delivers digital silence (every level reads −120 dB), so no acoustic echo could be produced; echo rejection was exercised with injected audio and, for the level gate, with simulated coupling in Core.Tests (`echoGainDb` read −104 dB, meaning « hears nothing »).
  - Two corrections found on the way (see design): the turn now waits for its early transcript (a 650 ms pause cut « …si » in two before), and the reaction phrases were made shorter (a first measurement wrongly suggested they delayed the answer; the corrected one shows they do not).

## Workflow follow-up

- Archive `improve-realtime-responsiveness` before archiving this change (its voice-capture blocks are the base of this one).
- When done: commit on `main` and push to origin; archive with the OpenSpec archive workflow.
