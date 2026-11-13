import asyncio
import base64
import io
import json
import os
import subprocess
import tempfile
import time
import wave
from pathlib import Path

import httpx
from dotenv import load_dotenv
from fastapi import FastAPI, File, Form, UploadFile
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import HTMLResponse, JSONResponse, Response, StreamingResponse
from pydantic import BaseModel

load_dotenv(override=True)  # .env wins over values inherited from the reloader process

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
# Added to the answer prompt when the UI asks for an expressive answer.
# Voice Studio's OmniVoice engine renders these inline tags as sounds (a
# laugh, a sigh, an interjection) instead of reading them; the UI hides them.
EXPRESSIVE_PROMPT = os.getenv(
    "EXPRESSIVE_PROMPT",
    "Write the way people speak in French, in short sentences, with punctuation that "
    "matches the emotion: '!' for joy, enthusiasm or surprise, '…' for hesitation, and "
    "calm, gentle sentences ending with '.' for sad or serious news (no '!' there). "
    "The answer is voiced by a speech engine that turns these "
    "inline tags into sounds: [laughter] (a laugh), [sigh] (a sigh), [surprise-oh] and "
    "[surprise-ah] (surprise), [question-ah] (a questioning 'ah?'), "
    "[dissatisfaction-hnn] (a doubtful 'hmm'). Insert a tag only where a person would "
    "really laugh, sigh or react, at most one or two per answer, and none when the tone "
    "is neutral. Examples: after a joke, '[laughter]'; before comforting words, "
    "'[sigh] Je suis vraiment désolé.'; before a surprising fact, '[surprise-oh] "
    "Eh oui !'. Never mention or explain the tags. You are the assistant: never repeat "
    "the speaker's own story as if it were yours.",
)

# ffmpeg converts the browser's webm to WAV. Set FFMPEG_BIN to its full path
# when ffmpeg is not on the PATH of the process running the server.
FFMPEG_BIN = os.getenv("FFMPEG_BIN") or "ffmpeg"

# Text-to-speech goes through Voice Studio's OpenAI-compatible /v1/audio/speech.
VOICE_STUDIO_URL = os.getenv("VOICE_STUDIO_URL", "http://localaitools:3900").rstrip("/")
VOICE_STUDIO_API_KEY = os.getenv("VOICE_STUDIO_API_KEY", "")
# Engine id: "omnivoice" handles French and cloned voices; "tts-1" means
# "whatever engine is active in Voice Studio" (KittenTTS speaks English only).
VOICE_STUDIO_MODEL = os.getenv("VOICE_STUDIO_MODEL", "omnivoice")
VOICE_STUDIO_VOICE = os.getenv("VOICE_STUDIO_VOICE", "default")
# Language of the spoken answers (ISO 639-1). Without it the engine guesses,
# and French text comes out with an English accent.
VOICE_STUDIO_LANGUAGE = os.getenv("VOICE_STUDIO_LANGUAGE", "fr")
# OmniVoice generation steps (32 is the model's "quality" preset).
VOICE_STUDIO_NUM_STEP = os.getenv("VOICE_STUDIO_NUM_STEP", "")  # empty = Voice Studio default (16)
# Same random seed for every chunk, so the sentences of an answer are sampled
# alike instead of each getting a fresh draw. Empty = random per request.
VOICE_STUDIO_SEED = os.getenv("VOICE_STUDIO_SEED", "42")
VOICE_STUDIO_PCM_RATE = 24000  # Voice Studio's raw PCM output: 24 kHz 16-bit mono
# Voice Studio runs one generation and queues one more; it answers 429 beyond
# that. /speak retries for up to this long before giving up.
VOICE_STUDIO_BUSY_WAIT_S = 20.0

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
            [FFMPEG_BIN, "-y", "-i", str(webm_path), "-ar", "16000", "-ac", "1", str(wav_path)],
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


async def fetch_text(
    client: httpx.AsyncClient, url: str, headers: dict, payload: dict
) -> tuple[str, dict, float]:
    """Non-streaming completion; returns (text, usage, elapsed ms)."""
    t0 = time.perf_counter()
    r = await client.post(url, json=payload, headers=headers)
    r.raise_for_status()
    body = r.json()
    text = (body["choices"][0]["message"]["content"] or "").strip()
    return text, body.get("usage") or {}, ms_since(t0)


def ms_since(t0: float) -> float:
    return round((time.perf_counter() - t0) * 1000, 1)


def wav_duration_ms(wav: bytes) -> float:
    # 16 kHz mono 16-bit PCM after the 44-byte header (see webm_to_wav_bytes).
    return round(max(len(wav) - 44, 0) / 32000 * 1000, 1)


def one_line(text: str) -> str:
    # The UI's SSE parser is line-based; keep each payload on one line.
    return text.replace("\r", " ").replace("\n", " ")


@app.post("/transcribe")
async def transcribe(
    audio: UploadFile = File(...),
    mode: str = Form("transcribe"),
    expressive: bool = Form(False),
):
    if mode not in PROMPTS:
        return JSONResponse({"error": f"Unknown mode: {mode}"}, status_code=400)
    prompt = PROMPTS[mode]
    expressive = expressive and mode == "answer"
    if expressive:
        prompt = f"{prompt} {EXPRESSIVE_PROMPT}"
    t_request = time.perf_counter()
    webm = await audio.read()
    t0 = time.perf_counter()
    wav = webm_to_wav_bytes(webm)
    # Timing and token stats, sent to the UI as an SSE "stats" event at the end.
    stats = {
        "mode": mode,
        "expressive": expressive,
        "upload_bytes": len(webm),
        "audio_ms": wav_duration_ms(wav),
        "convert_ms": ms_since(t0),
    }
    wav_b64 = base64.b64encode(wav).decode()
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

    payload = build_payload(wav_b64, prompt, stream=True)
    payload["stream_options"] = {"include_usage": True}  # token counts in the last chunk
    req = client.build_request("POST", url, json=payload, headers=headers)
    t_send = time.perf_counter()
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

    async def question_event():
        """Await the parallel transcription; return its SSE event (or "")."""
        try:
            question, usage, elapsed = await question_task
        except Exception as e:  # the answer is still useful without it
            print(f"[question transcription failed] {e}")
            return ""
        stats["question_ms"] = elapsed
        stats["question_tokens"] = usage.get("completion_tokens")
        return f"event: question\ndata: {one_line(question)}\n\n" if question else ""

    async def token_stream():
        question_sent = question_task is None
        t_first = t_last = None
        usage = {}
        try:
            async for line in upstream.aiter_lines():
                # Send the question as soon as it is ready, between answer tokens.
                if not question_sent and question_task.done():
                    question_sent = True
                    if event := await question_event():
                        yield event
                if not line.startswith("data:"):
                    continue
                data = line[5:].strip()
                if data == "[DONE]":
                    break
                try:
                    chunk = json.loads(data)
                except ValueError:
                    continue
                usage = chunk.get("usage") or usage
                choices = chunk.get("choices") or []
                delta = choices[0].get("delta", {}).get("content") if choices else None
                if delta:
                    t_last = time.perf_counter()
                    t_first = t_first or t_last
                    # The UI's SSE parser is line-based; keep each token on one line.
                    yield f"data: {one_line(delta)}\n\n"
            if not question_sent:
                if event := await question_event():
                    yield event
        finally:
            if question_task and not question_task.done():
                question_task.cancel()
            await upstream.aclose()
            await client.aclose()

        tokens = usage.get("completion_tokens")
        stats["prompt_tokens"] = usage.get("prompt_tokens")
        stats["completion_tokens"] = tokens
        if t_first:
            stats["first_token_ms"] = round((t_first - t_send) * 1000, 1)
            stats["generate_ms"] = round((t_last - t_send) * 1000, 1)
            if tokens and tokens > 1 and t_last > t_first:
                # Decode speed after the first token (excludes prompt/audio processing).
                stats["tokens_per_s"] = round((tokens - 1) / (t_last - t_first), 1)
        stats["server_ms"] = ms_since(t_request)
        yield f"event: stats\ndata: {json.dumps(stats)}\n\n"
        yield "data: [DONE]\n\n"

    return StreamingResponse(token_stream(), media_type="text/event-stream")


class SpeakRequest(BaseModel):
    text: str
    voice: str | None = None


def voice_studio_headers() -> dict:
    return {"Authorization": f"Bearer {VOICE_STUDIO_API_KEY}"} if VOICE_STUDIO_API_KEY else {}


def voice_studio_error(r: httpx.Response) -> JSONResponse:
    try:
        body = r.json()
        error = body.get("error")
        message = (error.get("message") if isinstance(error, dict) else error) or body.get("detail")
    except (ValueError, AttributeError):
        message = None
    message = message or r.text
    print(f"[Voice Studio {r.status_code}] {message}")
    return JSONResponse({"error": f"Voice Studio {r.status_code}: {message}"}, status_code=502)


@app.get("/voices")
async def voices():
    """List Voice Studio's voices (saved profiles first, then OpenAI aliases)."""
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(15.0, connect=5.0)) as client:
            r = await client.get(
                f"{VOICE_STUDIO_URL}/v1/audio/voices", headers=voice_studio_headers()
            )
    except httpx.HTTPError as e:
        return JSONResponse({"error": f"Voice Studio unreachable: {e}"}, status_code=502)
    if r.status_code != 200:
        return voice_studio_error(r)
    items = [
        {
            "id": v.get("id") or v.get("voice_id"),
            "name": v.get("name") or v.get("id") or v.get("voice_id"),
            "type": v.get("type", ""),
            "language": v.get("language") or "",
        }
        for v in r.json().get("voices", [])
        if v.get("id") or v.get("voice_id")
    ]
    items.sort(key=lambda v: (v["type"] != "profile", v["name"].lower()))
    return {"voices": items, "default": VOICE_STUDIO_VOICE}


@app.post("/speak")
async def speak(req: SpeakRequest):
    """Synthesize text with Voice Studio and return WAV audio.

    Asks for streamed raw PCM rather than a WAV file: Voice Studio sends the
    whole PCM stream as soon as it is generated, while its plain WAV/PCM
    responses take about 1 s more to arrive for a few seconds of speech.
    """
    text = req.text.strip()
    if not text:
        return JSONResponse({"error": "Empty text"}, status_code=400)
    payload = {
        "model": VOICE_STUDIO_MODEL,
        "voice": req.voice or VOICE_STUDIO_VOICE,
        "input": text,
        "response_format": "pcm",  # raw 24 kHz 16-bit little-endian mono
        "stream_format": "audio",
    }
    if VOICE_STUDIO_LANGUAGE:
        payload["language"] = VOICE_STUDIO_LANGUAGE
    if VOICE_STUDIO_NUM_STEP:
        payload["num_step"] = int(VOICE_STUDIO_NUM_STEP)
    if VOICE_STUDIO_SEED:
        payload["seed"] = int(VOICE_STUDIO_SEED)
    deadline = time.perf_counter() + VOICE_STUDIO_BUSY_WAIT_S
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(120.0, connect=10.0)) as client:
            while True:
                r = await client.post(
                    f"{VOICE_STUDIO_URL}/v1/audio/speech",
                    json=payload,
                    headers=voice_studio_headers(),
                )
                # GPU worker busy (another app, or a previous answer): wait and retry.
                if r.status_code != 429 or time.perf_counter() > deadline:
                    break
                await asyncio.sleep(0.2)
    except httpx.HTTPError as e:
        return JSONResponse({"error": f"Voice Studio unreachable: {e}"}, status_code=502)
    if r.status_code != 200:
        return voice_studio_error(r)
    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(VOICE_STUDIO_PCM_RATE)
        w.writeframes(r.content)
    return Response(buf.getvalue(), media_type="audio/wav")


def main():
    import uvicorn

    # Also restart when .env changes: settings are only read at startup.
    uvicorn.run(
        "server:app", host="0.0.0.0", port=8080, reload=True, reload_includes=[".env"]
    )


if __name__ == "__main__":
    main()
