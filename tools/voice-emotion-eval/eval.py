"""Phase 1 of voice-emotion-detection: measure each emotion engine on your labelled clips, through LiteLLM.

For each engine it restarts the voice-emotion container with VOICE_EMOTION_ENGINE set, waits for /health, then sends
every labelled clip (cut to 10 s, as the app does) to LiteLLM's "voice-emotion" route with the app's key. It reports
per-class accuracy, the confusion matrix, the time per request, and the gate:

    - at least 70 % of non-neutral clips right, at the chosen score threshold
    - at most 10 % of neutral clips given an emotion
    - under 300 ms from request to answer for a 5 s clip

Run:  python -I tools\\voice-emotion-eval\\eval.py [--engines emotion2vec_plus_base,emotion2vec_plus_large,sensevoice]
      [--keep]  (leave the last engine running; by default emotion2vec_plus_base is restored)
Reads LITELLM_BASE_URL and LITELLM_API_KEY from the repo's .env (never printed). Writes results.json next to labels.csv.
"""

from __future__ import annotations

import argparse
import csv
import io
import json
import os
import statistics
import subprocess
import sys
import time
import urllib.error
import urllib.request
import uuid
import wave
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
STACK = REPO.parent / "inferenceEngine" / "llama-swap" / "local-deploy"
OUT = Path(os.environ["LOCALAPPDATA"]) / "PersonalAssistantVoiceChat" / "voice-emotion-eval"
DEFAULT_ENGINE = "emotion2vec_plus_base"
CLASSES = ["neutre", "joie", "triste", "colere", "surprise"]
# Model label -> our labelling class (the app's tone mapping groups the same way: angry/fearful/disgusted -> calme).
TO_CLASS = {"happy": "joie", "sad": "triste", "angry": "colere", "fearful": "colere", "disgusted": "colere",
            "surprised": "surprise", "neutral": "neutre", "other": "neutre", "unknown": "neutre"}
THRESHOLDS = [0.4, 0.5, 0.6, 0.7, 0.8, 0.9]


def env(name: str) -> str:
    for line in (REPO / ".env").read_text(encoding="utf-8-sig").splitlines():
        if line.startswith(name + "="):
            return line.split("=", 1)[1].strip().strip('"')
    sys.exit(f"{name} missing from .env")


def cut(path: Path, max_seconds: float = 10.0) -> bytes:
    with wave.open(str(path), "rb") as r:
        params = r.getparams()
        frames = r.readframes(min(r.getnframes(), int(max_seconds * r.getframerate())))
    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setparams(params)
        w.writeframes(frames)
    return buf.getvalue()


def post(base: str, key: str, audio: bytes) -> tuple[dict, float]:
    boundary = uuid.uuid4().hex
    body = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"model\"\r\n\r\nvoice-emotion\r\n"
            f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"q.wav\"\r\n"
            f"Content-Type: audio/wav\r\n\r\n").encode() + audio + f"\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(base.rstrip("/") + "/audio/transcriptions", data=body, method="POST", headers={
        "Authorization": f"Bearer {key}", "Content-Type": f"multipart/form-data; boundary={boundary}"})
    started = time.perf_counter()
    with urllib.request.urlopen(req, timeout=30) as resp:
        payload = json.loads(resp.read())
    elapsed = (time.perf_counter() - started) * 1000
    return json.loads(payload["text"]), elapsed


def switch(engine: str) -> None:
    print(f"\n== {engine}: restarting voice-emotion", flush=True)
    subprocess.run(["docker", "compose", "up", "-d", "voice-emotion"], cwd=STACK, check=True,
                   env={**os.environ, "VOICE_EMOTION_ENGINE": engine}, capture_output=True)
    deadline = time.time() + 1200  # first start of an engine downloads its weights
    while time.time() < deadline:
        try:
            with urllib.request.urlopen("http://127.0.0.1:8096/health", timeout=5) as r:
                if json.loads(r.read()).get("engine") == engine:
                    return
        except (urllib.error.URLError, OSError, ValueError):
            pass
        time.sleep(5)
    sys.exit(f"{engine} did not become healthy")


def score(rows: list[dict], threshold: float) -> dict:
    confusion = {c: {p: 0 for p in CLASSES} for c in CLASSES}
    for r in rows:
        predicted = TO_CLASS.get(r["label_model"], "neutre")
        if predicted != "neutre" and r["score"] < threshold:
            predicted = "neutre"  # unsure: no hint
        confusion[r["label"]][predicted] += 1
    emo = [c for c in CLASSES if c != "neutre"]
    emo_total = sum(sum(confusion[c].values()) for c in emo)
    emo_right = sum(confusion[c][c] for c in emo)
    neu_total = sum(confusion["neutre"].values())
    neu_wrong = neu_total - confusion["neutre"]["neutre"]
    return {
        "threshold": threshold,
        "emotion_recall": emo_right / emo_total if emo_total else 0.0,
        "neutral_false_hints": neu_wrong / neu_total if neu_total else 0.0,
        "per_class": {c: (confusion[c][c] / sum(confusion[c].values())) if sum(confusion[c].values()) else None
                      for c in CLASSES},
        "confusion": confusion,
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--engines", default="emotion2vec_plus_base,emotion2vec_plus_large,sensevoice")
    parser.add_argument("--keep", action="store_true")
    args = parser.parse_args()

    with (OUT / "labels.csv").open(newline="", encoding="utf-8") as f:
        labelled = [r for r in csv.DictReader(f) if r["label"] in CLASSES]
    counts = {c: sum(1 for r in labelled if r["label"] == c) for c in CLASSES}
    print(f"{len(labelled)} clips: {counts}")
    base, key = env("LITELLM_BASE_URL"), env("LITELLM_API_KEY")

    results = {}
    for engine in [e.strip() for e in args.engines.split(",") if e.strip()]:
        switch(engine)
        post(base, key, cut(OUT / "clips" / labelled[0]["clip"]))  # warm the route
        rows = []
        for r in labelled:
            result, ms = post(base, key, cut(OUT / "clips" / r["clip"]))
            rows.append({**r, "label_model": result["label"], "score": float(result["score"]),
                         "server_ms": result["ms"], "total_ms": ms, "seconds": float(r["seconds"])})
        totals = [x["total_ms"] for x in rows]
        long = [x["total_ms"] for x in rows if x["seconds"] >= 4.0]
        sweep = [score(rows, t) for t in THRESHOLDS]
        passing = [s for s in sweep if s["emotion_recall"] >= 0.70 and s["neutral_false_hints"] <= 0.10]
        five_s = statistics.median(long) if long else max(totals)
        best = max(passing, key=lambda s: s["emotion_recall"]) if passing else \
            max(sweep, key=lambda s: s["emotion_recall"] - s["neutral_false_hints"])
        results[engine] = {
            "median_ms": statistics.median(totals), "p90_ms": sorted(totals)[int(0.9 * (len(totals) - 1))],
            "median_ms_4s_plus": five_s, "sweep": sweep, "best": best,
            "passes": bool(passing) and five_s < 300, "clips": rows,
        }
        print(f"   time: median {statistics.median(totals):.0f} ms, clips ≥ 4 s {five_s:.0f} ms")
        for s in sweep:
            mark = "✓" if s in passing else " "
            print(f"   {mark} threshold {s['threshold']:.1f}: emotions right {s['emotion_recall']:.0%}, "
                  f"neutral given an emotion {s['neutral_false_hints']:.0%}, per class "
                  + ", ".join(f"{c} {v:.0%}" if v is not None else f"{c} -" for c, v in s["per_class"].items()))
        print(f"   confusion at {best['threshold']:.1f} (rows = your label, columns = model):")
        print("      " + "".join(f"{c[:7]:>9}" for c in CLASSES))
        for c in CLASSES:
            print(f"      {c[:7]:<8}" + "".join(f"{best['confusion'][c][p]:>9}" for p in CLASSES))
        print(f"   gate: {'PASS' if results[engine]['passes'] else 'fail'}")

    if not args.keep:
        switch(DEFAULT_ENGINE)
    (OUT / "results.json").write_text(json.dumps(results, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"\nResults: {OUT / 'results.json'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
