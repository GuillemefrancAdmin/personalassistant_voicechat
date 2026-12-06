## Context

- **The llama-swap stack is where the models live.**
  - `D:\Github\inferenceEngine\llama-swap\local-deploy\docker-compose.yml` (compose project `llama-swap`) runs llama-swap
    and the always-on model services: `gemma-4-e4b` :8091, `nomic-embed` :8092 and `qwen35-9b` :8094.
  - Each service joins the external network `inference-net`, publishes its port on loopback only, and has a healthcheck.
    llama-swap's `config.yaml` lists nomic and Qwen3.5 as `peers` that it forwards to.
  - `deploy/start-all.ps1` pulls and starts that stack (`-LlamaSwapDir`). The folder is not a git repository.
- **Everything goes through LiteLLM.**
  - The app reaches every model by a LiteLLM route, using the `voice-assistant` access group's key.
  - Whisper is the closest example. Its route `whisper` is `openai/...`, with `api_base: http://whisper:8000/v1` and mode
    `audio_transcription`, and LiteLLM calls the container directly.
  - The embeddings work the same way: LiteLLM's `embed-model` calls `nomic-embed:8092` directly, even though llama-swap
    also lists nomic as a peer.
- **Speaker recognition is the timing pattern to follow.** It starts on the recording, in parallel with the transcription
  (`speakerTask` in `AnswerPipeline`). The answer waits for it at most a short grace period after the transcription, and it
  is skipped below `SPEAKER_MIN_AUDIO_MS` of speech. It runs in the app on the CPU, and stays there.
- **« Émotion de la voix »** (archived change `conversation-emotion`) asks the model to start its answer with a tone marker,
  chosen from how the person seems to feel and from what the answer says. Today that is from the words only, unless the
  answer is made from the audio.
- **The candidate models:**
  - **emotion2vec+** (FunASR / ModelScope): `emotion2vec_plus_base` (~90 M parameters) and `large` (~300 M). It gives 9
    classes: angry, disgusted, fearful, happy, neutral, other, sad, surprised and unknown. It was trained mostly on Chinese
    and English. FunASR runs it in PyTorch, so no ONNX export is needed.
  - **SenseVoice-Small** (FunAudioLLM): a transcription model that also tags the emotion (HAPPY, SAD, ANGRY, NEUTRAL, plus
    others). FunASR runs it too.
- **Where the audio comes from.** The user's recordings are under `%LOCALAPPDATA%\PersonalAssistantVoiceChat\conversations\`
  (`q<n>.wav`, 16 kHz mono). The evaluation reads them on this computer and sends them only to the user's own container.

## Goals / Non-Goals

**Goals:**
- Decide with numbers, on the user's own French speech, whether a voice emotion model helps.
- If it does, give an emotion cue for every spoken question. It adds no delay to the answer, and the audio goes only to the
  user's own server.
- Run the model like the other models: a container in the llama-swap stack, reached through LiteLLM.
- Keep the model's tone choice in charge. The voice gives a hint; the model does not follow it blindly.

**Non-Goals:**
- Tracking emotion over time, or showing a mood history.
- Detecting emotion in the assistant's own voice, or in text questions (`ask_text`).
- Storing the detected emotion in Mem0, or using it in the nightly memory check.
- Running the model inside the app, or bundling a model file with the installer.
- Using the GPU. The model is small enough for the CPU, and GPU 0's memory stays for the language models.

## Decisions

1. **The service: `voice-emotion` in the llama-swap compose project.**
   - **Its sources live in this repo**, under `deploy/voice-emotion/`: a `Dockerfile` (python-slim, CPU torch, funasr), a
     `server.py` (FastAPI), requirements and a README. The llama-swap compose file builds from there with a relative
     `build.context`, so the code is versioned even though the stack's folder is not.
   - **Its compose service** has `container_name: voice-emotion`, `restart: unless-stopped`, `networks: [inference-net]`,
     and ports `127.0.0.1:8096:8096` and `[::1]:8096:8096`. It has no GPU reservation, and `CUDA_VISIBLE_DEVICES` is
     empty.
   - **Its environment** sets `VOICE_EMOTION_ENGINE` (`emotion2vec_plus_base`, `emotion2vec_plus_large` or `sensevoice`),
     the thread count, and the model cache, `D:\AIData\Models\voice-emotion` mounted at `/models`. The first start downloads
     the weights into the cache, and later starts read them from there.
   - **Its health.** A healthcheck calls `/health`, which answers only once the model is loaded. llama-swap's
     `depends_on` waits for it, as it does for the other services.
   - **llama-swap** gets a peer `voice-emotion: proxy: http://voice-emotion:8096`, listing the model name, so the model
     shows with the others.
   - **Deploying** follows the project rule. `start-all.ps1` already pulls (`--ignore-buildable`) and runs `up -d`, and a
     `--build --pull` for buildable services refreshes the base image.
2. **The API: shaped like a transcription.**
   - `POST /v1/audio/transcriptions` takes a multipart `file` and `model`, and answers `{"text": "<json>"}`. The JSON in
     `text` is `{"label": "sad", "score": 0.78, "scores": {...}, "ms": 41}`.
   - Putting the result in `text` gets it through LiteLLM's transcription response unchanged. LiteLLM may drop extra
     top-level fields, so they are not used. Phase 1 checks this.
   - The LiteLLM route is `voice-emotion`: `openai/<engine>`, `api_base: http://voice-emotion:8096/v1`, `mode:
     audio_transcription`, `access_groups: ["voice-assistant"]`, with a short timeout. It is added to the group's model list
     in the header comment.
3. **Phase 1 is a gate, with numbers decided in advance.**
   - `tools/voice-emotion-eval/` holds `label.py` and `eval.py`, run with `-I` in their own venv. The user labels about 40
     clips of their own voice: neutral, happy, sad, angry or annoyed, and surprised.
   - `eval.py` sends each clip to the real service through LiteLLM, once per engine, after restarting the container with
     the matching `VOICE_EMOTION_ENGINE`. It reports per-class accuracy, the confusion matrix and the time per request.
   - **To pass:**
     - At least 70 % of non-neutral clips are detected correctly at the chosen score threshold.
     - At most 10 % of neutral clips are given a non-neutral emotion. False hints are worse than none.
     - Under 300 ms from request to answer for a 5 s clip, through LiteLLM, on the CPU.
   - **If no model passes:** stop. Remove the service, the peer and the route again, write the numbers in this file, and
     archive the change with phase 2 unchecked. The voice emotion is then left to the model's words-only judgement.
   - **Choice between models that pass:** the most accurate. On equal accuracy the faster one wins, so base comes before
     large.
4. **The timing: it runs where speaker recognition runs.**
   - The app sends the same trimmed audio (`SpeakerAudio.Prepare`, at most 10 s, as WAV) to LiteLLM, started next to
     `speakerTask`.
   - It is waited for under the same grace period, so the answer never waits for it longer than for the speaker.
   - Below `VOICE_EMOTION_MIN_AUDIO_MS` of speech (default 1000) it is not sent (« trop court »).
5. **The result is a hint, mapped to our tones.**
   - The classes map as follows:
     - happy → joyeux
     - surprised → enthousiaste
     - sad → compatissant
     - angry or fearful → calme (to soothe)
     - disgusted → calme
     - neutral, other or unknown → no hint
   - A hint is given only when the top score is at least `VOICE_EMOTION_MIN_SCORE`. The default is 0.6, then set from
     phase 1.
   - The hint is one sentence added to the emotion instruction, never a marker: « La voix de la personne semble triste
     (indice sonore, à confirmer par ses mots). »
   - The model keeps choosing the tone from the voice, the words and its answer, so a tired voice asking for the weather
     stays neutre.
6. **One option, shared by the computer.**
   - « Détecter l'émotion dans la voix » is a hearing setting like « Reconnaître les voix », not a matter of taste. It does
     nothing without « Émotion de la voix » or without a spoken recording.
   - **Availability** is learned from the first request and from the startup checks.
   - When the route is missing (LiteLLM 400/404) or the key may not use it (401/403), the option is shown unavailable with
     the reason, « service indisponible ». It is checked again on the next startup or check run.
   - A timeout or a connection error only skips that one question.
7. **What is kept.**
   - The emotion heard and its score go in `AnswerStats.VoiceEmotion`, which is saved with the answer and shown in the
     stats. They also go in the `speaker` event.
   - Nothing goes to Mem0. The hint is in the system prompt, which the memory proxy does not store.
   - The service logs no audio and keeps no file.

## Risks / Trade-offs

- **[French accuracy is poor]** → phase 1 measures it on the user's own voice before any integration. The no-hint rule for
  neutral and unsure results keeps false cues rare.
- **[CPU time: large may be too slow on the CPU]** → phase 1 measures the time for each engine. Base is preferred. The
  service is limited to a few threads so it does not starve Whisper's client work or the other containers.
- **[LiteLLM changes the transcription response or drops fields]** → the result travels inside `text`. Phase 1 checks the
  round trip, and LiteLLM upgrades are checked the same way as `voicestudio_params_callback`.
- **[The service is down]** → that question goes on without a hint; the answer is never blocked. A missing route makes the
  option unavailable with its reason.
- **[Licence of the weights]** → checked in phase 1. Nothing is redistributed: the container downloads the weights on the
  user's machine.
- **[Acted versus real emotion]** → the labelled set is the user's real questions to the assistant, not acted lines, plus
  a few acted clips only to fill classes with too few examples.

## Licences (checked 2026-12-06)

- emotion2vec+ base and large, and SenseVoice-Small, are all under the **FunASR Model Open Source License Agreement v1.1**
  (Hugging Face `license: other`, `license_name: model-license`).
- **It allows** use, copying, modification and sharing of the weights and their derivatives.
- **It requires** attribution: keep the source, the authors and the model names.
- **It ends** automatically on any breach, and it gives no warranty.
- **Here:** the weights are downloaded by the container on the user's machine, from ModelScope (`iic/...`) or Hugging Face,
  and are never redistributed by this repo or the installer. `deploy/voice-emotion/README.md` names the models, their
  authors (Alibaba DAMO / FunAudioLLM, emotion2vec team) and the licence.
- Sizes: base `model.pt` is 1.12 GB, large 1.95 GB and SenseVoice-Small 936 MB. That is cache space on `D:\AIData`, not
  the installer.

## Migration Plan

- Phase 1 adds the service, the peer and the route, and removes them again if the gate fails.
- Phase 2 ships as a new app version, with the option on by default.
- Without the route, everything works as in 0.2.2.
- Rollback means turning the option off, or stopping the container.

## Open Questions

- Which engine passes, its time on the CPU, and the score threshold. All are answered by phase 1 and written here.
