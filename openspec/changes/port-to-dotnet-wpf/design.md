# Design

## Context

The app is split across two processes (see proposal.md, Why):

- `server.py` (FastAPI, ~630 lines) holds the model logic: the prompts, the two-step answer, the parallel question transcription, the relay with `relay_cut` and the `[FIN]` hold-back, `one_line` normalization, the Voice Studio 429 retry and sound-tag normalization. It also runs ffmpeg to turn webm into 16 kHz WAV.
- `gemma4-voice-transcriber.jsx` (React, ~2,000 lines) holds the interaction and audio logic: MediaRecorder recording, the hands-free VAD state machine (the `VAD_*` constants), the live preview, `speakNewSentences` chunking, the TTS queue (2 in flight, merging, a generation counter), and Web Audio playback with `trimSilence`, `loudnessGain`, fades and the scheduled pauses. It also renders the stats chips.

Both halves are being ported. The behaviour to preserve is pinned down in `specs/`. Today the two halves talk over an SSE stream with the events `question`, the text deltas, `stats` and `[DONE]`. That event model is a good seam to keep in-process.

Constraints:

- .NET 10 LTS, WPF, Windows only.
- No local HTTP server.
- LiteLLM and Voice Studio payloads stay byte-for-byte equivalent to today's.

## Goals / Non-Goals

**Goals:**
- Keep the interaction logic (chunking, VAD, queue, relay filters) in a core library with no UI dependency, covered by unit tests.
- Keep latency at least as good as today. The first token and first sound must not regress: there is no more upload or ffmpeg step, and no extra buffering may be added.
- Make cancellation reliable. One token per answer and one per TTS generation, and cancelling closes the HTTP connections.

**Non-Goals:**
- Cross-platform support (macOS/Linux), installers/MSIX, auto-update.
- Conversation memory, new modes, new prompts.
- Pixel-perfect reproduction of the CSS (blur, gradient text). The goal is the same layout, colours and labels.
- The browser "demo mode" and the long "setup guide" section at the bottom of the page. The README covers setup.

## Decisions

### 1. Solution layout: Core library + WPF app + tests
- `src/Gemma4Transcribe.Core` (`net10.0`): configuration, LiteLLM client, answer pipeline, Voice Studio client, text utilities, speech chunker, speech queue, VAD state machine, DSP helpers (WAV, resample, trim, gain).
- `src/Gemma4Transcribe.App` (`net10.0-windows`, WPF): views, view models, WASAPI capture, the playback engine, preferences.
- `tests/Gemma4Transcribe.Core.Tests` (xUnit).

*Why:* the risky logic is pure and testable without audio devices or a UI. *Alternative:* a single WPF project. Rejected because it makes the core logic hard to test.

### 2. In-process event stream replaces SSE
`AnswerPipeline.RunAsync(WavRecording, RequestOptions, CancellationToken)` returns `IAsyncEnumerable<PipelineEvent>`, with the event types `QuestionReady(text)`, `TextDelta(text)` and `Completed(Stats)`. Errors surface as a typed `ModelException(message)` carrying the same text the spec defines ("LiteLLM 400: …").

This keeps a one-to-one mapping with `token_stream()` in `server.py`, including when the question event fires in parallel mode: it is checked between deltas and flushed at the end. *Alternative:* callbacks/events on a service. Rejected because they are harder to cancel and test.

### 3. HTTP: one shared `HttpClient` per upstream, streaming reads
`IHttpClientFactory` provides named clients ("litellm": 300 s timeout; "voicestudio": 120 s timeout). Streaming requests use `HttpCompletionOption.ResponseHeadersRead` and read the body line by line through `StreamReader.ReadLineAsync(ct)`. A small `SseLineParser` ports `sse_delta`, usage extraction and `[DONE]`.

Cancelling the token disposes the response, which closes the socket. That is how Voice Studio stops generating, the in-process equivalent of `request.is_disconnected()`. JSON goes through `System.Text.Json` with source-generated contexts.

*Alternative:* the OpenAI .NET SDK. Rejected because `input_audio` content, `stream_options`, `reasoning_effort` and Voice Studio's non-standard fields (`stream_format`, `num_step`, `seed`, `language`) need raw control. Plain `HttpClient` keeps the payloads identical to the Python ones.

### 4. No ffmpeg: capture PCM, resample in-process
WASAPI shared-mode capture (NAudio `WasapiCapture`) delivers float frames at the device mix format. They are downmixed to mono and buffered as `float[]` frames. This plays the role of `framesToWav` and covers push-to-record and hands-free alike.

On submit, NAudio's `WdlResamplingSampleProvider` (a band-limited sinc resampler, which satisfies the spec's anti-aliasing requirement) converts to 16 kHz, and the result is encoded as 16-bit WAV. `convert_ms` measures that step.

*Why:* this drops an external binary and a temp-file round trip. The JSX notes that naive averaging hurt accuracy, and WDL is a proper resampler. *Alternative:* keep ffmpeg via `Process`. Rejected as an unnecessary dependency now that we have raw PCM.

### 5. VAD as a pure state machine
`VoiceActivityDetector.Process(ReadOnlySpan<float> frame, int sampleRate, bool assistantSpeaking)` returns `None | SpeechStarted | SpeechEnded(frames, silenceMs) | SpeechDropped`. It carries over the floor tracking, the preroll and the constants of the JSX. The capture thread feeds it in 1,024-sample frames, matching the ScriptProcessor size. The view model reacts to the results: on start it stops the voice, and on end it submits with `tStop = now − silenceMs`.

*Why:* unit tests can feed synthetic signals to check the thresholds, the 500 ms minimum and the 30 s cap.

**Noise floor (the web app's fix, ported).** The JSX first tracked the floor only on frames under the start threshold, starting at -60 dB. In a room louder than about -48 dBFS (fans, automatic gain) the noise passed for speech, the floor could never climb to the real level, and pauses never ended a question before the 30 s cap. The floor is therefore tracked on every frame:
- it moves toward a quieter frame quickly (15% of the gap per 1,024-sample frame, about 0.3 s), so it sits at the noise's average rather than its dips;
- it rises at most 4 dB/s when everything stays louder, and never rises during speech, so a long sentence does not lift it to the voice's level;
- frames are clamped at -90 dBFS for the floor, so digital silence while the mic warms up does not pin it;
- the first 500 ms after listening starts only learn the room (no speech start).

End of speech also counts a frame as quiet when it is 20 dB below the utterance's peak (smoothed level), whatever the floor says. The C#-only rule that clicks shorter than 100 ms do not break the pause stays.

### 6. Playback engine: a single always-on output with a sample-accurate timeline
Web Audio's `source.start(when)` scheduling is replaced by one `WasapiOut` (shared mode, ~50 ms latency). It plays a custom `ScheduledMixer : ISampleProvider` at 24 kHz mono, resampled to the device rate by `WdlResamplingSampleProvider`.

- The mixer keeps a sample clock: the total number of samples rendered so far. This plays the role of `ctx.currentTime`.
- It holds a list of `(startSample, float[] samples)` entries. Gain envelopes are baked into the samples beforehand: trim, `loudnessGain`, the 10 ms fade-in and the 50 ms fade-out, all ported as pure functions in Core.
- `Schedule(samples, pauseAfter)` computes `startAt = max(now + 50 ms, prevEnd)`, exactly like `playChunk`, and returns the timing data for the stats (first sound, stall).
- `Stop()` clears the entries under a lock, so playback goes silent within one buffer.
- `IsPlaying` and an `Idle` event drive the "speaking" state, replacing `source.onended`.

*Alternative:* one `WaveOutEvent` per chunk, played back to back. Rejected because device start latency would put gaps between chunks, which is the exact problem the Web Audio port solved.

### 7. TTS queue and chunker ported as Core classes
- `SpeechChunker` ports `speakNewSentences` with `spokenUpTo` and the three strategies. It is fed `(fullText, isFinal)` and returns the chunks to enqueue.
- `SpeechQueue` ports `pumpTts`/`playChunk`: at most 2 in flight, merging up to 400 characters within the same message, and ordered scheduling through a `Channel`/sequence number.
- Each generation gets its own `CancellationTokenSource`, which replaces `ttsGenRef` and the `AbortController`. Stats are reported through a callback keyed by message id.
- `SpeechQueue` depends on `ISpeechSynthesizer` (the Voice Studio client) and `IAudioScheduler` (the mixer), so it can be tested with fakes.

### 8. WPF structure: MVVM with CommunityToolkit.Mvvm
- `MainViewModel` holds the state of the React component: mode, recording, processing, speaking, listening, vadState, streaming text and question, error, and the option flags.
- `ExchangeViewModel` represents a history entry with an observable `Stats`/`TtsStats` that keep updating after the entry is added.
- Background events are marshalled to the UI thread through `Dispatcher.InvokeAsync`. Text updates during streaming are coalesced to at most one UI update per rendered frame.
- Escape is a window `KeyBinding` bound to `StopAllCommand`.
- The waveform is a lightweight `FrameworkElement` that renders 32 bars from an FFT of the last 256 capture samples (`NAudio.Dsp.FastFourierTransform`), driven by `CompositionTarget.Rendering`.
- Layout follows the web app: the round button sits to the right of the waveform, with Arrêter centred below them. In hands-free mode the round button is blue while waiting for speech, green (pulsing) while a voice is detected and sent for transcription, and red only for a push-to-record recording, so waiting never reads as an error or a recording.
- Styling is a dark resource dictionary using the JSX colours (`#0f0f13` background, orange `#fb923c`, magenta `#e879f9`, blue `#38bdf8`). Fonts are Cascadia Mono, Georgia and Segoe UI Variable instead of the web fonts, so no font files are bundled.

### 9. Configuration: own tiny `.env` reader + typed options
`EnvFile.Read(path)` parses `KEY=VALUE` lines, ignoring blank lines and `#` comments. It strips matching single or double quotes and does no variable expansion. Its values are merged over `Environment.GetEnvironmentVariables()` (.env wins, matching `load_dotenv(override=True)`) into an immutable `AppSettings` record. Each property has the Python default, and the defaults' prompt texts are copied verbatim from `server.py`.

`AppSettings.Validate()` returns a list of errors, shown in a startup error banner. The settings are read once at startup; changing `.env` requires a restart, which the README documents.

*Alternative:* `Microsoft.Extensions.Configuration` + DotNetEnv. Rejected: it adds two packages and key-mapping glue for 20 flat keys.

### 10. Preferences: JSON in `%APPDATA%\Gemma4Transcribe\preferences.json`
A `UserPreferences` record (voice, chunking, expressive, relay, handsFree, liveEnabled, sttEngine, sttEngineHandsFree) is serialized with `System.Text.Json`. It is saved on each change, debounced to 500 ms. On load, an unknown chunking value or a parse error falls back to the defaults.

### 11. Packaging
`dotnet publish src/Gemma4Transcribe.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true` produces one exe, plus `.env.example` copied to the output folder. The .NET 10 Desktop Runtime is a prerequisite.

### 12. Kyutai STT: a second, streaming speech-to-text engine
The web app gained a per-mode choice between Gemma (record, then transcribe the clip) and Kyutai STT 1B fr/en (stream the microphone, words arrive live). The desktop app keeps the same choice and the same defaults: `STT_ENGINE` (gemma) for push-to-record, `STT_ENGINE_HANDS_FREE` (kyutai) for hands-free, the user's choice per mode saved in the preferences.

- `KyutaiSttClient` (Core) connects with `ClientWebSocket` straight to `KYUTAI_STT_URL` (default `ws://localaitools:8093/ws`, empty = off); there is no relay as in the web app. Protocol: the client sends binary frames of int16 little-endian mono PCM at 24 kHz, then `{"type":"end"}`; the server answers `ready`, `word {text}` (pieces to append), then `final {text, audio_ms, flush_ms, step_ms}` or `error {message}`.
- A session object exposes `Push(frame, sampleRate)`, a `TextChanged` callback with the text so far, `FinishAsync(ct)` (10 s timeout) and `Cancel()`. Frames pushed before the socket is open are queued, not lost.
- `StreamingResampler` keeps one WDL resampler per session, so 48 kHz (or any device rate) frames become 24 kHz frame by frame without clicks at block edges; the one-shot `Resampler.Resample` stays for the 16 kHz Gemma path.
- Availability: `GET <host:port>/health` at startup and when Kyutai is picked; `status: ok` = available. When it is known to be down, Gemma transcribes and the selector shows "— indisponible".
- Fallback: the capture keeps buffering frames for the Gemma path even while streaming, so if the socket fails, closes or times out, the same recording is resampled to 16 kHz and sent to Gemma, with the notice "… — transcription faite par Gemma à la place.".
- Answers: `AnswerPipeline.RunFromTextAsync(question, options, ct)` runs the second step of the two-step answer (relay and expressive included) and emits `QuestionReady` first, like `RunAsync`. In Transcrire mode the final text goes straight to the history; no LiteLLM request is made.
- Stats: `stt_engine` = `kyutai`, `audio_ms`, `stt_final_ms` (end of recording → final text), `stt_flush_ms`, `stt_step_ms` (GPU time per 80 ms frame); the STT chips show Moteur, Finalisation and Temps réel (80 ms ÷ step).
- Tests: the client is tested against an in-memory server built with `WebSocket.CreateFromStream` over a duplex stream pair, with no network.

*Alternative:* go through the web app's `/ws/stt` relay. Rejected: the desktop app has no web server, and the relay only exists to keep the browser on one origin.

## Risks / Trade-offs

- [Without the browser, there is no automatic echo cancellation. Hands-free mode on speakers may let the assistant interrupt itself.] → Capture uses plain shared mode. Communications mode (Windows AEC/noise suppression) was tried first, but on a Razer Barracuda X headset it gated speech down to near-silence (-86 to -116 dBFS), so the model heard nothing. It remains available behind `MicrophoneCapture.UseCommunicationsMode` (off). The +10 dB echo threshold stays. The README tells speaker users to wear headphones. A follow-up can add opt-in AEC (communications mode or the Voice Capture DSP `CLSID_CWMAudioAEC`) for speaker setups.
- [Mic-to-model audio changes: the old path was the browser's webm/Opus run through ffmpeg; the new path is raw PCM resampled by WDL.] → Raw PCM is higher quality than Opus. Verify transcription parity by recording the same French phrases through both versions before removing the Python code (task group 10).
- [WASAPI device changes (headset unplugged) can throw mid-stream.] → Catch `RecordingStopped`/`PlaybackStopped` exceptions, show "Microphone access denied…" or a TTS error, reset state, and recreate the output device on the next chunk.
- [UI-thread saturation from per-token updates on long answers.] → Coalesce text updates per frame (Decision 8). The streaming card uses a single `TextBlock`.
- [Breaking change: other devices can no longer use the app through a browser.] → Accepted, since the user chose the desktop app. The last Python commit stays in git history.
- [Kyutai picks the language itself between French and English; a short French phrase can come out in English ("This the transcription…").] → Gemma stays selectable per mode and forces French through its prompt; the README explains the trade-off.
- [The Kyutai server is a separate process that can be stopped, and uses about 2.3 GB of VRAM.] → Health check at startup, "indisponible" in the selector, automatic fallback to Gemma for the recording in progress.
- [Default prompts duplicated by hand from Python could drift.] → A unit test asserts that the defaults contain key phrases ("Transcribe the audio in French", "[laughter]"), and the copy is done verbatim.

## Migration Plan

1. Build the .NET solution next to the existing Python files (groups 1–9). Both versions can run against the same LiteLLM and Voice Studio.
2. Run the parity checks (group 10): the same recordings in both apps, comparing transcripts, the answer flow, relay, chunking modes, stop and hands-free.
3. Cut over (group 11): delete `server.py`, `gemma4-voice-transcriber.jsx`, `pyproject.toml`, `uv.lock`, `__pycache__` and the `.venv` instructions, and rewrite the README.
4. Rollback: `git revert` the cut-over commit restores the Python app unchanged. `.env` is shared, so no configuration migration is needed.
