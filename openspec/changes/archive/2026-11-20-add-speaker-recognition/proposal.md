# Proposal

## Why

The assistant doesn't know who is talking to it. Several people in the household use it, and they would like it to recognise their voice and call them by name, the way a person would, without anyone having to say who they are each time.

## What Changes

- **Voice profiles**: each person records a few short sentences once, with their first name, in a new "Voix reconnues" section of the settings. People can be added, renamed and deleted, with no limit on their number. Profiles stay on the machine: only the recognised first name ever reaches a model, never the recording or the voice print.
- **Recognition on every Répondre recording**: while Gemma transcribes the question, a small local speaker-recognition model compares the recording with the profiles. It runs on the CPU, in parallel with the transcription, so it adds no delay before the first word. A voice it doesn't recognise well enough, or a recording too short to judge (a « oui » that confirms a search), gets an answer as today, with no name.
- **Called by name, not in every sentence**: the answer prompts (Gemma's direct answer, the relay opener, the relay continuation and the answer after a search) learn the speaker's first name. The assistant addresses them by name at the start of a conversation and when the speaker changes; the rest of the time the name is context only, used when it makes sense (« Comment je m'appelle ? »).
- **Personalisation only, no filtering**: an unrecognised voice is never ignored or refused. Recognition doesn't control who may use the assistant.
- **New "Reconnaître les voix" option** in Répondre mode, remembered between runs, on by default. Without any profile it does nothing. Off: everything works exactly as today.
- **History**: an answer shows the recognised first name next to the question, and its stats show the recognition score and time.
- **Both apps**: the .NET desktop app (port-to-dotnet-wpf) and the current Python web app (`server.py` + `personalassistant-voicechat.jsx`). The two use the same model and the same profile file format, so profiles can be copied from one to the other.
- Transcrire mode, read-aloud, voices, web search and the Arrêter control are unchanged.

## Capabilities

### New Capabilities
- `speaker-recognition`: voice profiles (enrolment, rename, delete, local storage), identifying the speaker of a Répondre recording against them (threshold, short recordings, failure handling), how the recognised name reaches the answer prompts and when the assistant says it, the on/off option, and how the name and stats appear in the history.

### Modified Capabilities
<!-- None: openspec/specs/ is empty. The answer behaviour lives in the unarchived
     port-to-dotnet-wpf, add-relay-web-search and add-conversation-mode changes. With the
     option off, or without any profile, it is unchanged, so this change only adds requirements. -->

## Impact

- **.NET app**: new `Speakers/` folder in the Core library (embedding extractor, profile store, identifier); `AnswerRequest` gains the speaker; `AnswerPipeline` runs the recognition next to the transcription and `ChatPayloads` adds the name to the system prompts; `AppSettings` gains the `SPEAKER_*` settings; `UserPreferences` gains the option; `MainViewModel` and `MainWindow` gain the "Voix reconnues" section and the enrolment flow; the history card shows the name. New unit tests.
- **Python web app**: `/transcribe` runs the recognition and sends an SSE `speaker` event; new `/speakers` endpoints (list, enrol, rename, delete); the page gains the option, the profile section and the name on the cards. New pytest tests.
- **Dependencies**: sherpa-onnx (NuGet `org.k2fsa.sherpa.onnx`, Python package `sherpa-onnx`) and one speaker-embedding ONNX model of about 25 MB, downloaded by a deploy script, not committed.
- **Configuration**: `SPEAKER_MODEL`, `SPEAKER_PROFILES_PATH`, `SPEAKER_THRESHOLD`, `SPEAKER_MIN_AUDIO_MS`, `SPEAKER_GREET_PROMPT` and `SPEAKER_CONTEXT_PROMPT` in `.env.example` and the README.
- **Privacy**: voice prints are personal data. They are kept in one local file, never sent to LiteLLM, Voice Studio or the web search, and deleting a profile removes its voice print.
- **Ordering with other changes**: builds on port-to-dotnet-wpf (.NET side) and add-conversation-mode ("start of a conversation" uses its turns). As with add-conversation-mode, the Python tasks are dropped if the port's cut-over (its group 11) comes first.
