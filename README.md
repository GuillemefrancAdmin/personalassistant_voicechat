# Gemma 4 Voice Transcriber

A small web app that uses **Gemma 4's native audio understanding** to either transcribe what you say or answer your spoken question. A browser recorder sends audio to a FastAPI backend, which forwards it to Gemma 4 through an OpenAI-compatible **[LiteLLM](https://github.com/BerriAI/litellm) proxy** and streams the result back.

Forked from [hanneshapke/gemma4-transcribe](https://github.com/hanneshapke/gemma4-transcribe), which ran the model locally with Hugging Face Transformers. This version moves inference behind LiteLLM and adds a spoken Q&A mode.

## Modes

| Mode | What you get |
| --- | --- |
| **Transcrire** (transcribe) | The words you said, streamed as they are decoded. An optional live preview updates every few seconds while you record. |
| **Répondre** (answer) | Your transcribed question, then Gemma's answer, streamed. The answer can be read aloud with the browser's speech synthesis. |

The default prompts assume the speaker talks **French** and ask for answers in French. You can change them in `.env` (see below).

## How it works

```text
Browser (MediaRecorder, webm)
  └─► FastAPI  POST /transcribe
        ├─ ffmpeg: webm → 16 kHz mono WAV
        └─► LiteLLM  /v1/chat/completions  (input_audio, stream=true)
              └─► Gemma 4 server with audio input (e.g. llama.cpp llama-server)
```

In answer mode the server makes two calls in parallel: one transcribes the question and one answers it. The question is sent to the browser first, then the answer tokens follow.

## Requirements

- Python 3.10+ and [uv](https://docs.astral.sh/uv/)
- ffmpeg on the `PATH` (`winget install ffmpeg`, `brew install ffmpeg`, `apt install ffmpeg`)
- A LiteLLM proxy with a model that **accepts `input_audio`** content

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
| `TRANSCRIBE_PROMPT` | French transcription prompt | Instruction sent with the audio in transcribe mode |
| `ANSWER_PROMPT` | French answer prompt | Instruction sent with the audio in answer mode |

`.env` is git-ignored. Never commit your key.

## API

### `GET /`

Serves the UI as a single page (React 18 from a CDN, with in-browser Babel transpiling `gemma4-voice-transcriber.jsx`).

### `POST /transcribe`

`multipart/form-data` with these fields:

- `audio`: the recording (webm from MediaRecorder)
- `mode`: `transcribe` (default) or `answer`

The response is a Server-Sent Events stream, with one text chunk per `data:` line:

```text
event: question                      ← answer mode only, sent once
data: Quelle est la capitale du Canada ?

data: Ottawa
data: , ...

data: [DONE]
```

Errors from LiteLLM come back as HTTP 502 with `{"error": "..."}`. The UI displays that message.

## Project structure

```text
├── server.py                      # FastAPI: serves the UI, proxies audio to LiteLLM
├── gemma4-voice-transcriber.jsx   # React UI: recorder, waveform, modes, speech output
├── pyproject.toml / uv.lock       # Dependencies (uv)
├── .env.example                   # Configuration template
└── README.md
```

## Dependencies

| Package | Why |
| --- | --- |
| **fastapi** | Serves the UI and the `/transcribe` endpoint |
| **uvicorn[standard]** | ASGI server |
| **python-multipart** | Parses the audio upload |
| **httpx** | Async streaming client for the LiteLLM API |
| **python-dotenv** | Loads `.env` |
| **ffmpeg** (system) | Converts browser webm to WAV |

## Known limitations

- Each question is answered on its own, without conversation memory.
- The browser reads answers with a French voice (your browser's French variant, otherwise `fr-FR`).
- llama.cpp flags its Gemma 4 audio support as experimental, so quality can vary.

## License

Apache 2.0. See [LICENSE](LICENSE). Original work by Hannes Hapke.
