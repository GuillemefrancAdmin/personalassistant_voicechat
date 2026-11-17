# Tasks

## 1. Solution scaffolding

- [x] 1.1 Create `Gemma4Transcribe.sln` with `src/Gemma4Transcribe.Core` (`net10.0` class library), `src/Gemma4Transcribe.App` (`net10.0-windows` WPF) and `tests/Gemma4Transcribe.Core.Tests` (xUnit), with App and Tests referencing Core. Verify that `dotnet build` succeeds and `dotnet test` runs (0 tests).
- [x] 1.2 Add `Directory.Build.props` (nullable enabled, warnings as errors, LangVersion latest) and the packages: NAudio (Core: `NAudio.Core`; App: `NAudio.Wasapi`), `CommunityToolkit.Mvvm` and `Microsoft.Extensions.Http` in App. Verify that `dotnet restore` and `dotnet build` succeed.
- [x] 1.3 Add `bin/`, `obj/`, `.vs/`, `*.user` and `publish/` to `.gitignore`, and verify that `git status` shows no build output after a build.

## 2. Configuration and preferences (app-configuration)

- [x] 2.1 Implement `EnvFile.Read` (KEY=VALUE, `#` comments, blank lines, matching quotes stripped). Verify with unit tests for comments, quoted values, `=` inside values and a missing file.
- [x] 2.2 Implement the `AppSettings` record with every setting and its default, copying the six default prompts verbatim from `server.py`, plus the merge (`.env` over environment) and the boolean/empty rules. Verify with tests for ".env wins", the defaults, trailing-slash removal, `ANSWER_FROM_TEXT=False`, and empty seed/num_step/language/reasoning effort being omitted.
- [x] 2.3 Implement `AppSettings.Validate()` for the integer and absolute-URL settings. Verify with a test that `VOICE_STUDIO_SEED=abc` yields an error naming `VOICE_STUDIO_SEED`.
- [x] 2.4 Implement `UserPreferences` load/save to `%APPDATA%\Gemma4Transcribe\preferences.json` (path injectable for tests) with the defaults. Verify with tests for a round-trip, invalid JSON falling back to the defaults, and an unknown chunking value falling back to "sentences".
- [x] 2.5 Update `.env.example` with every supported variable and a short comment each (the config docs), and verify that loading it through `AppSettings` passes `Validate()` in a test.

## 3. Text utilities (speech-transcription, spoken-answers, answer-playback)

- [x] 3.1 Port `one_line` as `TextNormalizer.OneLine`. Verify with tests for `\r`/`\n` and U+2011, U+202F and U+00A0.
- [x] 3.2 Port `normalize_sound_tags` (for synthesis) and `stripSoundTags` (for display) as `SoundTags`. Verify with tests: `[ Surprise-oh ]` becomes `[surprise-oh]`, `[music]` is removed, and "C'est drôle ! [laughter] Voilà." displays as "C'est drôle ! Voilà.".
- [x] 3.3 Port `relay_cut` as `RelayCutter.FindCut(before, after, maxWords)`. Verify with tests for no cut under the limit, a cut at the first sentence end past 25 words, and no cut on a sentence end not followed by whitespace.
- [x] 3.4 Port the `[FIN]` hold-back filter and the `*`/`#` stripping as a stateful `ContinuationFilter` (leading single space, a marker split across deltas, tail flush). Verify with tests covering "**Elles** ont huit pattes.[FI" + "N]" producing " Elles ont huit pattes.".
- [x] 3.5 Implement `SseLineParser` (text delta, usage, `[DONE]`, invalid JSON ignored). Verify with tests on recorded LiteLLM stream lines.

## 4. LiteLLM client and answer pipeline (speech-transcription, spoken-answers)

- [x] 4.1 Implement the payload builders (audio payload with `max_tokens` 500, text payload with 2000, opener with 100, continuation with 3000 and `reasoning_effort`, and `stream_options.include_usage`). Verify with JSON snapshot tests matching `build_payload`/`build_text_payload`/`continuation` in `server.py`.
- [x] 4.2 Implement `LiteLlmClient` (streaming and non-streaming chat completions over `HttpClient`, bearer auth, the error mapping to "LiteLLM unreachable: …" and "LiteLLM <status>: <error.message or body>"). Verify with tests using a fake `HttpMessageHandler`, for the 200 stream, a 400 with a JSON error, a 500 with a plain body, and a connection failure.
- [x] 4.3 Implement `AnswerPipeline.RunAsync` for Transcrire mode (`TextDelta` events + `Completed(stats)` with `first_token_ms`, `generate_ms`, the tokens and `tokens_per_s`). Verify with a fake-handler test asserting the event order and that 101 tokens over 2 s give 50.0 tok/s.
- [x] 4.4 Add Répondre mode, two-step: the non-streaming question first, `QuestionReady` before any delta, and the answer from the text, falling back to audio when the question fails. Verify with tests for the success path (`answer_from`=`text`) and the failure path (`answer_from`=`audio`, no question).
- [x] 4.5 Add parallel mode (`ANSWER_FROM_TEXT` off): the question task runs alongside the answer stream and is emitted between deltas or at the end, then cancelled when the pipeline ends. Verify with a test where the question completes after the third delta.
- [x] 4.6 Add relay: the opener prompt, the cut via `RelayCutter` closing the upstream, the continuation through `ContinuationFilter`, the `opener_chars`/`opener_cut`/`continued`/`continue_*` stats, and relay disabled when `CONTINUE_MODEL` is empty or there is no question. Verify with tests for a normal relay, the opener cut at 25 words, a continuation returning 500 (`continued`=false), and an empty `CONTINUE_MODEL`.
- [x] 4.7 Add the expressive prompt composition for the audio, text, opener and continuation prompts, and the `CancellationToken` flow that closes every upstream response. Verify with tests that a cancelled pipeline disposes the fake responses and that expressive text appears only when requested.

## 5. Voice Studio client (answer-playback)

- [x] 5.1 Implement `VoiceStudioClient.ListVoicesAsync` (id/voice_id, name fallback, profiles first then sorted by name, errors as "Voice Studio <status>: <message>" from `error`, `error.message` or `detail`). Verify with fake-handler tests for the sorting and the three error shapes.
- [x] 5.2 Implement `SynthesizeAsync(text, voice, ct)`: normalize the tags, reject empty text, build the payload (pcm, `stream_format` audio, optional language/num_step/seed, bearer only when a key is set), retry 429 every 200 ms for up to 20 s, and return 24 kHz PCM as `float[]`. Verify with tests for the payload snapshot, 429→429→200 success, 429 past the deadline returning an error, and a cancellation that disposes the response.

## 6. Speech chunking and queue (answer-playback)

- [x] 6.1 Port `speakNewSentences` as `SpeechChunker` with the three strategies, the first-clause rule (5+ words, or 12 words with no punctuation) and the 4,000-character split. Verify with tests for each strategy, the "Les araignées ont huit pattes, et elles" case and a 6,000-character block.
- [x] 6.2 Implement `SpeechQueue` (2 in flight, merging up to 400 characters within one message, playback in written order, a per-generation `CancellationTokenSource`, muted-message skip, TTS stats callbacks, warm-up request) against the `ISpeechSynthesizer` and `IAudioScheduler` fakes. Verify with tests for merging when 3 sentences pile up, ordering when chunk 2 returns before chunk 1, stop cancelling the in-flight requests and dropping late chunks, and errors reported once as "TTS: …".

## 7. Audio DSP and voice activity detection (voice-capture, answer-playback)

- [x] 7.1 Implement `WavEncoder` (16-bit mono PCM) and `Resampler.To16kMono` (downmix + WDL resampling). Verify with tests that 1 s of 48 kHz stereo gives 16,000 samples in a valid 44-byte-header WAV, and that a 10 kHz tone at 48 kHz is attenuated by more than 40 dB after resampling (anti-aliasing).
- [x] 7.2 Port `trimSilence`, `loudnessGain` and the fade envelope as pure functions. Verify with tests for the trim margins (30 ms/150 ms), the gain clamped to ±6 dB and never pushing the peak above 0.99, and the first and last samples being 0 after fading.
- [x] 7.3 Implement `VoiceActivityDetector` with the JSX constants. Verify with synthetic-signal tests for a start after 200 ms of loud signal, the 400 ms preroll included, an end after 900 ms of silence, a 300 ms burst dropped, the 30 s cap, and the +10 dB threshold while the assistant speaks.

## 8. Windows audio devices (voice-capture, answer-playback)

- [ ] 8.1 Implement `MicrophoneCapture` (WASAPI shared mode, communications category, float mono frames, levels/FFT for the waveform, exceptions mapped to the microphone-denied error). Verify manually: the waveform moves when speaking, and unplugging or disabling the mic shows the error.
- [ ] 8.2 Implement `ScheduledMixer` + `PlaybackEngine` (one `WasapiOut`, 24 kHz→device resampling, a sample clock, `Schedule` returning the start time and stall, `Stop`, the `Idle` event) implementing `IAudioScheduler`. Verify with a unit test of the mixer's scheduling math (start = max(now+50 ms, prevEnd), pauses of 0.2/0.4 s), and manually that two chunks play without a click or gap.

## 9. WPF user interface (all capabilities)

- [ ] 9.1 Build the dark theme resource dictionary and the `MainWindow` layout: header, mode selector, options (including the "Transcription" engine list), "▸ Server Settings" panel, waveform with the round button on its right, Arrêter button centred below them, status line, live preview, error banner, streaming card, history list. Verify by running the app and comparing it side by side with the web UI.
- [x] 9.2 Implement `MainViewModel` startup (load settings, show validation errors, load preferences, load voices with "Voix indisponibles : …" on failure, ↻ refresh, warm-up when Répondre + reading aloud is selected or the voice changes). Verify by running against Voice Studio, then with Voice Studio stopped.
- [ ] 9.3 Wire push-to-record and live preview (timer mm:ss, preview every 5 s in Transcrire mode only, one at a time, errors ignored, live toggle in settings). Wire the engine list (choice per mode, "— indisponible" note with ↻ from the health check) and the Kyutai path: stream capture frames through `KyutaiSttClient`, show the words in the Live Preview (both modes), finish on stop, add the final text to the history in Transcrire mode, and fall back to Gemma with the notice on failure. Verify manually: record 12 s in Transcrire mode with Gemma and watch the preview update twice, confirm no preview runs in Répondre mode with Gemma, then record with Kyutai and watch the words appear live; stop the Kyutai server and confirm the fallback.
- [ ] 9.4 Wire the answer flow (from `RunAsync` for Gemma recordings and `RunFromTextAsync` for Kyutai transcripts): the streaming card with the "Ta question" block, tags stripped for display, chunker + queue fed from the deltas, a newer question cancelling the older one, history entries added on completion, model errors shown. Verify manually in Répondre mode with each Découpage option and with relay on and off.
- [ ] 9.5 Wire hands-free mode (the checkbox only relabels the button to Écouter, toggle listening, VAD results stop the voice and submit, "Je t'écoute…" status, turning it on during a recording submits it; with Kyutai, open a session on speech start with the preroll, stream while speaking, finish on speech end, cancel on a dropped burst; blue button while waiting, green while speech is detected). Verify manually with headphones: ask two questions in a row, and interrupt an answer by speaking.
- [ ] 9.6 Wire Arrêter + Escape (`StopAllCommand`: voice, generation, recording discarded, a finishing Kyutai session cancelled, listening off; enabled state; mode selector locked while busy). Verify manually for each of the four situations in the interaction-control spec.
- [ ] 9.7 Implement the history cards (Transcript/Échange #n, Copy formats) and the stats chips with French tooltips, ms/s formatting, the Kyutai STT chips (Moteur, Finalisation, Temps réel) and live TTS stats (voice, count, mean/first synthesis, audio, RTF, stalls, Voix → voix). Add unit tests for the formatting helper (349.6 ms → "350 ms", 1400 → "1.40 s") and verify the chips manually after one transcription and one spoken answer.
- [ ] 9.8 Persist preferences on change (voice, Découpage, expressions, relay, hands-free, live, engine per mode) and show the active configuration without keys in the settings panel, including the Kyutai STT URL. Verify manually by restarting the app, and check that `LITELLM_API_KEY` never appears.

## 10. Parity verification

- [ ] 10.1 Run the Python app and the .NET app against the same LiteLLM and Voice Studio with the same five French recordings (including the spider and octopus questions). Compare the transcripts, the answers and the first-token / Voix → voix latencies, with both speech-to-text engines (Gemma, and Kyutai including the end-of-recording → final text time and hands-free), and record the results in the change folder as `parity.md`. Verify that no latency regresses by more than 10% and that the transcripts are at least as accurate.
- [ ] 10.2 Publish with `dotnet publish src/Gemma4Transcribe.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true` and run the exe from a clean folder with only `.env`. Verify that it starts, lists the voices and answers a question.

## 11. Cut-over

- [ ] 11.1 Delete `server.py`, `gemma4-voice-transcriber.jsx`, `pyproject.toml`, `uv.lock` and `__pycache__/`, and remove the Python entries from `.gitignore`. Verify that `git grep -n "uvicorn\|fastapi\|ffmpeg"` returns nothing outside the README history notes and `openspec/`.
- [ ] 11.2 Rewrite `README.md` for the .NET app: requirements (.NET 10 Desktop Runtime / SDK, LiteLLM with audio input, Voice Studio), build/run/publish commands, the configuration table (same variables, minus `FFMPEG_BIN`), the speech-to-text engines (Gemma vs Kyutai, the `kyutai-stt` server, the per-mode defaults and the language caveat), the modes and options, the stats meanings, hands-free with the headphones advice, the known limitations, and the removed HTTP API noted as a breaking change. Verify that following the README from a fresh clone builds and runs the app.
- [ ] 11.3 Run `dotnet build -c Release` and `dotnet test` at the repo root after the cut-over, and verify that both succeed with all tests green.

## 12. Kyutai STT engine and VAD fix (Core, to do before groups 10–11; speech-transcription, voice-capture, spoken-answers, app-configuration, exchange-history)

- [ ] 12.1 Add `SttEngine` (`STT_ENGINE`, default `gemma`), `SttEngineHandsFree` (`STT_ENGINE_HANDS_FREE`, default `kyutai`) and `KyutaiSttUrl` (`KYUTAI_STT_URL`, default `ws://localaitools:8093/ws`, empty = off) to `AppSettings`, with unknown engine values falling back to the default and a non-empty URL validated as absolute ws(s). Verify with tests for the defaults, the fallback, `KYUTAI_STT_URL=` turning Kyutai off, an `http://` value reported by name, and `.env.example` still validating.
- [ ] 12.2 Add `SttEngine` and `SttEngineHandsFree` (null = the settings default) to `UserPreferences`, with unknown values loaded as null, and a helper that resolves the engine for a mode. Verify with tests for a round-trip, an unknown value, and the resolution with and without a saved choice.
- [ ] 12.3 Implement `StreamingResampler` (one WDL resampler kept across frames) and int16 little-endian PCM encoding for the 24 kHz stream. Verify with tests that 1 s of 48 kHz audio fed in 1,024-sample frames gives 24,000 samples (±1 frame), that a sine stays continuous across frame edges, and that a 14 kHz tone is attenuated by more than 40 dB.
- [ ] 12.4 Implement `KyutaiSttClient`: the `/health` check (available / reason), and a session (connect, frames queued until open, `TextChanged` with the text so far, `FinishAsync` with a 10 s timeout returning text and `audio_ms`/`flush_ms`/`step_ms`, `Cancel`, errors as "Kyutai STT unreachable: …" or the server's message). Verify with tests against an in-memory server (`WebSocket.CreateFromStream`): words then final, frames sent before the server is ready, a server `error` message, the socket closing before the final text, a timeout, and a cancel that closes the socket.
- [ ] 12.5 Add `AnswerPipeline.RunFromTextAsync(question, options, ct)`: `QuestionReady` first, then the answer from the text (relay and expressive as usual), no transcription request, stats with `answer_from` = `text`. Verify with fake-handler tests that no request carries audio, that relay still runs, and that cancellation disposes the responses.
- [ ] 12.6 Port the web VAD fix to `VoiceActivityDetector`: the noise floor tracked on every frame (15% of the gap per frame toward quieter frames, at most +4 dB/s, no rise during speech, clamped at -90 dBFS), a 500 ms warm-up, and the pause threshold raised to 20 dB below the speech's peak when that is higher; keep the 100 ms click tolerance. Expose the level, floor and current threshold for the UI meter. Verify with synthetic-signal tests: steady -42 dBFS noise never starts speech, speech at -25 dBFS followed by a -47 dBFS pause still ends after 900 ms, the warm-up blocks an immediate start, and the existing VAD tests still pass.

## Workflow follow-up

- Archive the change with `openspec archive port-to-dotnet-wpf` once implementation and parity checks are accepted.
- Decide whether to delete the superseded root-level `proposal.md` and `design.md` drafts.
