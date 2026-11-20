"""Speaker recognition for the web app (openspec change add-speaker-recognition).

Same model, same voice-print maths and same profile file as the .NET app (see
openspec/changes/add-speaker-recognition/design.md): a sherpa-onnx speaker-embedding model
on the CPU gives each recording a vector; the speaker is the profile with the highest cosine
similarity, if it reaches the threshold. Profiles hold a first name and a voice print, never
audio. Nothing here talks to a network.
"""
from __future__ import annotations

import io
import json
import math
import os
import threading
import time
import unicodedata
import uuid
from datetime import datetime, timezone
from pathlib import Path

import numpy as np

SAMPLE_RATE = 16000
MAX_SPEECH_S = 10.0
SILENCE_THRESHOLD = 0.01  # absolute sample amplitude, as in the .NET app's AudioDsp.TrimSilence
ENROLLMENT_RECORDINGS = 3
ENROLLMENT_MIN_SPEECH_MS = 2000
MAX_NAME_LENGTH = 40
FILE_VERSION = 1


class ProfileError(Exception):
    """A profile operation was refused. code: empty_name, name_too_long, duplicate_name, not_found, model_mismatch."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code


# ---- audio ---------------------------------------------------------------------------

def decode_wav(wav: bytes) -> np.ndarray:
    """Samples of a 16-bit PCM mono WAV as float32 in [-1, 1). Finds the data chunk, else assumes a 44-byte header."""
    start = 44
    i = 12
    while i + 8 <= len(wav):
        size = int.from_bytes(wav[i + 4:i + 8], "little", signed=True)
        if wav[i:i + 4] == b"data":
            start = i + 8
            break
        if size < 0:
            break
        i += 8 + size + (size & 1)
    n = max(len(wav) - start, 0) // 2
    return np.frombuffer(wav, dtype="<i2", count=n, offset=start).astype(np.float32) / 32768.0


def prepare(wav: bytes) -> tuple[np.ndarray, float]:
    """Samples trimmed of leading and trailing silence (no margin), at most MAX_SPEECH_S seconds, and their
    length in ms. A recording that is all silence has no speech: ([], 0.0)."""
    data = decode_wav(wav)
    loud = np.flatnonzero(np.abs(data) >= SILENCE_THRESHOLD)
    if loud.size == 0:
        return data[:0], 0.0
    trimmed = data[loud[0]:loud[-1] + 1][: int(MAX_SPEECH_S * SAMPLE_RATE)]
    return trimmed, round(len(trimmed) * 1000.0 / SAMPLE_RATE, 1)


def normalize(v: np.ndarray) -> np.ndarray:
    v = np.asarray(v, dtype=np.float64)
    norm = float(np.linalg.norm(v))
    return v if norm == 0 else v / norm


def cosine(a, b) -> float:
    a, b = np.asarray(a, dtype=np.float64), np.asarray(b, dtype=np.float64)
    if a.shape != b.shape or a.size == 0:
        return 0.0
    na, nb = float(np.linalg.norm(a)), float(np.linalg.norm(b))
    return 0.0 if na == 0 or nb == 0 else float(np.dot(a, b) / (na * nb))


# ---- model ---------------------------------------------------------------------------

class SpeakerEmbedder:
    """The sherpa-onnx speaker model, loaded on first use. One per process: onnxruntime allows a single
    instance at a time, so call close() before loading another."""

    def __init__(self, model_path: str | os.PathLike):
        self.model_path = str(model_path)
        self.model_name = Path(self.model_path).name
        self._lock = threading.Lock()
        self._extractor = None

    def _load(self):
        if self._extractor is None:
            if not Path(self.model_path).is_file():
                raise FileNotFoundError(f"Speaker model not found: {self.model_path}")
            import sherpa_onnx

            config = sherpa_onnx.SpeakerEmbeddingExtractorConfig(model=self.model_path, num_threads=1)
            self._extractor = sherpa_onnx.SpeakerEmbeddingExtractor(config)
        return self._extractor

    def load(self) -> None:
        with self._lock:
            self._load()

    @property
    def dim(self) -> int:
        with self._lock:
            return int(self._load().dim)

    def embed(self, wav: bytes) -> tuple[np.ndarray, float]:
        """(L2-normalised voice print, speech ms). An empty vector when the recording holds no speech."""
        samples, speech_ms = prepare(wav)
        if samples.size == 0:
            return np.zeros(0), 0.0
        with self._lock:
            extractor = self._load()
            stream = extractor.create_stream()
            stream.accept_waveform(SAMPLE_RATE, samples)
            stream.input_finished()
            return normalize(np.array(extractor.compute(stream))), speech_ms

    def close(self) -> None:
        with self._lock:
            self._extractor = None


# ---- profiles ------------------------------------------------------------------------

def clean_name(name: str | None) -> str:
    clean = (name or "").strip()
    if not clean:
        raise ProfileError("empty_name", "Le prénom est vide.")
    if len(clean) > MAX_NAME_LENGTH:
        raise ProfileError("name_too_long", f"Le prénom dépasse {MAX_NAME_LENGTH} caractères.")
    return clean


def name_key(name: str) -> str:
    """Name compared without case or accents."""
    decomposed = unicodedata.normalize("NFD", name.strip())
    kept = "".join(c for c in decomposed if unicodedata.category(c) != "Mn")
    return unicodedata.normalize("NFC", kept).lower()


def _float32_text(x: float) -> float:
    return float(f"{x:.9g}")  # the shortest text that round-trips a float32


class ProfileStore:
    """The profile file shared with the .NET app: {"version", "model", "dim", "profiles": [{"id", "name",
    "embedding", "samples", "created"}]}. Writes are atomic. Safe to call from several threads."""

    def __init__(self, path: str | os.PathLike, model_name: str, dim: int):
        self.path = Path(path)
        self.model_name = model_name
        self.dim = dim
        self._lock = threading.Lock()
        self._profiles: list[dict] = []
        self.ignored_reason: str | None = None  # profiles made with another model
        self.broken_file_moved_to: str | None = None
        self._load()

    @property
    def profiles(self) -> list[dict]:
        with self._lock:
            return [dict(p) for p in self._profiles]

    def _load(self) -> None:
        if not self.path.is_file():
            return
        try:
            data = json.loads(self.path.read_text(encoding="utf-8-sig"))
            profiles = data["profiles"]
            if not isinstance(profiles, list) or any(
                not isinstance(p, dict) or not isinstance(p.get("name"), str) or not isinstance(p.get("embedding"), list)
                for p in profiles
            ):
                raise ValueError("not a profile file")
            model, dim = data.get("model"), data.get("dim")
        except (ValueError, KeyError, TypeError, OSError):
            moved = f"{self.path}.bad-{datetime.now():%Y%m%d-%H%M%S}"
            try:
                self.path.rename(moved)
                self.broken_file_moved_to = moved
            except OSError:
                pass
            return
        if model != self.model_name or dim != self.dim:
            self.ignored_reason = f"profils faits avec un autre modèle ({model}, {dim})"
            return
        self._profiles = profiles

    def _save(self) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        doc = {"version": FILE_VERSION, "model": self.model_name, "dim": self.dim, "profiles": self._profiles}
        tmp = self.path.with_name(f"{self.path.name}.{uuid.uuid4().hex}.tmp")
        tmp.write_text(json.dumps(doc, indent=2, ensure_ascii=False), encoding="utf-8")
        os.replace(tmp, self.path)

    def _ensure_usable(self) -> None:
        if self.ignored_reason:
            raise ProfileError("model_mismatch", self.ignored_reason)

    def _index_of(self, profile_id: str) -> int:
        for i, p in enumerate(self._profiles):
            if p["id"] == profile_id:
                return i
        raise ProfileError("not_found", "Profil introuvable.")

    def _check_unique(self, name: str, except_id: str | None = None) -> None:
        if any(p["id"] != except_id and name_key(p["name"]) == name_key(name) for p in self._profiles):
            raise ProfileError("duplicate_name", f"Le prénom « {name} » est déjà utilisé.")

    def add(self, name: str, embedding, samples: int = ENROLLMENT_RECORDINGS) -> dict:
        with self._lock:
            self._ensure_usable()
            clean = clean_name(name)
            self._check_unique(clean)
            profile = {
                "id": uuid.uuid4().hex,
                "name": clean,
                "embedding": [_float32_text(float(x)) for x in embedding],
                "samples": samples,
                "created": datetime.now(timezone.utc).isoformat(),
            }
            self._profiles.append(profile)
            self._save()
            return dict(profile)

    def rename(self, profile_id: str, name: str) -> dict:
        with self._lock:
            self._ensure_usable()
            i = self._index_of(profile_id)
            clean = clean_name(name)
            self._check_unique(clean, except_id=profile_id)
            self._profiles[i] = {**self._profiles[i], "name": clean}
            self._save()
            return dict(self._profiles[i])

    def delete(self, profile_id: str) -> None:
        with self._lock:
            self._ensure_usable()
            del self._profiles[self._index_of(profile_id)]
            self._save()

    def reset_foreign_profiles(self) -> None:
        with self._lock:
            self.ignored_reason = None
            self._save()


# ---- identification ------------------------------------------------------------------

class SpeakerIdentifier:
    """Compares a recording with the profiles and enrols new voices. The model and the profile file load
    on first use (or preload()), once; `loader` returns (embedder, store, unavailable_reason) and must not raise."""

    def __init__(self, loader, threshold: float, min_audio_ms: int):
        self._loader = loader
        self._loaded = None
        self._load_lock = threading.Lock()
        self.threshold = threshold
        self.min_audio_ms = min_audio_ms

    @classmethod
    def of(cls, embedder, store, threshold: float, min_audio_ms: int, unavailable: str | None = None) -> SpeakerIdentifier:
        return cls(lambda: (embedder, store, unavailable), threshold, min_audio_ms)

    def _components(self):
        with self._load_lock:
            if self._loaded is None:
                self._loaded = self._loader()
            return self._loaded

    def preload(self) -> None:
        self._components()

    @property
    def store(self) -> ProfileStore | None:
        return self._components()[1]

    @property
    def available(self) -> bool:
        embedder, store, _ = self._components()
        return embedder is not None and store is not None

    @property
    def unavailable_reason(self) -> str | None:
        return None if self.available else (self._components()[2] or "indisponible")

    @property
    def has_profiles(self) -> bool:
        store = self.store
        return store is not None and len(store.profiles) > 0

    def close(self) -> None:
        if self._loaded and self._loaded[0] is not None and hasattr(self._loaded[0], "close"):
            self._loaded[0].close()

    @staticmethod
    def _result(t0: float, *, id=None, name=None, score=None, skipped=None, error=None) -> dict:
        return {"id": id, "name": name, "score": score, "ms": round((time.perf_counter() - t0) * 1000, 1),
                "skipped": skipped, "error": error}

    def identify(self, wav: bytes) -> dict:
        """{"id", "name", "score", "ms", "skipped", "error"}. id/name only when the best score reached the
        threshold; score is the best similarity even when too low; skipped is "short" or "no-profiles"."""
        t0 = time.perf_counter()
        embedder, store, _ = self._components()
        if embedder is None or store is None:
            return self._result(t0, error=self.unavailable_reason)
        if store.ignored_reason:
            return self._result(t0, error=store.ignored_reason)
        profiles = store.profiles
        if not profiles:
            return self._result(t0, skipped="no-profiles")
        try:
            if prepare(wav)[1] < self.min_audio_ms:
                return self._result(t0, skipped="short")
            vector, _ = embedder.embed(wav)
            if vector.size == 0:
                return self._result(t0, skipped="short")
            best, best_score = None, -math.inf
            for p in profiles:
                score = cosine(vector, p["embedding"])
                if score > best_score:
                    best, best_score = p, score
            rounded = round(best_score, 3)
            if best_score >= self.threshold:
                return self._result(t0, id=best["id"], name=best["name"], score=rounded)
            return self._result(t0, score=rounded)
        except Exception as e:  # noqa: BLE001 - recognition never fails an answer
            return self._result(t0, error=str(e))

    def enroll(self, name: str, recordings: list[bytes]) -> tuple[dict | None, list[int]]:
        """Makes a profile from three recordings. Each needs ENROLLMENT_MIN_SPEECH_MS of speech, otherwise nothing is
        saved and the numbers (from 1) of the recordings that are too short are returned. The voice print is the
        normalised mean of the three vectors."""
        embedder, store, _ = self._components()
        if embedder is None or store is None:
            raise RuntimeError(self.unavailable_reason or "La reconnaissance vocale n'est pas disponible.")
        if len(recordings) != ENROLLMENT_RECORDINGS:
            raise ValueError(f"{ENROLLMENT_RECORDINGS} recordings are needed.")
        clean = clean_name(name)
        if any(name_key(p["name"]) == name_key(clean) for p in store.profiles):
            raise ProfileError("duplicate_name", f"Le prénom « {clean} » est déjà utilisé.")
        too_short = [i + 1 for i, r in enumerate(recordings) if prepare(r)[1] < ENROLLMENT_MIN_SPEECH_MS]
        if too_short:
            return None, too_short
        vectors = [embedder.embed(r)[0] for r in recordings]
        mean = normalize(np.mean(vectors, axis=0))
        return store.add(clean, mean, samples=len(recordings)), []


# ---- prompts and tracking ------------------------------------------------------------

def sanitize_name(name: str) -> str:
    """The name as it goes into a prompt: control characters removed, trimmed, at most 40 characters."""
    clean = "".join(c for c in name if unicodedata.category(c) != "Cc").strip()
    return clean[:MAX_NAME_LENGTH].rstrip() if len(clean) > MAX_NAME_LENGTH else clean


def apply_speaker(system: str, name: str | None, greet: bool, greet_prompt: str, context_prompt: str) -> str:
    """The prompt with the greet text (say the name) or the context text (known, don't say it unless asked)
    added after it. No name leaves it unchanged."""
    if not name or not name.strip():
        return system
    clean = sanitize_name(name)
    if not clean:
        return system
    template = greet_prompt if greet else context_prompt
    return f"{system} {template.replace('{name}', clean)}"


def next_previous_speaker(previous_id: str | None, result: dict | None) -> str | None:
    """Who spoke last after an answer completed: a known voice; None when a voice was compared and not
    recognised; unchanged when the recording was too short, had nothing to compare with, or recognition failed."""
    if result is None:
        return previous_id
    if result.get("id"):
        return result["id"]
    if result.get("skipped") or result.get("error"):
        return previous_id
    if result.get("score") is not None:
        return None
    return previous_id


def wav_bytes(samples: np.ndarray) -> bytes:
    """A 16 kHz mono 16-bit WAV (44-byte header) of float samples, for tests and tools."""
    import wave

    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SAMPLE_RATE)
        w.writeframes((np.clip(samples, -1, 1) * 32767).astype("<i2").tobytes())
    return buf.getvalue()
