# Proposal

## Why

The conversation loop still has dead time a person notices. Measured on this machine (2026-11-26, `ask_text` through the control point): Gemma's opener answers in 139 ms, but the relay continuation takes **4.5 s to its first token** — during that gap the voice stops after the opener and nothing plays until the continuation arrives. On top of that, hands-free mode always waits a fixed 900 ms pause before submitting, barge-in pauses the voice only at frame granularity, and each sentence is synthesized as a whole before it can start playing. The app should feel like a person answering in real time.

## What Changes

- A new **« Réactivité »** choice (Rapide / Équilibré / Qualité, default Équilibré) remembered between runs and settable through the control point, which trades relay depth for speed:
  - Rapide: short VAD pause, continuation opened speculatively in parallel with Gemma's opener, smaller/faster continuation route.
  - Équilibré: today's models, plus speculative continuation opening (no quality cost).
  - Qualité: today's behavior with the long pause kept.
- **Speculative continuation**: the `CONTINUE_MODEL` request is opened as soon as the question is transcribed, in parallel with the opener stream; when the opener finishes, its answer text is sent on the already-open request (or the pre-built payload is used directly). The 4.5 s first-token wait overlaps the opener generation and the opener's own playback instead of stacking after it.
- **Adaptive end-of-speech pause**: hands-free submission fires after a shorter pause when the recording already ends at sentence punctuation and the voice level was steady, longer when the pause is ambiguous; floor-based thresholds unchanged.
- **Faster barge-in**: the assistant voice ducks (volume ramp, not only pause) within one audio frame of speech confirmation, and ducking starts while the burst is still being confirmed at a lower bar than full pause.
- **Progressive playback**: synthesis requests for a sentence start as soon as its text is final, and the first chunk begins playing as soon as its audio arrives — no extra wait for the second request; today's 2-in-flight cap and merge rule stay.
- Stats gain `continueOpenMs` (when the continuation request was opened) so the overlap is visible in the stats line and the Journal.

## Capabilities

### New Capabilities

(none — this change tunes existing capabilities)

### Modified Capabilities

- `spoken-answers`: a « Réactivité » setting chooses how eager the relay is; the continuation request MAY be opened before the opener finishes (speculative open), with its result discarded when the opener was empty or replaced (a cut opener ends on a sentence and keeps it); stats record the overlap.
- `voice-capture`: the end-of-speech pause adapts to the sentence ending and the Réactivité setting instead of a fixed 900 ms; barge-in ducks the voice at confirmation-start rather than only at confirmation.
- `answer-playback`: playback of the first chunk starts as soon as its audio arrives while later chunks are still synthesizing; the Réactivité setting is honored by the chunking choices.
- `local-control`: « Réactivité » is a remembered setting reachable through `set_options` and reported by `get_state`.

## Impact

- `src/PersonalAssistant.VoiceChat.Core/Llm/AnswerPipeline.cs` — speculative continuation open, discard-on-cut path, new stats fields.
- `src/PersonalAssistant.VoiceChat.Core/Audio/VoiceActivityDetector.cs` — adaptive pause; the confirmation state machine in the App layer for early ducking.
- `src/PersonalAssistant.VoiceChat.App/Audio/PlaybackEngine.cs` / `ScheduledMixer` — duck (gain ramp) alongside pause.
- `Core/Configuration/AppSettings.cs`, `UserPreferences.cs` — new setting; `.env.example` documents the optional knobs.
- `Control/ControlTools.cs`, `AssistantControlAdapter.cs`, `ControlCoverage.cs` — the option and its coverage entry.
- LiteLLM (`deploy/litellm/config.yaml`) may gain a fast continuation route alias used only by Rapide; no container changes required for Équilibré.
- Tests: Core.Tests (pipeline overlap, VAD pause, fake controller), App.Tests (ControlCoverage).
