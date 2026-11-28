# Design

## Context

See proposal.md — Why, for the measured numbers. The pipeline today (`AnswerPipeline.AnswerAsync`) is strictly serial in relay mode: question transcription → Gemma opener stream (cut at `RelayMaxWords`) → `ContinuationAsync` opens `CONTINUE_MODEL` only after the opener loop ends (`AnswerPipeline.cs:474`). The continuation payload needs the final opener text (`ChatPayloads.Continuation(question, opener, …)`), which is what forces the ordering. Hands-free end-of-speech is the constant `VadActivityDetector.EndSilenceMs = 900`. Barge-in pauses the mixer at speech confirmation; `ScheduledMixer.Paused` is a hard gate, there is no gain ramp. Playback already schedules each chunk as its audio arrives (`PlaybackEngine`/`ScheduledMixer`, 2 requests in flight), so "play first chunk immediately" is mostly already true — the change locks it in as a requirement and removes any accidental waits.

## Goals / Non-Goals

**Goals:**
- Take the perceived gap after the spoken opener from ~4.5 s to under ~1.5 s on this machine, measured by the existing stats line (`continueFirstTokenMs` relative to `continueOpenMs`).
- Cut hands-free submit latency by 200–400 ms for punctuated questions without raising false submissions.
- Keep every behavior reversible with one setting; Équilibré/Qualité must answer exactly as today apart from the overlap.

**Non-Goals:**
- No streaming TTS (synthesis of unfinished sentences) — chunking already gives sentence granularity and Voice Studio's `stream_format` stays `audio`.
- No change to Mem0, web search or browsing timing beyond discarding speculative streams.
- No new models or containers for Équilibré; the Rapide fast route is optional configuration.

## Decisions

**D1 — Speculative open carries a placeholder opener.** OpenAI-style `/v1/chat/completions` payloads are fixed at request time, and `ChatPayloads.Continuation` embeds the opener in the prompt. Decision: send the continuation request with the *partial* opener accumulated when the question became available is not possible (the question arrives after the opener starts) — instead open it as soon as `QuestionReady` fires, with the system/question payload and an empty opener marker ("Écris seulement la suite." with no opener yet), then rely on `ContinuationFilter(alreadySaid: answer)` to strip any text that repeats or ignores the real opener. This risks the model answering the question from scratch rather than continuing. **Alternative chosen instead:** two-phase — open only the *connection* (an HTTP/2 + LiteLLM warm call, e.g. a 1-token completion of the system prompt) when `QuestionReady` fires, then send the real continuation payload on the warmed client. Measured cost of a cold LiteLLM→llama-swap first token was ~4.4 s; most of it is server-side prefill of the long system+question prompt, which a warm-up call with the same prompt prefix does not reuse. Therefore: **prefill-aware speculation** — send the real payload as soon as `QuestionReady` fires with `opener = ""` and an explicit instruction that the opener will follow as the assistant turn is left open (the model sees a trailing assistant message being continued via `partial: true` where the route supports it; llama.cpp/llama-swap supports partial assistant messages). If speculation produced text before the real opener was known, the opener's first sentence is prepended client-side and `ContinuationFilter` drops overlap. Fallback when the route rejects partial assistant turns: today's serial order (Qualité behavior) — detected once per route at warm-up and remembered in settings cache.

**D2 — VAD pause becomes an instance field, not a const.** `VoiceActivityDetector` gains `_endSilenceMs` chosen per utterance: when the last confirmed-voice frame ends within 300 ms of a punctuation-carrying transcript boundary is not knowable in Core (no transcript yet), so "punctuated ending" is decided by prosody proxy: the pause clock uses the short value only after the speech level has decayed to floor for ≥250 ms **and** Réactivité is Rapide/Équilibré. Punctuation is checked post-hoc only to decide the *next* utterance's default (a user who ends sentences keeps getting the short path). This keeps Core free of transcript coupling. Alternative considered: always 650 ms — rejected because mid-phrase breaths then submit fragments.

**D3 — Ducking lives in `ScheduledMixer` as a gain factor.** Add `DuckGain` (1.0 → 0.0 over 80 ms, back over 250 ms) multiplied into the render loop; `Paused` stays for confirmed barge-in and commands. The VAD confirmation state machine in `MainViewModel` calls Duck on speech-start detection and Un-duck when a burst is dropped. Alternative: WASAPI session mute via `SimpleAudioVolume` — rejected: it would duck *all* system sound, not the assistant's own output.

**D4 — Réactivité stored like Chunking.** A string in `UserPreferences` (`rapide|equilibre|qualite`, default equilibre), surfaced as a segmented control next to « Découpage », exposed via `set_options reactivity` + `get_state`, mapped in `ControlCoverage`. `.env` gets optional `VAD_PAUSE_FAST_MS`/`VAD_PAUSE_NORMAL_MS` overrides; no new required keys.

**D5 — Rapide's fast continuation route.** New optional `CONTINUE_MODEL_FAST` (Core setting). LiteLLM config gains a `reasoning-fast` alias pointing at the already-running Gemma 4 E4B with the continue prompt; Rapide uses it, falls back to `CONTINUE_MODEL` on failure. Équilibré/Qualité never send it.

## Risks / Trade-offs

- [Speculative continuation answers without continuing] → `ContinuationFilter` overlap stripping already handles repeated openings; a new Core test asserts the opener sentence is always present and no duplicate text plays; worst case discards the speculative stream (same as Qualité).
- [Short VAD pause submits fragments] → short path only after sustained decay to floor; a fragment still transcribes and the next utterance continues the conversation (Conversation mode keeps context); Qualité restores today exactly.
- [Ducking makes the assistant inaudible during self-echo with speakers] → duck only on *confirmed-track* detection, restore within 250 ms for unconfirmed bursts; hands-free-with-speakers echo warning already exists in the UI tooltip.
- [Partial-assistant-turn speculation unsupported by a route] → capability probed at warm-up, remembered; falls back to serial order without user action.

## Migration Plan

No data migration. Deploy = build + relaunch; `.env` untouched (all new keys optional). Rollback: set Réactivité to Qualité (behavior identical to today) or revert the commit. LiteLLM alias addition is additive and can stay.

## Open Questions

- Exact Rapide thresholds (500/700 ms) are starting values; tune from the stats after a week of use — recorded as `.env` overrides so tuning needs no rebuild.
- Whether llama-swap's route honors `partial: true` on this deployment is to be confirmed in task 2.1; if not, D1's fallback path ships unchanged.
