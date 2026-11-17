# Proposal

## Why

Today the app is two pieces: a Python FastAPI server (`server.py`) and a React page (`gemma4-voice-transcriber.jsx`) that a browser transpiles at load time from a CDN. You need Python/uv, a running server, a browser tab and microphone permission prompts just to talk to the assistant. We want one native Windows desktop app on the C#/.NET stack (.NET 10 LTS, WPF). It does everything in-process and talks straight to the LiteLLM proxy and Voice Studio. Users get the same transcription and spoken Q&A features with less to set up and run.

## What Changes

- **New WPF desktop app** (.NET 10, Windows) replaces the browser UI: mode selector (Transcrire / Répondre), record button, Arrêter button + Escape, waveform, live preview, streaming answer, history cards with Copy and per-message stats, and options (hands-free, read aloud, relay, expressions, Découpage, Voix). The French labels and dark look stay the same.
- **In-process core library** replaces `server.py`. It keeps the current behaviour: two-step answer (transcribe, then answer the text), fallback to answering from the audio, relay to `CONTINUE_MODEL` with the `RELAY_MAX_WORDS` cut and `[FIN]` marker handling, expressive prompt, sound-tag normalization, Voice Studio streamed PCM with the 429 retry for up to 20 s, and cancelling the Voice Studio request when the user stops.
- **Second speech-to-text engine (Kyutai STT 1B, fr/en)**, selectable per mode next to Gemma: Gemma by default for push-to-record, Kyutai by default for hands-free. With Kyutai, the app streams the microphone live over a WebSocket to a Kyutai STT server (the sibling `kyutai-stt` project), shows the words while the user speaks, and gets the final text about 0.3 s after the end; Répondre then answers that text. Gemma stays a complete engine: if Kyutai is unreachable or fails during a recording, the same recording goes to Gemma with a notice.
- **Native audio capture and playback** replace MediaRecorder/Web Audio. The app records the mic as PCM and resamples it to 16 kHz mono WAV in-process, so ffmpeg is no longer needed. Playback stays gapless: silence trimming, fades, loudness levelling and the measured pauses between chunks.
- **Configuration**: the same variable names (`LITELLM_*`, `VOICE_STUDIO_*`, prompts, `ANSWER_FROM_TEXT`, `CONTINUE_*`, `RELAY_MAX_WORDS`, and the web app's `STT_ENGINE`, `STT_ENGINE_HANDS_FREE`, `KYUTAI_STT_URL`) are read from a `.env` file next to the app and from environment variables. UI choices (voice, Découpage, expressions, relay, hands-free, and the speech-to-text engine for each mode) are saved in a per-user settings file instead of browser localStorage.
- **BREAKING**: the HTTP API (`GET /`, `POST /transcribe`, `GET /voices`, `POST /speak`) goes away, and with it the SSE contract. Nothing serves a web page anymore.
- **BREAKING**: the files `server.py`, `gemma4-voice-transcriber.jsx`, `pyproject.toml` and `uv.lock` are removed, along with the Python/uv and ffmpeg requirements. The README is rewritten for the .NET build and run steps.
- **Removed**: the browser "demo mode" (blank endpoint) and the editable endpoint field. The settings panel shows the active configuration instead.

## Capabilities

### New Capabilities
- `voice-capture`: recording the user's speech, both push-to-record and hands-free voice detection, plus the live level waveform and live streaming of the microphone to Kyutai.
- `speech-transcription`: Transcrire mode and the choice of speech-to-text engine. With Gemma, sends the recording to the audio model, streams the transcript, and refreshes a live preview while recording; with Kyutai, shows the words live and keeps the final text, falling back to Gemma on failure.
- `spoken-answers`: Répondre mode. Transcribes the question, then answers it from the text (falling back to the audio), with the optional relay to a stronger model and the optional expressive style.
- `answer-playback`: reads answers aloud through Voice Studio. Covers voice selection, chunking strategies, request concurrency and busy retry, sound-tag handling, and gapless playback.
- `exchange-history`: the list of past transcripts and Q&A exchanges, with copy to clipboard and per-message timing and token stats.
- `interaction-control`: the single Arrêter control (and Escape) that stops the voice, the answer being generated, any recording in progress and hands-free listening.
- `app-configuration`: where model, prompt and Voice Studio settings come from, and how UI preferences are remembered between runs.

### Modified Capabilities
<!-- None: openspec/specs/ is empty; the current behaviour is only documented in README.md. -->

## Impact

- **Code**: new `.sln` with a core class library (LLM, TTS, audio, chunking), a WPF app project and an xUnit test project. Removes `server.py`, `gemma4-voice-transcriber.jsx`, `pyproject.toml` and `uv.lock`. Rewrites `README.md`. Updates `.gitignore` for `bin/`, `obj/` and `.vs/`.
- **APIs**: the local HTTP API is removed. LiteLLM `/v1/chat/completions` and Voice Studio `/v1/audio/speech` and `/v1/audio/voices` are called directly by the app, with the same payloads as today. The Kyutai STT server's WebSocket `/ws` and `GET /health` are called directly too (the web app's `/ws/stt` relay is not needed).
- **Dependencies**: adds the .NET 10 SDK and NAudio (WASAPI capture/playback, resampling), plus a `.env` loader; the Kyutai client uses the built-in `ClientWebSocket`, so no new package. Removes Python, uv, FastAPI, httpx and ffmpeg from this app. Optional: the Kyutai STT server (a separate Python project, about 2.3 GB of VRAM) for the Kyutai engine.
- **Platform**: the app now runs on Windows only. Using it from another machine's browser is no longer possible.
- **Unrelated root files**: the untracked `proposal.md` and `design.md` at the repo root are an earlier draft of a server-based rewrite. This change supersedes them.
