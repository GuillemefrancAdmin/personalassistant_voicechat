# Install, build and configure

What the app needs, how to build and run it, and every `.env` setting. Back to the [README](../README.md).

## Requirements

- Windows 10/11 x64
- To run a published build: the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) and the ASP.NET Core Runtime 10 (used by the [local control point](architecture.md#local-control-point-for-an-ai-agent)); the installer bundles both. To build: the .NET 10 SDK.
- A LiteLLM proxy with a model that **accepts `input_audio`** content
- [Voice Studio](https://github.com/debpalash/VoiceStudio) for reading answers aloud
- Optional: a stronger model for relay mode (LM Studio), SearXNG + LiteLLM `search_tools` for web search, the command model for "Commandes vocales" (`deploy\command-model\download.ps1`), the speaker model for "Reconnaître les voix"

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

Everything needed to deploy the services (compose files for `gemma-audio`, Voice Studio, SearXNG and LiteLLM, `.env` templates, LM Studio settings) is in [deploy/](../deploy/README.md). Which GPU each one uses, and why, is explained in [docs/docker-containers.md](docker-containers.md).

## Build and run

```powershell
git clone https://github.com/GuillemefrancAdmin/personalassistant_voicechat.git
cd personalassistant_voicechat
copy .env.example .env                      # then fill in your LiteLLM and Voice Studio URLs and keys
.\deploy\speaker-model\download.ps1         # optional: speaker recognition
.\deploy\command-model\download.ps1         # optional: voice commands without Gemma (about 41 MB)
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

**Installer**: `.\installer\build-installer.ps1` builds a self-contained Inno Setup installer in `publish\installer\`. It includes a credential-free starter configuration, never the publisher's `.env`. The old `-StripKeys`, `-ServerHost` and `-KeepServerHost` options no longer alter the configuration; set addresses and credentials on each client instead. The installer bundles the downloaded Vosk and speaker models; the build stops if either is missing (`-OptionalModels` builds without them).

**First client setup**: After a fresh install, edit the app's `.env` using the Start menu's **Edit settings** shortcut. Set `LITELLM_BASE_URL` to the server address reachable from that client, `LITELLM_API_KEY` to its key, and `GITHUB_UPDATE_TOKEN` to that client's own fine-grained GitHub token with access to this repository and **Contents: read-only**. Never share the token in a release or commit it. Restart the app after editing. Updates and reinstalls preserve the client's `.env` and saved settings. If an older installer replaced `.env`, inspect `.env.previous` locally and restore the needed settings before restarting; do not upload either file.

**Publishing a version (updates)**:

1. Change `<Version>` in `Directory.Build.props` to a new version.
2. Commit the intended changes on `main` and push `main` to `origin` (never commit `.env`).
3. With Inno Setup 6 installed and `gh` authenticated with repository write access, run:

   ```powershell
   .\installer\publish-release.ps1
   ```

The command builds the installer and publishes the private GitHub Release `v<version>` with `PersonalAssistantVoiceChat-Setup-<version>.exe` and its `.sha256` file. It refuses a dirty tree, an unpushed `main`, or an existing tag or release. If publication fails partway, inspect the tag and release on GitHub and resolve the partial publication before retrying; do not overwrite an existing version.

Installed clients with a valid token and « Vérifier les mises à jour » enabled check after one minute and then every `UPDATE_CHECK_HOURS` hours (six by default), download and verify the checksum, and offer « Version x.y.z prête — Mettre à jour ». To check immediately, open **Outils › Vérifier les mises à jour** or **Réglages › Mises à jour › Vérifier maintenant**; either works even when automatic checks are off. Outils shows the progress and result, including a missing or refused token. Installation requires the user's approval. Give each client its own revocable read-only `GITHUB_UPDATE_TOKEN` and restart after changing it. A client without a working updater or token needs an authenticated manual download and install once before it can receive updates this way.

**Logs**: `%LOCALAPPDATA%\PersonalAssistantVoiceChat\app.log` (startup, warm-up, model and Voice Studio errors).

### Mise en route

On the first start on a computer (no preferences file yet; an existing install never sees it by itself), « Mise en route » opens over the main window: **Micro** (the capture devices, a live level meter, « Le micro fonctionne. » once it hears you, and how to allow the microphone with « Ouvrir les paramètres du micro » and « Réessayer » when nothing arrives), **Serveur** (the checks as four plain lines, Modèle de réponse, Transcription, Voix and Recherche web, each ✓, ✗ with what to do, or —, with « Relancer » and « Ouvrir Outils › Serveur »), **Voix** (the assistant's voice, as in Assistant › Voix, with « Écouter un exemple »), **Google** (only when notebooks are configured: whether NotebookLM is signed in, and « Se connecter à Google ») and **Terminé**. Every step has « Suivant » and « Passer », and « Précédent » after the first. « Terminer » or closing it ends it for good; the greeting and the relances wait until then. **Outils › Mise en route** opens it again on its first step.

### Startup warm-up

When the app starts (in Répondre mode with reading aloud), it loads every model once in the background so the first question isn't slow: the relay model, Gemma (text, then 0.5 s of silence as audio), Whisper, the web search, one synthesis per voice offered, and the speaker model. Each step and its duration goes to `app.log`; a failed step is only logged. After the backends restart, run `.\deploy\warm-up.ps1` to do the same without the app (`deploy\start-all.ps1` runs it at the end, unless `-NoWarmUp`).

### Check everything the app needs

**Vérifications** (Outils) answers, in one click, whether everything the app needs is present and reachable — the same checks startup already runs in the background, asked again on demand. A banner at the top gives the verdict at a glance: green « Tout fonctionne », amber when something failed but the assistant can still listen and answer, red when it cannot, blue while a run is going. Under it, counters (✓ working, ✕ failed, – not configured) and one card per check, failures first with their reason in red; hovering a card says what the check tests and what to do when it fails (`help` in `run_checks`). The checks:

| Line | What it needs | When it says « non configuré » |
| --- | --- | --- |
| Réglages | a valid `.env` (a bad value names the variable) | never |
| Modèle de relais | `CONTINUE_MODEL` answering on its server | `CONTINUE_MODEL` empty |
| Réponses (Gemma) | `LITELLM_BASE_URL` + `LITELLM_MODEL`, text only | never |
| Transcription Gemma | the same, accepting an audio part | never |
| Transcription Whisper | Whisper through LiteLLM, or `WHISPER_URL` when set (a recording of silence is sent) | `LITELLM_BASE_URL` invalid |
| Reconnaissance des voix / (fichier) | the ONNX model at `SPEAKER_MODEL`, and its profile file | « Reconnaître les voix » off |
| Commandes vocales (fichier) | the Vosk folder at `COMMAND_MODEL` (it must contain `am\`) | « Commandes vocales » off |
| Recherche web | `WEB_SEARCH_TOOL` on the LiteLLM proxy | `WEB_SEARCH_TOOL` empty |
| Voix (Voice Studio) | Voice Studio, one synthesis per voice (startup: every voice offered; on demand: the one in use) | `LITELLM_BASE_URL` empty |
| Point de contrôle | the control port answering (see below) | `CONTROL_MCP_ENABLED` off |

A line is red when it failed, and says why: a missing file names the path looked for, an unset variable names the variable. The last line counts what is ok, failed or not configured, and says whether the app can transcribe and answer — which answers « does my app work at all ». A run never stops a question in progress, takes a few seconds, and clicking again while one is going joins it instead of starting a second. Startup's result is kept: opening the view right after a failed start shows what startup found, with its date.

### Read and share the log

**Journal** (Outils) shows `%LOCALAPPDATA%\PersonalAssistantVoiceChat\app.log` inside the window: the path in the header, the most recent 500 lines newest first, and how many older lines are hidden. Lines the app wrote as failures are red (`failed (`, `send failed`, `unreachable`, `Whisper:`, `HTTP 4xx/5xx`, `modèle introuvable`, `Exception`, `erreur`). **Rafraîchir** reads the file again without leaving the view, so a problem still going can be followed.

**Copier** puts the log on the clipboard as plain text, ready to paste into another AI chat: the newest lines first, capped at 200 ko, with a first line saying how many lines were kept. **Key values never appear in it**: every value of `*_API_KEY` and `CONTROL_MCP_TOKEN` is replaced by `…`, as is any `NOM_API_KEY=…` written in the log — so what you paste can be shared safely. The same text, with the same hiding, comes back from `get_log`.

### When something goes wrong

An unexpected error writes a **crash report** next to the log (`crash-yyyyMMdd-HHmmss.txt`): version, Windows, where it came from, the exception and the last 50 log lines, with keys and tokens removed (the same hiding as Copier, plus `Bearer` tokens and `sk-`/`ghp_` style keys). Then:

- **An error the app survives** (in the window) opens « Un problème est survenu »: what happened in plain French, the report under « Détails », and **Copier le rapport**, **Ouvrir le journal** (Outils › Journal on the report), **Redémarrer** and **Continuer**. If the same error comes back more than three times in ten seconds, the app stops instead of looping.
- **An error the app does not survive** ends it; at the next start a banner « L'application s'est fermée de façon inattendue » offers **Voir le rapport** or **Ignorer**, once per report.
- **An error in a background task** only writes the report.

### Project folders

**Dossier racine des projets** is a remembered application preference, not a `.env` variable. Choose an existing absolute folder in Réglages; it starts unset and changing it does not move existing projects. An agent can set or unset the same preference with `set_options projects_root`; see [Project folders](features.md#project-folders) for transcript storage, retention and recovery.

### Configuration (`.env`)

| Variable | Default | Purpose |
| --- | --- | --- |
| `LITELLM_BASE_URL` | `http://localaitools:4000/v1` | OpenAI-compatible LiteLLM endpoint |
| `LITELLM_API_KEY` | *(empty)* | LiteLLM virtual key |
| `LITELLM_MODEL` | `fast-local` | Model group with audio input, e.g. `gemma-audio` |
| `TRANSCRIBE_PROMPT` | French transcription prompt | Instruction sent with the audio to transcribe |
| `TRANSCRIBE_TEMPERATURE` | `0` | Temperature of transcription requests only; answers keep the server default. Empty = not sent. At llama.cpp's default (0.8), Gemma E4B sometimes carried out a spoken request instead of transcribing it |
| `WHISPER_URL` | *(empty)* | « Transcription Whisper » goes through the LiteLLM proxy (`LITELLM_BASE_URL`) when empty: LiteLLM's `whisper` model forwards to faster-whisper (speaches, see [deploy/whisper](../deploy/whisper/docker-compose.yml)). Set it only for another `/audio/transcriptions` server (in `.env`; not shown in **Serveur**). With the option on, Whisper writes the transcript in Transcrire and the question in Répondre; Gemma still answers. For Gemma to transcribe, choose Transcription: Gemma |
| `WHISPER_API_KEY` | *(empty)* | Bearer token for `WHISPER_URL`. Empty: the `LITELLM_API_KEY` when Whisper goes through LiteLLM, otherwise none |
| `WHISPER_MODEL` | `whisper` | LiteLLM model group. Behind it, large-v3-turbo in int8 takes about 0.6 s per spoken question on an RTX 5060 Ti, against 1.9 s for large-v3, with nearly the same accuracy |
| `WHISPER_LANGUAGE` | `fr` | Spoken language given to Whisper (empty = detected) |
| `VAD_MIN_VOICE_DB` | `-42` | Hands-free: a recording is sent only if it spends 250 ms at this level (dBFS) or louder; fainter ones (a breath, a click, a distant noise) are dropped, because Gemma makes up a sentence for them. Lower it (e.g. `-48`) for a microphone without gain control where your voice stays faint; `app.log` shows `vad: too quiet, dropped` for each one, and the last one is saved as `last-dropped.wav` |
| `ANSWER_FROM_TEXT` | `1` | Répondre mode: answer the transcribed question (`1`) or straight from the audio (`0`) |
| `ANSWER_TEXT_PROMPT` | French voice-assistant prompt | System prompt used to answer the transcribed question |
| `ANSWER_PROMPT` | French answer prompt | Instruction sent with the audio when answering straight from it (`ANSWER_FROM_TEXT=0`, or if the transcription fails) |
| `EXPRESSIVE_PROMPT` | French spoken-style prompt | Added when **Expressions** is on |
| `CONTINUE_MODEL` | `reasoning-local` | Relay mode: the stronger LiteLLM model that writes the actual answer. Empty = relay off |
| `CONTINUE_REASONING_EFFORT` | `low` | `reasoning_effort` sent to `CONTINUE_MODEL` (empty = not sent). Use `none` for `gemma-4-26b-a4b-it`, which otherwise thinks for seconds before answering |
| `CONTINUE_PROMPT` | Continuation prompt | Tells `CONTINUE_MODEL` to give the answer after the spoken opening, without repeating it or using lists |
| `OPENER_PROMPT` | First-sentence prompt | Relay mode: asks Gemma for the real first sentence of the answer (at most 15 words, simple and certainly true, never a question), or a lead-in with no fact for a name it is not sure of; only its first sentence is spoken |
| `RELAY_MAX_WORDS` | `25` | Relay mode, search confirmation: Gemma is stopped at the first sentence end after this many words (the plain opening stops at its first sentence end) |
| `EARLY_TRANSCRIPT_AFTER_MS` | `150` | Hands-free with Whisper: transcribe the recording so far once a pause lasts this many ms, so the transcript is ready when the pause ends and its ending can extend the pause; `0` = off. Whisper answers in about 0.5–0.6 s, so much later than this and a thinking pause can no longer be recognised in time |
| `TURN_CONTINUES_PAUSE_MS` | `1500` | Hands-free: the pause (ms) used when the early transcript ends on a word that announces more (« et », « parce que », « euh »…) |
| `ECHO_MARGIN_DB` | `10` | Hands-free, while the assistant speaks: speech must start this many dB above the echo its own voice is expected to make at the microphone (learned after about 2 s of speaking; `get_state` reports `echoGainDb`). `0` = only the fixed margin above the noise floor |
| `RELAY_FAST_MS` | `1500` | Réactivité Équilibré: once the relay model's first token comes within this many ms (median of its last 3 answers), the continuation waits for the opening instead of being opened early; `0` = always open it early |
| `WEB_SEARCH_TOOL` | *(empty)* | Relay mode: name of the LiteLLM search tool (e.g. `web-search`). Empty = web search off |
| `WEB_SEARCH_MAX_RESULTS` | `5` | Results given to the model per search |
| `WEB_SEARCH_MAX_CALLS` | `2` | Searches allowed per answer |
| `WEB_SEARCH_PROMPT` | Search-results prompt | Added to the relay model's prompt, with today's date, when it answers from a confirmed search: only facts found in the results, and says plainly what they don't contain (showtimes, prices…) |
| `OPENER_SEARCH_PROMPT` | Search-confirmation opening | Says the information is not at hand and asks whether to search the web |
| `SEARCH_DECIDE_PROMPT` | Search-decision prompt | Gemma replies `NON` or a search query (current information, or a specific product, brand, local business, place or person; never for a remark); `{date}` is replaced by today's date |
| `ASSISTANT_NAME` | `Georges` | The computer's assistant first name: said in the greeting at launch and given to the models for the guest and for a person who chose none (**Serveur**; each person's own is in the **Assistant** view) |
| `ASSISTANT_SEX` | `homme` | The computer's assistant sex, `homme` or `femme`, for French agreement (**Serveur**) |
| `ASSISTANT_CHARACTER_PROMPT` | warm, calm, curious, light humour | The computer's assistant character, added to every answer prompt (`{nom}` = the assistant's name); empty: none (**Serveur**) |
| `ASSISTANT_TUTOIEMENT` | `true` | The computer's choice: the answers say « tu » to the user; `false`: « vous » (**Serveur**) |
| `ASSISTANT_SEX_PROMPT` | Assistant-sex prompt | Tells the models the assistant's sex so it agrees in French (`{genre}` = « un homme » / « une femme », `{accord}` = « masculin » / « féminin »); empty: none |
| `SPEAKER_SEX_PROMPT` | Speaker-sex prompt | Tells the models the speaker's sex when it is known (`{name}`, `{genre}`, `{accord}`); empty: none |
| `SPEAKER_ABOUT_PROMPT` | Speaker-card prompt | Gives the models the speaker's **À propos** card, at most 600 characters (`{name}`, `{about}`); empty: not given |
| `SPEAKER_SINCE_PROMPT` | Service-date prompt | Tells the models since when the assistant has been at the speaker's service (`{name}`, `{date}`, `{duree}`); empty: not said |
| `STARTUP_GREETING_TEXT` | six phrases | What the assistant says at launch: several phrases separated by `|` (one is chosen, never the same twice in a row); `{bonjour}` becomes « Bonjour » or « Bonsoir », `{nom}` the assistant's name. Editable in the **Serveur** view (applies at the next start) |
| `WELCOME_TEXT` | five phrases | What the assistant says when it recognises a voice, before that person's answer (once, until another person speaks or the app restarts): phrases separated by `|`, `{prenom}` the person's first name, `{bonjour}` and `{nom}` as above |
| `ONBOARDING_ABOUT_QUESTIONS` | four questions | The questions of the onboarding's about-you step, `topic=question` separated by `\|` (a question alone is its own topic); empty: the built-in ones, in « tu » or « vous » (**Assistant** view) |
| `ONBOARDING_CHARACTER_PROMPT` | Character-writing prompt | Asks Gemma to write the assistant's character from the person's own words in the onboarding (`Your character: …`); empty: their words are used as they are (**Assistant** view) |
| `REGISTRATION_REPLY_PROMPT` | Registration reply prompt | Gemma classifies a spoken reply during voice registration as `OUI`, `NON`, `JAMAIS` (do not ask again), `ANNULER` or `AUTRE` (a question or anything else) |
| `REGISTRATION_NAME_PROMPT` | Registration name prompt | Gemma finds the first name in what the person said when it is not plain (« je m'appelle Marie »); `AUCUN` when none |
| `SEARCH_REPLY_PROMPT` | Reply-classification prompt | Gemma classifies a reply to the confirmation question as `OUI`, `NON` (only a clear refusal) or `AUTRE` (a question, a request, or unsure) |
| `SEARCH_ACCEPTED_TEXT` | `D'accord, je lance la recherche.` | Said at once when you confirm the search |
| `SEARCH_DECLINED_TEXT` | `D'accord.` | Said when you decline the search |
| `SEARCH_AUTO_TEXT` | `Je regarde sur le web.` | Said instead of Gemma's opener when **Recherche automatique** runs a search without asking |
| `BROWSER_CHANNEL` | `msedge` | Browser used for **Lire les pages web**: `msedge` (Microsoft Edge) or `chrome`, as installed on the PC |
| `BROWSE_INITIAL_PAGES` | `2` | Result pages (from different sites) opened after a confirmed search |
| `BROWSE_MAX_PAGES` | `4` | Most pages opened for one answer, followed links included (`0` turns browsing off) |
| `BROWSE_PAGE_TIMEOUT_MS` | `8000` | Longest wait for one page |
| `BROWSE_TOTAL_TIMEOUT_MS` | `20000` | Longest browsing for one answer; the answer is then made from what was read |
| `BROWSE_MAX_CHARS` | `6000` | Most characters of one page's text given to the model |
| `BROWSE_SCREENSHOTS` | `1` | Give the relay model screenshots of the last two pages read |
| `BROWSE_WAIT_TEXT` | `Je consulte la page…` | Said once when browsing takes more than 3 s |
| `BROWSE_OPEN_TEXT` | `Je vais voir sur ce site.` | Said when you name a site, before it is opened |
| `CONVERSATION_MAX_CHARS` | `8000` | Conversation option: most characters of earlier questions and answers sent with each answer (latest whole turns first, about 2,500 tokens); `0` sends none |
| `COMMAND_MODEL` | `models\commands\vosk-model-small-fr-0.22` | Vosk French model folder for **Commandes vocales** (relative paths start at the folder holding `.env`); missing, commands work from Gemma's transcript only |
| `SPEAKER_MODEL` | `models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx` | Speaker-embedding model (relative paths start at the folder holding `.env`). Voices enrolled with one model can't be used with another |
| `SPEAKER_PROFILES_PATH` | `speakers.json` next to the preferences | The enrolled voices (first names and voice prints, no audio). Files enrolled with the former web app load as is |
| `SPEAKER_THRESHOLD` | `0.5` | Lowest cosine similarity (0 to 1) at which a voice is taken for an enrolled one. Too low names the wrong person, too high loses the name |
| `SPEAKER_MIN_AUDIO_MS` | `1000` | Recordings with less speech than this are not identified |
| `SPEAKER_GREET_PROMPT` | Greeting prompt | Added to the system prompt when a known speaker is greeted; `{name}` is the first name |
| `ASSISTANT_IDENTITY_PROMPT` | Assistant-name prompt | Added to every answer prompt so the models know their name (`{nom}` = `ASSISTANT_NAME`); empty: none |
| `NUDGE_STARTUP_SECONDS` | `60` | First relance after launch, and between the launch ones, while nobody has spoken (at least 5; **Assistant** view) |
| `NUDGE_STARTUP_COUNT` | `3` | Relances at launch (0: none) |
| `NUDGE_SILENCE_MINUTES` | `10` | Minutes without speech or answer before a relance, and between the next ones (at least 1) |
| `NUDGE_SILENCE_COUNT` | `2` | Relances in a row after a silence (0: none) |
| `NUDGE_PROMPT` | Relance prompt | Asks the relay model for one friendly question from the user's facts (`{nom}` = `ASSISTANT_NAME`; it answers NONE when it has nothing) |
| `NUDGE_FALLBACK_TEXT` | six invitations | General invitations when the memory has nothing (separated by `|`; never the same twice in a row; « vous » version with **Tutoyer** off) |
| `ABOUT_USER_PROMPT` | Memory-answer prompt | Added to every answer prompt when the question is about the user (« Qu'est-ce que tu sais de moi ? », « Comment s'appelle ma fille ? »): answer from the memories given by the proxy, say it does not know yet when none holds the answer, never invent; empty: none |
| `SPEAKER_CONTEXT_PROMPT` | Name-as-context prompt | Added when the speaker is known but not greeted |
| `VOICE_STUDIO_VOICES_URL` | *(empty)* | Where the voice list is read from. Empty: the LiteLLM proxy (`GET /v1/audio/voices` at the root of `LITELLM_BASE_URL`, with `LITELLM_API_KEY`), served by its `voicestudio_params_callback.py`; the key needs that route in its `allowed_routes`. Set it only to read the list from Voice Studio itself (e.g. `http://localaitools:3900`), in `.env`: not shown in **Serveur**. Speech always goes through `LITELLM_BASE_URL`. `set_options voices_url` changes it |
| `VOICE_STUDIO_MODEL` | `voicestudio-tts` | The proxy's name for speech; LiteLLM rejects any other. The engine (OmniVoice, …) is chosen on the server (`POST /engines/select`), not here. `VOICE_STUDIO_URL` and `VOICE_STUDIO_API_KEY` are no longer read |
| `VOICE_STUDIO_VOICE` | `default` | Voice used until one is picked |
| `VOICE_STUDIO_VOICES` | *(empty)* | Voices offered (names or ids, comma-separated). Empty = every Voice Studio voice |
| `VOICE_STUDIO_LANGUAGE` | `fr` | Language of the spoken answers (ISO 639-1); empty lets Voice Studio guess |
| `VOICE_STUDIO_NUM_STEP` | *(empty)* | OmniVoice generation steps. Empty = Voice Studio's default (16) |
| `VOICE_STUDIO_SEED` | `42` | Seed sent with every chunk, so the sentences of an answer sound alike. Empty = random |
| `CONTROL_MCP_ENABLED` | off | `1` starts the [local control point](architecture.md#local-control-point-for-an-ai-agent) for an AI agent |
| `CONTROL_MCP_PORT` | `8765` | Its port, on 127.0.0.1 only (1 to 65535) |
| `CONTROL_MCP_TOKEN` | *(empty)* | Bearer token every control request must carry; required when enabled |

`.env` is git-ignored. Never commit your keys. `FFMPEG_BIN` and the `SERVER_*` settings of the former web app are no longer used.
