# voice-emotion-eval

These tools run phase 1 of the `voice-emotion-detection` change. The phase decides, with numbers from your own voice,
whether an emotion model is good enough to give the assistant a hint. The tools use only the Python standard library, so no
venv packages are needed. They are not shipped with the app.

## 1. Label your recordings

    python -I tools\voice-emotion-eval\label.py

- The script plays each question the app kept (`q*.wav`, at least 1 s long) and asks for the emotion in your voice.
- Keys:
  - **Emotions:** `n` neutre, `j` joie, `t` triste, `c` colère or agacé, `s` surprise.
  - **Other:** `p` skip, `x` not your voice (excluded), `r` replay, `q` quit.
- Labelled clips are copied to `%LOCALAPPDATA%\PersonalAssistantVoiceChat\voice-emotion-eval\clips\`, next to
  `labels.csv`. The app deletes conversations after 24 h, but these copies stay. Nothing is written in the repo.
- Aim for about 40 clips, with at least 5 in each class.
- When a class has too few clips, ask the assistant a few questions in that tone (for example, read a sad or annoyed
  sentence), then run `label.py` again. It skips the clips you already labelled.

## 2. Measure the engines

    python -I tools\voice-emotion-eval\eval.py

- For each engine (emotion2vec+ base, emotion2vec+ large and SenseVoice-Small), the script restarts the `voice-emotion`
  container of the llama-swap stack with that engine.
- It then sends every clip through LiteLLM's `voice-emotion` route with the app's key, from `.env`, cut to 10 s as the app
  does.
- The first start of an engine downloads its weights into `D:\AIData\Models\voice-emotion`.
- It prints the accuracy for each score threshold, the confusion matrix, the time per request and the gate. It saves
  everything to `results.json` next to the labels.
- At the end it puts emotion2vec+ base back, unless you pass `--keep`.

**The gate (from design.md):**

- At least 70 % of non-neutral clips right.
- At most 10 % of neutral clips given an emotion.
- Under 300 ms from request to answer for a clip of 5 s.
