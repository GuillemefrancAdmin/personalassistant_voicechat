# Proposal

## Why

Today the app is two pieces: a Python FastAPI server (`server.py`) and a React page (`personalassistant-voicechat.jsx`) that a browser transpiles at load time from a CDN. You need Python/uv, a running server, a browser tab and microphone permission prompts just to talk to the assistant. We want one native Windows desktop app on the C#/.NET stack (.NET 10 LTS, WPF). It does everything in-process and talks straight to the LiteLLM proxy and Voice Studio. Users get the same transcription and spoken Q&A features with less to set up and run.

## What Changes

- **New WPF desktop app** (.NET 10, Windows) replaces the browser UI: mode selector (Transcrire / Répondre), record button, Arrêter button + Escape, waveform, live preview, streaming answer, history cards with Copy and per-message stats, and options (hands-free, read aloud, relay, expressions, Découpage, Voix). The French labels and dark look stay the same.
- **In-process core library** replaces `server.py`. It keeps the current behaviour: two-step answer (transcribe, then answer the text), fallback to answering from the audio, relay to `CONTINUE_MODEL` with the `RELAY_MAX_WORDS` cut and `[FIN]` marker handling, expressive prompt, sound-tag normalization, Voice Studio streamed PCM with the 429 retry for up to 20 s, and cancelling the Voice Studio request when the user stops.
- **Native audio capture and playback** replace MediaRecorder/Web Audio. The app records the mic as PCM and resamples it to 16 kHz mono WAV in-process, so ffmpeg is no longer needed. Playback stays gapless: silence trimming, fades, loudness levelling and the measured pauses between chunks.
- **Web search in relay mode, with spoken confirmation** (added to the Python app after this plan by `add-relay-web-search`): Gemma decides whether the question needs current information and, if so, its opener asks whether to search the web. The user's next recording answers « oui » / « non » or asks something else, and a confirmed search runs through LiteLLM's search endpoint (SearXNG) before the relay model answers from the results. The "Recherche web" option, the search line on each answer and the search stats come with it.
- **Voice list limited by `VOICE_STUDIO_VOICES`**, shown as radio buttons when there are 3 voices or fewer, and **relay on by default**, as in the current Python app.
- **Models loaded at startup**: the app loads the relay model, Gemma (text and audio), the web search and the allowed voices in the background when it starts, so the first question doesn't pay the model loading. `deploy\warm-up.ps1` does the same for the whole stack, run at the end of `deploy\start-all.ps1`.
- **Configuration**: the same variable names (`LITELLM_*`, `VOICE_STUDIO_*`, prompts, `ANSWER_FROM_TEXT`, `CONTINUE_*`, `RELAY_MAX_WORDS`, `WEB_SEARCH_*`, `SEARCH_*`) are read from a `.env` file next to the app and from environment variables. UI choices (voice, Découpage, expressions, relay, web search, hands-free) are saved in a per-user settings file instead of browser localStorage.
- **BREAKING**: the HTTP API (`GET /`, `POST /transcribe`, `GET /voices`, `POST /speak`) goes away, and with it the SSE contract. Nothing serves a web page anymore.
- **BREAKING**: the files `server.py`, `personalassistant-voicechat.jsx`, `pyproject.toml`, `uv.lock` and the Python tests (`tests_py/`) are removed, along with the Python/uv and ffmpeg requirements. The README is rewritten for the .NET build and run steps.
- **Removed**: the browser "demo mode" (blank endpoint) and the editable endpoint field. The settings panel shows the active configuration instead.

## Capabilities

### New Capabilities
- `voice-capture`: recording the user's speech, both push-to-record and hands-free voice detection, plus the live level waveform.
- `speech-transcription`: Transcrire mode. Gemma 4 is the only speech-to-text engine, in push-to-record and hands-free alike: it sends the recording to the audio model, streams the transcript, and refreshes a live preview while recording.
- `spoken-answers`: Répondre mode. Transcribes the question, then answers it from the text (falling back to the audio), with the optional relay to a stronger model and the optional expressive style.
- `answer-playback`: reads answers aloud through Voice Studio. Covers voice selection, chunking strategies, request concurrency and busy retry, sound-tag handling, and gapless playback.
- `exchange-history`: the list of past transcripts and Q&A exchanges, with copy to clipboard and per-message timing and token stats.
- `interaction-control`: the single Arrêter control (and Escape) that stops the voice, the answer being generated, any recording in progress and hands-free listening.
- `app-configuration`: where model, prompt and Voice Studio settings come from, and how UI preferences are remembered between runs.

### Modified Capabilities
- `answer-web-search` (added by `add-relay-web-search`, which must be archived first): same behaviour in the desktop app. Only the server and browser wording changes (form field, SSE events, single-use token, browser storage become in-app state and the preferences file). The tool-loop limit is dropped because the answer flow no longer offers the relay model a tool.

## Impact

- **Code**: new `.sln` with a core class library (LLM, TTS, audio, chunking), a WPF app project and an xUnit test project. Removes `server.py`, `personalassistant-voicechat.jsx`, `pyproject.toml` and `uv.lock`. Rewrites `README.md`. Updates `.gitignore` for `bin/`, `obj/` and `.vs/`.
- **APIs**: the local HTTP API is removed. LiteLLM `/v1/chat/completions` and `/v1/search/{WEB_SEARCH_TOOL}`, and Voice Studio `/v1/audio/speech` and `/v1/audio/voices` are called directly by the app, with the same payloads as today.
- **Dependencies**: adds the .NET 10 SDK and NAudio (WASAPI capture/playback, resampling), plus a `.env` loader. Removes Python, uv, FastAPI, httpx and ffmpeg from this app.
- **Platform**: the app now runs on Windows only. Using it from another machine's browser is no longer possible.
- **Deployment**: `deploy/searxng` and LiteLLM's `search_tools:` stay, since the desktop app uses them. New `deploy/warm-up.ps1`, run by `deploy/start-all.ps1` (`-NoWarmUp` skips it).
- **Ordering**: archive `add-relay-web-search` before this change, so its `answer-web-search` spec exists for this change's delta to modify.
- **Unrelated root files**: the untracked `proposal.md` and `design.md` at the repo root are an earlier draft of a server-based rewrite. This change supersedes them.
