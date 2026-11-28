# Design

## Context

See proposal.md for the motivation; the requirements are in this change's specs. What the code does today:

- **Hands-free capture.**
  - `MainViewModel.HandleMicFrame` runs `VoiceActivityDetector.Process(frame, rate, assistantSpeaking)` on the capture thread.
  - The only echo defence is `EchoExtraDb = 10`, a fixed stricter threshold while the assistant speaks.
  - Windows' communications-mode echo cancellation (`MicrophoneCapture.UseCommunicationsMode`) exists but is off by default, because on the user's microphone it gated the voice to near-silence.
- **Barge-in.**
  - `SpeechStarted` ducks the voice (`ScheduledMixer.Ducked`), `SpeechConfirmed` pauses it (`PauseForBargeIn`), and `SpeechEnded` goes to `HandleHandsFreeRecordingAsync`.
  - That method tries a command first. Otherwise it calls `StopVoice()` and `ProcessAudioAsync`, which transcribes the whole recording (Whisper, about 0.6 s) and then runs `AnswerPipeline`. A failed or empty transcript falls back to answering from the audio.
- **End of turn.** `ShortPauseMs` and `LongPauseMs` come from Réactivité. A level-only proxy, `FallingEndDb`, picks between them. No transcript exists before the pause ends.
- **Playback.**
  - `SpeechQueue` synthesizes chunks (at most 2 in flight) and schedules them on `ScheduledMixer` through `IAudioScheduler.Schedule`.
  - `Schedule` returns `StartInS`, when each chunk starts. That is enough to know which chunk texts had started playing at any moment.
- **Conversation.** `Conversation.Add(ConversationTurn(User, Assistant))` is called only when an answer completes.
- **Prompts.** `DefaultPrompts.AnswerText`, `Opener`, `Continue` and `ContinueSpeculative` are all overridable by `.env`.
- **Order.** This change builds on `improve-realtime-responsiveness`, which must be archived first. Its voice-capture requirement texts (ducking, Réactivité pauses) are the base of the MODIFIED blocks here.

## Goals / Non-Goals

**Goals:**
- Stop self-interruption on speakers without touching the microphone signal path.
- Cut the end-of-turn delay by overlapping the transcription with the pause, and make the pause follow what was said.
- Make every change testable in Core.Tests, with fake time, fake STT and scripted levels.

**Non-Goals:**
- **True acoustic echo cancellation** (subtracting the playback from the microphone signal). See Decision 1.
- **Streaming or incremental STT.** Whisper stays a request per recording.
- **Full duplex.** The assistant does not talk and listen to content at the same time beyond barge-in.
- **Backchannels while the user speaks** (« mm-hm » during the user's turn). The risk of talking over them is too high for now.
- **Changing the Rapide, Équilibré and Qualité pause values.**

## Decisions

### 1. Echo: a level gate plus a transcript check, not signal cancellation

The app knows exactly what it plays. `ScheduledMixer` publishes a short history of output levels: block RMS in dBFS, 10 ms blocks, the last 1 s, with timestamps.

**`EchoEstimator` (Core)** learns the echo gain:
- **Input.** On each mic frame while the assistant speaks and the VAD is not in speech, it takes the mic level and the loudest output level over the last 300 ms. The 300 ms window covers the output-to-input latency without measuring it.
- **Learning.** It keeps the 90th percentile of (mic − output) over a rolling 10 s.
- **Ready.** The estimate counts as known after 2 s of playback.
- **Using it.** The VAD gets an extra threshold, `echoThreshold = outputLevel(last 300 ms) + gain + EchoMarginDb (10)`, and uses `max(current threshold, echoThreshold)` for speech start.

**Transcript check** (`EchoText.Matches(transcript, spokenWindow)`, Core):
- The barge-in recording's transcript is normalized with the existing `ContinuationFilter.Normalize` rules.
- It counts as echo when at least 70 % of its words, and at least 3, appear in order inside the text of the chunks that played during the recording (with 2 s of margin before it).
- An empty transcript (after `WhisperText.Clean`) also counts as echo.

**Why not WebRTC AEC or communications mode?** Communications mode was tried, and it gates this user's voice. Adding WebRTC APM means a native dependency plus delay alignment, for a problem the two cheap checks cover. The gate stops most self-triggers before they duck the voice. The transcript check catches the rest, at the cost of a short pause (about 0.5 s to confirm, plus about 0.6 s of STT) before the voice resumes.

**Transcribing a barge-in before deciding.** A barge-in recording always goes through Whisper before it is answered, even when Gemma is the transcriber, because the echo check needs text. When the Whisper route is unavailable, the transcript check is skipped and only the level gate applies.

### 2. Early transcript at 150 ms of pause

**What the VAD exposes.** It gets a `PauseStarted(frames so far)` signal when the silence first passes 150 ms (`EarlyTranscriptAfterMs`). It also exposes a caller-set `PauseOverrideMs` that replaces `RequiredPauseMs` for the current pause, cleared when speech resumes.

**The flow** (view model, off the capture thread):
1. It starts `whisper.TranscribeAsync` on the frames so far.
2. `TurnEnding.Classify(text)` returns `Finished` (ends with `.`, `?`, `!` or `…` after a non-connector word), `Continues` (the last word is in a French connector list: et, mais, ou, donc, parce, que, qui, si, de, du, des, le, la, les, un, une, à, au, pour, avec, euh, hum, alors, puis, comme), or `Unknown`.
3. `Finished` sets `PauseOverrideMs = ShortPauseMs`, `Continues` sets 1,500 ms (`TurnContinuesPauseMs`), and `Unknown` leaves the pause alone.
4. The task is kept with the pause's number. **The turn waits for it:** the detector holds the pause (`HoldPause`) until the transcript settles (`ReleasePause`: arrived, failed or cancelled), at most `MaxHoldMs` (500 ms) past the required pause. Without the hold, a transcript arriving just after the pause ended could not extend it (seen 2026-11-28 with a 650 ms pause: « …si » arrived at 661 ms, the question was cut in two). The wait costs nothing: the question needs the transcript anyway, and it was already running.

**Reusing it.** At `SpeechEnded`, if the kept task covers every voiced frame (no speech after it), `ProcessAudioAsync` gets the transcript task instead of transcribing. If it failed, or speech followed, the transcription runs as today.

**Why 150 ms?** Measured on 2026-11-28: Whisper answers 0.5–0.6 s after it is asked, so a call started at 250 ms came back 750–830 ms into the pause: only about 70 ms inside the 900 ms pause, and after the 650 ms short pause. At 150 ms it comes back at about 730 ms. That is still too late to shorten a 650 ms pause, but early enough to extend a 900 ms one and to shorten a 900 ms one that the level rule did not recognise as a finished ending. The main gain does not depend on this: the question is already transcribed when the pause ends (`question_ms` about 0 against about 600 ms). 150 ms is still above the gaps between syllables (under 100 ms), so wasted calls stay limited to real pauses between phrases; `EARLY_TRANSCRIPT_AFTER_MS` tunes it.

**Alternatives.**
- A level-only « falling ending », which is today's proxy. It can't hear « et… ».
- Running Gemma on the partial audio. Slower, and it competes with the opener.

### 3. Acknowledgement from pre-synthesized clips

**Preparing.** `Acknowledgements` (Core) holds the phrase list and a « last played » index. On TTS warm-up (reading aloud on, or a voice change), the view model synthesizes each phrase through the existing `ISpeechSynthesizer` and keeps the PCM in memory per voice. This replaces the « Bonjour. » warm-up: the first phrase warms the voice.

**Playing.**
- On a hands-free submission that will be answered (not a command, not echo, not asleep), the clip is scheduled at once through the same `IAudioScheduler`, with a 0.15 s pause after it.
- `SpeechQueue` schedules after what is already scheduled, so the answer naturally follows the clip. The answer's text and stats are unaffected.
- `StopVoice()` already clears the mixer, so it stops the clip too.

**Why not ask the TTS live?** A live request costs the same 0.5–1 s the clip is meant to hide. Gemma's relay opener stays: the acknowledgement covers the transcription and first-token gap, and the opener covers the relay gap.

### 4. Played-text tracking for interrupted turns

`SpeechQueue` records, per message, each scheduled chunk's text and its absolute start timestamp (now + `StartInS`). `PlayedText(messageId, at)` returns the chunk texts whose start is at or before `at`.

On a barge-in that replaces the answer, the view model takes `PlayedText` at the confirmation timestamp. If it isn't empty, it adds `ConversationTurn(question, played + " … (interrompu)")`, saved like any turn. Chunk granularity (a sentence or clause) is precise enough. A chunk that started counts as heard.

### 5. Prompts and recent openers

- **Prompts.** `AnswerText`, `Continue` and `ContinueSpeculative` gain the spoken-length sentence and the « never ask what to develop on a clear question » sentence. The existing « match the length; long content in full » line is reworded, not removed. `.env` overrides keep winning.
- **Recent openers.** `AnswerPipeline` keeps the last 3 opener texts in memory, per session. `ChatPayloads` appends « Don't reuse these wordings: « … », « … ». » to the opener's system prompt. Keeping this in memory and out of the conversation history keeps the history clean.

### 6. Settings and control

- **The setting.** `UserPreferences.Acknowledge` (default true) becomes the view-model property `AcknowledgeEnabled`, toggled from the Réglages view.
- **Control.** It is reachable through `ControlTools.OptionNames` `acknowledge` → `IAssistantController` → `AssistantControlAdapter`, and mapped in `ControlCoverage.cs`.
- **Reporting.** `get_state` gets `acknowledge` and `echoGainDb`. The new events go through the existing `Report(...)`.
- **New `.env` settings:**
  - `ECHO_MARGIN_DB` (10).
  - `EARLY_TRANSCRIPT_AFTER_MS` (150, 0 = off).
  - `TURN_CONTINUES_PAUSE_MS` (1500).

## Risks / Trade-offs

- **[A real interruption repeats the assistant's words]** (« attends, le mont Logan ? ») → The 70 % in-order rule plus a 3-word minimum leaves short repeats and questions with extra words as questions. The user can still say « stop ».
- **[A wrong echo estimate when the user talks during learning]** → Learning only runs while the VAD is not in speech. The 90th percentile over 10 s is robust to a few loud frames. A device change resets the estimate.
- **[Extra Whisper load]** (about one call per turn, more with mid-sentence pauses) → At most one early call in flight. Calls are cancelled when speech resumes. 0.6 s calls on the local GPU are cheap.
- **[The extended pause feels slow when the user really ends on « et »]** → Capped at 1,500 ms. `TURN_CONTINUES_PAUSE_MS` tunes it.
- **[An acknowledgement plays and then the turn is dropped]** (too quiet, a command found late) → The acknowledgement waits until the command check returns « not a command ». The Vosk check runs in tens of ms, so the 150 ms target holds.
- **[Shorter answers disappoint when the user wanted detail]** → The user can always say « dis-m'en plus ». Long requests keep the full length.

## Migration Plan

- Archive `improve-realtime-responsiveness` first. Its voice-capture blocks are this change's base.
- No data migration. Saved conversations gain turns ending in « … (interrompu) », which older builds read as plain text.
- **Rollback:**
  - `set_options acknowledge=false`.
  - `EARLY_TRANSCRIPT_AFTER_MS=0`.
  - `ECHO_MARGIN_DB=0` (the fixed 22 dB rule alone).
  - Prompts overridable in `.env`.

## Open Questions

- The exact acknowledgement phrase list and how each sounds in OmniVoice voices. Tune during the live check; the requirement only fixes « short, no content, not twice in a row ».
