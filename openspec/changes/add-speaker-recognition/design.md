# Design

## Context

See proposal.md - Why. What exists today, in both apps:

- **.NET** (port-to-dotnet-wpf): `MicrophoneCapture` records 16 kHz mono PCM and `MainViewModel` hands the WAV to `AnswerPipeline.RunAsync(AnswerRequest)`. In Répondre mode the pipeline starts the transcription (`ChatPayloads.Audio` with `TranscribePrompt`). When it is done, it builds the answer requests: `Text` for the direct answer and the relay opener, `Audio` for the answer from the audio, `Continuation` for the relay, `SearchContinuation` after a confirmed search. Preferences are in `%APPDATA%\PersonalAssistantVoiceChat\preferences.json`; `AudioDsp.TrimSilence` already trims silence for playback; `ModelWarmUp` loads the models at startup.
- **Python**: `/transcribe` converts the webm to the same 16 kHz WAV with ffmpeg, starts the transcription with `fetch_text`, then `stream_answer` builds the same requests. The server holds no session state other than `PENDING_SEARCHES`. The page owns the history and the conversation turns (add-conversation-mode).
- A pending web search (`PendingSearch` / `PENDING_SEARCHES`) carries the question from the confirmation turn to the « oui » turn.

Constraints: the first word must stay fast (0.35–0.65 s today). Both GPUs are busy with Gemma, the relay model and Voice Studio. Nothing about the voice may leave the machine.

## Goals / Non-Goals

**Goals:**
- One speaker model, one voice-print format and one profile file format for both apps.
- With the option off or no profiles, requests identical to today's (existing tests unchanged).

**Non-Goals:**
- Verifying identity or refusing unknown voices (see proposal: personalisation only).
- Telling apart several people talking in the same recording (diarisation).
- Learning voices automatically or improving a profile from later recordings. A user who is badly recognised enrols again.
- Speaker labels in Transcrire mode.

## Decisions

### 1. Local speaker-embedding model through sherpa-onnx
Both apps compute a voice print (a fixed-length embedding vector) with sherpa-onnx's `SpeakerEmbeddingExtractor`, on the CPU, in-process. sherpa-onnx has an official Python package (`sherpa-onnx`) and an official NuGet package (`org.k2fsa.sherpa.onnx`, with native Windows x64 runtimes), so both apps run the same code on the same ONNX model and get comparable vectors. The default model is WeSpeaker's ResNet34 trained on VoxCeleb (`wespeaker_en_voxceleb_resnet34_LM.onnx`, about 25 MB, 16 kHz, 256 dimensions). VoxCeleb covers many languages and accents, and voice prints depend little on language. `SPEAKER_MODEL` points to the file, so another sherpa-onnx speaker model (3D-Speaker ERes2Net, NeMo TitaNet) can be tried without code changes. Task 6.2 checks the default on the household's voices.

*Alternatives:* SpeechBrain ECAPA or Resemblyzer: Python and PyTorch only, so the .NET app would need its own model and the profiles would not be shared. pyannote: heavier, gated on Hugging Face, built for diarisation. Asking Gemma who is speaking: an LLM can't compare a voice with enrolled ones. Cloud speaker recognition: sends voice prints out of the house, and Azure's has been retired.

### 2. Profile file
One JSON file, written by both apps:

```json
{
  "version": 1,
  "model": "wespeaker_en_voxceleb_resnet34_LM.onnx",
  "dim": 256,
  "profiles": [
    { "id": "3f2a…", "name": "François", "embedding": [0.0123, …], "samples": 3, "created": "2026-11-19T20:15:00Z" }
  ]
}
```

- `embedding` is the L2-normalised mean of the three normalised enrolment vectors. No audio is stored.
- `model` is the model's file name. If it differs from the `SPEAKER_MODEL` file name, or `dim` differs from the extractor's, the profiles are not used and the stats show « profils faits avec un autre modèle ». Vectors from different models can't be compared, and silently using them would recognise the wrong person.
- Default path: `%APPDATA%\PersonalAssistantVoiceChat\speakers.json` for .NET (next to the preferences), `speakers.json` in the repo root for Python (git-ignored). `SPEAKER_PROFILES_PATH` overrides both.
- Writes go to a temporary file in the same folder, then replace the file. A file that won't parse is left untouched (renamed `speakers.json.bad-<date>`), and the app starts with no profiles and logs it.

*Alternative:* store the three vectors and compare against each. Rejected for now: the mean of three short sentences is the usual and sufficient approach, and one vector per person keeps the file and the maths simple. `samples` leaves room to change this later.

### 3. Identification: our own cosine search
The app extracts the recording's vector and computes its cosine similarity with each profile. The best match is the speaker if its score is at least `SPEAKER_THRESHOLD`. We don't use sherpa-onnx's `SpeakerEmbeddingManager`: plain arithmetic on the shared file is easier to test, and both apps then behave identically.

- `SPEAKER_THRESHOLD` defaults to 0.5, a common operating point for this model on cosine scores. Task 6.2 measures the household's genuine and impostor scores and sets the default from them. A threshold too high only loses the name. A threshold too low says the wrong name, which is worse, so the default leans high.
- **Speech length**: the recording is trimmed of leading and trailing silence with the same energy rule in both apps (`AudioDsp.TrimSilence` in .NET, a port of it in Python). Below `SPEAKER_MIN_AUDIO_MS` (default 1000) no identification runs (stats: `speaker_skipped: "short"`). Only the first 10 s of speech are used. That is plenty for a voice print and bounds the CPU time of long dictations.
- Enrolment uses the same trimming and requires 2000 ms per sentence.

### 4. Running next to the transcription
- **.NET**: in Répondre mode, `AnswerPipeline` starts `Task.Run(() => identifier.Identify(wav))` at the same moment as the transcription request. Once the transcription is done, it awaits the identification with `Task.WhenAny(idTask, Task.Delay(50))`. In audio-answer mode (`ANSWER_FROM_TEXT=0`, or after a failed transcription), the 50 ms run from the start of the request instead.
- **Python**: the same with `asyncio.to_thread(identify, wav)` and `asyncio.wait_for(asyncio.shield(task), 0.05)` after the transcription.
- If the 50 ms pass, the speaker is unknown and the stats show `speaker_error: "timeout"`. The thread finishes in the background and its result is dropped. Extraction for 3–5 s of speech is expected at 20–60 ms on the CPU, which is well under the ~400 ms the transcription takes. Task 6.1 measures it.
- The extractor is loaded once at startup, in `ModelWarmUp` / `lifespan`, together with the profile file. A load failure is kept and reported in each answer's stats; it never stops the app.

### 5. The name in the prompts
Two new settings, appended to the system instructions (after the expressive prompt) with `{name}` replaced:

- `SPEAKER_GREET_PROMPT`: « The person speaking is named {name}. Address them by their first name once, naturally, near the start of your reply (for example "Bonne question, {name} !"), and not again. »
- `SPEAKER_CONTEXT_PROMPT`: « The person speaking is named {name}. Don't use their name unless the question is about it or calls for it. »

| Request | Speaker known, greet | Speaker known, no greet |
|---|---|---|
| Gemma direct answer | greet | context |
| Relay opener | greet | context |
| Relay continuation | context | context |
| Answer after a confirmed search | context | context |
| Answer from the audio | greet (appended to the prompt text) | context |
| Search decision, reply classification | none | none |

In relay mode only the opener greets. `CONTINUE_PROMPT` already forbids greeting again, so the continuation only needs the name as context, for « Comment je m'appelle ? ». The name is sanitised before it goes into a prompt: control characters removed, trimmed, at most 40 characters.

*Alternative:* let the model decide how often to say the name, from a single prompt. Rejected: Gemma E4B says the name in nearly every answer when told to "sometimes" use it. A rule the code applies is predictable and easy to test.

### 6. When to greet: the client remembers the previous speaker
Greeting is decided as `speaker known && speaker.id != previousSpeakerId`.

- The client keeps `previousSpeakerId`: the speaker id of the last completed answer (null when the speaker was unknown). A recording skipped because it was too short does not change it, so a « oui » between two of François's questions doesn't make the assistant greet him again.
- It starts as null when the app starts or the page loads, and "Nouvelle conversation" resets it. That gives the "start of the session or conversation" rule from the spec.
- An answer stopped with Arrêter doesn't update it, the same rule as conversation turns.
- **.NET**: `AnswerRequest` gains `PreviousSpeakerId`. The pipeline returns the speaker in a new `SpeakerIdentified(string? Id, string? Name, double? Score, double Ms, string? Error)` event, sent right after `QuestionReady`.
- **Python**: the page sends the form field `previous_speaker` (id or empty), and the server sends an SSE `event: speaker` with `{"id", "name", "score"}` right after the question.

### 7. The speaker of a confirmed search
A « oui » is too short to identify. So `PendingSearch` (and `PENDING_SEARCHES`) also keeps the speaker identified on the question that proposed the search, and the answer after the search uses that name as context. The search confirmation turn itself (the opener asking « Voulez-vous que je cherche ? ») is a normal answer and can greet.

### 8. Enrolment
- **Sentences**: three French sentences built for varied sounds, shown one at a time, for example « Le petit chat gris saute sur la table de la cuisine. », « Quelle heure est-il à Montréal en ce moment ? », « J'aimerais écouter de la musique douce ce soir. ».
- **.NET**: the "Voix reconnues" section of the settings panel lists the profiles (name, Renommer, Supprimer) with an "Ajouter une voix" button. It opens an enrolment panel with the first name, the sentence to read, the existing record button (push-to-record, hands-free paused), a 1/3 counter, and Annuler. Each recording is checked and turned into a vector at once. The profile is saved after the third.
- **Python**: the page has the same section and records each sentence with MediaRecorder. It posts the three recordings at the end to `POST /speakers` (multipart: `name`, `audio1..3`). The server checks every recording and answers `400 {"error": "too_short", "recordings": [2]}` so the page asks only for those again. Other endpoints: `GET /speakers` (id and name only, never vectors), `PATCH /speakers/{id}` `{name}`, `DELETE /speakers/{id}`. Duplicate names give `409`.
- The page and the desktop app re-read nothing during an answer: changes take effect on the next recording.

### 9. Settings and preferences
- `SPEAKER_MODEL` (default `models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx`, relative to the app folder or the repo root), `SPEAKER_PROFILES_PATH`, `SPEAKER_THRESHOLD` (0 to 1, default 0.5), `SPEAKER_MIN_AUDIO_MS` (integer ≥ 0, default 1000), `SPEAKER_GREET_PROMPT`, `SPEAKER_CONTEXT_PROMPT`. Validated in `AppSettings` like the other settings, read at startup in `server.py`, documented in `.env.example` and the README.
- The option is `UserPreferences.RecognizeSpeakers` (default true) and a `personalassistant_voicechat.recognizeSpeakers` localStorage key, shown in Répondre mode next to Conversation.
- `deploy/speaker-model/download.ps1` fetches the model from the sherpa-onnx GitHub release into `models/speaker/` (git-ignored). The installer copies it next to the app.

## Risks / Trade-offs

- [Two family members with similar voices (parent and grown child) get mixed up] → The threshold leans high, and task 6.2 tests the household's closest pair. If they still clash, the margin between the best and second-best score can be required to exceed a minimum; that is a later setting, not in this change.
- [A different microphone, a cold or a noisy room lowers scores] → Enrol with the microphone actually used. A missed recognition only loses the name, and re-enrolling is quick.
- [The sherpa-onnx NuGet package or wheel doesn't load on a machine (missing VC++ runtime)] → Recognition is reported unavailable in the stats and answers go on. The README lists the runtime.
- [Voice prints are personal data] → Stored in a local user file only, never sent anywhere, deleted with the profile. The Python endpoints never return vectors.
- [The Python server listens on the LAN without authentication, so anyone on the network can list or delete profiles] → The same exposure as the existing endpoints. Noted in the README; out of scope here.
- [The extraction thread competes with the TTS and transcription for CPU] → It is one short single-threaded inference per question (`num_threads=1`), and the 50 ms grace bounds its effect on the answer.

## Migration Plan

Nothing to migrate: no profile file means the feature is idle. Rollback means turning the option off or deleting `speakers.json`. Deploy: run `deploy/speaker-model/download.ps1` once, then restart the server or the app.

## Open Questions

- The final default `SPEAKER_THRESHOLD` and whether the 0.5 starting point holds for French household voices: decided by task 6.2's measurements.
- The exact asset name in the sherpa-onnx release (the release tag is spelled `speaker-recongition-models`): confirmed when writing the download script.
