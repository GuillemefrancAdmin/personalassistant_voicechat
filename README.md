# Gemma 4 Voice Transcriber

A minimal demo project to test **Gemma 4's native audio capabilities** for speech-to-text transcription. It pairs a browser-based voice recorder UI with a FastAPI backend that runs the model locally via Hugging Face Transformers.

## Why This Project?

I wanted to test Gemma 4's audio understanding capabilities for voice transcription. The E2B and E4B model variants accept audio input natively alongside text and images, which means you can transcribe speech without a separate ASR model — just prompt the multimodal model directly. This project wraps that into a simple record-and-transcribe web app to make it easy to experiment with.

## Demo

1. Open the app in your browser
2. Click the record button and speak
3. Click stop — the audio is sent to the local Gemma 4 model
4. The transcription appears on screen

The UI works in demo mode (with simulated transcriptions) even without the model running, so you can explore the interface immediately.

## Quick Start

### Prerequisites

- Python 3.10+
- [uv](https://docs.astral.sh/uv/) package manager
- ffmpeg (`brew install ffmpeg` on macOS, `apt install ffmpeg` on Linux)
- A GPU with enough VRAM for the Gemma 4 E2B model (or CPU with patience)

### Run

```bash
git clone https://github.com/hanneshapke/gemma4-transcribe.git
cd gemma4-transcribe
brew install ffmpeg   # if not already installed
uv sync
uv run server.py
```

Open http://localhost:8080 in your browser.

The server downloads the `google/gemma-4-E2B-it` model on first run (this takes a while). Subsequent starts are fast.

## Project Structure

```
├── server.py                      # FastAPI server (API + serves the UI)
├── gemma4-voice-transcriber.jsx   # React UI component (voice recorder + waveform visualizer)
├── pyproject.toml                 # Python dependencies managed by uv
└── README.md
```

## API

### `GET /`

Serves the voice transcriber UI as a single-page app (React 18 via CDN with in-browser Babel transpilation of the JSX).

### `POST /transcribe`

Accepts a `multipart/form-data` upload with an `audio` field (webm from the browser's MediaRecorder). Returns:

```json
{"text": "The transcribed text from Gemma 4."}
```

## Dependencies

### Python Packages

| Package | Why |
|---|---|
| **fastapi** | Web framework — serves the UI and the `/transcribe` endpoint |
| **uvicorn[standard]** | ASGI server to run FastAPI |
| **python-multipart** | Parses `multipart/form-data` file uploads |
| **transformers** | Hugging Face library — provides the `pipeline("any-to-any", ...)` interface for Gemma 4 |
| **torch** | PyTorch — tensor computation backend for model inference |
| **accelerate** | Device placement and mixed-precision inference for large models |
| **pillow** | Required by `Gemma4Processor` (imports PIL unconditionally at load time) |
| **torchvision** | Required by `Gemma4VideoProcessor` (unconditionally imported when model loads) |
| **librosa** | Decodes and resamples audio files before passing them to the model |

### System

| Dependency | Why |
|---|---|
| **ffmpeg** | Converts `.webm` (browser recording format) to `.wav` — librosa/soundfile can't read webm directly |

## License

Apache 2.0
