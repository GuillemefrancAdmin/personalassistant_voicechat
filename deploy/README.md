# Deploying the services

Everything the desktop app needs besides its own code, one folder per service:

| Folder | Service | Port | GPU |
| --- | --- | --- | --- |
| gemma-audio | Gemma 4 E4B (audio + vision) through llama.cpp: transcription, short answers, relay opening. **Moved to the llama-swap stack** (`D:\Github\inferenceEngine\llama-swap\local-deploy`) | 8091 | 0 |
| nomic-embed | nomic-embed-text v1.5 through llama.cpp: embeddings for Mem0 (LiteLLM `embed-model`, 768 dimensions). **In the llama-swap stack** (`D:\Github\inferenceEngine\llama-swap\local-deploy`) | 8092 | 0 |
| [voice-emotion/](voice-emotion/README.md) | Speech emotion (emotion2vec+ base, CPU): « Détecter l'émotion dans la voix », reached through LiteLLM's `voice-emotion` route. **Runs in the llama-swap stack**, which builds the image from this folder; weights in `D:\AIData\Modelsoice-emotion` | 8096 (loopback) | CPU |
| [whisper/](whisper/docker-compose.yml) | Whisper large-v3-turbo through faster-whisper (speaches, int8): transcription when « Transcription Whisper » is on, reached through LiteLLM's `whisper` model. Model in `D:\AIData\Models\whisper` | 8093 (loopback) | 0 |
| [voicestudio/](voicestudio/) | Voice Studio / OmniVoice: reads answers aloud | 3900 | 1 |
| [litellm/](litellm/) | LiteLLM proxy + Postgres (+ Qdrant/Mem0): the app's single endpoint for the models and for web search. **Moved to `D:\Github\memory\mem0\litellm`** | 4000 | — |
| [searxng/](searxng/) | SearXNG metasearch: LiteLLM's `web-search` tool, gives the relay model web search | 8095 (loopback) | — |
| [server-service/](server-service/) | **Obsolete**: the former Python web server as a Windows service. Run its `uninstall.ps1` (administrator) if it is installed | — | — |
| [lm-studio/](lm-studio/) | LM Studio on the host (not Docker): `gemma-4-26b-a4b-it` for relay mode | 1234 | 0 + 1 |

Why each setting is what it is (GPU pinning under Docker Desktop, the VRAM budget, troubleshooting) is explained in [../docs/docker-containers.md](../docs/docker-containers.md).

## Requirements

- Docker Desktop with the WSL 2 backend and NVIDIA GPU support (`docker run --rm --gpus all ubuntu nvidia-smi` lists the GPUs)
- LM Studio
- The Gemma 4 E4B files `gemma-4-E4B-it-Q4_K_M.gguf` and `mmproj-gemma-4-E4B-it-BF16.gguf` (`lmstudio-community/gemma-4-E4B-it-GGUF`)
- Two 16 GB GPUs for the layout below. With one GPU, set every `*_GPU` to `0` and shrink the 26B's context or skip relay mode.

## First deployment

1. **Secrets and paths.** In each Docker folder, copy `.env.example` to `.env` and fill it in. The `.env` files are git-ignored.
2. **LiteLLM.** If you already run LiteLLM for other apps, you can add the `gemma-audio` and `reasoning-local` entries from `D:\Github\memory\mem0\litellm\config.yaml` to your own config instead. Otherwise:
   ```powershell
   cd D:\Github\memory\mem0\litellm; docker compose up -d
   ```
3. **LM Studio.** Load `gemma-4-26b-a4b-it` and start its server on port 1234, as described in [lm-studio/README.md](lm-studio/README.md). Load it **before** the containers, so the GPU split is decided while both cards are still free.
4. **Gemma and Voice Studio:**
   ```powershell
   .\deploy\start-all.ps1
   ```
   Gemma takes about 50 s to load. Voice Studio downloads about 4 GB of models on its first start, then loads OmniVoice on the first speech request (about 22 s).
5. **The app.** In the repo root's `.env`:
   ```dotenv
   LITELLM_BASE_URL=http://localhost:4000/v1
   LITELLM_API_KEY=<LITELLM_MASTER_KEY or a virtual key>
   LITELLM_MODEL=gemma-audio
   CONTINUE_MODEL=reasoning-local
   CONTINUE_REASONING_EFFORT=none
   WHISPER_URL=http://localhost:4000/v1
   VOICE_STUDIO_VOICES_URL=http://localhost:3900
   VOICE_STUDIO_MODEL=voicestudio-tts
   ```
   Then build and run the desktop app as described in the [main README](../README.md#build-and-run). For speaker recognition, also run `.\deploy\speaker-model\download.ps1` once.

## Updating

`start-all.ps1` always pulls the newest images before starting the containers (`-NoPull` skips that, for offline use only). To also recreate containers whose image didn't change:

```powershell
.\deploy\start-all.ps1 -WithLiteLLM -Recreate
```

All images are prebuilt (ghcr.io, Docker Hub), so nothing is compiled locally. Voice Studio follows its `stable` tag (latest release). Use `:latest` in [voicestudio/docker-compose.yml](voicestudio/docker-compose.yml) to follow its main branch instead.

## Taking over an existing installation

The compose files keep the project and container names of the original stacks (`gemma-audio`, `voicestudio`, `litellm`). Running `docker compose up -d` from these folders **replaces** the running containers instead of failing on a name conflict. To keep the existing data, point the volume variables at the existing volumes:

| `.env` | Variable | Existing volume |
| --- | --- | --- |
| `voicestudio/.env` | `OMNIVOICE_DATA_VOLUME` | `deploy_omnivoice-data` |
| `litellm/.env` | `LITELLM_DB_VOLUME` | `default_litellm_postgres_data` |

SearXNG has no data to keep: its `.env` only needs a new random `SEARXNG_SECRET`.

Whisper is reached through LiteLLM only: the app sends recordings to LiteLLM's `whisper` model (`WHISPER_URL` = `LITELLM_BASE_URL`, with the LiteLLM key), and LiteLLM forwards them to the `whisper` container on the shared `inference-net` network. Whisper's own port stays on loopback. Its `.env` holds `API_KEY`, a random token LiteLLM sends (`WHISPER_API_KEY` in LiteLLM's `.env`). Apps installed on other tailnet PCs reach Whisper the same way, through LiteLLM's Tailscale address.

`D:\Github\memory\mem0\litellm\config.yaml` is the full config of the local stack: this app's `gemma-audio` and `reasoning-local`, plus `fast-local`, `complex-local`, `router-judge` and `smart-router` for other clients. Edit models here, then run `docker compose restart litellm`.

With `LITELLM_DB_VOLUME=default_litellm_postgres_data`, `docker compose up` warns that the volume "was created for project default". The warning is harmless: the existing keys and spend are used.

## Checking

```powershell
docker ps --format "{{.Names}} | {{.Status}}"
nvidia-smi --query-gpu=index,memory.used,memory.free --format=csv
docker exec omnivoice-studio-gpu python -c "import torch;print(torch.cuda.get_device_properties(0).uuid)"   # UUID of GPU 1
D:\Github\memory\mem0\litellm\test-smart-router.ps1   # which real model smart-router picks for a simple and a hard prompt
curl.exe -s "http://127.0.0.1:8095/search?q=test&format=json"   # SearXNG answers (JSON with "results")
```

LiteLLM's search tool (web search for the relay model), with the app's LiteLLM key:

```powershell
$k = "<LITELLM_API_KEY>"
Invoke-RestMethod http://localhost:4000/v1/search/web-search -Method Post -Headers @{Authorization="Bearer $k"} -ContentType application/json -Body '{"query":"meteo Montreal"}' | Select-Object -ExpandProperty results | Select-Object -First 3 title,url
```

More checks are in [../docs/docker-containers.md](../docs/docker-containers.md#checking-the-setup).
