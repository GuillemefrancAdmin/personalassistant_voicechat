# Proposal

## Why

Answering and transcribing already go through the LiteLLM proxy, which is published on the server's Tailscale
address, so they work from every machine. Voice Studio is not: its port 3900 is published on loopback only
(`deploy/voicestudio/docker-compose.yml:31`), so `VOICE_STUDIO_URL=http://localaitools:3900` is refused from
anywhere else and the app can answer a question without being able to read it aloud. Sending speech through the
same proxy makes the voice reachable wherever the rest of the app already works, with one endpoint and one key.

## What Changes

- Speech requests (`/v1/audio/speech`) are sent to the LiteLLM proxy instead of straight to Voice Studio, using the
  proxy's existing `voicestudio-tts` route.
- **BREAKING** `VOICE_STUDIO_URL` and `VOICE_STUDIO_API_KEY` no longer take effect: speech uses `LITELLM_URL` and
  `LITELLM_API_KEY`. They are removed from settings, `.env`, `.env.example` and the installer's `.env.example`.
- **BREAKING** `VOICE_STUDIO_MODEL` defaults to `voicestudio-tts` (the proxy's model name). Any other value is
  rejected by the proxy with `Invalid model name passed in model=…`.
- The voice list (`GET /v1/audio/voices`) keeps going to Voice Studio directly, because the proxy does not serve it
  (404). Its address comes from a new setting, and it no longer decides whether speech is configured.
- `run_checks` and startup keep one « Voix » check per voice; it now exercises the proxy path, so an unreachable
  Voice Studio behind the proxy still shows as a failed voice check with the proxy's message.

## Capabilities

### New Capabilities

(None — the behaviour belongs to existing capabilities.)

### Modified Capabilities

- `app-configuration`: speech settings move to the LiteLLM endpoint and key; `VOICE_STUDIO_MODEL` defaults to
  `voicestudio-tts`; a new setting names where the voice list is read from.
- `answer-playback`: the synthesis request goes to the proxy endpoint with the LiteLLM key and the proxy model name;
  the voice list keeps its own address; a failure is still reported as a speech error without touching the text answer.
- `local-control`: an agent can read and change the voice-list address like any other remembered setting, and the
  « Voix » failure it sees in `run_checks` / `get_state` names the proxy.

## Impact

- `src/PersonalAssistant.VoiceChat.Core/Configuration/AppSettings.cs` — `VoiceStudioUrl` / `VoiceStudioApiKey`
  dropped, `VoicesUrl` added, new `VoiceStudioModel` default.
- `src/PersonalAssistant.VoiceChat.Core/Tts/VoiceStudioClient.cs` — two endpoints (proxy for speech, direct for the
  voice list), one authorisation header each.
- `src/PersonalAssistant.VoiceChat.Core/Diagnostics/DiagnosticsRunner.cs` — the voice check's skipped reason.
- `src/PersonalAssistant.VoiceChat.App/Control/*` — the new option in `ControlTools`, `AssistantControlAdapter`,
  `ControlCoverage.cs`; `MainViewModel`'s « Voice Studio : … » line.
- `.env`, `.env.example`, `publish/.env.example`, `README.md`, `docs/docker-containers.md`.
- Server: nothing to deploy — the `voicestudio-tts` route already exists in the LiteLLM config
  (`D:\Github\memory\mem0\litellm\config.yaml:184`). Port 3900 stays loopback-only; it must stay reachable from the
  proxy container, which it is via `host.docker.internal`.
- Measured cost: first audio byte 0.22 s direct vs 0.60–0.86 s through the proxy (three runs each).
