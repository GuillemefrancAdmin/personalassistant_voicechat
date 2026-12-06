"""Label your own recorded questions by the emotion in your voice, for the voice-emotion evaluation (phase 1).

Plays each q*.wav the app kept (conversations are deleted 24 h after their last exchange) and asks for its emotion.
Each labelled clip is copied to the evaluation folder, so it survives that cleanup, and written to labels.csv there:

    %LOCALAPPDATA%\\PersonalAssistantVoiceChat\\voice-emotion-eval\\   (clips\\ and labels.csv, never in the repo)

Run:  python -I tools\\voice-emotion-eval\\label.py
Keys: n neutre, j joie, t triste, c colère/agacé, s surprise, p passer, x pas ma voix (exclu), r rejouer, q quitter.
Already labelled or excluded clips are skipped, so it can be run again after new conversations.
"""

from __future__ import annotations

import csv
import hashlib
import os
import shutil
import sys
import wave
from pathlib import Path

try:
    import winsound
except ImportError:  # not Windows
    winsound = None

APP = Path(os.environ["LOCALAPPDATA"]) / "PersonalAssistantVoiceChat"
CONVERSATIONS = APP / "conversations"
OUT = APP / "voice-emotion-eval"
CLIPS = OUT / "clips"
LABELS = OUT / "labels.csv"
KEYS = {"n": "neutre", "j": "joie", "t": "triste", "c": "colere", "s": "surprise", "x": "exclu"}
FIELDS = ["clip", "label", "seconds", "source"]


def seconds(path: Path) -> float:
    with wave.open(str(path), "rb") as w:
        return w.getnframes() / float(w.getframerate())


def clip_id(path: Path) -> str:
    return hashlib.sha1(path.read_bytes()).hexdigest()[:12] + ".wav"


def play(path: Path) -> None:
    if winsound is None:
        print("  (pas de lecture audio hors Windows)")
        return
    winsound.PlaySound(str(path), winsound.SND_FILENAME)


def main() -> int:
    CLIPS.mkdir(parents=True, exist_ok=True)
    done: dict[str, dict] = {}
    if LABELS.exists():
        with LABELS.open(newline="", encoding="utf-8") as f:
            done = {row["clip"]: row for row in csv.DictReader(f)}

    pending = []
    for wav in sorted(CONVERSATIONS.rglob("q*.wav"), key=lambda p: p.stat().st_mtime):
        try:
            if seconds(wav) < 1.0:
                continue  # too short for the detector (VOICE_EMOTION_MIN_AUDIO_MS)
            cid = clip_id(wav)
        except (wave.Error, OSError):
            continue
        if cid not in done:
            pending.append((wav, cid))

    counts: dict[str, int] = {}
    for row in done.values():
        counts[row["label"]] = counts.get(row["label"], 0) + 1
    print(f"Déjà étiquetés : {counts or 'aucun'}. À écouter : {len(pending)}.")
    print("n neutre · j joie · t triste · c colère/agacé · s surprise · p passer · x pas ma voix · r rejouer · q quitter\n")

    new = not LABELS.exists()
    with LABELS.open("a", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=FIELDS)
        if new:
            writer.writeheader()
        for i, (wav, cid) in enumerate(pending, 1):
            length = seconds(wav)
            print(f"[{i}/{len(pending)}] {length:.1f} s")
            play(wav)
            while True:
                key = input("  émotion ? ").strip().lower()[:1]
                if key == "r":
                    play(wav)
                    continue
                if key in KEYS or key in ("p", "q"):
                    break
            if key == "q":
                break
            if key == "p":
                continue
            label = KEYS[key]
            if label != "exclu":
                shutil.copy2(wav, CLIPS / cid)
            writer.writerow({"clip": cid, "label": label, "seconds": f"{length:.2f}", "source": wav.parent.name})
            f.flush()
            counts[label] = counts.get(label, 0) + 1

    print(f"\nTotal : {counts}. Fichier : {LABELS}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
