# Gemma 4 Voice Transcriber

A small web app that uses **Gemma 4's native audio understanding** to either transcribe what you say or answer your spoken question. A browser recorder sends audio to a FastAPI backend, which forwards it to Gemma 4 through an OpenAI-compatible **[LiteLLM](https://github.com/BerriAI/litellm) proxy** and streams the result back.

Forked from [hanneshapke/gemma4-transcribe](https://github.com/hanneshapke/gemma4-transcribe), which ran the model locally with Hugging Face Transformers. This version moves inference behind LiteLLM and adds a spoken Q&A mode.

## Modes

| Mode | What you get |
| --- | --- |
| **Transcrire** (transcribe) | The words you said, streamed as they are decoded. An optional live preview updates every few seconds while you record. |
| **Répondre** (answer) | Your transcribed question, then Gemma's answer, streamed. The answer can be read aloud with [Voice Studio](https://github.com/debpalash/VoiceStudio). |

The default prompts assume the speaker talks **French** and ask for answers in French. You can change them in `.env` (see below).

## Speech-to-text engines

The **Transcription** list in the UI picks who turns your voice into text, with one choice per mode: push-to-talk and hands-free. Each choice is remembered in the browser. The defaults are Gemma for push-to-talk (`STT_ENGINE`) and Kyutai for hands-free (`STT_ENGINE_HANDS_FREE`); when the Kyutai server is down, Gemma transcribes meanwhile.

| Engine | How it works | When the text is ready |
| --- | --- | --- |
| **Gemma (après l'enregistrement)** (push-to-talk default) | The recording is uploaded when you stop, and Gemma 4 transcribes the whole clip through LiteLLM (`POST /transcribe`). | ~0.4 s after you stop for a short question, more for long ones |
| **Kyutai (temps réel)** (hands-free default) | The microphone streams live over `/ws/stt` to [Kyutai STT 1B (fr/en)](https://huggingface.co/kyutai/stt-1b-en_fr). Words appear while you speak, in both modes and in hands-free mode. In answer mode, Gemma then answers the text (`POST /answer`). | ~0.3 s after you stop, whatever the length |

Kyutai needs its own server, in the sibling folder `kyutai-stt` (`start.ps1`, port 8093, about 2.3 GB of VRAM). If it is not running, the list marks it **indisponible**. If it fails during a recording, that recording goes to Gemma instead and a notice says so. In our tests on 5 French questions, both engines transcribed accurately; Kyutai wrote "pâtes à" for "pattes a" once, and it never answers the question instead of transcribing it.

## How it works

```text
Browser (MediaRecorder, webm)
  └─► FastAPI  POST /transcribe
        ├─ ffmpeg: webm → 16 kHz mono WAV
        └─► LiteLLM  /v1/chat/completions  (input_audio, stream=true)
              └─► Gemma 4 server with audio input (e.g. llama.cpp llama-server)

Browser (answer read aloud, chunk by chunk, gapless Web Audio playback)
  └─► FastAPI  POST /speak
        └─► Voice Studio  /v1/audio/speech  (wav)
```

In answer mode the server works in two steps: Gemma first transcribes the question, then answers the transcribed **text**. Gemma 4 E4B answers much more accurately from text than straight from the audio: in our tests, from the audio it gave a spider 5 legs and denied that octopuses have 3 hearts, and from the text it got both right. The cost is about 0.2 s more before the first word (0.35–0.65 s in total). The question is sent to the browser first, then the answer tokens follow. With `ANSWER_FROM_TEXT=0`, the server answers straight from the audio instead, running the transcription in parallel.

**Relay mode** (the UI's **Relais modèle avancé** option, form field `relay=true`) keeps Gemma's fast first word and lets a stronger model give the actual answer. Gemma is asked (`OPENER_PROMPT`) for only a short, generic spoken opening: one or two sentences that react to the question and introduce its subject without any fact, so it cannot get the answer wrong. `CONTINUE_MODEL` (`gpt-oss-20b` by default) then receives the question and that opening and writes the answer, which streams after it while the opening is already being spoken. Its first token arrives 1.1–2.4 s after the opening, well before the opening finishes playing (6–10 s). If Gemma runs on past `RELAY_MAX_WORDS` words, it is stopped at the next sentence end (stats `opener_cut`).

## Requirements

- Python 3.10+ and [uv](https://docs.astral.sh/uv/)
- ffmpeg on the `PATH` (`winget install ffmpeg`, `brew install ffmpeg`, `apt install ffmpeg`)
- A LiteLLM proxy with a model that **accepts `input_audio`** content
- [Voice Studio](https://github.com/debpalash/VoiceStudio) for reading answers aloud (optional)

The backend behind LiteLLM must support audio input. **LM Studio does not**: it rejects any content other than `text` and `image_url`. One setup that works is llama.cpp's `llama-server` (CUDA image) serving `gemma-4-E4B-it` GGUF with its audio `mmproj` file, run with `--reasoning off`. You then register it in the LiteLLM `config.yaml`:

```yaml
model_list:
  - model_name: gemma-audio
    litellm_params:
      model: openai/gemma-4-e4b-it-audio      # the alias exposed by llama-server
      api_base: http://host.docker.internal:8091/v1
      api_key: "none"
      timeout: 300
    model_info:
      supports_audio_input: true
```

## Quick start

```bash
git clone https://github.com/GuillemefrancAdmin/gemma4-transcribe.git
cd gemma4-transcribe
cp .env.example .env      # then fill in your LiteLLM URL, key and model
uv sync
uv run server.py
```

Open http://localhost:8080.

### Configuration (`.env`)

| Variable | Default | Purpose |
| --- | --- | --- |
| `LITELLM_BASE_URL` | `http://localaitools:4000/v1` | OpenAI-compatible LiteLLM endpoint |
| `LITELLM_API_KEY` | *(empty)* | LiteLLM virtual key |
| `LITELLM_MODEL` | `fast-local` | Model group with audio input, e.g. `gemma-audio` |
| `STT_ENGINE` | `gemma` | Default speech-to-text engine for push-to-talk (`gemma` or `kyutai`) until one is picked in the UI |
| `STT_ENGINE_HANDS_FREE` | `kyutai` | Default speech-to-text engine for hands-free mode |
| `KYUTAI_STT_URL` | `ws://localaitools:8093/ws` | WebSocket of the Kyutai STT server. Empty = Kyutai off |
| `TRANSCRIBE_PROMPT` | French transcription prompt | Instruction sent with the audio in transcribe mode |
| `TRANSCRIBE_TEMPERATURE` | `0` | Sampling temperature of transcription requests only (transcribe mode, live preview, and the question in answer mode); answers keep the server's default. Empty = not sent. At llama.cpp's default (0.8), Gemma E4B wrote the story a recording asked for instead of transcribing it in 1 run out of 3; at 0 it transcribed every test clip |
| `ANSWER_FROM_TEXT` | `1` | Answer mode: answer the transcribed question (`1`) or straight from the audio (`0`) |
| `ANSWER_TEXT_PROMPT` | French voice-assistant prompt | System prompt used to answer the transcribed question |
| `CONTINUE_MODEL` | `reasoning-local` | Relay mode: the stronger LiteLLM model (`gpt-oss-20b`) that writes the actual answer. Empty = relay off |
| `CONTINUE_REASONING_EFFORT` | `low` | `reasoning_effort` sent to `CONTINUE_MODEL` (empty = not sent) |
| `OPENER_PROMPT` | Generic-opening prompt | Relay mode: asks Gemma for a short opening that introduces the subject without answering |
| `RELAY_MAX_WORDS` | `25` | Relay mode: safety cap, Gemma is stopped at the first sentence end after this many words |
| `CONTINUE_PROMPT` | Continuation prompt | Tells `CONTINUE_MODEL` to give the actual answer after the spoken opening, without repeating it or using lists |
| `ANSWER_PROMPT` | French answer prompt | Instruction sent with the audio when answering straight from it (`ANSWER_FROM_TEXT=0`, or if the transcription fails) |
| `EXPRESSIVE_PROMPT` | French spoken-style prompt | Added to `ANSWER_PROMPT` when the UI asks for sound tags (see `expressive` below) |
| `FFMPEG_BIN` | `ffmpeg` | Full path to ffmpeg, if it is not on the server's `PATH` |
| `VOICE_STUDIO_URL` | `http://localaitools:3900` | Voice Studio server used for text-to-speech |
| `VOICE_STUDIO_API_KEY` | *(empty)* | The server's `OMNIVOICE_API_KEY`, if it sets one |
| `VOICE_STUDIO_MODEL` | `omnivoice` | Voice Studio engine. `omnivoice` speaks French and uses cloned voices; `tts-1` uses whatever engine is active in Voice Studio |
| `VOICE_STUDIO_VOICE` | `default` | Voice used until one is picked in the UI's voice list |
| `VOICE_STUDIO_LANGUAGE` | `fr` | Language of the spoken answers (ISO 639-1); empty lets Voice Studio guess |
| `VOICE_STUDIO_NUM_STEP` | *(empty)* | OmniVoice generation steps. Empty = Voice Studio's default (16). 8 saves only about 0.2 s per sentence and can degrade the sound; 32 = quality preset |
| `VOICE_STUDIO_SEED` | `42` | Random seed sent with every chunk, so the sentences of an answer are generated alike. Empty = a new random draw per request |

`.env` is git-ignored. Never commit your key.

## API

### `GET /`

Serves the UI as a single page (React 18 from a CDN, with in-browser Babel transpiling `gemma4-voice-transcriber.jsx`).

### `POST /transcribe`

`multipart/form-data` with these fields:

- `audio`: the recording (webm from MediaRecorder)
- `mode`: `transcribe` (default) or `answer`
- `expressive`: `true` to ask Gemma, in answer mode, for spoken-style French with Voice Studio sound tags. OmniVoice turns `[laughter]`, `[sigh]`, `[surprise-oh]`, `[surprise-ah]`, `[question-ah]` and `[dissatisfaction-hnn]` into a laugh, a sigh or an interjection instead of reading them. The UI's **Expressions (rires, soupirs…)** option sends it (on by default), passes the tags to `/speak` and hides them in the text shown on screen. `/speak` lowercases these tags (models sometimes write `[Surprise-oh]`, which OmniVoice would read aloud) and drops any other bracketed word.

The response is a Server-Sent Events stream, with one text chunk per `data:` line:

```text
data: Ottawa
data: , ...

event: question                      ← answer mode only, sent once, as soon as it is ready
data: Quelle est la capitale du Canada ?

event: stats                         ← sent once, just before [DONE]
data: {"mode": "answer", "audio_ms": 4174.1, "convert_ms": 30.9, "question_ms": 322.0, ...}

data: [DONE]
```

The `stats` event holds timings in milliseconds and token counts:

| Field | Meaning |
| --- | --- |
| `audio_ms`, `upload_bytes` | Recording length and webm size |
| `convert_ms` | ffmpeg webm → WAV conversion |
| `question_ms`, `question_tokens` | Answer mode: the transcription of the question |
| `answer_from` | Answer mode: `text` (answered from the transcription) or `audio` |
| `relay`, `opener_chars`, `opener_cut`, `continued` | Relay mode: on or off, length of Gemma's opening, whether it hit `RELAY_MAX_WORDS`, and whether the stronger model answered |
| `continue_first_token_ms`, `continue_ms` | Relay mode: request to `CONTINUE_MODEL` → its first token / its last token |
| `first_token_ms` | Answer request sent to LiteLLM → first token (in two-step answer mode, this starts after the transcription) |
| `generate_ms` | Request sent to LiteLLM → last token (the STT time in transcribe mode) |
| `prompt_tokens`, `completion_tokens` | Token usage reported by LiteLLM (the prompt includes the audio) |
| `tokens_per_s` | Decode speed after the first token |
| `server_ms` | Total time spent in the server |

The UI shows these under each message, along with the TTS timings it measures itself: synthesis time per sentence, audio length and real-time factor, silences while waiting for the next sentence, and the "voice to voice" latency (end of recording → first sound of the answer). Hover a value for its definition.

Errors from LiteLLM come back as HTTP 502 with `{"error": "..."}`. The UI displays that message.

### `GET /config`

The speech-to-text default and whether the Kyutai server answers its `/health`:

```json
{"stt_default": "gemma", "stt_default_hands_free": "kyutai", "gemma": {"model": "gemma-audio"}, "kyutai": {"url": "ws://localaitools:8093/ws", "available": true, "status": "ok"}}
```

### `WebSocket /ws/stt`

Relays the browser's live microphone to the Kyutai STT server and its words back, so the browser only talks to this app. The browser sends binary frames of 16-bit mono PCM at 24 kHz, then `{"type": "end"}` when you stop. It receives `{"type": "word", "text": " bonjour"}` while you speak, then `{"type": "final", "text": "...", "audio_ms": ..., "flush_ms": ..., "step_ms": ...}`, or `{"type": "error", "message": "..."}`.

### `POST /answer`

JSON body `{"question": "...", "expressive": false, "relay": false}`: answers a question already transcribed (by Kyutai). The response is the same SSE stream as `/transcribe` in answer mode, starting with the `question` event. Its stats carry `"stt_engine": "kyutai"`; the UI adds Kyutai's own timings (end of recording → final text, and speed).

### `GET /voices`

Lists Voice Studio's voices (from its `/v1/audio/voices`): saved profiles first, then the OpenAI alias names. The UI shows them in the **Voix** dropdown in answer mode and remembers your choice in the browser.

An **Arrêter** button always sits above the record button, lit whenever something can be stopped (Escape does the same). It stops everything at once: the voice goes quiet and the rest of the answer is not read, the answer being generated is dropped, a recording in progress is discarded (not sent), and hands-free listening stops (the mode stays selected). The server also drops its Voice Studio request when the browser gives up, so Voice Studio stops working on audio nobody will hear.

**Mains libres (détection de la voix)** picks the hands-free mode (the choice is remembered in the browser). The microphone only opens when you press the round button, which reads **Écouter** in this mode (**Enregistrer** otherwise) and **Arrêter** once listening or recording, never on its own when the page loads; pressing it again, or **Arrêter**, stops listening. While listening, the microphone stays open. When you start speaking, the voice stops (and any answer still coming is dropped), and recording starts, including the 0.4 s just before speech was detected. When you pause for 0.9 s, what you said is sent like a normal recording and answered. Detection compares the microphone level with the background noise; the threshold is raised while the assistant talks, and the browser's echo cancellation removes most of its voice from the microphone. With speakers, the assistant can still interrupt itself in a loud room: headphones avoid that. The thresholds are the `VAD_*` constants at the top of the JSX file. The **Voix → voix** latency counts from the real end of your speech, so it includes the 0.9 s pause.

```json
{"voices": [{"id": "…", "name": "Narrateur", "type": "profile", "language": "French"}], "default": "default"}
```

### `POST /speak`

JSON body `{"text": "...", "voice": "<voice id>"}` (`voice` is optional and defaults to `VOICE_STUDIO_VOICE`). The server forwards it to Voice Studio's OpenAI-compatible `/v1/audio/speech` and returns the WAV audio. Voice Studio runs one generation and queues one more; when it answers 429 (busy), the server retries for up to 20 s. The UI keeps at most two `/speak` requests in flight. Its first chunk stops at the first clause so the first sound comes early, and sentences that arrive while both requests are busy are merged into one. The UI plays the audio with the Web Audio API: it trims the silence at both ends of each chunk (keeping the fading end of the last syllable), fades each chunk in and out over a few milliseconds so no click is heard where chunks join, brings every chunk to the same loudness (Voice Studio normalizes each one on its own), and schedules each chunk right after the previous one with the pauses Voice Studio itself leaves in a one-block render: about 0.5 s between sentences and 0.3 s after a comma. Voice Studio shapes the intonation over the whole text it receives, so each cut is audible. The **Découpage** list picks the trade-off:

| Option | Requests | Result |
| --- | --- | --- |
| **Phrase par phrase** (default) | The first clause, then one request per sentence (merged when they pile up) | The earliest first sound; a cut at every sentence |
| **1re phrase + reste** | The first sentence as soon as it is written, then the rest of the answer once it is complete | One cut; the first sound comes after the first sentence |
| **Tout d'un coup** | The whole answer once it is complete | No cut, the most natural; the first sound comes last |

Text longer than 4,000 characters is cut at a sentence end (Voice Studio's limit is 4,096).

`/speak` asks Voice Studio for streamed raw PCM (`response_format: pcm`, `stream_format: audio`) and wraps it in a WAV header. Voice Studio sends that stream as soon as the audio is generated, whereas its plain WAV response takes about 1 s more to arrive for a few seconds of speech. Voice Studio errors come back as HTTP 502 with `{"error": "..."}`.

## Project structure

```text
├── server.py                      # FastAPI: serves the UI, proxies to LiteLLM and Voice Studio
├── gemma4-voice-transcriber.jsx   # React UI: recorder, waveform, modes, speech output
├── pyproject.toml / uv.lock       # Dependencies (uv)
├── .env.example                   # Configuration template
└── README.md
```

## Dependencies

| Package | Why |
| --- | --- |
| **fastapi** | Serves the UI and the `/transcribe` and `/speak` endpoints |
| **uvicorn[standard]** | ASGI server |
| **python-multipart** | Parses the audio upload |
| **httpx** | Async client for the LiteLLM and Voice Studio APIs |
| **python-dotenv** | Loads `.env` |
| **websockets** | Client for the Kyutai STT server (`/ws/stt` relay) |
| **ffmpeg** (system) | Converts browser webm to WAV |

## Known limitations

- Each question is answered on its own, without conversation memory.
- The spoken language and accent depend on the Voice Studio voice you pick.
- llama.cpp flags its Gemma 4 audio support as experimental, so quality can vary.

## License

Apache 2.0. See [LICENSE](LICENSE). Original work by Hannes Hapke.
