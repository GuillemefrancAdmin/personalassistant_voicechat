# voice-emotion

This service hears the emotion in a spoken question for « Détecter l'émotion dans la voix ». It runs on the CPU, inside the
llama-swap compose project, next to the other models:

    D:\Github\inferenceEngine\llama-swap\local-deploy\docker-compose.yml   (service "voice-emotion")

That compose file builds the image from this folder, so the code is versioned here. Start the service with
`docker compose up -d --build voice-emotion` in that folder, or with `deploy\start-all.ps1`.

## How the app reaches it

The app → LiteLLM route `voice-emotion` (group `voice-assistant`) → `http://voice-emotion:8096/v1` on `inference-net`.
llama-swap also lists the model as a peer, as it does for nomic and Qwen3.5. Port 8096 is published on loopback only.

The service answers like an OpenAI transcription, so LiteLLM passes the answer through unchanged. The result is JSON inside
`text`:

    POST /v1/audio/transcriptions   (multipart: file = WAV, model)
    {"text": "{\"label\": \"sad\", \"score\": 0.78, \"scores\": {...}, \"ms\": 83, \"engine\": \"emotion2vec_plus_base\", \"seconds\": 4.1}"}

The labels are angry, disgusted, fearful, happy, neutral, other, sad, surprised and unknown. `GET /health` answers 200 only
once the model is loaded.

## Settings (compose environment)

| Variable | Default | Meaning |
| --- | --- | --- |
| `VOICE_EMOTION_ENGINE` | `emotion2vec_plus_base` | `emotion2vec_plus_base`, `emotion2vec_plus_large` or `sensevoice` |
| `VOICE_EMOTION_HUB` | `hf` | Where the weights are downloaded from: `hf` (Hugging Face) or `ms` (ModelScope) |
| `VOICE_EMOTION_THREADS` | `4` | CPU threads, so it does not starve the other containers |
| `API_KEY` | (none) | When set, every request must carry `Authorization: Bearer <key>` (LiteLLM sends it) |

The weights are downloaded on the first start into `/models`, mounted from `D:\AIData\Models\voice-emotion`, and read from
there afterwards. Sizes: base 1.1 GB, large 2 GB, SenseVoice-Small 0.9 GB. Measured: emotion2vec+ base takes about 85 ms on
the CPU for a 1.5 s clip.

## Privacy

The upload is decoded in memory and dropped. No audio is written or logged; the log has one line per request (label,
score, time).

## Models and licence

- emotion2vec+ (emotion2vec authors, Alibaba DAMO Academy): `emotion2vec/emotion2vec_plus_base`, `emotion2vec_plus_large`.
- SenseVoice-Small (FunAudioLLM, Alibaba): `FunAudioLLM/SenseVoiceSmall`.
- All three are under the FunASR Model Open Source License Agreement v1.1, which allows use, modification and sharing, with
  attribution. This repo does not redistribute the weights: the container downloads them on the user's machine.
