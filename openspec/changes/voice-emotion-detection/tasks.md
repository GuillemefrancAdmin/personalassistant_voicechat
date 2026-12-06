## 1. The service (container in the llama-swap stack)

- [x] 1.1 Check the licences of the emotion2vec+ (base/large) and SenseVoice-Small weights; note them in design.md
- [x] 1.2 `deploy/voice-emotion/`: Dockerfile (python-slim, CPU torch, funasr), `server.py` (FastAPI: `/health` once loaded, `POST /v1/audio/transcriptions` → `{"text": "<json label/score/scores/ms>"}`), `VOICE_EMOTION_ENGINE`, thread limit, model cache at `/models`, no audio logged; README
- [x] 1.3 llama-swap stack: service `voice-emotion` in `docker-compose.yml` (build from this repo's `deploy/voice-emotion`, inference-net, loopback 8096, CPU only, healthcheck, `D:\AIData\Models\voice-emotion` cache, in llama-swap's `depends_on`); peer `voice-emotion` in `config.yaml`; back up both files first
- [x] 1.4 LiteLLM: route `voice-emotion` (`openai/<engine>`, `api_base: http://voice-emotion:8096/v1`, `audio_transcription`, `voice-assistant` group, short timeout), group comment updated; back up `config.yaml` first; restart and check the route with the app's key
- [x] 1.5 `deploy/start-all.ps1` (build with `--pull` for the buildable service) and the `deploy/README.md` table row; deploy (pull, build, up) and check `/health`

## 2. Phase 1: evaluation (gate)

- [x] 2.1 `tools/voice-emotion-eval/`: venv requirements, README, `label.py` (lists the user's `q*.wav`, plays each one, writes the labels CSV locally, never committed)
- [x] 2.2 `eval.py`: sends each clip through LiteLLM to `voice-emotion` → per-class accuracy, confusion matrix, time per request; checks the result survives LiteLLM inside `text`
- [ ] 2.3 With the user: label about 40 clips (a few acted clips for classes with too few)
- [ ] 2.4 Run base, large and SenseVoice (restart the container with each `VOICE_EMOTION_ENGINE`)
- [ ] 2.5 Write the numbers, pass/fail against the thresholds, the chosen engine and `VOICE_EMOTION_MIN_SCORE` in design.md; set the engine in the compose file. If nothing passes: remove the service, peer and route, and stop here

## 3. Client (Core)

- [ ] 3.1 `IVoiceEmotionDetector` and its LiteLLM client (multipart WAV of `SpeakerAudio.Prepare` audio to `/v1/audio/transcriptions`, parses the JSON in `text`), with `Available` and the reason (missing route or refused key → unavailable; timeout or connection error → that question skipped)
- [ ] 3.2 `VoiceEmotionResult` (class, score, ms, skipped/error) and the mapping to our tones with the score threshold
- [ ] 3.3 Settings `VOICE_EMOTION_MODEL` (default `voice-emotion`), `VOICE_EMOTION_MIN_SCORE`, `VOICE_EMOTION_MIN_AUDIO_MS` (AppSettings, catalog, help, .env.example); `UserPreferences.DetectVoiceEmotion` (on); a startup check line for the route

## 4. Pipeline

- [ ] 4.1 `AnswerRequest.DetectVoiceEmotion`; start the request next to `speakerTask`, waited for under the same grace period
- [ ] 4.2 Add the hint sentence (`DefaultPrompts.VoiceEmotionHint`) to the emotion instruction when confident; none for neutral, unsure, skipped or failed
- [ ] 4.3 `AnswerStats.VoiceEmotion` and the stats chip « Voix : triste 0,78 » (or « trop court », « délai dépassé », « indisponible »)

## 5. Window and control

- [ ] 5.1 « Détecter l'émotion dans la voix » check box next to « Reconnaître les voix », unavailable with the reason when the service is; strings
- [ ] 5.2 `detect_voice_emotion` in `set_options` and `OptionNames`; `get_state.detectVoiceEmotion`, `voiceEmotionAvailable` and the reason; `voice_emotion` on the `speaker` event; ControlCoverage entry
- [ ] 5.3 Core.Tests against `FakeController` for the option and the state

## 6. Tests, docs, check

- [ ] 6.1 Core tests with a fake detector and a fake HTTP handler: hint given when confident; none when neutral, unsure, short, text, late, failed or unavailable; the hint never decides alone (prompt wording); JSON-in-`text` parsing; mapping table; stats chip
- [ ] 6.2 Live check: a sad and a happy spoken question; the stats, the hint in the log and the chosen tone; answer timing unchanged; container stopped → answers still work, no hint
- [ ] 6.3 docs/features.md, docs/configuration.md (settings), docs/architecture.md (service, option, event data), docs/docker-containers.md (the new service), CHANGELOG, version bump
