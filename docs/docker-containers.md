# Docker Desktop containers

The transcriber relies on two GPU containers running in Docker Desktop (WSL 2 backend), plus LM Studio on the host for the relay model:

| Container | What it serves | Port | GPU |
| --- | --- | --- | --- |
| `gemma-audio` | Gemma 4 E4B (audio + vision) through llama.cpp `llama-server`: transcription, short answers, the relay opening | `8091` | GPU 0 |
| `omnivoice-studio-gpu` (+ `omnivoice-llm-relay`) | Voice Studio with the OmniVoice engine: reads answers aloud | `3900` | GPU 1 |
| LM Studio (host, not Docker) | `gemma-4-26b-a4b-it` Q4_K_M, the stronger relay model (`CONTINUE_MODEL`) | `1234` | split over GPU 0 and 1 |

The app reaches the containers through the LiteLLM proxy (`litellm-proxy`, port `4000`) for Gemma, and directly for Voice Studio. The reference machine has two RTX 5060 Ti 16 GB cards.

## Choosing a GPU under Docker Desktop

Docker Desktop's WSL 2 backend **ignores** `device_ids` and `count` in `deploy.resources.reservations.devices`. Every container sees both GPUs, and:

- llama.cpp spreads the model over every GPU it sees;
- PyTorch (OmniVoice) picks `cuda:0`, which is the GPU with the Windows desktop.

What actually pins a container to one GPU is the **`CUDA_VISIBLE_DEVICES`** environment variable. Keep `device_ids` set to the same index, so the file still works on a Linux host. The indexes match `nvidia-smi` on Windows. Check them by UUID:

```powershell
nvidia-smi --query-gpu=index,uuid --format=csv
```

## VRAM budget

Measured with all three models loaded and the desktop running on GPU 0:

| | GPU 0 | GPU 1 |
| --- | --- | --- |
| Windows desktop and apps | ~1–1.5 GB | — |
| LM Studio 26B (context 262k) | ~11 GB | ~10 GB |
| `gemma-audio` (E4B Q4_K_M 5.0 GB + mmproj 0.9 GB, `-c 65536`) | +3.4 GB measured | — |
| OmniVoice | — | +2.2 GB, after the first request |
| **Free** | **~0.4 GB** | **~3.7 GB** |

GPU 0 is close to full. If it runs out, Windows silently moves memory to system RAM and everything slows down. To make room, in order of payoff:

1. In LM Studio, load the 26B with a 16k–32k context instead of 262k.
2. Lower `gemma-audio`'s `-c 65536` to `-c 16384`. A transcription clip or short answer never needs 32k per slot.
3. In LM Studio, offload a few MoE expert layers to the CPU. The model uses only about 4B parameters per token, so it stays fast.

A container that exits with code **137** usually ran out of memory.

## 1. `gemma-audio` (llama.cpp)

LM Studio can't serve this model for the app: it rejects any message content other than `text` and `image_url`, so audio input fails. llama.cpp's server accepts `input_audio` when it gets the audio `mmproj` file.

Files: download `gemma-4-E4B-it-Q4_K_M.gguf` and `mmproj-gemma-4-E4B-it-BF16.gguf`, for example from LM Studio (`lmstudio-community/gemma-4-E4B-it-GGUF`). The container mounts that folder read-only, so LM Studio and llama.cpp share one copy.

`docker-compose.yml` (in a folder of its own, for example `D:\Github\gemma-audio`):

```yaml
# Gemma 4 E4B (audio + vision) served by llama.cpp llama-server, OpenAI API on port 8091.
# Used by LiteLLM (model group "gemma-audio") through http://host.docker.internal:8091/v1
services:
  gemma-audio:
    image: ghcr.io/ggml-org/llama.cpp:server-cuda
    container_name: gemma-audio
    restart: unless-stopped
    ports:
      - "8091:8091"
    environment:
      # Docker Desktop (WSL) ignores device_ids: without this, llama.cpp splits the
      # model over both GPUs.
      - CUDA_VISIBLE_DEVICES=0
    volumes:
      # Files already downloaded by LM Studio (read-only, shared)
      - C:/AImodel/LmStudio/Models/lmstudio-community/gemma-4-E4B-it-GGUF:/models:ro
    command:
      - -m
      - /models/gemma-4-E4B-it-Q4_K_M.gguf
      - --mmproj
      - /models/mmproj-gemma-4-E4B-it-BF16.gguf
      - --alias
      - gemma-4-e4b-it-audio          # the model name LiteLLM asks for
      - --host
      - 0.0.0.0
      - --port
      - "8091"
      - -ngl
      - "99"                          # every layer on the GPU
      # Total context shared by the parallel requests: 65536 / 2 = 32k per request.
      - -c
      - "65536"
      - -np
      - "2"
      - --jinja
      # No thinking phase: transcription doesn't need it, and it delays the first word.
      - --reasoning
      - "off"
    # The image checks port 8080 by default (always "unhealthy"): the server listens on 8091.
    healthcheck:
      test: ["CMD", "curl", "-f", "http://localhost:8091/health"]
      interval: 30s
      timeout: 5s
      retries: 3
      start_period: 60s
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              device_ids: ["0"]       # keep in step with CUDA_VISIBLE_DEVICES
              capabilities: [gpu]
```

Start or apply a change:

```powershell
cd D:\Github\gemma-audio
docker compose up -d --force-recreate
```

Loading takes about **50 s**, because the model is read from a Windows folder mounted into WSL. The server is ready when the log shows `listening on http://0.0.0.0:8091`.

### LiteLLM entry

Register the container in the LiteLLM `config.yaml`. `LITELLM_MODEL` in the app's `.env` names this group:

```yaml
model_list:
  - model_name: gemma-audio
    litellm_params:
      model: openai/gemma-4-e4b-it-audio      # the --alias above
      api_base: http://host.docker.internal:8091/v1
      api_key: "none"
      timeout: 300
    model_info:
      supports_audio_input: true

  # Relay mode's stronger model (CONTINUE_MODEL), served by LM Studio on the host
  - model_name: reasoning-local
    litellm_params:
      model: openai/gemma-4-26b-a4b-it
      api_base: http://host.docker.internal:1234/v1
      api_key: "lm-studio"
```

## 2. Voice Studio / OmniVoice

Use the compose files that ship in the [VoiceStudio](https://github.com/debpalash/VoiceStudio) repository under `deploy/`, started with the `gpu` profile. The upstream `docker-compose.yml` stays as it is. Local changes go in `deploy/docker-compose.override.yml`, which Compose merges in automatically.

### `deploy/.env`

The `gpu` profile won't start without an API key:

```dotenv
OMNIVOICE_API_KEY=<a long random string>
```

Put the same value in the transcriber's `.env` as `VOICE_STUDIO_API_KEY`.

### `deploy/docker-compose.override.yml`

```yaml
services:
  # Loopback relay so VoiceStudio can reach the host's LiteLLM proxy as
  # http://localhost:4000 (VoiceStudio only sends API keys over HTTP to
  # loopback). VoiceStudio shares this container's network namespace, so the
  # Studio port is published here instead of on omnivoice-gpu.
  llm-relay:
    image: alpine/socat:latest
    container_name: omnivoice-llm-relay
    # Stable hostname: with no machine-id, VoiceStudio derives its secret
    # encryption key from hostname+user, so a random hostname would make saved
    # keys undecryptable after every container recreate.
    hostname: voicestudio
    profiles: ["gpu"]
    command: TCP-LISTEN:4000,fork,reuseaddr,bind=127.0.0.1 TCP:host.docker.internal:4000
    extra_hosts:
      - "host.docker.internal:host-gateway"
    ports:
      - "127.0.0.1:3900:3900"
      # Optional: this PC's Tailscale IP, to reach Voice Studio from the tailnet
      # only (not the LAN).
      - "<tailscale-ip>:3900:3900"
    restart: unless-stopped

  omnivoice-gpu:
    build:
      context: ..
      dockerfile: deploy/Dockerfile
    network_mode: "service:llm-relay"
    ports: !reset []
    environment:
      # Docker Desktop (WSL) ignores the GPU picked by `count`/`device_ids`:
      # this pins OmniVoice to GPU 1 (GPU 0 holds the screen, LM Studio and
      # gemma-audio).
      - CUDA_VISIBLE_DEVICES=1
    depends_on:
      - llm-relay

volumes:
  # Reuse the data volume created before the project was renamed `voicestudio`
  # (models, voices, DB) instead of starting from an empty one.
  omnivoice-data:
    name: deploy_omnivoice-data
    external: true
```

Notes:

- `ports: !reset []` removes the port that the upstream file publishes on `omnivoice-gpu`. It must be published on `llm-relay` instead, because the two containers share one network. Some editors flag `!reset` as an unknown tag, but Docker Compose accepts it.
- `deploy_omnivoice-data` holds the downloaded models (about 4 GB), saved voices and the database. On a fresh machine, create it first with `docker volume create deploy_omnivoice-data`, or remove the `volumes:` block to use a new volume.
- The `build:` lines mean Compose would rebuild the image from source. Pass `--no-build` to use the `ghcr.io/debpalash/voicestudio:stable` image already present.

Start or apply a change:

```powershell
cd D:\Github\VoiceStudio\deploy
docker compose --profile gpu up -d --no-build
```

The container becomes `healthy` in under a minute. The OmniVoice model loads on the **first** speech request (about 22 s). Later sentences take a fraction of a second.

## Transcriber `.env`

```dotenv
LITELLM_BASE_URL=http://<host>:4000/v1
LITELLM_API_KEY=sk-...
LITELLM_MODEL=gemma-audio
CONTINUE_MODEL=reasoning-local           # LiteLLM group pointing at LM Studio's 26B

VOICE_STUDIO_URL=http://<host>:3900
VOICE_STUDIO_API_KEY=<OMNIVOICE_API_KEY from VoiceStudio/deploy/.env>
VOICE_STUDIO_MODEL=omnivoice
VOICE_STUDIO_LANGUAGE=fr
```

Port 3900 listens only on `127.0.0.1` and the Tailscale IP. `<host>` must therefore be `localhost`, or a name that resolves to the Tailscale IP when the app runs on another machine.

## Checking the setup

Containers and GPU memory:

```powershell
docker ps --format "{{.Names}} | {{.Status}}"
nvidia-smi --query-gpu=index,memory.used,memory.free --format=csv
```

Which GPU each container uses:

```powershell
# Must print the UUID of GPU 1 (compare with nvidia-smi on Windows)
docker exec omnivoice-studio-gpu python -c "import torch;print(torch.cuda.device_count(), torch.cuda.get_device_properties(0).uuid)"

# Gemma: GPU 0's memory goes up by ~3–6 GB when the container starts
docker logs gemma-audio 2>&1 | Select-String "listening"
```

Gemma answers (about 75 tokens/s when fully on the GPU):

```powershell
$b = '{"model":"gemma-4-e4b-it-audio","messages":[{"role":"user","content":"Dis bonjour."}],"max_tokens":30}'
(Invoke-RestMethod http://localhost:8091/v1/chat/completions -Method Post -ContentType application/json -Body $b).timings.predicted_per_second
```

Voice Studio speaks:

```powershell
$key = "<OMNIVOICE_API_KEY>"
$b = '{"model":"omnivoice","input":"Bonjour, ceci est un test.","voice":"alloy","language":"fr"}'
Invoke-WebRequest http://127.0.0.1:3900/v1/audio/speech -Method Post -Headers @{Authorization="Bearer $key"} -ContentType application/json -Body $b -OutFile test.wav
```

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| A container exits with code 137 | Out of GPU or system memory. Free VRAM (see the budget above) and start it again |
| Gemma or the 26B suddenly much slower | GPU 0 is full and Windows moved memory to system RAM. Reduce a context size |
| Both GPUs fill up when `gemma-audio` starts | `CUDA_VISIBLE_DEVICES` is missing: llama.cpp splits over every GPU it sees |
| OmniVoice lands on the desktop GPU | Same cause: PyTorch defaults to `cuda:0` |
| `gemma-audio` always `unhealthy` | The healthcheck must target port 8091, not the image's default 8080 |
| `compose up` stops with `export a long random OMNIVOICE_API_KEY` | `deploy/.env` is missing or doesn't set `OMNIVOICE_API_KEY` |
| First spoken answer takes ~20 s | Normal: OmniVoice loads its model on the first request |
| Answers start 4–9 s late in relay mode | The 26B is thinking first: send `reasoning_effort: "none"` (`CONTINUE_REASONING_EFFORT`) |
