# Design

## Context

Transcription already goes through the proxy: `WHISPER_URL` points at LiteLLM and, when it does, the LiteLLM key is
used automatically ([AppSettings.cs:240-253](../../../src/PersonalAssistant.VoiceChat.Core/Configuration/AppSettings.cs#L240-L253)).
Speech does not: `VoiceStudioClient` posts to `settings.VoiceStudioUrl` with `settings.VoiceStudioApiKey`
([VoiceStudioClient.cs:153](../../../src/PersonalAssistant.VoiceChat.Core/Tts/VoiceStudioClient.cs#L153)), and the same
setting builds the URL for `/v1/audio/voices` ([VoiceStudioClient.cs:92](../../../src/PersonalAssistant.VoiceChat.Core/Tts/VoiceStudioClient.cs#L92)).

The proxy already routes speech — `voicestudio-tts`, `model: openai/tts-1`,
`api_base: http://host.docker.internal:3900/v1` (`D:\Github\memory\mem0\litellm\config.yaml:184`) — and it answers
from another machine because LiteLLM is published on the Tailscale IP. Verified against the running stack:

| | first byte | total |
|---|---|---|
| direct `http://127.0.0.1:3900` | 0.217 / 0.219 / 0.217 s | ~0.6 s |
| proxy `http://100.105.126.85:4000/v1/audio/speech` | 0.858 / 0.604 / 0.718 s | same as first byte |

The proxy buffers: `aspeech()` has no `stream` parameter, and the route re-chunks the finished body in 8 KiB pieces
(`AUDIO_SPEECH_CHUNK_SIZE`). It also does not serve `/v1/audio/voices` (404), and it rejects any model name other than
one of its own (`Invalid model name passed in model=omnivoice`).

## Goals / Non-Goals

**Goals:**
- One endpoint and one key for every model call the app makes, so a machine that can reach LiteLLM can also speak.
- Keep the PCM contract (24 kHz 16-bit mono) and the playback path untouched.
- Keep the voice picker working without routing it through a proxy that does not serve it.

**Non-Goals:**
- No direct/proxy switch: the user chose one path, always through LiteLLM.
- No change to the server stack: no compose file is edited, port 3900 stays loopback-only.
- No attempt to recover streaming through the proxy (LiteLLM 1.110.0 does not offer it for `audio_speech`).

## Decisions

**Reuse `LITELLM_BASE_URL` / `LITELLM_API_KEY` rather than add a TTS URL setting.** The Whisper route already derives
its key from LiteLLM when its URL is LiteLLM's; doing it unconditionally for speech is simpler and matches "everything
through LiteLLM". Alternative considered: keep `VOICE_STUDIO_URL` pointed at the proxy — rejected, because then the
same value would name two different services (speech via proxy, voices direct) and the model name would still have to
change.

**Split the client's endpoints instead of splitting the client.** `VoiceStudioClient` keeps one class: speech to
`LiteLlmBaseUrl` with `LiteLlmApiKey`, voices to the new `VoicesUrl` with no bearer token unless a key is set for it.
Alternative: a second `LiteLlmSpeechClient` behind `ISpeechSynthesizer` — more code and a second 429-retry path to
test, for no behavioural gain.

**New setting `VOICE_STUDIO_VOICES_URL`, default `http://localaitools:3900`.** The old default of `VOICE_STUDIO_URL`
moves here unchanged, so the voice picker keeps working on the machine that runs Voice Studio and on the work PC via
Tailscale. Alternative: read voices from `LITELLM_BASE_URL` — verified 404. Alternative: drop the picker and use only
`VOICE_STUDIO_VOICE` — loses the profile list the user already selects from.

**`VOICE_STUDIO_MODEL` default becomes `voicestudio-tts`, still configurable.** The proxy needs its own name; keeping
the setting lets a deployment point at a different route. An empty value would be rejected by the proxy, so it falls
back to the default like `WHISPER_MODEL` does ([AppSettings.cs:250](../../../src/PersonalAssistant.VoiceChat.Core/Configuration/AppSettings.cs#L250)).

**Error wording stays "Voice Studio".** The user reads « Voice Studio » in the window and in the log; a proxy failure
is still a speech failure. `answer-playback` already says "TTS: Voice Studio unreachable: …", so no new strings, and
the existing red-line patterns in `LogFailureLines` keep matching.

**`run_checks` keeps one check per voice** ([DiagnosticsRunner.cs:146-151](../../../src/PersonalAssistant.VoiceChat.Core/Diagnostics/DiagnosticsRunner.cs#L146-L151)),
now through the proxy. The "not configured" branch keys off the LiteLLM endpoint instead of `VOICE_STUDIO_URL`.

## Risks / Trade-offs

- ~0.4-0.6 s more before the first audio byte of each chunk → measured, not guessed; playback is sentence-by-sentence
  already, so the cost is per sentence, and it buys a voice that works off the server machine. Re-measure after
  implementation with the same three-run comparison.
- LiteLLM down means no voice *and* no answer → accepted by the user's choice; « Vérifications » shows the relay/proxy
  check failing, which names the cause immediately.
- The proxy re-writes the model name to `openai/tts-1`, so the active engine is whatever Voice Studio has selected,
  not what `VOICE_STUDIO_MODEL` says → document it; OmniVoice is currently selected server-side, and
  `POST /engines/select` restores it if a test changed it.
- The voice list still needs direct reachability of 3900 → if that address is unreachable the picker degrades to
  "Voix indisponibles : …" and speech continues; this is already specified behaviour.

## Migration Plan

1. Build, run the suite, then update `.env` on each machine: delete `VOICE_STUDIO_URL` / `VOICE_STUDIO_API_KEY`, set
   `VOICE_STUDIO_VOICES_URL` where the picker is needed. Old keys are ignored, not fatal.
2. Verify with « Vérifications » from the work PC: every line grey except a deliberate failure.
3. Rollback: revert the commit; the old `.env` lines still describe the previous behaviour, and the server stack was
   never touched.

## Open Questions

- Whether the proxy's per-character cost (`input_cost_per_character: 0.0000204`) should be surfaced in the app's stats
  — no logging path reads it today; can be answered later without changing this design.
