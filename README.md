# Personal Assistant Voicechat

A Windows desktop app (.NET 10, WPF) that uses **Gemma 4's native audio understanding** to either transcribe what you say or answer your spoken question out loud. The app records the microphone, sends the audio to Gemma 4 through an OpenAI-compatible **[LiteLLM](https://github.com/BerriAI/litellm) proxy**, streams the result back, and reads answers aloud with [Voice Studio](https://github.com/debpalash/VoiceStudio).

Forked from [hanneshapke/gemma4-transcribe](https://github.com/hanneshapke/gemma4-transcribe), which ran the model locally with Hugging Face Transformers. This version moved inference behind LiteLLM, added a spoken Q&A mode, and was then ported from a Python web app (FastAPI + React) to a native desktop app (see [Breaking change](#breaking-change-the-http-api-is-gone)).

## Modes

| Mode | What you get |
| --- | --- |
| **Transcrire** (transcribe) | The words you said, streamed as they are decoded. An optional live preview updates every 5 s while you record. |
| **Répondre** (answer) | Your transcribed question ("Ta question"), then Gemma's answer, streamed, and read aloud by Voice Studio. |

The default prompts assume the speaker talks **French** and ask for answers in French. You can change them in `.env` (see below).

## How it works

```text
Microphone (WASAPI, communications device)
  └─► 16 kHz mono WAV, in memory
        └─► LiteLLM  /v1/chat/completions  (input_audio, stream=true)
              └─► Gemma 4 server with audio input (llama.cpp llama-server)

Answer text, chunk by chunk
  └─► Voice Studio  /v1/audio/speech  (streamed PCM)
        └─► one always-open WASAPI output, chunks scheduled back to back
```

In Répondre mode the app works in two steps: Gemma first transcribes the question, then answers the transcribed **text**. Gemma 4 E4B answers much more accurately from text than straight from the audio: in our tests, from the audio it gave a spider 5 legs and denied that octopuses have 3 hearts, and from the text it got both right. The cost is about 0.2 s more before the first word (0.35–0.65 s in total). With `ANSWER_FROM_TEXT=0`, the app answers straight from the audio instead, running the transcription in parallel.

**Relay mode** (option **Relais modèle avancé**, on by default) keeps Gemma's fast first word and lets a stronger model give the actual answer. Gemma is asked (`OPENER_PROMPT`) for only a short, generic spoken opening that reacts to the question without any fact, so it cannot get the answer wrong. `CONTINUE_MODEL` then receives the question and that opening and writes the answer, which streams after it while the opening is already being spoken. If Gemma runs on past `RELAY_MAX_WORDS` words, it is stopped at the next sentence end.

**Web search** (relay mode, `WEB_SEARCH_TOOL` set, option **Recherche web**), with your spoken confirmation: right after the question is transcribed, Gemma decides whether the answer needs current information (`SEARCH_DECIDE_PROMPT`, about 0.1–0.3 s) and writes a dated search query. If it does, Gemma's opening (`OPENER_SEARCH_PROMPT`) says it doesn't have this information at hand and asks whether to search the web, and the answer stops there (the card shows « 🔎 Recherche proposée : … »). Your next recording is the reply: « oui » (or « d'accord », « vas-y »…) says `SEARCH_ACCEPTED_TEXT` at once, runs the search through LiteLLM (SearXNG) and `CONTINUE_MODEL` answers the original question from the results; « non » says `SEARCH_DECLINED_TEXT` and stops; anything else is handled as a new question. Common short replies are recognised directly, others by Gemma (`SEARCH_REPLY_PROMPT`). The search tool is set up in LiteLLM's `config.yaml` (`search_tools:`, backed by [deploy/searxng/](deploy/searxng/)).

**Conversation** (option in Répondre mode, off by default and remembered): the assistant keeps the thread of the conversation, like ChatGPT, Gemini or Claude, so follow-ups such as « Et pourquoi ? » work. The latest turns that fit in `CONVERSATION_MAX_CHARS` go before the new question in Gemma's answer, the relay opener and continuation, and the answer after a confirmed search; Gemma's search decision also sees the last two turns, so « Et demain ? » after a weather question is searched correctly. History entries show their turn number (« Échange #7 · tour 3 »). **Nouvelle conversation** starts over; closing the app ends the conversation (it is kept in memory only). Stopped answers are not remembered.

**Speaker recognition** (option **Reconnaître les voix** in Répondre mode, on by default and remembered; needs at least one enrolled voice): the assistant recognises who is speaking and calls them by their first name. Each person enrols once in the settings panel, under **Voix reconnues** (**Ajouter une voix**): a first name and three short sentences read aloud (at least 2 s of speech each). A small speaker-embedding model (WeSpeaker ResNet34, about 25 MB, run by [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) on the CPU) turns each recording into a voice print; while Gemma transcribes the question, the app compares the recording with the enrolled voices (about 30 ms, in parallel; the answer never waits more than 50 ms for it). The best match is the speaker if its cosine similarity reaches `SPEAKER_THRESHOLD`; otherwise, or for a recording with less than `SPEAKER_MIN_AUDIO_MS` of speech (a « oui » that confirms a search), the question is answered as usual, without a name: recognition personalises, it never refuses anyone. The assistant says the name when it greets (the first answer of the session or of a conversation, and when the known speaker changes); otherwise it only knows it, for « Comment je m'appelle ? ». Voice prints are kept in one local file (`speakers.json` next to the preferences, or `SPEAKER_PROFILES_PATH`) with no audio, and are never sent anywhere. Download the model once with `.\deploy\speaker-model\download.ps1`. sherpa-onnx needs the Microsoft Visual C++ runtime.

## Controls

- **Enregistrer** (the round button): push to record, push again to send.
- **Arrêter** (or **Escape**), lit whenever something can be stopped: the voice goes quiet and the rest of the answer is not read, the answer being generated is dropped, a recording in progress is discarded (not sent), and hands-free listening stops. The mode selector is locked while something is running.
- **Mains libres (détection de la voix)**: the round button becomes **Écouter**. While listening, the microphone stays open; when you start speaking the voice stops and recording starts (including the 0.4 s before speech was detected), and after a 0.9 s pause what you said is sent and answered. The button is blue while waiting and green while speech is detected. Detection follows the background noise level and is stricter while the assistant talks. **With speakers, the assistant can hear itself and interrupt its own answer: use headphones.** The thresholds are the constants at the top of [VoiceActivityDetector.cs](src/PersonalAssistant.VoiceChat.Core/Audio/VoiceActivityDetector.cs). The **Voix → voix** latency counts from the real end of your speech, so it includes the 0.9 s pause.
- **Voix**: the Voice Studio voice (radio buttons with 3 or fewer, a list otherwise; ↻ reloads the list).
- **Découpage**: how the answer is cut for Voice Studio, which shapes the intonation over the whole text it receives:

| Option | Requests | Result |
| --- | --- | --- |
| **Phrase par phrase** (default) | The first clause, then one request per sentence | The earliest first sound; a cut at every sentence |
| **1re phrase + reste** | The first sentence, then the rest once the answer is complete | One cut; the first sound comes after the first sentence |
| **Tout d'un coup** | The whole answer once it is complete | No cut, the most natural; the first sound comes last |

- **Expressions (rires, soupirs…)**: asks Gemma for spoken-style French with Voice Studio sound tags (`[laughter]`, `[sigh]`…), which OmniVoice performs instead of reading. The tags are hidden on screen.
- **▸ Server Settings**: the active configuration (keys never shown), the live-preview toggle, the web search setting and **Voix reconnues**.

Every choice above is remembered in `%APPDATA%\PersonalAssistantVoiceChat\preferences.json`.

## Requirements

- Windows 10/11 x64
- To run a published build: the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) and the ASP.NET Core Runtime 10 (used by the [local control point](#local-control-point-for-an-ai-agent)); the installer bundles both. To build: the .NET 10 SDK.
- A LiteLLM proxy with a model that **accepts `input_audio`** content
- [Voice Studio](https://github.com/debpalash/VoiceStudio) for reading answers aloud
- Optional: a stronger model for relay mode (LM Studio), SearXNG + LiteLLM `search_tools` for web search, the speaker model for "Reconnaître les voix"

The backend behind LiteLLM must support audio input. **LM Studio does not**: it rejects any content other than `text` and `image_url`. One setup that works is llama.cpp's `llama-server` (CUDA image) serving `gemma-4-E4B-it` GGUF with its audio `mmproj` file, run with `--reasoning off`. You then register it in the LiteLLM `config.yaml`:

```yaml
model_list:
  - model_name: gemma-audio
    litellm_params:
      model: openai/gemma-4-e4b-it-audio      # the alias exposed by llama-server
      api_base: http://host.docker.internal:8091/v1
      api_key: "none"
      timeout: 300
    model_info:
      supports_audio_input: true
```

Everything needed to deploy the services (compose files for `gemma-audio`, Voice Studio, SearXNG and LiteLLM, `.env` templates, LM Studio settings) is in [deploy/](deploy/README.md). Which GPU each one uses, and why, is explained in [docs/docker-containers.md](docs/docker-containers.md).

## Build and run

```powershell
git clone https://github.com/GuillemefrancAdmin/personalassistant_voicechat.git
cd personalassistant_voicechat
copy .env.example .env                      # then fill in your LiteLLM and Voice Studio URLs and keys
.\deploy\speaker-model\download.ps1         # optional: speaker recognition
dotnet build -c Release
dotnet test
dotnet run --project src\PersonalAssistant.VoiceChat.App -c Release
```

The app reads `.env` from its own folder, or from the current folder when its folder has none (so `dotnet run` from the repo root uses the repo's `.env`). Settings are read once: restart the app after changing `.env`. An invalid setting is shown at startup, naming the variable.

**Publish** a single exe:

```powershell
dotnet publish src\PersonalAssistant.VoiceChat.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

Copy the contents of `src\PersonalAssistant.VoiceChat.App\bin\Release\net10.0-windows\win-x64\publish\` to any folder: the exe, plus `onnxruntime.dll` and `sherpa-onnx-c-api.dll`, which speaker recognition needs and which stay outside the single file. Put a `.env` next to them (and `models\speaker\` for speaker recognition). Without the DLLs or the model, the app still runs and answers, without names.

**Installer**: `.\installer\build-installer.ps1` builds a self-contained Inno Setup installer in `publish\installer\`. It carries this repo's `.env` **with its keys** (`-StripKeys` empties them), so keep it on your own machines; see the script header for the options.

**Logs**: `%LOCALAPPDATA%\PersonalAssistantVoiceChat\app.log` (startup, warm-up, model and Voice Studio errors).

### Startup warm-up

When the app starts (in Répondre mode with reading aloud), it loads every model once in the background so the first question isn't slow: the relay model, Gemma (text, then 0.5 s of silence as audio), the web search, one synthesis per voice offered, and the speaker model. Each step and its duration goes to `app.log`; a failed step is only logged. After the backends restart, run `.\deploy\warm-up.ps1` to do the same without the app (`deploy\start-all.ps1` runs it at the end, unless `-NoWarmUp`).

### Configuration (`.env`)

| Variable | Default | Purpose |
| --- | --- | --- |
| `LITELLM_BASE_URL` | `http://localaitools:4000/v1` | OpenAI-compatible LiteLLM endpoint |
| `LITELLM_API_KEY` | *(empty)* | LiteLLM virtual key |
| `LITELLM_MODEL` | `fast-local` | Model group with audio input, e.g. `gemma-audio` |
| `TRANSCRIBE_PROMPT` | French transcription prompt | Instruction sent with the audio to transcribe |
| `TRANSCRIBE_TEMPERATURE` | `0` | Temperature of transcription requests only; answers keep the server default. Empty = not sent. At llama.cpp's default (0.8), Gemma E4B sometimes carried out a spoken request instead of transcribing it |
| `ANSWER_FROM_TEXT` | `1` | Répondre mode: answer the transcribed question (`1`) or straight from the audio (`0`) |
| `ANSWER_TEXT_PROMPT` | French voice-assistant prompt | System prompt used to answer the transcribed question |
| `ANSWER_PROMPT` | French answer prompt | Instruction sent with the audio when answering straight from it (`ANSWER_FROM_TEXT=0`, or if the transcription fails) |
| `EXPRESSIVE_PROMPT` | French spoken-style prompt | Added when **Expressions** is on |
| `CONTINUE_MODEL` | `reasoning-local` | Relay mode: the stronger LiteLLM model that writes the actual answer. Empty = relay off |
| `CONTINUE_REASONING_EFFORT` | `low` | `reasoning_effort` sent to `CONTINUE_MODEL` (empty = not sent). Use `none` for `gemma-4-26b-a4b-it`, which otherwise thinks for seconds before answering |
| `CONTINUE_PROMPT` | Continuation prompt | Tells `CONTINUE_MODEL` to give the answer after the spoken opening, without repeating it or using lists |
| `OPENER_PROMPT` | Generic-opening prompt | Relay mode: asks Gemma for a short opening that introduces the subject without answering |
| `RELAY_MAX_WORDS` | `25` | Relay mode: Gemma is stopped at the first sentence end after this many words |
| `WEB_SEARCH_TOOL` | *(empty)* | Relay mode: name of the LiteLLM search tool (e.g. `web-search`). Empty = web search off |
| `WEB_SEARCH_MAX_RESULTS` | `5` | Results given to the model per search |
| `WEB_SEARCH_MAX_CALLS` | `2` | Searches allowed per answer |
| `WEB_SEARCH_PROMPT` | Search-results prompt | Added to the relay model's prompt, with today's date, when it answers from a confirmed search |
| `OPENER_SEARCH_PROMPT` | Search-confirmation opening | Says the information is not at hand and asks whether to search the web |
| `SEARCH_DECIDE_PROMPT` | Search-decision prompt | Gemma replies `NON` or a search query; `{date}` is replaced by today's date |
| `SEARCH_REPLY_PROMPT` | Reply-classification prompt | Gemma classifies a reply to the confirmation question as `OUI`, `NON` or `AUTRE` |
| `SEARCH_ACCEPTED_TEXT` | `D'accord, je lance la recherche.` | Said at once when you confirm the search |
| `SEARCH_DECLINED_TEXT` | `D'accord.` | Said when you decline the search |
| `CONVERSATION_MAX_CHARS` | `8000` | Conversation option: most characters of earlier questions and answers sent with each answer (latest whole turns first, about 2,500 tokens); `0` sends none |
| `SPEAKER_MODEL` | `models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx` | Speaker-embedding model (relative paths start at the folder holding `.env`). Voices enrolled with one model can't be used with another |
| `SPEAKER_PROFILES_PATH` | `speakers.json` next to the preferences | The enrolled voices (first names and voice prints, no audio). Files enrolled with the former web app load as is |
| `SPEAKER_THRESHOLD` | `0.5` | Lowest cosine similarity (0 to 1) at which a voice is taken for an enrolled one. Too low names the wrong person, too high loses the name |
| `SPEAKER_MIN_AUDIO_MS` | `1000` | Recordings with less speech than this are not identified |
| `SPEAKER_GREET_PROMPT` | Greeting prompt | Added to the system prompt when a known speaker is greeted; `{name}` is the first name |
| `SPEAKER_CONTEXT_PROMPT` | Name-as-context prompt | Added when the speaker is known but not greeted |
| `VOICE_STUDIO_URL` | `http://localaitools:3900` | Voice Studio server |
| `VOICE_STUDIO_API_KEY` | *(empty)* | The server's `OMNIVOICE_API_KEY`, if it sets one |
| `VOICE_STUDIO_MODEL` | `omnivoice` | `omnivoice` speaks French and uses cloned voices; `tts-1` uses whatever engine is active |
| `VOICE_STUDIO_VOICE` | `default` | Voice used until one is picked |
| `VOICE_STUDIO_VOICES` | *(empty)* | Voices offered (names or ids, comma-separated). Empty = every Voice Studio voice |
| `VOICE_STUDIO_LANGUAGE` | `fr` | Language of the spoken answers (ISO 639-1); empty lets Voice Studio guess |
| `VOICE_STUDIO_NUM_STEP` | *(empty)* | OmniVoice generation steps. Empty = Voice Studio's default (16) |
| `VOICE_STUDIO_SEED` | `42` | Seed sent with every chunk, so the sentences of an answer sound alike. Empty = random |
| `CONTROL_MCP_ENABLED` | off | `1` starts the [local control point](#local-control-point-for-an-ai-agent) for an AI agent |
| `CONTROL_MCP_PORT` | `8765` | Its port, on 127.0.0.1 only (1 to 65535) |
| `CONTROL_MCP_TOKEN` | *(empty)* | Bearer token every control request must carry; required when enabled |

`.env` is git-ignored. Never commit your keys. `FFMPEG_BIN` and the `SERVER_*` settings of the former web app are no longer used.

## Local control point for an AI agent

With `CONTROL_MCP_ENABLED=1`, the app runs a [Model Context Protocol](https://modelcontextprotocol.io) server at `http://127.0.0.1:8765/mcp` (Streamable HTTP), so an AI agent on this PC, such as Claude Code, can drive it in real time: ask questions without speaking, send recordings, change options and follow answers as they stream. It is how the voice scenarios (web search confirmation, interruption, Découpage) can be tested without someone at the microphone. Off by default; with it off, no port is opened.

```dotenv
CONTROL_MCP_ENABLED=1
CONTROL_MCP_PORT=8765
CONTROL_MCP_TOKEN=<a long random string>
```

Restart the app; the settings panel shows « Contrôle IA : http://127.0.0.1:8765/mcp », or why it could not start (for example, port already in use). Then register it with the agent, for example Claude Code:

```powershell
claude mcp add --transport http personalassistant http://127.0.0.1:8765/mcp --header "Authorization: Bearer <token>"
```

| Tool | What it does |
| --- | --- |
| `get_state` | Mode, options, voice and voices offered, hands-free state (off / listening / speech), whether an answer is being generated or spoken, the pending search, conversation turns, last error |
| `set_options` | Change any option of the window (mode, reading aloud, relay, web search, conversation, speaker recognition, expressions, Découpage, voice, live preview, hands-free) and start or stop listening. Remembered like a click; refused with the option's name when invalid, and refused while busy for the mode, as in the window |
| `ask_text` | Ask a question as text (Répondre mode): answered like a spoken one (relay, web search and « oui » / « non », conversation, reading aloud, history), without transcription. `wait=true` returns the answer and its stats |
| `ask_audio` | Send a WAV (PCM 16-bit or float 32-bit, mono or stereo, 16 kHz or more, at most 60 s) by path or base64. `as=recording`: processed like push-to-record. `as=microphone`: played in real time into the voice detection in place of the microphone (listening must be on), to test speech start, barge-in and dropped bursts; the real microphone is ignored meanwhile |
| `stop` | Same as Arrêter / Escape |
| `new_conversation` | Same as « Nouvelle conversation » |
| `get_history` | History entries with question, answer, searches, turn, speaker and stats; questions from the control point are marked « via contrôle IA » |
| `get_events` | Live events after a sequence number (question, answer text, searches, speaker, completed, voice started and stopped, listening state, speech started, confirmed, ended and dropped, errors), with an optional wait of up to 30 s |

**Security.** The server listens on 127.0.0.1 only: nothing on the LAN or tailnet can reach it. Every request needs the token (HTTP 401 otherwise). Any process on this PC that knows the token can make the app speak, listen and send questions to the models, so keep the token private. Keys from `.env` are never returned. Every call is written to `app.log`.

## Stats

Each message shows its timings as chips, grouped; hover a chip for its definition (in French).

| Group | Chips |
| --- | --- |
| **Entrée** | Recording length, resampling to 16 kHz |
| **STT** | Transcription: first token, total |
| **Voix** | Who spoke (or « inconnue »), score, time; « trop court » or « indisponible » with the reason |
| **LLM** | Answer: first token, generation time |
| **Relais** | Stronger model: first token, duration; proposed search, decision time, search errors |
| **Tokens** | Prompt and completion tokens, decoding speed, processing and total time |
| **TTS** | Voice, chunks, mean and first synthesis time, audio generated, real-time factor, waits between chunks |
| **Latence** | **Voix → voix** (end of speech → first sound) and **1er texte** (end of speech → first word shown) |

## Breaking change: the HTTP API is gone

Up to the port, this was a Python web app: `server.py` (FastAPI) served a React page and the endpoints `POST /transcribe`, `POST /speak`, `GET /voices` and `/speakers`. They no longer exist; nothing listens on port 8080. Anything that called them (another device's browser, scripts) must use the desktop app instead. The Python code is in the git history before the cut-over. If you installed the web server as a Windows service, remove it from an administrator PowerShell with `.\deploy\server-service\uninstall.ps1`.

## Project structure

```text
├── src/
│   ├── PersonalAssistant.VoiceChat.Core/   # Settings, LiteLLM and Voice Studio clients, answer pipeline,
│   │                                       # web search, conversation, speakers, audio DSP and VAD (no UI)
│   └── PersonalAssistant.VoiceChat.App/    # WPF: window, view models, WASAPI capture and playback
├── tests/PersonalAssistant.VoiceChat.Core.Tests/   # xUnit tests for Core
├── installer/                     # Inno Setup installer
├── deploy/                        # Services: gemma-audio, voicestudio, litellm, searxng, lm-studio, speaker model
├── docs/docker-containers.md      # GPU placement, VRAM budget, checks, troubleshooting
├── openspec/                      # Change proposals and specs
└── .env.example                   # Configuration template
```

## Known limitations

- Without the **Conversation** option each question is answered on its own; with it, there is one conversation per session, kept in memory only, and old turns beyond `CONVERSATION_MAX_CHARS` are dropped, not summarized.
- Hands-free mode with speakers can pick up the assistant's own voice; use headphones.
- The spoken language and accent depend on the Voice Studio voice you pick.
- Windows only (WPF, WASAPI).
- llama.cpp flags its Gemma 4 audio support as experimental, so quality can vary.

## License

Apache 2.0. See [LICENSE](LICENSE). Original work by Hannes Hapke.
