# Tasks

## 1. Settings

- [x] 1.1 Replace `VoiceStudioUrl` / `VoiceStudioApiKey` with `VoicesUrl` (`VOICE_STUDIO_VOICES_URL`, default `http://localaitools:3900`, trailing slash removed) in `AppSettings`, and change the `VoiceStudioModel` default to `voicestudio-tts`; verify Core.Tests assert the defaults and that a leftover `VOICE_STUDIO_URL` changes nothing
- [x] 1.2 Keep `VOICE_STUDIO_MODEL` falling back to the default when set empty, as `WHISPER_MODEL` does; verify with a Core test
- [x] 1.3 Add `VoiceStudioConfigured` (the LiteLLM endpoint is set) and use it where "is speech configured" is decided; verify a test that an unset LiteLLM endpoint reports speech as not configured

## 2. Speech client

- [x] 2.1 Post `/v1/audio/speech` to `LiteLlmBaseUrl` with `LiteLlmApiKey` as bearer token in `VoiceStudioClient`; keep the payload, the PCM decoding and the 429 busy retry unchanged; verify Core.Tests against a stub server assert the URL, the key and the payload with model `voicestudio-tts`
- [x] 2.2 Read `/v1/audio/voices` from `VoicesUrl` instead; verify the existing voice-list tests still pass with the new address, and that a failure there leaves speech working
- [x] 2.3 Keep the error wording "TTS: Voice Studio <status>: <message>" / "unreachable" for proxy answers, including a 400 naming a bad model name; verify against copied proxy error bodies

## 3. Diagnostics

- [x] 3.1 Make the « Voix » checks use the proxy path and report the skipped reason as the LiteLLM setting when speech is not configured, in `DiagnosticsRunner`; verify Core.Tests cover both
- [x] 3.2 Confirm a proxy-500 case (synthesis service down behind the proxy) still lands in `checksFailed` / `checksFailedNames` and raises a `check_failed` event; verify against `FakeController`

## 4. Control point

- [x] 4.1 Add `voices_url` to `ControlTools.OptionNames`, `get_state` and `set_options`, backed by `IAssistantController` and implemented in `AssistantControlAdapter`; refuse an empty or malformed value naming the option; verify Core.Tests against `FakeController` for both the change and the refusal
- [x] 4.2 Map the setting in `ControlCoverage.cs`; verify `ControlCoverageTests` passes and names nothing

## 5. Window and configuration files

- [x] 5.1 Update the Serveur view line to show the address speech is requested from (the LiteLLM endpoint) instead of the Voice Studio URL, with no key shown; verify by running the app
  - Verified 2026-11-28 (screenshot of the Serveur view): « Voix (synthèse) : http://localaitools:4000/v1/audio/speech », « Liste des voix : http://localaitools:3900 », no key shown.
- [x] 5.2 Update `.env`, `.env.example`, `publish/.env.example`: drop `VOICE_STUDIO_URL` / `VOICE_STUDIO_API_KEY`, add `VOICE_STUDIO_VOICES_URL`, set `VOICE_STUDIO_MODEL=voicestudio-tts`; verify `.env` is not committed and the example files match what the app reads

## 6. Docs

- [x] 6.1 Update README.md and docs/docker-containers.md: speech goes through LiteLLM's `voicestudio-tts` route, port 3900 stays loopback-only plus the Tailscale address for the voice list, and the engine is chosen server-side (`POST /engines/select`) rather than by `VOICE_STUDIO_MODEL`; verify the documented steps against the running stack

## 7. Integration check

- [x] 7.1 Run the full suite (`dotnet test -c Release`) with the app closed
- [x] 7.2 Live pass from this machine with the app running: ask a question in Répondre mode and hear the answer; run `run_checks` through the control MCP and confirm every « Voix » line is ok; then stop the Voice Studio container and confirm the voice checks fail naming the proxy while the text answer still appears
  - Verified 2026-11-28: answers heard all day through the proxy; `run_checks` 12 ok including « Voix ». With `omnivoice-studio-gpu` stopped: the « Voix » check failed (`[Voice Studio 500] litellm.APIConnectionError …`, and the window error names the LiteLLM model group `voicestudio-tts`), while `ask_text` still returned the text answer. Container started again afterwards.
- [x] 7.3 Measure first-audio latency again through the proxy (three requests, same sentence) and record the numbers next to the direct ones in this change, so the cost of the decision stays visible
  - Measured 2026-11-28, same sentence, three runs each: proxy first byte 23.5 s (cold, Voice Studio just restarted), then 0.43 and 0.42 s; direct 0.30, 0.22, 0.20 s. Warm cost of the proxy ≈ 0.2 s per chunk (was 0.38–0.64 s at decision time).

## Workflow follow-up

- Archive the change with the OpenSpec archive workflow once the live check passes; commit on `main` and push to origin.
