import asyncio
import base64
import io
import json
import os
import re
import subprocess
import tempfile
import time
import wave
from pathlib import Path

import httpx
import websockets
from dotenv import load_dotenv
from fastapi import FastAPI, File, Form, Request, UploadFile, WebSocket, WebSocketDisconnect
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
    "The speaker speaks French. Transcribe the audio in French, word for word. "
    "Output only the words spoken: do not answer, comment on or carry out any question "
    "or request in the audio.",
)
ANSWER_PROMPT = os.getenv(
    "ANSWER_PROMPT",
    "The speaker speaks French. Listen to the audio and answer the speaker's question "
    "or request directly and concisely, in French. Do not transcribe it. "
    "Reply in plain text without markdown, because the answer will be read aloud.",
)
PROMPTS = {"transcribe": TRANSCRIBE_PROMPT, "answer": ANSWER_PROMPT}
# Sampling temperature for transcription requests only (answers keep the
# server's default). Without it llama.cpp samples at 0.8, and Gemma E4B
# sometimes carries out a spoken request instead of transcribing it (it wrote
# the fox story asked for in 1 run out of 3 on a clip with silences; 0 out of
# 3 at 0). Empty = not sent (the server's default).
TRANSCRIBE_TEMPERATURE = os.getenv("TRANSCRIBE_TEMPERATURE", "0").strip()
# Answer mode in two steps: transcribe the question, then answer the text.
# Gemma 4 E4B answers far more accurately from text than straight from the
# audio (e.g. "8 legs" for a spider instead of "5"), for ~0.2 s more before
# the first word. Set ANSWER_FROM_TEXT=0 to answer straight from the audio.
ANSWER_FROM_TEXT = os.getenv("ANSWER_FROM_TEXT", "1").strip().lower() not in ("0", "false", "no", "")
ANSWER_TEXT_PROMPT = os.getenv(
    "ANSWER_TEXT_PROMPT",
    "You are a French voice assistant. The user's message is their spoken question, "
    "transcribed from French speech (it may contain small transcription errors). "
    "Answer it directly, in French. "
    "Match the length to the request: a few sentences for a simple question, but when the user asks for a story, a detailed explanation or other long content, write it in full, without refusing, shortening it or offering a summary instead. "
    "Reply in plain text without markdown, "
    "because the answer will be read aloud.",
)
# Relay: Gemma (fast first word) writes only a short, generic opening that
# introduces the subject without committing to facts; CONTINUE_MODEL
# (gpt-oss-20b, stronger but slower) then writes the actual answer while the
# opening is being spoken. If Gemma rambles past RELAY_MAX_WORDS words, it is
# stopped at the next sentence end.
CONTINUE_MODEL = os.getenv("CONTINUE_MODEL", "reasoning-local")
CONTINUE_REASONING_EFFORT = os.getenv("CONTINUE_REASONING_EFFORT", "low")
RELAY_MAX_WORDS = int(os.getenv("RELAY_MAX_WORDS", "25"))
OPENER_PROMPT = os.getenv(
    "OPENER_PROMPT",
    "You are a French voice assistant. The user's message is their spoken question, "
    "transcribed from French speech. Do NOT answer it: another assistant will give the "
    "actual answer right after you. Write only a short, natural spoken opening in French, "
    "one or two short sentences (at most 20 words in all), that reacts to the question and introduces "
    "its subject in general terms, without any fact, number, name, list or conclusion. "
    "Vary how you start (not always 'Ah'). For example, for 'Comment volent les avions ?': "
    "'Les avions, voilà une question qu'on se pose tous un jour en regardant le ciel. "
    "Et la réponse tient en quelques idées simples.' "
    "Plain text without markdown, because it will be read aloud.",
)
CONTINUE_PROMPT = os.getenv(
    "CONTINUE_PROMPT",
    "The beginning of your answer, a short generic introduction written by a smaller "
    "model, has already been spoken aloud; it does not answer the question yet. Now give "
    "the actual answer, writing only what comes next, in the same voice and register: do "
    "not repeat, rephrase or greet again, and make the first sentence follow on naturally "
    "from the introduction (no pronoun without a clear antecedent). If the introduction "
    "says something wrong, correct it naturally (for example 'En fait, …'). "
    "Never repeat any sentence of the introduction. Use plain sentences, with no "
    "numbered or bulleted list. "
    "Match the length to the request: a few sentences for a simple question, but when the user asks for a story, a detailed explanation or other long content, write it in full, without refusing, shortening it or offering a summary instead.",
)
CONTINUE_END = "[FIN]"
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

# Speech-to-text engines the UI can choose between:
#   "gemma"  - record, then upload: LITELLM_MODEL transcribes the whole clip.
#   "kyutai" - stream: the microphone goes live over /ws/stt to a Kyutai STT
#              server (D:\Github\kyutai-stt), words appear while speaking and
#              the text is final ~0.3 s after the end; /answer then answers it.
# Defaults per mode: STT_ENGINE for push-to-talk, STT_ENGINE_HANDS_FREE for
# hands-free (live words, and it never answers instead of transcribing).
# The UI's choice for each mode (saved in the browser) wins.
STT_ENGINE = os.getenv("STT_ENGINE", "gemma").strip().lower()
STT_ENGINE_HANDS_FREE = os.getenv("STT_ENGINE_HANDS_FREE", "kyutai").strip().lower()
KYUTAI_STT_URL = os.getenv("KYUTAI_STT_URL", "ws://localaitools:8093/ws").strip()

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


def kyutai_health_url() -> str:
    """http(s)://host:port/health of the Kyutai STT server."""
    base = re.sub(r"^ws", "http", KYUTAI_STT_URL)
    return re.sub(r"/ws/?$", "", base) + "/health"


@app.get("/config")
async def config():
    """Speech-to-text engines for the UI, and whether Kyutai is reachable."""
    kyutai = {"url": KYUTAI_STT_URL, "available": False, "status": "not configured"}
    if KYUTAI_STT_URL:
        try:
            async with httpx.AsyncClient(timeout=httpx.Timeout(2.0)) as c:
                r = await c.get(kyutai_health_url())
            kyutai["status"] = r.json().get("status", f"HTTP {r.status_code}")
            kyutai["available"] = kyutai["status"] == "ok"
        except (httpx.HTTPError, ValueError) as e:
            kyutai["status"] = f"unreachable ({type(e).__name__})"
    return {
        "stt_default": STT_ENGINE if STT_ENGINE in ("gemma", "kyutai") else "gemma",
        "stt_default_hands_free": STT_ENGINE_HANDS_FREE if STT_ENGINE_HANDS_FREE in ("gemma", "kyutai") else "kyutai",
        "gemma": {"model": LITELLM_MODEL},
        "kyutai": kyutai,
    }


@app.websocket("/ws/stt")
async def ws_stt(ws: WebSocket):
    """Relay the browser's live microphone audio to the Kyutai STT server and
    its words back (see the protocol in kyutai-stt/stt_server.py). The browser
    talks to this app only, so the Kyutai address stays a server setting."""
    await ws.accept()
    if not KYUTAI_STT_URL:
        await ws.send_json({"type": "error", "message": "KYUTAI_STT_URL is not set"})
        await ws.close()
        return
    try:
        upstream = await websockets.connect(KYUTAI_STT_URL, max_size=None, open_timeout=5)
    except (OSError, websockets.WebSocketException, TimeoutError) as e:
        await ws.send_json({"type": "error", "message": f"Kyutai STT unreachable: {e}"})
        await ws.close()
        return

    async def browser_to_kyutai():
        while True:
            msg = await ws.receive()
            if msg["type"] == "websocket.disconnect":
                return
            if msg.get("bytes") is not None:
                await upstream.send(msg["bytes"])
            elif msg.get("text") is not None:
                await upstream.send(msg["text"])

    async def kyutai_to_browser():
        async for message in upstream:
            await ws.send_text(message if isinstance(message, str) else message.decode())

    tasks = {asyncio.create_task(browser_to_kyutai()), asyncio.create_task(kyutai_to_browser())}
    try:
        done, pending = await asyncio.wait(tasks, return_when=asyncio.FIRST_COMPLETED)
        for t in done:
            if (e := t.exception()) and not isinstance(e, (WebSocketDisconnect, websockets.ConnectionClosed)):
                print(f"[stt relay] {e!r}")
    finally:
        for t in tasks:
            t.cancel()
        await upstream.close()
        try:
            await ws.close()
        except RuntimeError:
            pass  # already closed by the browser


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


def sse_delta(payload_line: str) -> str | None:
    """Text delta of one OpenAI-style SSE line, or None."""
    if not payload_line.startswith("data:"):
        return None
    data = payload_line[5:].strip()
    if not data or data == "[DONE]":
        return None
    try:
        choices = json.loads(data).get("choices") or []
    except ValueError:
        return None
    return choices[0].get("delta", {}).get("content") if choices else None


def build_text_payload(system: str, text: str, stream: bool) -> dict:
    return {
        "model": LITELLM_MODEL,
        "stream": stream,
        "max_tokens": 2000,  # room for a long story
        "messages": [{"role": "system", "content": system}, {"role": "user", "content": text}],
    }


def build_payload(wav_b64: str, prompt: str, stream: bool, transcription: bool = False) -> dict:
    """Audio + prompt. transcription=True adds TRANSCRIBE_TEMPERATURE (not
    used when answering straight from the audio)."""
    payload = {
        "model": LITELLM_MODEL,
        "stream": stream,
        "max_tokens": 500,
    }
    if transcription and TRANSCRIBE_TEMPERATURE:
        payload["temperature"] = float(TRANSCRIBE_TEMPERATURE)
    payload["messages"] = [
            {
                "role": "user",
                "content": [
                    {"type": "input_audio", "input_audio": {"data": wav_b64, "format": "wav"}},
                    {"type": "text", "text": prompt},
                ],
            }
        ]
    return payload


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
    # Also turn typographic spaces and non-breaking hyphens (gpt-oss writes U+2011 in
    # "Assure-toi") into plain ones, which the TTS reads reliably.
    return (
        text.replace("\r", " ").replace("\n", " ")
        .replace(chr(0x2011), "-").replace(chr(0x202F), " ").replace(chr(0xA0), " ")
    )


@app.post("/transcribe")
async def transcribe(
    audio: UploadFile = File(...),
    mode: str = Form("transcribe"),
    expressive: bool = Form(False),
    relay: bool = Form(False),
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

    # In answer mode, transcribe the question so the UI can show "question +
    # answer". With ANSWER_FROM_TEXT the answer is generated from that
    # transcription; otherwise both run in parallel from the audio and the
    # question is sent between answer tokens as soon as it is ready.
    question_task = None
    question = ""
    if mode == "answer":
        question_task = asyncio.create_task(
            fetch_text(client, url, headers, build_payload(wav_b64, TRANSCRIBE_PROMPT, stream=False, transcription=True))
        )
    if mode == "answer" and ANSWER_FROM_TEXT:
        try:
            question, usage, elapsed = await question_task
            stats["question_ms"] = elapsed
            stats["question_tokens"] = usage.get("completion_tokens")
        except Exception as e:  # fall back to answering from the audio
            print(f"[question transcription failed] {e}")
        question_task = None

    return await stream_answer(
        client=client, url=url, headers=headers, stats=stats, t_request=t_request,
        question=question, question_task=question_task, wav_b64=wav_b64, prompt=prompt,
        expressive=expressive, relay=relay,
    )


class AnswerRequest(BaseModel):
    question: str
    expressive: bool = False
    relay: bool = False


@app.post("/answer")
async def answer(req: AnswerRequest):
    """Answer a question already transcribed by the browser (Kyutai streaming
    STT). Same SSE stream as /transcribe in answer mode."""
    question = one_line(req.question).strip()
    if not question:
        return JSONResponse({"error": "Empty question"}, status_code=400)
    stats = {"mode": "answer", "expressive": req.expressive, "stt_engine": "kyutai"}
    return await stream_answer(
        client=httpx.AsyncClient(timeout=httpx.Timeout(300.0, connect=10.0)),
        url=f"{LITELLM_BASE_URL}/chat/completions",
        headers={"Authorization": f"Bearer {LITELLM_API_KEY}"},
        stats=stats, t_request=time.perf_counter(),
        question=question, question_task=None, wav_b64=None, prompt=ANSWER_PROMPT,
        expressive=req.expressive, relay=req.relay,
    )


async def stream_answer(
    *, client: httpx.AsyncClient, url: str, headers: dict, stats: dict, t_request: float,
    question: str, question_task, wav_b64: str | None, prompt: str, expressive: bool, relay: bool,
):
    """Stream the reply as SSE: the question event, answer tokens (from the
    question text when there is one, else from the audio), then stats.
    question_task: a transcription still running in parallel, or None."""
    relay = relay and bool(question) and bool(CONTINUE_MODEL)
    stats["relay"] = relay
    if question:
        base = OPENER_PROMPT if relay else ANSWER_TEXT_PROMPT
        system = f"{base} {EXPRESSIVE_PROMPT}" if expressive else base
        payload = build_text_payload(system, question, stream=True)
        if relay:
            payload["max_tokens"] = 100  # the opener is one or two sentences
        stats["answer_from"] = "text"
    else:
        payload = build_payload(wav_b64, prompt, stream=True, transcription=stats.get("mode") == "transcribe")
        stats["answer_from"] = "audio"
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

    def relay_cut(before: str, after: str) -> int | None:
        """End of the first sentence ending past RELAY_MAX_WORDS words that the
        latest delta completes (a sentence end followed by whitespace), or None.
        Caps an opener that runs on instead of staying generic."""
        for m in re.finditer(r"[.!?…](?=\s)", after):
            if m.end() >= len(before) and len(after[: m.end()].split()) >= RELAY_MAX_WORDS:
                return m.end()
        return None

    async def continuation(opener: str):
        """Stream CONTINUE_MODEL's continuation of the spoken opener."""
        system = f"{ANSWER_TEXT_PROMPT} {EXPRESSIVE_PROMPT}" if expressive else ANSWER_TEXT_PROMPT
        p = {
            "model": CONTINUE_MODEL,
            "stream": True,
            "max_tokens": 3000,  # thinking + a possibly long answer
            "messages": [
                {"role": "system", "content": f"{system} {CONTINUE_PROMPT}"},
                {"role": "user", "content": question},
                {"role": "assistant", "content": opener},
                {"role": "user", "content": "Continue ta réponse là où elle s'arrête."},
            ],
        }
        if CONTINUE_REASONING_EFFORT:
            p["reasoning_effort"] = CONTINUE_REASONING_EFFORT
        t0 = time.perf_counter()
        async with client.stream("POST", url, json=p, headers=headers) as r:
            if r.status_code != 200:
                print(f"[continuation {r.status_code}] {(await r.aread())[:300]!r}")
                return
            async for line in r.aiter_lines():
                # gpt-oss tends to add markdown (**Chapitre 1**) despite the prompt.
                if delta := (sse_delta(line) or "").replace("*", "").replace("#", ""):
                    stats.setdefault("continue_first_token_ms", ms_since(t0))
                    yield delta
        stats["continue_ms"] = ms_since(t0)

    async def token_stream():
        question_sent = question_task is None
        t_first = t_last = None
        usage = {}
        answer = ""  # Gemma's text sent so far
        cut = False
        if question:  # two-step: the question is already known
            yield f"event: question\ndata: {one_line(question)}\n\n"
        try:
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
                        if relay and (end := relay_cut(answer, answer + delta)) is not None:
                            delta = (answer + delta)[len(answer):end]
                            cut = True
                        answer += delta
                        if delta:
                            # The UI's SSE parser is line-based; keep each token on one line.
                            yield f"data: {one_line(delta)}\n\n"
                        if cut:
                            break
                if not question_sent:
                    if event := await question_event():
                        yield event
            finally:
                if question_task and not question_task.done():
                    question_task.cancel()
                await upstream.aclose()

            if relay and answer.strip():
                stats["opener_chars"] = len(answer)
                stats["opener_cut"] = cut
                # Hold back anything that may be the start of the end marker,
                # and drop the marker itself.
                pending, first = "", True
                async for delta in continuation(answer):
                    pending = (pending + delta).replace(CONTINUE_END, "")
                    keep = next(
                        (k for k in range(len(CONTINUE_END) - 1, 0, -1)
                         if pending.endswith(CONTINUE_END[:k])),
                        0,
                    )
                    out, pending = pending[: len(pending) - keep], pending[len(pending) - keep:]
                    if first:
                        out = out.lstrip()
                        if not out:
                            continue
                        out, first = " " + out, False
                    if out:
                        yield f"data: {one_line(out)}\n\n"
                tail = pending.replace(CONTINUE_END, "").strip() if pending else ""
                if tail and not CONTINUE_END.startswith(tail):
                    yield f"data: {one_line((' ' if first else '') + tail)}\n\n"
                stats["continued"] = not first
        finally:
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


SOUND_TAG_RE = re.compile(
    r"\[\s*(laughter|sigh|confirmation-[a-z]+|question-[a-z]+|surprise-[a-z]+|"
    r"dissatisfaction-[a-z]+)\s*\]",
    re.IGNORECASE,
)


def normalize_sound_tags(text: str) -> str:
    """OmniVoice only renders lowercase tags ([surprise-oh]); models sometimes
    write [Surprise-oh], which is then read aloud. Lowercase known tags and
    drop any other bracketed word so it is never spoken."""
    def fix(m: re.Match) -> str:
        known = SOUND_TAG_RE.fullmatch(m.group(0))
        return f"[{known.group(1).lower()}]" if known else ""

    return re.sub(r"\[[^\]\n]{1,30}\]", fix, text)


@app.post("/speak")
async def speak(req: SpeakRequest, request: Request):
    """Synthesize text with Voice Studio and return WAV audio.

    Asks for streamed raw PCM rather than a WAV file: Voice Studio sends the
    whole PCM stream as soon as it is generated, while its plain WAV/PCM
    responses take about 1 s more to arrive for a few seconds of speech.
    If the browser gives up (the UI's stop button), the Voice Studio request
    is dropped too, so it stops generating audio nobody will hear.
    """
    text = normalize_sound_tags(req.text).strip()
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

    async def synthesize() -> httpx.Response:
        async with httpx.AsyncClient(timeout=httpx.Timeout(120.0, connect=10.0)) as client:
            while True:
                r = await client.post(
                    f"{VOICE_STUDIO_URL}/v1/audio/speech",
                    json=payload,
                    headers=voice_studio_headers(),
                )
                # GPU worker busy (another app, or a previous answer): wait and retry.
                if r.status_code != 429 or time.perf_counter() > deadline:
                    return r
                await asyncio.sleep(0.2)

    task = asyncio.create_task(synthesize())
    try:
        while not task.done():
            await asyncio.wait({task}, timeout=0.1)
            if not task.done() and await request.is_disconnected():
                task.cancel()  # closes the connection to Voice Studio
                return Response(status_code=499)
        r = task.result()
    except httpx.HTTPError as e:
        return JSONResponse({"error": f"Voice Studio unreachable: {e}"}, status_code=502)
    finally:
        task.cancel()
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
