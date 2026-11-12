import asyncio
import base64
import json
import os
import subprocess
import tempfile
from pathlib import Path

import httpx
from dotenv import load_dotenv
from fastapi import FastAPI, File, Form, UploadFile
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import HTMLResponse, JSONResponse, StreamingResponse

load_dotenv()

# Inference goes through an OpenAI-compatible LiteLLM proxy.
LITELLM_BASE_URL = os.getenv("LITELLM_BASE_URL", "http://localaitools:4000/v1").rstrip("/")
LITELLM_API_KEY = os.getenv("LITELLM_API_KEY", "")
LITELLM_MODEL = os.getenv("LITELLM_MODEL", "fast-local")
TRANSCRIBE_PROMPT = os.getenv(
    "TRANSCRIBE_PROMPT",
    "The speaker speaks French. Transcribe the audio in French, word for word.",
)
ANSWER_PROMPT = os.getenv(
    "ANSWER_PROMPT",
    "The speaker speaks French. Listen to the audio and answer the speaker's question "
    "or request directly and concisely, in French. Do not transcribe it. "
    "Reply in plain text without markdown, because the answer will be read aloud.",
)
PROMPTS = {"transcribe": TRANSCRIBE_PROMPT, "answer": ANSWER_PROMPT}

app = FastAPI()

app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_methods=["*"],
    allow_headers=["*"],
)

STATIC_DIR = Path(__file__).parent

HTML_TEMPLATE = """<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Gemma 4 Voice Transcriber</title>
  <script src="https://unpkg.com/react@18/umd/react.production.min.js"></script>
  <script src="https://unpkg.com/react-dom@18/umd/react-dom.production.min.js"></script>
  <script src="https://unpkg.com/@babel/standalone/babel.min.js"></script>
  <style>
    * { margin: 0; padding: 0; box-sizing: border-box; }
    body { background: #0f0f13; }
  </style>
</head>
<body>
  <div id="root"></div>
  <script type="text/babel" data-type="module">
    const { useState, useRef, useCallback, useEffect } = React;

    __JSX_CODE__

    ReactDOM.createRoot(document.getElementById("root")).render(
      React.createElement(Gemma4VoiceTranscriber)
    );
  </script>
</body>
</html>"""


@app.get("/", response_class=HTMLResponse)
def index():
    jsx_code = (STATIC_DIR / "gemma4-voice-transcriber.jsx").read_text(encoding="utf-8")
    jsx_code = jsx_code.replace(
        'import { useState, useRef, useCallback, useEffect } from "react";', ""
    )
    jsx_code = jsx_code.replace("export default function", "function")
    return HTML_TEMPLATE.replace("__JSX_CODE__", jsx_code)


def webm_to_wav_bytes(data: bytes) -> bytes:
    """Convert the browser's webm recording to 16 kHz mono WAV with ffmpeg."""
    with tempfile.TemporaryDirectory() as tmp:
        webm_path = Path(tmp) / "in.webm"
        wav_path = Path(tmp) / "out.wav"
        webm_path.write_bytes(data)
        subprocess.run(
            ["ffmpeg", "-y", "-i", str(webm_path), "-ar", "16000", "-ac", "1", str(wav_path)],
            check=True,
            capture_output=True,
        )
        return wav_path.read_bytes()


def build_payload(wav_b64: str, prompt: str, stream: bool) -> dict:
    return {
        "model": LITELLM_MODEL,
        "stream": stream,
        "max_tokens": 500,
        "messages": [
            {
                "role": "user",
                "content": [
                    {"type": "input_audio", "input_audio": {"data": wav_b64, "format": "wav"}},
                    {"type": "text", "text": prompt},
                ],
            }
        ],
    }


async def fetch_text(client: httpx.AsyncClient, url: str, headers: dict, payload: dict) -> str:
    """Non-streaming completion; returns the message text."""
    r = await client.post(url, json=payload, headers=headers)
    r.raise_for_status()
    return (r.json()["choices"][0]["message"]["content"] or "").strip()


def one_line(text: str) -> str:
    # The UI's SSE parser is line-based; keep each payload on one line.
    return text.replace("\r", " ").replace("\n", " ")


@app.post("/transcribe")
async def transcribe(audio: UploadFile = File(...), mode: str = Form("transcribe")):
    if mode not in PROMPTS:
        return JSONResponse({"error": f"Unknown mode: {mode}"}, status_code=400)
    wav_b64 = base64.b64encode(webm_to_wav_bytes(await audio.read())).decode()
    url = f"{LITELLM_BASE_URL}/chat/completions"
    headers = {"Authorization": f"Bearer {LITELLM_API_KEY}"}
    client = httpx.AsyncClient(timeout=httpx.Timeout(300.0, connect=10.0))

    # In answer mode, transcribe the question in parallel so the UI can show
    # "question + answer". The transcription is short, so it is usually ready
    # before the first answer token.
    question_task = None
    if mode == "answer":
        question_task = asyncio.create_task(
            fetch_text(client, url, headers, build_payload(wav_b64, TRANSCRIBE_PROMPT, stream=False))
        )

    req = client.build_request(
        "POST", url, json=build_payload(wav_b64, PROMPTS[mode], stream=True), headers=headers
    )
    try:
        upstream = await client.send(req, stream=True)
    except httpx.HTTPError as e:
        if question_task:
            question_task.cancel()
        await client.aclose()
        return JSONResponse({"error": f"LiteLLM unreachable: {e}"}, status_code=502)

    if upstream.status_code != 200:
        body = (await upstream.aread()).decode(errors="replace")
        await upstream.aclose()
        if question_task:
            question_task.cancel()
        await client.aclose()
        try:
            message = json.loads(body)["error"]["message"]
        except (ValueError, KeyError, TypeError):
            message = body
        print(f"[LiteLLM {upstream.status_code}] {message}")
        return JSONResponse(
            {"error": f"LiteLLM {upstream.status_code}: {message}"}, status_code=502
        )

    async def token_stream():
        try:
            if question_task:
                try:
                    question = await question_task
                except Exception as e:  # the answer is still useful without it
                    print(f"[question transcription failed] {e}")
                    question = ""
                if question:
                    yield f"event: question\ndata: {one_line(question)}\n\n"
            async for line in upstream.aiter_lines():
                if not line.startswith("data:"):
                    continue
                data = line[5:].strip()
                if data == "[DONE]":
                    break
                try:
                    delta = json.loads(data)["choices"][0]["delta"].get("content")
                except (ValueError, KeyError, IndexError):
                    continue
                if delta:
                    # The UI's SSE parser is line-based; keep each token on one line.
                    yield f"data: {one_line(delta)}\n\n"
        finally:
            if question_task and not question_task.done():
                question_task.cancel()
            await upstream.aclose()
            await client.aclose()
        yield "data: [DONE]\n\n"

    return StreamingResponse(token_stream(), media_type="text/event-stream")


def main():
    import uvicorn

    uvicorn.run("server:app", host="0.0.0.0", port=8080, reload=True)


if __name__ == "__main__":
    main()
