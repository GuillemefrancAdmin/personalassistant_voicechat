"""Speech emotion recognition for personalassistant_voicechat (« Détecter l'émotion dans la voix »).

An always-on CPU service in the llama-swap compose project, reached through LiteLLM (route "voice-emotion").
It answers like an OpenAI transcription so LiteLLM passes it through unchanged: the result is JSON inside "text":

    POST /v1/audio/transcriptions  (multipart: file, model)
    -> {"text": "{\"label\": \"sad\", \"score\": 0.78, \"scores\": {...}, \"ms\": 41, \"engine\": \"...\"}"}

Engines (VOICE_EMOTION_ENGINE): emotion2vec_plus_base, emotion2vec_plus_large, sensevoice.
No audio is logged or kept: the upload is decoded in memory and dropped.
"""

from __future__ import annotations

import io
import json
import logging
import os
import threading
import time

import numpy as np
import soundfile as sf
import torch
from fastapi import FastAPI, File, Form, Header, HTTPException, UploadFile
from fastapi.responses import JSONResponse
from starlette.concurrency import run_in_threadpool

ENGINE = os.environ.get("VOICE_EMOTION_ENGINE", "emotion2vec_plus_base").strip()
HUB = os.environ.get("VOICE_EMOTION_HUB", "hf").strip()  # hf (Hugging Face) or ms (ModelScope)
THREADS = int(os.environ.get("VOICE_EMOTION_THREADS", "4"))
API_KEY = os.environ.get("API_KEY", "")
MAX_SECONDS = 30.0
RATE = 16000

# Model ids per hub. The weights are the same on both (FunASR Model License v1.1, attribution: Alibaba DAMO /
# FunAudioLLM and the emotion2vec authors).
MODELS = {
    "emotion2vec_plus_base": {"hf": "emotion2vec/emotion2vec_plus_base", "ms": "iic/emotion2vec_plus_base"},
    "emotion2vec_plus_large": {"hf": "emotion2vec/emotion2vec_plus_large", "ms": "iic/emotion2vec_plus_large"},
    "sensevoice": {"hf": "FunAudioLLM/SenseVoiceSmall", "ms": "iic/SenseVoiceSmall"},
}

# SenseVoice writes the emotion as a tag in its text (<|SAD|>); it gives no score.
SENSEVOICE_TAGS = {
    "HAPPY": "happy", "SAD": "sad", "ANGRY": "angry", "NEUTRAL": "neutral", "FEARFUL": "fearful",
    "DISGUSTED": "disgusted", "SURPRISED": "surprised", "EMO_UNKNOWN": "unknown",
}

# FunASR logs every checkpoint tensor and httpx every download request at INFO: keep only warnings from them.
logging.basicConfig(level=logging.WARNING, format="%(asctime)s %(levelname)s %(message)s")
log = logging.getLogger("voice-emotion")
log.setLevel(logging.INFO)

app = FastAPI(title="voice-emotion")
_model = None
_error: str | None = None
_lock = threading.Lock()  # one inference at a time: FunASR models are not thread-safe


def _load() -> None:
    global _model, _error
    try:
        if ENGINE not in MODELS:
            raise ValueError(f"unknown VOICE_EMOTION_ENGINE {ENGINE!r} (expected one of {', '.join(MODELS)})")
        torch.set_num_threads(THREADS)
        from funasr import AutoModel

        model_id = MODELS[ENGINE][HUB]
        log.info("loading %s from %s (%d threads)", model_id, HUB, THREADS)
        started = time.perf_counter()
        model = AutoModel(model=model_id, hub=HUB, device="cpu", disable_update=True)
        _infer(model, np.zeros(RATE, dtype=np.float32))  # warm-up: the first real request is not slower
        _model = model
        log.info("ready in %.1f s", time.perf_counter() - started)
    except Exception as exc:  # noqa: BLE001 - reported by /health
        _error = f"{type(exc).__name__}: {exc}"
        log.exception("load failed")


def _label(raw: str) -> str:
    """emotion2vec labels are bilingual ('生气/angry'); keep the English word."""
    word = raw.split("/")[-1].strip().lower()
    return "unknown" if word in ("<unk>", "unk", "") else word


def _infer(model, audio: np.ndarray) -> dict:
    if ENGINE == "sensevoice":
        res = model.generate(input=audio, cache={}, language="auto", use_itn=False, disable_pbar=True)
        text = res[0].get("text", "") if res else ""
        label = "unknown"
        for tag, name in SENSEVOICE_TAGS.items():
            if f"<|{tag}|>" in text:
                label = name
                break
        return {"label": label, "score": 1.0, "scores": {label: 1.0}}

    res = model.generate(audio, granularity="utterance", extract_embedding=False, disable_pbar=True)
    first = res[0] if res else {}
    labels = [_label(l) for l in first.get("labels", [])]
    scores = [float(s) for s in first.get("scores", [])]
    if not labels or len(labels) != len(scores):
        return {"label": "unknown", "score": 0.0, "scores": {}}
    best = int(np.argmax(scores))
    return {"label": labels[best], "score": round(scores[best], 4),
            "scores": {l: round(s, 4) for l, s in zip(labels, scores)}}


def _decode(data: bytes) -> np.ndarray:
    try:
        audio, rate = sf.read(io.BytesIO(data), dtype="float32", always_2d=True)
    except Exception as exc:  # noqa: BLE001
        raise HTTPException(status_code=400, detail=f"unreadable audio: {exc}") from exc
    audio = audio.mean(axis=1)  # mono
    if rate != RATE:
        import torchaudio.functional as F

        audio = F.resample(torch.from_numpy(audio), rate, RATE).numpy()
    return audio[: int(MAX_SECONDS * RATE)]


def _check_key(authorization: str | None) -> None:
    if API_KEY and authorization != f"Bearer {API_KEY}":
        raise HTTPException(status_code=401, detail="invalid API key")


@app.on_event("startup")
def _startup() -> None:
    threading.Thread(target=_load, name="load", daemon=True).start()


@app.get("/health")
def health():
    if _model is not None:
        return {"status": "ok", "engine": ENGINE}
    return JSONResponse(status_code=503, content={"status": "error" if _error else "loading", "engine": ENGINE,
                                                  "error": _error})


@app.get("/v1/models")
def models(authorization: str | None = Header(default=None)):
    _check_key(authorization)
    return {"object": "list", "data": [{"id": ENGINE, "object": "model", "owned_by": "voice-emotion"}]}


@app.post("/v1/audio/transcriptions")
async def transcriptions(file: UploadFile = File(...), model: str = Form(default=ENGINE),
                         authorization: str | None = Header(default=None)):
    _check_key(authorization)
    if _model is None:
        raise HTTPException(status_code=503, detail=_error or "model loading")
    audio = _decode(await file.read())
    if audio.size < RATE // 4:
        raise HTTPException(status_code=400, detail="audio shorter than 0.25 s")

    def run() -> dict:
        with _lock:
            started = time.perf_counter()
            result = _infer(_model, audio)
            result["ms"] = round((time.perf_counter() - started) * 1000)
            return result

    result = await run_in_threadpool(run)
    result["engine"] = ENGINE
    result["seconds"] = round(audio.size / RATE, 2)
    log.info("%s %.2f (%d ms, %.1f s of audio)", result["label"], result["score"], result["ms"], result["seconds"])
    return {"text": json.dumps(result, ensure_ascii=False)}
