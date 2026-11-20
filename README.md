# Personal Assistant Voicechat

A small web app that uses **Gemma 4's native audio understanding** to either transcribe what you say or answer your spoken question. A browser recorder sends audio to a FastAPI backend, which forwards it to Gemma 4 through an OpenAI-compatible **[LiteLLM](https://github.com/BerriAI/litellm) proxy** and streams the result back.

Forked from [hanneshapke/gemma4-transcribe](https://github.com/hanneshapke/gemma4-transcribe), which ran the model locally with Hugging Face Transformers. This version moves inference behind LiteLLM and adds a spoken Q&A mode.

## Modes

| Mode | What you get |
| --- | --- |
| **Transcrire** (transcribe) | The words you said, streamed as they are decoded. An optional live preview updates every few seconds while you record. |
| **Répondre** (answer) | Your transcribed question, then Gemma's answer, streamed. The answer can be read aloud with [Voice Studio](https://github.com/debpalash/VoiceStudio). |

The default prompts assume the speaker talks **French** and ask for answers in French. You can change them in `.env` (see below).

## Speech-to-text

Gemma 4 always turns your voice into text, in push-to-talk and hands-free mode alike. The recording is uploaded when you stop (or when you pause in hands-free mode), and Gemma 4 transcribes the whole clip through LiteLLM (`POST /transcribe`). The text is ready about 0.4 s after you stop for a short question, more for long ones.

## How it works

```text
Browser (MediaRecorder, webm)
  └─► FastAPI  POST /transcribe
        ├─ ffmpeg: webm → 16 kHz mono WAV
        └─► LiteLLM  /v1/chat/completions  (input_audio, stream=true)
              └─► Gemma 4 server with audio input (e.g. llama.cpp llama-server)

Browser (answer read aloud, chunk by chunk, gapless Web Audio playback)
  └─► FastAPI  POST /speak
        └─► Voice Studio  /v1/audio/speech  (wav)
```

In answer mode the server works in two steps: Gemma first transcribes the question, then answers the transcribed **text**. Gemma 4 E4B answers much more accurately from text than straight from the audio: in our tests, from the audio it gave a spider 5 legs and denied that octopuses have 3 hearts, and from the text it got both right. The cost is about 0.2 s more before the first word (0.35–0.65 s in total). The question is sent to the browser first, then the answer tokens follow. With `ANSWER_FROM_TEXT=0`, the server answers straight from the audio instead, running the transcription in parallel.

**Relay mode** (the UI's **Relais modèle avancé** option, on by default; form field `relay=true`) keeps Gemma's fast first word and lets a stronger model give the actual answer. Gemma is asked (`OPENER_PROMPT`) for only a short, generic spoken opening: one or two sentences that react to the question and introduce its subject without any fact, so it cannot get the answer wrong. `CONTINUE_MODEL` (`gpt-oss-20b` by default) then receives the question and that opening and writes the answer, which streams after it while the opening is already being spoken. Its first token arrives 1.1–2.4 s after the opening, well before the opening finishes playing (6–10 s). If Gemma runs on past `RELAY_MAX_WORDS` words, it is stopped at the next sentence end (stats `opener_cut`).

**Web search in relay mode** (`WEB_SEARCH_TOOL` set, UI option **Recherche web**), with the user's spoken confirmation: right after the question is transcribed, Gemma decides whether the answer needs current information (`SEARCH_DECIDE_PROMPT`, about 0.1–0.3 s; Gemma is already loaded, so this costs no switch to the relay model) and writes a dated search query. If it does, Gemma's opening (`OPENER_SEARCH_PROMPT`) says it doesn't have this information at hand and asks whether to search the web, and the answer stops there (`event: confirm`). The user's next recording is the reply: « oui » (or « d'accord », « vas-y »…) says `SEARCH_ACCEPTED_TEXT` at once, runs the search through LiteLLM (SearXNG) and `CONTINUE_MODEL` answers the original question from the results; « non » says `SEARCH_DECLINED_TEXT` and stops; anything else is handled as a new question. Common short replies are recognised directly, others by Gemma (`SEARCH_REPLY_PROMPT`). A question that needs no search gets the usual opening and answer, without any tool.

**Conversation** (UI option in Répondre mode, off by default and remembered): the assistant keeps the thread of the conversation, like ChatGPT, Gemini or Claude, so follow-ups such as « Et pourquoi ? » work. The page keeps the questions and answers of the conversation in memory and sends them with each recording (form field `history`); the server puts the latest ones that fit in `CONVERSATION_MAX_CHARS` before the new question, in Gemma's answer, the relay opener and continuation, and the answer after a confirmed search. Gemma's search decision also sees the last two turns, so « Et demain ? » after a weather question is searched correctly. **Nouvelle conversation** starts over; reloading the page ends the conversation. Stopped answers are not remembered.

**Speaker recognition** (UI option **Reconnaître les voix** in Répondre mode, on by default and remembered; needs at least one enrolled voice): the assistant recognises who is speaking and calls them by their first name. Each person enrols once in the settings, under **Voix reconnues** (**Ajouter une voix**): a first name and three short sentences read aloud (at least 2 s of speech each). A small speaker-embedding model (WeSpeaker ResNet34, about 25 MB, run by [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) on the CPU) turns each recording into a voice print; while Gemma transcribes the question, the server compares the recording with the enrolled voices (about 30 ms, in parallel, and the answer never waits for it more than 50 ms). The best match is the speaker if its cosine similarity reaches `SPEAKER_THRESHOLD`; otherwise, or for a recording with less than `SPEAKER_MIN_AUDIO_MS` of speech (a « oui » that confirms a search), the question is answered as usual, without a name: recognition personalises, it never refuses anyone. The name goes into the answer prompts (Gemma's answer, the relay opener, the relay continuation, the answer after a search), not into the search decision. The assistant says the name when it greets (the first answer of the page or of a conversation, and when the known speaker changes); otherwise it only knows it, for « Comment je m'appelle ? ». The history shows « Question de Marie » and the stats a **Voix** group (who, score, time). Voice prints are kept in one local file (`speakers.json`, or `SPEAKER_PROFILES_PATH`) with no audio, never sent to LiteLLM, Voice Studio or anything else, and deleted with the profile; the desktop app uses the same file format, so profiles can be copied from one app to the other (same model required). Download the model once with `.\deploy\speaker-model\download.ps1`. The `/speakers` endpoints (list, enrol, rename, delete) have no authentication, like the other endpoints: anyone who can reach the server on the network can list first names or delete a voice. sherpa-onnx needs the Microsoft Visual C++ runtime on Windows.

## Requirements

- Python 3.10+ and [uv](https://docs.astral.sh/uv/)
- ffmpeg on the `PATH` (`winget install ffmpeg`, `brew install ffmpeg`, `apt install ffmpeg`)
- A LiteLLM proxy with a model that **accepts `input_audio`** content
- [Voice Studio](https://github.com/debpalash/VoiceStudio) for reading answers aloud (optional)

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

Everything needed to deploy the services (compose files for `gemma-audio`, Voice Studio and LiteLLM, `.env` templates, LM Studio settings) is in [deploy/](deploy/README.md). Which GPU each one uses, and why, is explained in [docs/docker-containers.md](docs/docker-containers.md).

## Quick start

```bash
git clone https://github.com/GuillemefrancAdmin/personalassistant_voicechat.git
cd personalassistant_voicechat
cp .env.example .env      # then fill in your LiteLLM URL, key and model
uv sync
uv run server.py
```

Open http://localhost:8080.

To run the server as a Windows service (always on, starts with Windows, restarts after a crash), see [deploy/server-service/](deploy/server-service/README.md): one administrator command, `.\deploy\server-service\install.ps1`.

### Configuration (`.env`)

| Variable | Default | Purpose |
| --- | --- | --- |
| `SERVER_HOST` | `0.0.0.0` | Address the web server listens on |
| `SERVER_PORT` | `8080` | Port the web server listens on (a whole number from 1 to 65535, otherwise the server refuses to start) |
| `SERVER_RELOAD` | `1` | Restart the server when `server.py` or `.env` changes. For development: `0`, `false` or `no` turn it off. The Windows service always runs with it off, so restart the service after changing `.env` |
| `LITELLM_BASE_URL` | `http://localaitools:4000/v1` | OpenAI-compatible LiteLLM endpoint |
| `LITELLM_API_KEY` | *(empty)* | LiteLLM virtual key |
| `LITELLM_MODEL` | `fast-local` | Model group with audio input, e.g. `gemma-audio` |
| `TRANSCRIBE_PROMPT` | French transcription prompt | Instruction sent with the audio in transcribe mode |
| `TRANSCRIBE_TEMPERATURE` | `0` | Sampling temperature of transcription requests only (transcribe mode, live preview, and the question in answer mode); answers keep the server's default. Empty = not sent. At llama.cpp's default (0.8), Gemma E4B wrote the story a recording asked for instead of transcribing it in 1 run out of 3; at 0 it transcribed every test clip |
| `ANSWER_FROM_TEXT` | `1` | Answer mode: answer the transcribed question (`1`) or straight from the audio (`0`) |
| `ANSWER_TEXT_PROMPT` | French voice-assistant prompt | System prompt used to answer the transcribed question |
| `CONTINUE_MODEL` | `reasoning-local` | Relay mode: the stronger LiteLLM model (here `gemma-4-26b-a4b-it` in LM Studio) that writes the actual answer. Empty = relay off |
| `CONTINUE_REASONING_EFFORT` | `low` | `reasoning_effort` sent to `CONTINUE_MODEL` (empty = not sent) |
| `OPENER_PROMPT` | Generic-opening prompt | Relay mode: asks Gemma for a short opening that introduces the subject without answering |
| `OPENER_SEARCH_PROMPT` | Search-confirmation opening | Relay mode, when Gemma decided a search is needed: says the information is not at hand and asks whether to search the web |
| `SEARCH_DECIDE_PROMPT` | Search-decision prompt | Gemma replies `NON` or a search query; `{date}` is replaced by today's date |
| `SEARCH_REPLY_PROMPT` | Reply-classification prompt | Gemma classifies a reply to the confirmation question as `OUI`, `NON` or `AUTRE` when the common words don't settle it |
| `SEARCH_ACCEPTED_TEXT` | `D'accord, je lance la recherche.` | Said at once when the user confirms the search |
| `SEARCH_DECLINED_TEXT` | `D'accord.` | Said when the user declines the search; the answer ends there |
| `RELAY_MAX_WORDS` | `25` | Relay mode: safety cap, Gemma is stopped at the first sentence end after this many words |
| `CONVERSATION_MAX_CHARS` | `8000` | Conversation option: most characters of earlier questions and answers sent with each answer (latest whole turns first, about 2,500 tokens); `0` sends none |
| `SPEAKER_MODEL` | `models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx` | Speaker-embedding model for "Reconnaître les voix" (relative paths start at the repo root); downloaded by `deploy\speaker-model\download.ps1`. Voices enrolled with one model can't be used with another: enrol again after changing it |
| `SPEAKER_PROFILES_PATH` | `speakers.json` in the repo root | The enrolled voices (first names and voice prints, no audio; git-ignored) |
| `SPEAKER_THRESHOLD` | `0.5` | Lowest cosine similarity (0 to 1) at which a voice is taken for an enrolled one. Too low names the wrong person, too high loses the name: measure it on your household's voices |
| `SPEAKER_MIN_AUDIO_MS` | `1000` | Recordings with less speech than this (after trimming the silence) are not identified |
| `SPEAKER_GREET_PROMPT` | Greeting prompt | Added to the system prompt when a known speaker is greeted; `{name}` is the first name |
| `SPEAKER_CONTEXT_PROMPT` | Name-as-context prompt | Added when the speaker is known but not greeted (same person as the previous answer) |
| `WEB_SEARCH_TOOL` | *(empty)* | Relay mode: name of the LiteLLM search tool (`web-search` in `D:\Github\memory\mem0\litellm\config.yaml`) the relay model may call to search the web. Empty = web search off |
| `WEB_SEARCH_MAX_RESULTS` | `5` | Results given to the model per search |
| `WEB_SEARCH_MAX_CALLS` | `2` | Searches allowed per answer; after that the model must answer |
| `WEB_SEARCH_PROMPT` | Search-results prompt | Added to the relay model's prompt, with today's date, when it answers from a confirmed search |
| `CONTINUE_PROMPT` | Continuation prompt | Tells `CONTINUE_MODEL` to give the actual answer after the spoken opening, without repeating it or using lists |
| `ANSWER_PROMPT` | French answer prompt | Instruction sent with the audio when answering straight from it (`ANSWER_FROM_TEXT=0`, or if the transcription fails) |
| `EXPRESSIVE_PROMPT` | French spoken-style prompt | Added to `ANSWER_PROMPT` when the UI asks for sound tags (see `expressive` below) |
| `FFMPEG_BIN` | `ffmpeg` | Full path to ffmpeg, if it is not on the server's `PATH` |
| `VOICE_STUDIO_URL` | `http://localaitools:3900` | Voice Studio server used for text-to-speech |
| `VOICE_STUDIO_API_KEY` | *(empty)* | The server's `OMNIVOICE_API_KEY`, if it sets one |
| `VOICE_STUDIO_MODEL` | `omnivoice` | Voice Studio engine. `omnivoice` speaks French and uses cloned voices; `tts-1` uses whatever engine is active in Voice Studio |
| `VOICE_STUDIO_VOICE` | `default` | Voice used until one is picked in the UI's voice list |
| `VOICE_STUDIO_VOICES` | *(empty)* | Voices the user may pick (Voice Studio names or ids, comma-separated, e.g. `female-standard,Male-standard`). `/voices` lists only these and `/speak` uses the default for any other voice. With 3 or fewer, the **Voix** choice is radio buttons. Empty = every Voice Studio voice |
| `VOICE_STUDIO_LANGUAGE` | `fr` | Language of the spoken answers (ISO 639-1); empty lets Voice Studio guess |
| `VOICE_STUDIO_NUM_STEP` | *(empty)* | OmniVoice generation steps. Empty = Voice Studio's default (16). 8 saves only about 0.2 s per sentence and can degrade the sound; 32 = quality preset |
| `VOICE_STUDIO_SEED` | `42` | Random seed sent with every chunk, so the sentences of an answer are generated alike. Empty = a new random draw per request |

`.env` is git-ignored. Never commit your key.

## API

### `GET /`

Serves the UI as a single page (React 18 from a CDN, with in-browser Babel transpiling `personalassistant-voicechat.jsx`).

### `POST /transcribe`

`multipart/form-data` with these fields:

- `audio`: the recording (webm from MediaRecorder)
- `mode`: `transcribe` (default) or `answer`
- `expressive`: `true` to ask Gemma, in answer mode, for spoken-style French with Voice Studio sound tags. OmniVoice turns `[laughter]`, `[sigh]`, `[surprise-oh]`, `[surprise-ah]`, `[question-ah]` and `[dissatisfaction-hnn]` into a laugh, a sigh or an interjection instead of reading them. The UI's **Expressions (rires, soupirs…)** option sends it (on by default), passes the tags to `/speak` and hides them in the text shown on screen. `/speak` lowercases these tags (models sometimes write `[Surprise-oh]`, which OmniVoice would read aloud) and drops any other bracketed word.
- `web_search`: `false` to turn off web search for this answer (default `true`). It only matters with `relay=true` and `WEB_SEARCH_TOOL` set. The UI's **Recherche web** option sends it.
- `history`: Conversation option, the earlier turns as a JSON list of `{"user": …, "assistant": …}` (answer mode only). The server keeps the latest turns that fit in `CONVERSATION_MAX_CHARS`; malformed input is ignored.
- `confirm_search`: the `token` of the previous answer's `event: confirm`. This recording is then the user's reply to the search question (the UI sends it automatically with the next recording). A token is used once and expires after 5 minutes.

The response is a Server-Sent Events stream, with one text chunk per `data:` line:

```text
data: Ottawa
data: , ...

event: question                      ← answer mode only, sent once, as soon as it is ready
data: Quelle est la capitale du Canada ?

event: confirm                       ← relay with web search: Gemma asks whether to search; the next recording is the reply
data: {"token": "…", "query": "météo Montréal 18 novembre 2026"}

event: search                        ← the confirmed search starts
data: météo Montréal 18 novembre 2026

event: stats                         ← sent once, just before [DONE]
data: {"mode": "answer", "audio_ms": 4174.1, "convert_ms": 30.9, "question_ms": 322.0, ...}

data: [DONE]
```

The `stats` event holds timings in milliseconds and token counts:

| Field | Meaning |
| --- | --- |
| `audio_ms`, `upload_bytes` | Recording length and webm size |
| `convert_ms` | ffmpeg webm → WAV conversion |
| `question_ms`, `question_tokens` | Answer mode: the transcription of the question |
| `answer_from` | Answer mode: `text` (answered from the transcription) or `audio` |
| `relay`, `opener_chars`, `opener_cut`, `continued` | Relay mode: on or off, length of Gemma's opening, whether it hit `RELAY_MAX_WORDS`, and whether the stronger model answered |
| `continue_first_token_ms`, `continue_ms` | Relay mode: request to `CONTINUE_MODEL` → its first token / its last token |
| `web_search`, `search_decision_ms`, `search_pending`, `confirm_reply`, `search_queries`, `search_results`, `search_ms`, `web_search_error` | Relay mode: whether web search was on, how long Gemma's decision (or the reading of the reply) took, the search proposed to the user, how the reply was understood (`oui`, `non`, `autre`), the queries the model searched, results kept per search, total search time, and the last search error (`timeout`, `no results`, `HTTP 503: …`, `tools rejected: …`) |
| `first_token_ms` | Answer request sent to LiteLLM → first token (in two-step answer mode, this starts after the transcription) |
| `generate_ms` | Request sent to LiteLLM → last token (the STT time in transcribe mode) |
| `prompt_tokens`, `completion_tokens` | Token usage reported by LiteLLM (the prompt includes the audio) |
| `tokens_per_s` | Decode speed after the first token |
| `server_ms` | Total time spent in the server |

The UI shows these under each message, along with the TTS timings it measures itself: synthesis time per sentence, audio length and real-time factor, silences while waiting for the next sentence, and the "voice to voice" latency (end of recording → first sound of the answer). Hover a value for its definition.

Errors from LiteLLM come back as HTTP 502 with `{"error": "..."}`. The UI displays that message.

### `GET /voices`

Lists Voice Studio's voices (from its `/v1/audio/voices`): saved profiles first, then the OpenAI alias names. With `VOICE_STUDIO_VOICES` set, only those voices, in that order. The UI shows them in answer mode, as radio buttons when there are 3 or fewer (otherwise a **Voix** dropdown), and remembers your choice in the browser; a saved choice that is no longer listed falls back to `default`.

An **Arrêter** button always sits above the record button, lit whenever something can be stopped (Escape does the same). It stops everything at once: the voice goes quiet and the rest of the answer is not read, the answer being generated is dropped, a recording in progress is discarded (not sent), and hands-free listening stops (the mode stays selected). The server also drops its Voice Studio request when the browser gives up, so Voice Studio stops working on audio nobody will hear.

**Mains libres (détection de la voix)** picks the hands-free mode (the choice is remembered in the browser). The microphone only opens when you press the round button, which reads **Écouter** in this mode (**Enregistrer** otherwise) and **Arrêter** once listening or recording, never on its own when the page loads; pressing it again, or **Arrêter**, stops listening. While listening, the microphone stays open. When you start speaking, the voice stops (and any answer still coming is dropped), and recording starts, including the 0.5 s just before speech was detected. 0.1 s of voice is enough to start, so a quick « oui » is caught; under 0.15 s of voice (a click) the recording is dropped. When you pause for 0.9 s, what you said is sent like a normal recording (at 16 kHz, a third the size of the raw microphone audio) and answered. Detection compares the microphone level with the background noise; the threshold is raised while the assistant talks, and the browser's echo cancellation removes most of its voice from the microphone. With speakers, the assistant can still interrupt itself in a loud room: headphones avoid that. The thresholds are the `VAD_*` constants at the top of the JSX file. The **Voix → voix** latency counts from the real end of your speech, so it includes the 0.9 s pause.

```json
{"voices": [{"id": "…", "name": "Narrateur", "type": "profile", "language": "French"}], "default": "default"}
```

### `POST /speak`

JSON body `{"text": "...", "voice": "<voice id>"}` (`voice` is optional and defaults to `VOICE_STUDIO_VOICE`). The server forwards it to Voice Studio's OpenAI-compatible `/v1/audio/speech` and returns the WAV audio. Voice Studio runs one generation and queues one more; when it answers 429 (busy), the server retries for up to 20 s. The UI keeps at most two `/speak` requests in flight. Its first chunk stops at the first clause so the first sound comes early, and sentences that arrive while both requests are busy are merged into one. The UI plays the audio with the Web Audio API: it trims the silence at both ends of each chunk (keeping the fading end of the last syllable), fades each chunk in and out over a few milliseconds so no click is heard where chunks join, brings every chunk to the same loudness (Voice Studio normalizes each one on its own), and schedules each chunk right after the previous one with the pauses Voice Studio itself leaves in a one-block render: about 0.5 s between sentences and 0.3 s after a comma. Voice Studio shapes the intonation over the whole text it receives, so each cut is audible. The **Découpage** list picks the trade-off:

| Option | Requests | Result |
| --- | --- | --- |
| **Phrase par phrase** (default) | The first clause, then one request per sentence (merged when they pile up) | The earliest first sound; a cut at every sentence |
| **1re phrase + reste** | The first sentence as soon as it is written, then the rest of the answer once it is complete | One cut; the first sound comes after the first sentence |
| **Tout d'un coup** | The whole answer once it is complete | No cut, the most natural; the first sound comes last |

Text longer than 4,000 characters is cut at a sentence end (Voice Studio's limit is 4,096).

`/speak` asks Voice Studio for streamed raw PCM (`response_format: pcm`, `stream_format: audio`) and wraps it in a WAV header. Voice Studio sends that stream as soon as the audio is generated, whereas its plain WAV response takes about 1 s more to arrive for a few seconds of speech. Voice Studio errors come back as HTTP 502 with `{"error": "..."}`.

## Project structure

```text
├── server.py                      # FastAPI: serves the UI, proxies to LiteLLM and Voice Studio
├── personalassistant-voicechat.jsx   # React UI: recorder, waveform, modes, speech output
├── pyproject.toml / uv.lock       # Dependencies (uv)
├── .env.example                   # Configuration template
├── deploy/                        # Services to run: gemma-audio, voicestudio, litellm, lm-studio
├── docs/docker-containers.md      # GPU placement, VRAM budget, checks, troubleshooting
└── README.md
```

## Dependencies

| Package | Why |
| --- | --- |
| **fastapi** | Serves the UI and the `/transcribe` and `/speak` endpoints |
| **uvicorn[standard]** | ASGI server |
| **python-multipart** | Parses the audio upload |
| **httpx** | Async client for the LiteLLM and Voice Studio APIs |
| **python-dotenv** | Loads `.env` |
| **ffmpeg** (system) | Converts browser webm to WAV |

## Known limitations

- Without the **Conversation** option each question is answered on its own; with it, there is one conversation per page, kept in memory only (not saved), and old turns beyond `CONVERSATION_MAX_CHARS` are dropped, not summarized.
- The spoken language and accent depend on the Voice Studio voice you pick.
- llama.cpp flags its Gemma 4 audio support as experimental, so quality can vary.

## License

Apache 2.0. See [LICENSE](LICENSE). Original work by Hannes Hapke.
