# Design

## Context

- **Speaker recognition today.** `SpeakerIdentifier` compares each Répondre recording with the voice prints in `SpeakerProfileStore`, a JSON file shared with the web app. It runs next to the transcription, and the answer waits at most `SpeakerGrace` (50 ms) after it. The result only feeds `SpeakerPrompts` (the name in the system prompt) and `SpeakerTracking` (when to greet).
- **Preferences today.** All remembered choices are one flat `UserPreferences` record in `%APPDATA%\PersonalAssistantVoiceChat\preferences.json`. They are loaded once in the `MainViewModel` constructor into observable properties, and written back by a 500 ms debounced `SavePreferences()`.
- **How answers read settings.** An answer reads relay, web search and the other options when its `AnswerRequest` is built, before the speaker is known. Speech reads `Voice` and `TtsChunkingId` live, through `SpeechChunker(() => TtsChunkingId)` and the speech queue.
- **Spoken yes/no today.** The search confirmation already has one: `SearchReplies.Quick` handles the obvious words, and Gemma classifies the rest with `SearchReplyPrompt`.
- **Control rule (AGENTS.md).** Every window action and every remembered setting needs an MCP route, a `ControlCoverage` entry and `FakeController` tests.

## Goals / Non-Goals

**Goals:**
- A recognised voice switches the assistant-behaviour settings to that person's own settings, in time for their answer.
- A newcomer can register entirely by voice, offered once per session.
- Old preference files and old voice profiles keep working with no migration step.

**Non-Goals:**
- **Per-person conversation lists or long-term memory.** Mem0 keeps its single user, as today.
- **Access control.** Recognition still personalises; it never blocks anyone.
- **Profiles in the web app.** It keeps reading the voice print file, which does not change format.
- **Recognising the speaker without a question.** There is no « say something » prompt at launch: the first question identifies the speaker.

## Decisions

### 1. Two files: shared preferences, and profile settings by voice id
- **`preferences.json`** stays as it is. Its per-person fields become the **guest** settings, so an old file loads unchanged.
- **`profiles.json`** is new, in the same folder. It holds `{ version, profiles: { "<voice id>": PersonalSettings } }`.
- **`PersonalSettings`** is a new record holding exactly the per-person fields: Voice, Chunking, Reactivity, Expressive, Relay, WebSearch, BrowsePages, AutoSearch, CiteMemory, Conversation, Acknowledge, Transcriber, Face, FaceModelPath and FaceBuiltIn. `UserPreferences` gains `Personal` and `WithPersonal` helpers, so the guest settings and a profile's settings use the same type.
- **Why a separate file:** voice ids come from the voice print file. Keeping the settings out of it leaves that file's format, shared with the web app, untouched. Keying by id, not by name, means a rename keeps the settings.
- **Alternative considered:** one preferences file per profile. Rejected: it makes more files to clean up on delete, and gives no benefit.
- **Unreadable file:** `profiles.json` is set aside as `profiles.json.broken-<time>`, the way `SpeakerProfileStore` handles a broken file, and the guest settings are used.

### 2. One `ActiveProfile` in the view model; apply = set the observable properties
- `MainViewModel` keeps `ActiveProfileId` (null for the guest) and `ActiveProfileName`.
- **`ApplyProfile(id, cause)`:**
  1. saves the current per-person values into the outgoing profile, or into the guest;
  2. sets the observable properties from the incoming profile, with `_applyingProfile = true` so the existing `On…Changed` handlers don't treat this as a user edit;
  3. raises `profile_changed`.
- **`SavePreferences()`** writes the shared fields to `preferences.json` always. It writes the per-person fields to the guest part when the guest is active, otherwise to that profile's entry in `profiles.json`.
- **Why:** every existing binding, `get_state` field and `set_options` path keeps working unchanged. They already read and write those properties, so "changes go to the active profile" follows naturally.

### 3. Switching before the answer: the pipeline asks for the speaker's settings
The settings an answer uses are fixed when its request is built, which is too early.
- **The change.** `AnswerRequest` gains `Func<string, PersonalSettings?>? SettingsFor`. Right after `AwaitSpeakerAsync` returns a known speaker different from the active profile, the pipeline:
  - takes that person's settings;
  - uses its relay, web search, page reading, automatic search and memory citation values for the rest of this answer;
  - emits the existing `SpeakerIdentified` event.
- **The view model** handles `SpeakerIdentified` on the UI thread by calling `ApplyProfile(id, "voice")`. That event comes before the first answer delta, so the answer's speech reads the new voice and chunking.
- **Transcriber exception.** The transcriber is used before the speaker is known, so the switch changes it from the next question on.
- **No change to an answer in flight.** Each queued speech message captures its voice when its first chunk is queued, so the end of the previous answer keeps its voice.
- **Alternative considered:** delaying the whole request until identification. Rejected: it adds latency, and the "No added delay" requirement forbids it.

### 4. Registration: a small state machine in Core, driven by the view model
- **`VoiceRegistration`** (Core/Speakers) has the states Idle, Offered, AskingName, ConfirmingName(name), Reading(step) and Done. It takes three inputs:
  - the transcript of each recording, with its WAV;
  - a button press;
  - a timeout.

  It returns what to do next: say a line, show a step, enrol, or end with an outcome. It holds no audio device or UI, so Core.Tests cover it entirely.
- **While a registration is open**, the view model routes the next hands-free or push-to-talk recording to it instead of `AnswerPipeline`. The recording is transcribed with the same transcriber as questions. Spoken lines go through the existing speech path (`SpeakAsync`/acknowledgement path) with the active voice.
- **Replies.**
  - Yes/no/never: `SearchReplies.Quick`, extended with « ne plus demander » / « ne me le demande plus » → `never` and « annuler » → `cancel`. Gemma's reply classifier handles the rest, with a separate `RegistrationReplyPrompt` that has four answers: oui, non, jamais, autre.
  - « autre » after the offer hands the recording back to the normal answer path. This is the "a question instead" scenario.
- **First name.** Taken from the transcript: a quick pattern strips « je m'appelle », « c'est », « moi c'est » and trailing punctuation. If that leaves more than three words, Gemma extracts the name with a one-line prompt. The name is checked with `SpeakerProfileStore.CleanName` and the duplicate check, as the window does.
- **Sentences.** The three `EnrollSentences` are said and shown. Each recording goes through `SpeakerAudio.Prepare` and the 2 s check, then `_speakers.Enroll`. This is the same code the window enrolment uses (`HandleEnrollmentRecordingAsync`), so it is factored out to be shared.
- **After enrolling,** the view model:
  1. stores a copy of the current settings under the new id;
  2. calls `ApplyProfile(id, "voice")`;
  3. resets `_previousSpeakerId` so the next answer greets the person.
- **Echo.** Lines spoken by the assistant are already rejected by the echo check, so the offer itself is never taken as the reply.
- **Session flag.** `_registrationOfferedThisSession` is in memory only. `OfferProfiles` is a shared preference, on by default.

### 5. Offer trigger
After an answer completes, `SpeakerResult` tells whether the voice was compared and not recognised (`Score` set, `Known` false). That case, or "no profile exists yet and the model is available", together with the conditions in the spec, starts the offer once the answer's speech has finished playing. Waiting for the speech uses the existing `voice_stopped` signal.

### 5b. Startup greeting
- **When.** At the end of `WarmUpModelsAsync`, once the speech path for the current voice is ready, if `StartupGreeting` is on and the process was not started with `--restart`. `App.xaml.cs` passes a `launchedByRestart` flag to the view model.
- **What.** A Core `StartupGreeting.Pick(now, lastPhrase)` picks from a fixed list of about eight French phrases. Each starts with « Bonjour » or « Bonsoir » by the hour and ends with an invitation to speak (« Dis-moi ce que je peux faire pour toi. », « Je t'écoute. »). The last phrase is kept in the shared preferences (`LastGreeting`, internal like `TrayNoticeShown`) so two launches in a row differ. A fixed list rather than a Gemma call: it is instant, never a question and never off-topic.
- **How it is said.** Through the same speech path as answers, as a message that is not saved in the history, so barge-in, echo rejection and the face work as they do for an answer. If Voice Studio fails, the app logs « greeting skipped » and stays silent.
- **Why it doesn't use a name.** Nobody has spoken yet at launch. The existing rule (greet by name on the first answer of the session) greets the person once they reply.

### 6. Control point
- **`ControlState`** gains:
  - `ActiveProfileId` and `ActiveProfileName`;
  - `Registration`: null, or `{ Step, Name?, Sentence? }`;
  - `OfferProfiles` and `StartupGreeting`.
- **New tool** `set_active_profile(id?)`.
- **New options** `offer_profiles` and `startup_greeting` in `ControlTools.OptionNames`.
- **New events:** `greeted` (the phrase, or skipped with its reason), `profile_changed` (id, name, cause), `registration_offered`, `registration_step` and `registration_ended` (outcome, id, name).
- **Window commands:**
  - `SetActiveProfileCommand` (the menu): Tool `set_active_profile`.
  - `AcceptRegistrationCommand`, `DeclineRegistrationCommand`, `NeverRegistrationCommand` and `CancelRegistrationCommand` (the banner): reached by agents through the spoken flow with `ask_text`/`ask_audio`. They map to the `ask_text` tool in `ControlCoverage`, with a note, and to the `offer_profiles` option for « never ».
- **`ask_text` during a registration step** is routed to the state machine like a transcript. Sentence steps need audio and refuse text, with a message.

### 7. Window
- **Active profile chip** in the side bar header: a person glyph with the name or « Invité ». Clicking it opens a menu of the voices, « Invité », and « Gérer les voix… » (opens Voix reconnues).
- **Banner** above the record card while the offer or enrolment is open: the step, the first name, the sentence to read, and the buttons.
- **Réglages › Écoute** gains « Saluer au démarrage », with a tooltip.
- **Réglages › Voix reconnues** gains the « Proposer un profil aux nouvelles voix » checkbox, with a tooltip.
- **A « Paramètres de Marie » subtitle** at the top of Réglages, so it is clear whose settings are being edited.

## Risks / Trade-offs

- **A wrong recognition changes settings.** A misrecognised voice would switch to someone else's settings for that answer. The existing similarity threshold already guards the greeting, and the window always shows the active profile, which can be changed back from the menu.
- **The pipeline reads per-person options after identification.** This touches the start of `AnswerPipeline.RunAsync`, which is latency-sensitive. Reading settings from a callback is cheap, and tests check that the request's original values are used when the callback returns null.
- **Transcriber switch lags by one question.** This is accepted and documented in the setting's help.
- **First name from speech can be mangled by transcription** (« Mari », « Marie »). The confirmation step and up to three retries cover it. The name can still be renamed in Voix reconnues.
- **Background noise after the offer** could be taken as « autre ». The noise is then answered as a question, which is no worse than today. The offer is not repeated in the session.
- **Two apps, one voice print file.** The web app may enrol voices that have no settings yet. That case is covered by "copy the guest settings on first activation".
