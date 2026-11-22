# Measurements

Machine: the development PC (two RTX 5060 Ti, the real LiteLLM / Gemma / relay model stack of `deploy/`), 2026-11-19.
Model: `wespeaker_en_voxceleb_resnet34_LM.onnx`, sherpa-onnx, CPU, 1 thread, in both apps.

The test voices are **synthetic** (a harmonic tone with a slow amplitude wobble, enrolled at 110–113 Hz and 230–233 Hz, "recognised" at 111.5 Hz). Identification time depends only on the amount of speech, not on what is said, so these timings hold for real speech. The scores do not say anything about real voices: the threshold is task 6.2.

## Identification time (task 6.1)

Median / maximum of 20 runs, after 3 warm-up runs. The model loads in 100–225 ms (in the warm-up, off the UI thread).

| Speech | .NET median | .NET max | Python median | Python max |
|---|---|---|---|---|
| 1.3 s | 18.9 ms | 19.5 ms | 19.5 ms | 20.1 ms |
| 3 s | 41.9 ms | 42.7 ms | 43.4 ms | 45.0 ms |
| 5 s | 69.6 ms | 74.6 ms | 73.6 ms | 81.9 ms |
| 10 s | 139.7 ms | 147.7 ms | 145.9 ms | 157.9 ms |
| 30 s | 140.1 ms | 146.3 ms | 147.3 ms | 149.8 ms |

- The cost is linear in the speech length, and the 10 s cap makes it flat after that (30 s of speech costs the same as 10 s).
- The target "under 100 ms for 5 s of speech" is met in both apps (about 70 ms).
- A 1.0 s tone is trimmed to a little under 1000 ms of speech and is skipped as "short" (`SPEAKER_MIN_AUDIO_MS`), which is the intended behaviour; the 1.3 s row is the shortest that is identified.

## First word with and without the option (task 6.1)

Answer mode, relay on, web search off, the same 2.5 s recording, alternating which condition goes first. The first word is the first text token of the answer, measured from the start of the request.

| App | Runs | OFF median / mean | ON median / mean | Difference (median / mean) |
|---|---|---|---|---|
| .NET `AnswerPipeline` | 24 each | 2585 / 3450 ms | 2358 / 2607 ms | −227 / −843 ms |
| Python `/transcribe` (first run) | 24 each | 2045 / 2603 ms | 2564 / 3104 ms | +519 / +501 ms |
| Python `/transcribe` (second run) | 40 each | 2663 / 2638 ms | 2111 / 2636 ms | −552 / −2 ms |

The real stack is too noisy to show a 50 ms difference: single runs vary from about 900 ms to 15 s, and the sign of the difference changed between two runs of the same test. What the measurements do show is that **the answer never waits for the identification**:

- Identification (38–40 ms for this clip) finished before the transcription in every one of the 64 runs, by a median of 764–1134 ms (smallest margin 324 ms). The 50 ms grace after the transcription is therefore never used with the model loaded.
- In the Python runs the parts recognition could affect are unchanged: transcription median 829 ms (OFF) vs 803 ms (ON), Gemma's first token from the send 1678 ms vs 1246 ms (medians; means 1703 vs 1677 ms).
- By design the worst case is bounded: if identification is late, the answer goes on after 50 ms without a name (`speaker_error: "timeout"`, tested in both apps with a 600–800 ms embedder).

Result: no measurable slowdown, so the 10 s cap and the single thread stay as designed.

The .NET figures are for the pipeline (`AnswerPipeline.RunAsync`), not the whole WPF app with microphone capture.

## Observations

- onnxruntime allows **one** speaker-model instance at a time in a process (a second one crashes the host with "Only one instance of LoggingManager"). The apps create one, and the tests that load the model run in one non-parallel collection. `SpeakerIdentifier` is `IDisposable` for that reason.
- Real Gemma E4B greeting by name (Python server, 3 runs each, a synthetic voice saying the same sentence): a **new** speaker was greeted by name in 2 runs out of 3; the **same** speaker as the previous answer was never named (0 out of 3). A rule the code applies keeps the "don't repeat the name" half reliable; the "say it once at the start" half depends on the model following `SPEAKER_GREET_PROMPT` and can be tuned there.

## Profiles shared between the apps (part of task 6.3)

Checked with the real model and the same recording (3 s tone, "Anna" enrolled from three 3 s clips), through the apps' own code but without the browser or the WPF window:

| Profile file written by | Read and identified by | Score for Anna |
|---|---|---|
| Python | Python | 0.989 |
| Python | .NET | 0.989 |
| .NET | .NET | 0.988 (earlier benchmark, similar clip) |
| .NET | Python | 0.986 |

The scores agree within 0.003 (the limit in 6.3 is 0.05), and each app reads the file the other one wrote (also covered by the fixtures `tests_py/fixtures/speakers_dotnet.json` and `speakers_python.json`, now `tests/PersonalAssistant.VoiceChat.Core.Tests/Fixtures/`). **The hand check in the browser was dropped**: the cut-over to the desktop app (commit `84c015c`) removed the web app, so there is no browser and no server-side profile path left to test. The numbers above and the fixtures stay as the evidence that both implementations agree, and the .NET suite still reads the file the former Python `speakers.py` wrote (`SpeakerProfileStoreTests`).

## Thresholds

**Not measured yet — task 6.2, run by hand at the microphone.** The default is still the provisional `0.5` (`AppSettings.SpeakerThreshold`, `.env.example`, README table); nothing in this file says anything about real voices, only synthetic tones.

How to get the numbers (about 25 minutes, no code needed):

1. Start the app, open **▸ Server Settings → Voix reconnues**, and enrol at least two household members (**Ajouter une voix**: a first name, then the three sentences, each at least 2 s of speech).
2. Stay in **Répondre** mode with **Reconnaître les voix** on. For each person ask 10 questions — 5 push-to-record and 5 hands-free, half close to the microphone and half a couple of metres away.
3. After each answer, open its stats and read the « Voix : … » chip: « Voix : Marie (0,72) · 34 ms » when recognised, « Voix : inconnue (0,31) » when the best match is under the threshold. Write down the score of every answer — the number in parentheses is what matters here. The chip shows the **best** score, so for a matched voice the score against the *other* profile is not displayed; note it as « — » unless the answer came out « inconnue », which is itself the interesting case.
4. Record 5 to 10 questions from a voice with **no profile** (the television, or someone who has not enrolled) and write those scores too.
5. Take the highest impostor score and the lowest genuine score, put the threshold halfway between them, rounded to 0.05 and leaning high, then set it in `AppSettings.SpeakerThreshold`, `.env.example` and the README table, and fill in the "Chosen threshold" line below.

| Person | Push-to-record, near | Push-to-record, far | Hands-free, near | Hands-free, far |
|---|---|---|---|---|
| *(name)* | | | | |
| *(name)* | | | | |

| Voice without a profile | Scores |
|---|---|
| *(TV or visitor)* | |

Genuine: recognised **/10**, lowest score …; highest impostor score …; wrong names given: none.

Chosen threshold: … (midpoint of … and …, rounded to 0.05 leaning high) — set in `AppSettings.cs`, `.env.example`, `README.md`.
