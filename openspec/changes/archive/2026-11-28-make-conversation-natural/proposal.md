# Proposal

## Why

Talking to the app still feels like push-and-wait rather than a conversation:
- **It interrupts itself.** On speakers it hears its own voice, pauses, and then answers that voice; an empty transcript is answered from the raw audio.
- **Its timing is fixed.** It waits a set 500–900 ms pause whatever you were saying, and only then transcribes (about 0.6 s).
- **Silence after your turn.** Nothing is heard for 1–2 s after you stop.
- **Interruptions are forgotten.** When you cut in, the interrupted answer is dropped from the conversation, so « non, attends » has no context.
- **Answers read like written text.** They run long, open with « bonne question » almost every time, and sometimes end with « je ne suis pas sûre de comprendre ce que tu souhaites que je développe » (seen 2026-11-28 with Gemma 4 26B).

The relay is now fast: 0.6–1 s to the first continuation word. The remaining delays and the unnatural moments are on the app's side, so this is the next thing to fix.

## What Changes

- **Echo rejection on speakers.**
  - While the assistant speaks, hands-free speech detection compares the microphone with the level of what is being played, and needs speech clearly above the expected echo.
  - A recording that interrupted the assistant is dropped, and the voice resumes, when its transcript is empty or matches what the assistant was saying. It is not answered from the audio.
- **Smarter end of turn.**
  - Shortly after a pause begins, the recording so far is transcribed early.
  - When the user doesn't resume, that transcript is used, so the transcription wait overlaps the pause.
  - The transcript's ending tunes the pause:
    - A finished sentence submits after the short pause.
    - An ending that announces more (« et », « mais », « parce que », « euh », a preposition…) waits longer.
- **Instant acknowledgement.**
  - The moment a hands-free question is submitted, the app plays a short spoken reaction (« Mm. », « Alors… », « Voyons. »), synthesized ahead of time in the selected voice.
  - The reaction never repeats the previous one.
  - It is a remembered setting, « Accusé de réception », on by default, reachable through `set_options acknowledge`.
- **Interrupted answers stay in the conversation.**
  - When a new question cuts an answer off, the conversation keeps the question and the part of the answer that was actually played, marked as interrupted.
  - The next answer can then follow « non, attends » or « et l'autre ? ».
- **Conversational answers.**
  - The answer prompts ask for spoken-length turns: two to four sentences for conversational questions, while long content asked for is still written in full.
  - Answers just stop once the question is answered: no summary, and no offer to say more or question for the user at the end of every answer.
  - The relay opener is told the last openings it used, so it varies them.
  - The continuation prompt forbids asking what to develop when the question is clear.
- **Control and reporting.**
  - `get_state` reports the acknowledgement setting and the echo estimate.
  - Events tell an agent when a recording was rejected as echo, and when the pause was shortened or extended.
- **BREAKING (spec):** an answer replaced by a newer question is now kept as an interrupted turn. Today the conversation-mode spec says it adds no turn.

## Capabilities

### New Capabilities
- `spoken-acknowledgement`: the short spoken reaction played when a question is submitted. Covers when it plays, the phrases, preparing them per voice, not repeating, and the setting.

### Modified Capabilities
- `voice-capture`: speech start while the assistant speaks is judged against the playback level (echo); the end-of-speech pause depends on the early transcript's ending; a barge-in recording that is empty or echo is dropped and the voice resumes.
- `speech-transcription`: hands-free recordings are transcribed early at the start of a pause, and that transcript is reused when the pause ends without new speech.
- `conversation-mode`: an answer replaced by a newer question adds an interrupted turn with what was played.
- `spoken-answers`: spoken-length answers that simply end when answered, varied relay openings using the recent ones, and no clarification request on a clear question; a barge-in with no transcript is not answered from the audio.
- `local-control`: `acknowledge` option in `set_options` and `get_state`; echo estimate in `get_state`; `speech_rejected_echo` and `pause_adjusted` events.

## Impact

- **Core:**
  - `Audio/VoiceActivityDetector.cs`: playback-level input, echo margin, and a pause the caller can set.
  - New `Audio/EchoEstimator.cs`.
  - New `Text/TurnEnding.cs`: classifies a transcript's ending.
  - `Text/TextUtilities.cs`: echo transcript match.
  - `Llm/Conversation.cs`: interrupted turns.
  - `Llm/AnswerPipeline.cs`, `Llm/ChatPayloads.cs`: recent openers.
  - `Configuration/DefaultPrompts.cs`, `AppSettings.cs`: new settings, `UserPreferences.cs`: `Acknowledge`.
  - `Tts/SpeechQueue.cs`: played-text tracking.
  - New `Tts/Acknowledgements.cs`.
- **App:**
  - `ViewModels/MainViewModel*.cs`: hands-free flow, early transcription, acknowledgement playback, barge-in turn.
  - `Audio/PlaybackEngine.cs`: playback level for echo.
  - `MainWindow.xaml`: the « Accusé de réception » toggle.
  - Control files: `AssistantControlAdapter.cs`, `ControlCoverage.cs`.
- **Control:** `Contracts.cs`, `ControlTools.cs` (`acknowledge` option, state fields, events).
- **Services:**
  - Whisper gets about one extra transcription per hands-free turn: the early one, discarded when the user resumes.
  - The Voice Studio route gets a few short syntheses per voice change, to prepare the acknowledgements.
  - No new dependency.
- **Docs:** README (hands-free and Réglages), `.env.example`.
