# Design

## Context

- **Voice registration** (`Core/Speakers/VoiceRegistration.cs`, `App/ViewModels/MainViewModel.Registration.cs`) is a small state machine. The view model routes the next hands-free recording to it, uses quick reply matching (`RegistrationReplies.Quick`) before asking Gemma, speaks fixed lines from `RegistrationLines`, has a 30 s timeout and a banner, and reports `registration_*` events. The onboarding follows the same pattern and starts where registration ends (`RegistrationOutcome.Created`, or the window's enrolment saving a profile).
- **Per-person settings** are `PersonalSettings` in `profiles.json`, keyed by voice id. The guest's copy lives in `UserPreferences`. The assistant's name, character and tu/vous are `.env` settings (`AppSettings`), read once at startup and used by `SpeakerPrompts.WithAssistant(system, settings, …)`.
- **Memory**: the LiteLLM proxy's Mem0 hook stores facts from relay-model exchanges. It can be given context (`X-Mem0-Context`) or told to store nothing (`X-Mem0-Readonly`). The app has one Mem0 user for everyone, so facts are not kept apart by person (see Risks).
- **Command training**: `CommandTraining.Train(command, heard)` turns recognizer results into a threshold, saved in `voice-commands.json`. The window's training records with push-to-record.

## Goals / Non-Goals

**Goals:**
- One onboarding engine where a step is a self-contained unit, so a fourth step means adding one class and one entry in the order.
- The flow is fully testable in Core without audio: text in, lines to say and effects out.
- Per-person assistant identity with no restart, falling back to the computer's values.

**Non-Goals:**
- Separating Mem0 memories by person (a proxy change, out of scope).
- Training all 17 voice commands during onboarding: the window's « Entraîner les commandes » stays for that.
- Making the startup greeting or the Phrases per person.
- A new voice catalogue with gender or style metadata: voices are offered by listening.

## Decisions

### D1. A step-based engine in Core, driven like registration
`Core/Onboarding/` holds:
- `VoiceOnboarding`: owns the profile id, the ordered steps, the current step, pause/cancel/timeout, and the progress.
- `IOnboardingStep`: `Start()`, `Hear(string transcript)`, `Skip()`. Each returns an `OnboardingTurn` (lines to say, a question to show, and effects such as `SaveAnswer`, `SetAssistantName`, `PlayVoiceSample`, `TrainCommand`, `StepDone`).
- Three steps: `AboutYouStep`, `AssistantStep` (sub-parts name → character → tu/vous → voice), `CommandsStep`.
- `OnboardingLines`: the fixed French phrases.
- `OnboardingReplies`: quick matching of passer / plus tard / annuler / oui / non / garde / ordinals.

The view model (`MainViewModel.Onboarding.cs`) turns effects into actions: it saves to the profile store, posts the memory note, plays samples, and runs the command recognizer. It also owns the timers and the banner, and reports events.

*Why:* this is the registration's proven shape (pure state machine plus a view-model adapter), which keeps the logic testable against `FakeController`. *Alternative:* one large generic "dialog script" interpreter (data-driven steps). Rejected for now: the steps need custom behaviour (voice samples, recognizer training, Gemma calls), and a script language would be more code than three classes. The step interface still leaves room for it later.

### D2. Reply routing: control words first, then the step
Each recording during onboarding goes through `OnboardingReplies.Quick` for « passer », « plus tard », « annuler » (and, where a step asks yes/no, « oui »/« non »). Anything else goes to the current step as free text. There is no « Other → close » rule like registration has, because a free answer such as « je travaille à Québec » is exactly what is expected. Voice commands are suppressed while onboarding is open, except that `CommandsStep` runs the Vosk recognizer itself on its samples. The transcript comes from Whisper as usual. Gemma is used only where the reply needs interpretation (D4, D5).

### D3. Per-person assistant identity with nullable overrides
`PersonalSettings` gains `AssistantName`, `AssistantSex`, `AssistantCharacter`, `AssistantTutoiement` (all nullable: null means use the computer's value), `Sex` (the person's: `homme`, `femme` or null), `About` (string), and `Onboarding` (`{ done: [steps], state: none|paused|cancelled|declined }`). An `AssistantIdentity` record (name, sex, character, tutoiement) is resolved from the active profile plus `AppSettings`, and `SpeakerPrompts.WithAssistant` takes that record instead of reading `AppSettings` directly. Every caller (opener, continuation, speculation, search continuation, nudges, welcome {nom}) passes the active identity. For the guest, editing Identité keeps writing `.env` and now also updates the in-memory value, so it applies at once.

*Why nullable:* a profile that never chose keeps following the computer's value (spec scenario « Computer's value followed »). Copying the values at profile creation would freeze them.

### D4. Character: presets or Gemma-written instruction
There are four presets (calme, enjoué, direct, chaleureux), each a short French instruction kept in `DefaultPrompts`. The reply is matched against preset keywords first. Otherwise Gemma rewrites the person's words into a one- or two-sentence character instruction (`ONBOARDING_CHARACTER_PROMPT`), stored as `AssistantCharacter`. The assistant confirms in a short line.

### D5. Name extraction reuses registration's
The assistant's name is taken with `NameExtraction.Quick` and the Gemma fallback (with a prompt variant: « appelle-toi Léa », « Léa c'est bien »), then confirmed like the person's own name. It is sanitised as `SpeakerPrompts.Sanitize` does today.

### D6. Voice choice by listening
`AssistantStep` asks the view model for the voice list (max 6 offered). For each voice it says « Voix N : {sample} » with that voice, then asks « Laquelle préfères-tu ? ». It accepts an ordinal or number (« la deuxième », « 2 »), or « celle-là » / « oui » right after a sample when samples are played one at a time with a pause. « répète » replays them. The choice sets the per-person `Voice`.

### D7. About-you answers: card plus memory note
Each answer is appended to `About` as `« {topic} : {answer} »`. The topic is a short label paired with each question in `ONBOARDING_ABOUT_QUESTIONS` (format `topic=question|…`, with defaults built in). The memory note is a single non-streamed relay-model request carrying `X-Mem0-Context` = the question and a user message written as « {Prénom} : {answer} ». The model's reply is discarded, and the request does not wait on the flow: it runs fire-and-forget, with failures logged. The note names the person because Mem0's user is shared.

*Alternative:* a direct Mem0 API call. Rejected: the app talks only to LiteLLM (project rule), and the proxy's extraction, dedupe and context rules already apply on this path.

### D8. Card in prompts
`SpeakerPrompts.Apply` gains the card: after the speaker-context sentence, « Ce que {prénom} a dit de lui-même : … » (prompt text `SPEAKER_ABOUT_PROMPT`), capped at 600 characters. It applies only for the active recognised profile.

### D9. Commands step with hands-free samples
For each of stop, pause, continue, redis (repeat) and the help command (said « quelles sont les commandes »: « aide » is only its label in the window), the assistant says one line explaining the command, then asks for it twice. Each hands-free recording goes to the Vosk recognizer unrestricted by thresholds, and the two results go to `CommandTraining.Train`, the same code the window uses. If neither try is recognised, it suggests `Result.Suggestions[0..1]` once and moves on. The step saves `voice-commands.json` once at its end. It is skipped (explain only) when `VoiceCommandsEnabled` is false or the model is unavailable.

### D10. Resume offer
After a welcome, if the profile's onboarding state is `paused` and it has not been offered this session, the assistant says « On finit de faire connaissance ? ». The yes/no/never reply reuses `RegistrationReplies`. `declined` (« ne plus demander ») and `cancelled` are never offered on their own.

### D11. Control
- `start_onboarding(id, step?)` and `set_speaker_details(id, about?, sex?)` are new tools, backed by `IAssistantController` and implemented in `AssistantControlAdapter` on the view model's command paths.
- `assistant_name`, `assistant_sex`, `assistant_character` and `tutoiement` are added to `set_options` (`ControlTools.OptionNames`).
- `get_state.onboarding` is `{ profile, step, question }` or null. `list_speakers` items gain `about`, `sex` and `onboarding`.
- New events: `onboarding_step`, `onboarding_answer`, `onboarding_ended`.
- `ControlCoverage` entries are added for « Faire connaissance », the banner's three buttons, the card and sex editors, and the Identité fields (sex included).

### D12. Sex of the person and of the assistant
- **The person:** the about-you step opens with « Tu es un homme ou une femme ? ». `OnboardingReplies` maps homme / un homme / masculin and femme / une femme / féminin, and « passer » leaves it null. It is saved to `Sex` and never sent to memory (the card and memory notes are for what the person tells about their life). `SpeakerPrompts.Apply` adds one sentence after the speaker context (`SPEAKER_SEX_PROMPT`, e.g. « {prénom} est une femme : accorde au féminin ce qui la concerne. »), and nothing when it is null.
- **The assistant:** `AssistantStep` asks right after the name. `WithAssistant` adds `ASSISTANT_SEX_PROMPT` (« Tu es une femme : accorde au féminin ce que tu dis de toi. », or the masculine version) from the resolved identity. `ASSISTANT_SEX` defaults to `homme` to match « Georges ».
- **Effects of the onboarding answer:** it sets this person's `FaceBuiltIn` (`female`/`male`) and orders the voice offer (D6): voices whose name contains female/femme/woman, or male/homme/man (case-insensitive, `female` checked before `male`), come first, and the rest keep their order. Editing the sex by hand in Identité changes only the grammar. Face and voice stay separate choices there, so a hand-picked VRM or voice is never overwritten.
- *Why not gender metadata from the voice service:* Voice Studio's list gives names only. Ordering by name is a hint, and all voices are still offered.

### D13. Date of entry into service from the enrolment date
The voice profile store already saves `created` (UTC) for every profile, including those enrolled before this change, so nothing new is stored and nothing is asked. `SpeakerPrompts.Apply` adds `SPEAKER_SINCE_PROMPT` (« Tu es au service de {prénom} depuis le {date}, soit {durée}. ») after the speaker context. The date is written in French on the local calendar (`FrenchDates`), and the duration is rounded: « aujourd'hui », « N jours », « N semaines », « N mois », « N ans et M mois ». Voix reconnues shows the date read-only, and `list_speakers` reports it as `in_service_since` (ISO date). *Alternative:* a separate « date de mise en service » field that the user can edit. Rejected: you asked for it to be automatic, and the enrolment date is what was asked for.

## Risks / Trade-offs

- [Shared Mem0 user: Marie's facts can come back in François's answers] → notes name the person (« Marie est infirmière »), and the card (per person, local) is the reliable source in prompts. Separating memories by person is a later proxy change.
- [A free answer that happens to be « passer » or « plus tard »] → the quick matcher requires the whole reply to be the control phrase, as registration does.
- [Whisper mishears a name or a character description] → names are confirmed aloud, and everything can be fixed afterwards in Assistant › Identité and the card.
- [Onboarding is long: about 4 questions + 4 choices + 5×2 commands] → each part can be skipped, « plus tard » keeps progress, and the steps end with no extra confirmation.
- [Voice samples cost TTS time] → short fixed samples, at most 6 voices, played in sequence.
- [Prompt growth from the card] → 600-character cap. Only the active person's card is included.
- [Voice names don't say their sex] → only the order changes; every voice is still offered and heard.
- [Per-person identity touches every prompt builder] → one resolver (`AssistantIdentity`) and existing prompt tests are extended to cover both sources.

## Migration Plan

Existing `profiles.json` entries load with the new fields null or empty (sex not said, assistant sex from `ASSISTANT_SEX`): they follow the computer's identity and have no onboarding progress. Existing profiles are **not** onboarded automatically. They can start it from Voix reconnues. Rollback: older versions ignore the unknown JSON fields.
