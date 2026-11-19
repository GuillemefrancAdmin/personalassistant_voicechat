# Tasks

## 1. Solution scaffolding

- [x] 1.1 Create `PersonalAssistantVoiceChat.sln` with `src/PersonalAssistant.VoiceChat.Core` (`net10.0` class library), `src/PersonalAssistant.VoiceChat.App` (`net10.0-windows` WPF) and `tests/PersonalAssistant.VoiceChat.Core.Tests` (xUnit), with App and Tests referencing Core. Verify that `dotnet build` succeeds and `dotnet test` runs (0 tests).
- [x] 1.2 Add `Directory.Build.props` (nullable enabled, warnings as errors, LangVersion latest) and the packages: NAudio (Core: `NAudio.Core`; App: `NAudio.Wasapi`), `CommunityToolkit.Mvvm` and `Microsoft.Extensions.Http` in App. Verify that `dotnet restore` and `dotnet build` succeed.
- [x] 1.3 Add `bin/`, `obj/`, `.vs/`, `*.user` and `publish/` to `.gitignore`, and verify that `git status` shows no build output after a build.

## 2. Configuration and preferences (app-configuration)

- [x] 2.1 Implement `EnvFile.Read` (KEY=VALUE, `#` comments, blank lines, matching quotes stripped). Verify with unit tests for comments, quoted values, `=` inside values and a missing file.
- [x] 2.2 Implement the `AppSettings` record with every setting and its default, copying the six default prompts verbatim from `server.py`, plus the merge (`.env` over environment) and the boolean/empty rules. Verify with tests for ".env wins", the defaults, trailing-slash removal, `ANSWER_FROM_TEXT=False`, and empty seed/num_step/language/reasoning effort being omitted.
- [x] 2.3 Implement `AppSettings.Validate()` for the integer and absolute-URL settings. Verify with a test that `VOICE_STUDIO_SEED=abc` yields an error naming `VOICE_STUDIO_SEED`.
- [x] 2.4 Implement `UserPreferences` load/save to `%APPDATA%\PersonalAssistantVoiceChat\preferences.json` (path injectable for tests) with the defaults. Verify with tests for a round-trip, invalid JSON falling back to the defaults, and an unknown chunking value falling back to "sentences".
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

- [ ] 9.1 Build the dark theme resource dictionary and the `MainWindow` layout: header, mode selector, options, "▸ Server Settings" panel, waveform with the round button on its right, Arrêter button centred below them, status line, live preview, error banner, streaming card, history list. Verify by running the app and comparing it side by side with the web UI.
- [x] 9.2 Implement `MainViewModel` startup (load settings, show validation errors, load preferences, load voices with "Voix indisponibles : …" on failure, ↻ refresh, warm-up when Répondre + reading aloud is selected or the voice changes). Verify by running against Voice Studio, then with Voice Studio stopped.
- [ ] 9.3 Wire push-to-record and live preview (timer mm:ss, preview every 5 s in Transcrire mode only, one at a time, errors ignored, live toggle in settings). Verify manually: record 12 s in Transcrire mode and watch the preview update twice, then confirm no preview runs in Répondre mode.
- [ ] 9.4 Wire the answer flow (from `RunAsync`): the streaming card with the "Ta question" block, tags stripped for display, chunker + queue fed from the deltas, a newer question cancelling the older one, history entries added on completion, model errors shown. Verify manually in Répondre mode with each Découpage option and with relay on and off.
- [ ] 9.5 Wire hands-free mode (the checkbox only relabels the button to Écouter, toggle listening, VAD results stop the voice and submit, "Je t'écoute…" status, turning it on during a recording submits it; blue button while waiting, green while speech is detected). Verify manually with headphones: ask two questions in a row, and interrupt an answer by speaking.
- [ ] 9.6 Wire Arrêter + Escape (`StopAllCommand`: voice, generation, recording discarded, listening off; enabled state; mode selector locked while busy). Verify manually for each of the four situations in the interaction-control spec.
- [ ] 9.7 Implement the history cards (Transcript/Échange #n, Copy formats) and the stats chips with French tooltips, ms/s formatting and live TTS stats (voice, count, mean/first synthesis, audio, RTF, stalls, Voix → voix). Add unit tests for the formatting helper (349.6 ms → "350 ms", 1400 → "1.40 s") and verify the chips manually after one transcription and one spoken answer.
- [ ] 9.8 Persist preferences on change (voice, Découpage, expressions, relay, hands-free, live) and show the active configuration without keys in the settings panel. Verify manually by restarting the app, and check that `LITELLM_API_KEY` never appears.

## 10. Parity verification

- [ ] 10.1 Run the Python app and the .NET app against the same LiteLLM and Voice Studio with the same five French recordings (including the spider and octopus questions). Compare the transcripts, the answers and the first-token / Voix → voix latencies, in push-to-record and hands-free, plus the three web search turns (the Saguenay weather question answered « oui », then « non », then « Pourquoi le ciel est bleu ? »), and record the results in the change folder as `parity.md`. Verify that no latency regresses by more than 10% and that the transcripts are at least as accurate.
- [ ] 10.2 Publish with `dotnet publish src/PersonalAssistant.VoiceChat.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true` and run the exe from a clean folder with only `.env`. Verify that it starts, lists the voices and answers a question.

## 11. Cut-over

- [ ] 11.1 Delete `server.py`, `personalassistant-voicechat.jsx`, `pyproject.toml`, `uv.lock`, `tests_py/` and `__pycache__/`, and remove the Python entries from `.gitignore` (keep `deploy/searxng` and LiteLLM's `search_tools:`). Verify that `git grep -n "uvicorn\|fastapi\|ffmpeg"` returns nothing outside the README history notes and `openspec/`.
- [ ] 11.2 Rewrite `README.md` for the .NET app: requirements (.NET 10 Desktop Runtime / SDK, LiteLLM with audio input, Voice Studio), build/run/publish commands, the configuration table (same variables, minus `FFMPEG_BIN`, including `WEB_SEARCH_*`, `SEARCH_*` and `VOICE_STUDIO_VOICES`), the modes and options, web search with voice confirmation and its SearXNG/LiteLLM setup, the stats meanings, hands-free with the headphones advice, the startup warm-up and `deploy\warm-up.ps1`, the known limitations, and the removed HTTP API noted as a breaking change. Verify that following the README from a fresh clone builds and runs the app.
- [ ] 11.3 Run `dotnet build -c Release` and `dotnet test` at the repo root after the cut-over, and verify that both succeed with all tests green.

## 12. VAD fix (Core, to do before groups 10–11; voice-capture)

- [x] 12.1 Port the web VAD fix to `VoiceActivityDetector`: the noise floor tracked on every frame (15% of the gap per frame toward quieter frames, at most +4 dB/s, no rise during speech, clamped at -90 dBFS), a 500 ms warm-up, and the pause threshold raised to 20 dB below the speech's peak when that is higher; keep the 100 ms click tolerance. Expose the level, floor and current threshold for the UI meter. Verify with synthetic-signal tests: steady -42 dBFS noise never starts speech, speech at -25 dBFS followed by a -47 dBFS pause still ends after 900 ms, the warm-up blocks an immediate start, and the existing VAD tests still pass.

## 13. Web search and voice list (answer-web-search, app-configuration, answer-playback, exchange-history; before groups 10–11)

- [x] 13.1 Add the web search settings to `AppSettings` (`WEB_SEARCH_TOOL`, `WEB_SEARCH_MAX_RESULTS`, `WEB_SEARCH_MAX_CALLS`, `WEB_SEARCH_PROMPT`, `OPENER_SEARCH_PROMPT`, `SEARCH_DECIDE_PROMPT`, `SEARCH_REPLY_PROMPT`, `SEARCH_ACCEPTED_TEXT`, `SEARCH_DECLINED_TEXT`, with the defaults and `WEB_SEARCH_HINT` copied verbatim from `server.py`) and `VOICE_STUDIO_VOICES` (comma-separated, trimmed). Add the two new integers to `Validate()`. Change the `UserPreferences` defaults to relay on, and add `WebSearch` (default on). Update `.env.example`. Verify with tests for the defaults, `WEB_SEARCH_MAX_RESULTS=abc` naming the setting, the voices list parsing, the new preference defaults, and `.env.example` still passing `Validate()`.
- [x] 13.2 Port the pure helpers: the French date (`18 novembre 2026`, `1er`) and the date sentence (« Nous sommes le mercredi 18 novembre 2026. »); `QuickReply` (the yes/no regexes, 6-word limit, apostrophe normalization); the decision line parsing (first line, quotes and guillemets stripped, « NON… » = no search, 200-character cap); and `SearchResultsFormatter` (host-less URLs and repeated titles skipped, `WEB_SEARCH_MAX_RESULTS` kept, 3,000-character cap, "rien trouvé" and failure texts). Verify with tests ported from `tests_py/test_web_search.py`.
- [x] 13.3 Implement `WebSearchClient.SearchAsync(query, ct)` (`POST {LITELLM_BASE_URL}/search/{WEB_SEARCH_TOOL}`, `{query, max_results}`, bearer, 8 s timeout, never throws, returns the text for the model, the result count, the error and the duration). Verify with fake-handler tests for the request shape, a 200 with 47 results keeping 5, a 500, a timeout, invalid JSON and an empty result list.
- [x] 13.4 Add web search to `AnswerPipeline` (design decision 11): availability (relay + tool + option), Gemma's decision (temperature 0, `max_tokens` 40, `{date}`) before the opener, `OPENER_SEARCH_PROMPT` and `SearchProposed(query)` with no continuation, and the `PendingSearch` in `RequestOptions` with the reply classified (« oui »: the accepted text first with a trailing space, `SearchStarted`, the search in parallel, the continuation in the search layout with the `tool_calls`/`tool` messages, the date sentence, `WEB_SEARCH_HINT` and no `tools`; « non »: the declined text, then end; « autre » or expired: a new question). Add the stats keys. Verify with fake-handler tests for each path, a failed decision (no search, error in stats), a failed classification (« autre »), a failed search still answering, the option off and an empty `WEB_SEARCH_TOOL` (no decision request sent), and the continuation payload snapshot matching `relay_continuation` with `prefetched`.
- [x] 13.5 Apply `VOICE_STUDIO_VOICES` in `VoiceStudioClient.ListVoicesAsync` (match by id or by name ignoring case, in the configured order, default kept when allowed or else the first; if none match, every voice) and map a saved voice that is not allowed to the default before synthesis. Verify with tests ported from `tests_py/test_voices.py`.
- [ ] 13.6 Wire the UI: the "Recherche web" checkbox (shown only when relay is checked, persisted); relay checked by default; the pending search kept by `MainViewModel`, taken once by the next push-to-record or hands-free recording; the « 🔎 Recherche proposée : … — réponds « oui » ou « non » » and « 🔎 Recherche : … » lines on the streaming card and history entry (never spoken); radio buttons for up to 3 voices; the web search setting in the settings panel; and the search stats chips with their French tooltips (`StatsPresenter` tests). Verify manually with `WEB_SEARCH_TOOL=web-search`: ask the Saguenay weather question and answer « oui », then « non », then « Pourquoi le ciel est bleu ? », in push-to-record and in hands-free mode.

## 14. Startup model warm-up (app-configuration; before groups 10–11)

- [x] 14.1 Implement `ModelWarmUp` in Core (design decision 12): the relay model with `reasoning_effort`, then Gemma text, then Gemma with 0.5 s of silence, alongside the web search and one synthesis per distinct voice; `max_tokens` 5; each step returned with its name, result and duration; never throws. Verify with fake-handler tests for the order (relay → Gemma text → Gemma audio), `max_tokens` 5, the reasoning effort, the search and each distinct voice, the relay and search steps skipped when not configured, and failures reported rather than thrown.
- [x] 14.2 Start the warm-up from `MainViewModel` after the voice list loads (allowed voices, or the resolved voice) and write each step to `app.log`. Verify by starting the app and reading the warm-up lines in `app.log`, then again with Voice Studio stopped: the voice step is logged as failed, no error banner appears, and the app stays usable.
- [x] 14.3 Add `deploy\warm-up.ps1` (reads the repository's `.env`, retries until `-TimeoutSec`, resolves `VOICE_STUDIO_VOICES` to Voice Studio ids, ASCII-only for PowerShell 5.1) and run it at the end of `deploy\start-all.ps1` unless `-NoWarmUp`. Verify by running it with the stack up: every step reports ok with its duration.

## Workflow follow-up

- Archive `add-relay-web-search` before archiving this change: this change's `answer-web-search` delta modifies the spec that change adds.

- Archive the change with `openspec archive port-to-dotnet-wpf` once implementation and parity checks are accepted.
- Decide whether to delete the superseded root-level `proposal.md` and `design.md` drafts.
