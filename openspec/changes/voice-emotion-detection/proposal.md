## Why

« Émotion de la voix » lets the model choose each answer's tone, but it reads the person's mood only from the words Whisper
transcribed. A « oui, ça va » said in a sad voice, or an annoyed question, sounds neutral as text. A speech emotion model
listens to the voice itself and can give the model that missing cue.

## What Changes

- **A container in the llama-swap stack.**
  - The emotion model runs as a new service, `voice-emotion`, in the llama-swap compose project
    (`D:\Github\inferenceEngine\llama-swap\local-deploy`), next to the other models.
  - It is always on, on the `inference-net` network, on the CPU, with port 8096 on loopback only.
  - Its image (`Dockerfile`, `server.py`, FunASR) lives in this repo under `deploy/voice-emotion/`, and the compose file
    builds from there.
  - It answers `/v1/audio/transcriptions` the way Whisper does, with the emotion label and the scores.
  - The model is chosen with an environment variable: emotion2vec+ base or large, or SenseVoice-Small.
- **Reached through LiteLLM, like every model.**
  - A new route, `voice-emotion` (mode `audio_transcription`, access group `voice-assistant`), points at
    `http://voice-emotion:8096/v1`.
  - llama-swap also lists the model as a peer, as it does for nomic and Qwen3.5.
- **Phase 1, evaluation (a gate).**
  - The container is built first. A script sends the user's own French recordings, labelled by hand, to the real service
    through LiteLLM, once for each candidate model.
  - It measures accuracy and the time from request to answer.
  - Integration goes ahead only if one model is good enough (thresholds in design.md). Otherwise the service is removed
    again.
- **Phase 2, integration (only if phase 1 passes).**
  - The app sends each spoken question's recording to `voice-emotion`, in parallel with the transcription, like speaker
    recognition. It never waits for the result longer than for the speaker.
  - New option « Détecter l'émotion dans la voix ». It is on by default and shared by the computer, like « Reconnaître les
    voix ». It is used only with « Émotion de la voix » on.
  - A confident result goes to the model as a hint in the answer prompt (« La voix de la personne semble triste »). The model
    still chooses the tone from the voice, the words and its answer together. Neutral or unsure results give no hint.
  - The emotion heard is shown in the answer's stats (« Voix : triste 0,78 ») and reported to the control point. It is
    never stored in long-term memory.
  - Settings: `VOICE_EMOTION_MODEL` (the LiteLLM route, `voice-emotion`), `VOICE_EMOTION_MIN_SCORE`,
    `VOICE_EMOTION_MIN_AUDIO_MS`.
  - Control: `set_options(detect_voice_emotion)`, `get_state.detectVoiceEmotion` and `voiceEmotionAvailable`, and
    `voice_emotion` on the `speaker` event and in the answer stats.

## Capabilities

### New Capabilities
- `voice-emotion-detection`: hearing the person's emotion in their voice, on the user's own model server, and handing it to
  the answer as a hint.

### Modified Capabilities
- `conversation-emotion`: the model's choice also uses the emotion heard in the voice.
- `local-control`: the option, the state fields and the event data.

## Impact

- **New in this repo:**
  - `deploy/voice-emotion/`: Dockerfile, `server.py`, requirements and README.
  - `tools/voice-emotion-eval/`: Python, phase 1 only, not shipped.
  - A Core HTTP client next to `Speakers/`.
- **Changed outside this repo:**
  - The llama-swap stack: `docker-compose.yml` gets the service and `config.yaml` gets the peer.
  - LiteLLM's `config.yaml` (`D:\Github\memory\mem0\litellm`): the route, and the `voice-assistant` group's model list.
- **Changed in this repo:**
  - `AnswerPipeline`, which starts the request next to the speaker task and adds the hint.
  - `AnswerStats`, `StatsPresenter`, `AppSettings`/`SettingsCatalog`/`SettingsHelp`, `UserPreferences`, and the window's
    option.
  - The control contracts, tools, adapter and coverage.
  - `deploy/README.md` and `deploy/start-all.ps1`.
- **What does not change:**
  - No new NuGet dependency, and no model file in the app or the installer.
  - The recording leaves the app only for the user's own server, as it already does for Whisper.
