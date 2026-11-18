# LM Studio (relay model)

Relay mode's stronger model runs in LM Studio on the Windows host, not in Docker. LiteLLM reaches it as `reasoning-local` (see [../litellm/config.yaml](../litellm/config.yaml)).

## Model

- **`gemma-4-26b-a4b-it`**, Q4_K_M (`lmstudio-community`), about 16–17 GB of weights.
- Serve it with the **local server on port 1234** (Developer tab → Start server). Turn on **"Serve on local network"** so Docker containers can reach it through `host.docker.internal`.
- Model identifier: `gemma-4-26b-a4b-it`. This is the name LiteLLM asks for.

## Load settings

| Setting | Value | Why |
| --- | --- | --- |
| Context length | **16k–32k** (120064 still works) | The default 262k reserves a lot of VRAM for the KV cache. This is the first thing to cut when a GPU is full. |
| GPU offload | All layers | |
| GPU split | Mostly GPU 0, the rest on GPU 1 (for example 90/10) | GPU 1 must keep about 3 GB free for OmniVoice |
| Offload MoE experts to CPU | A few layers, only if VRAM runs out | Only about 4B parameters are active per token, so it stays fast |
| KV cache | Q8 (optional) | Halves the KV cache size |

## Thinking

Gemma 4 26B thinks for 4–9 s before its first word unless the request carries `reasoning_effort: "none"`. LM Studio ignores `low` and `enable_thinking=false` for this model. Set this in the app's `.env`:

```dotenv
CONTINUE_MODEL=reasoning-local
CONTINUE_REASONING_EFFORT=none
```
