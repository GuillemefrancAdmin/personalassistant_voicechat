# Design

## Context

The spoken registration already exists (see `openspec/specs/voice-registration/spec.md`). It works like this:

- `VoiceRegistration` (Core) is a state machine with these steps: Offered → AskingName → ConfirmingName → Reading →
  Enrolling.
- `MainViewModel.Registration.cs` (App) gives it a voice, ears, a banner and storage.
- `ShouldOfferRegistration` triggers it after an answer, once per session (`_registrationOffered`).
- `SpeakerIdentifier.Enroll` requires exactly 3 recordings, each with at least 2 s of speech, and stores the
  normalised mean of their embeddings with `samples = 3`.
- `SpeakerResult` carries the id, name and score of a recording, but not its embedding.
- The answer path in `MainViewModel.cs` (around lines 2581 and 2791) calls `HandleRegistrationInputAsync` before
  answering, and `ShouldOfferRegistration` after answering.

## Goals / Non-Goals

**Goals:**
- Reuse the existing state machine, banner, events and reply classifiers. The new mode is a second entry point and
  a second way to finish, not a parallel flow.
- Keep the three-sentence path unchanged and selectable.

**Non-Goals:**
- Telling voices apart inside one recording (diarisation). A recording still has one speaker.
- Asking in the middle of an answer. The name is asked only after the answer has been spoken, as the offer is today.
- Writing the voice prints of declined voices to disk.

## Decisions

### 1. One state machine, with a mode
`VoiceRegistration` gets a `RegistrationMode` (`Sentences`, `AskName`) chosen when the flow starts:

- `Offer()` keeps the current behaviour.
- A new `AskName()` goes straight to `AskingName`, saying `RegistrationLines.AskNameDirect` (« Je ne reconnais pas ta
  voix. Comment t'appelles-tu ? »).
- In `AskName` mode, the « oui » at `ConfirmingName` leads to `Enrolling` when enough speech has been collected, or
  to a new step, `ExtraSentence`, which is asked once.
- `HearName` in `AskName` mode gets a first-ask rule. A quick No/Never reply ends the flow as Declined/Never. No name
  at the first attempt ends it as `Question`. After the first attempt, the existing retry applies.
- New outcome: `NotEnoughSpeech`.
- `Enrolled()` says « Enchanté, X. » in this mode.

Alternative considered: a separate state machine class. Rejected because it would duplicate the confirmation, retry
and cancel logic, which has already been tuned.

The state machine stays audio-free. The view-model tells it whether enough speech has been collected, through a
boolean passed to `Reply(Yes)` / `ExtraChecked(bool)`, the same way `RecordingChecked(bool)` works today.

### 2. Voice print from the collected recordings
- `SpeakerResult` gets an `Embedding` field (`float[]?`, `[JsonIgnore]`, never in stats or logs). `Identify` fills it
  when an embedding was computed.
- When the flow starts, the view-model keeps the triggering question's WAV and embedding as the reference.
- Each later recording in the flow (name reply, confirmation, extra sentence) is embedded. It is kept if its cosine
  with the reference is at least the recognition threshold, so a different person answering for the guest is left
  out. Short replies (« oui ») may be below the embedder's useful length. They are kept only when their own speech is
  at least `SpeakerMinAudioMs`. Otherwise they are not used, and nothing is said about it.
- "Enough" means the kept recordings add up to at least 3000 ms of speech.
- New method `SpeakerIdentifier.EnrollFrom(name, recordings, minTotalSpeechMs)` stores a speech-weighted, normalised
  mean of the embeddings, with `samples = recordings.Count` and `source = "conversation"`. The existing `Enroll`
  stays unchanged for the sentence paths.

Alternative considered: concatenate the WAVs and embed them once. Rejected because silence between recordings and
level changes hurt ECAPA-type embedders. A weighted mean of per-recording vectors matches what `Enroll` already does.

### 3. Refinement
- `SpeakerProfile` gets an optional `Source` field (`"conversation"` or null), with
  `JsonIgnore(WhenWritingNull)`, so files written for sentence profiles stay byte-for-byte as they are today.
- New method `SpeakerProfileStore.Refine(id, vector, maxSamples)`. It computes
  `normalize(old * n + new) / (n + 1)`, increments `samples` up to 10, and saves.
- After `Identify` in the answer path, refinement runs on a background task when all of these hold: the result is
  known, the profile's source is `conversation`, its score is at least threshold + 0.2 (0.7 with the default threshold of 0.5; live testing showed two different voices scoring 0.655, so 0.05 let another voice refine the print), its speech is at least
  2000 ms, and its samples are below 10.
- The margin and the cap are constants in `SpeakerIdentifier`, not settings. They can be promoted to settings later
  without changing the spec.

### 4. Voices already asked
- `MainViewModel` keeps a `List<float[]> _askedVoices` in memory for the session.
- When a flow in `AskName` mode ends without a profile, the reference embedding is added to the list.
- `ShouldOfferRegistration` in `AskName` mode replaces the `_registrationOffered` check with: the triggering
  recording's embedding has cosine below the threshold with every entry in `_askedVoices`. A voice that just got a
  profile is recognised from then on, so it does not need to be in the list.
- In `Sentences` mode the `_registrationOffered` check stays as it is.
- For the no-profile case (`speaker is null && !HasProfiles`), there is no embedding yet. The view-model computes one
  for the triggering WAV when the offer starts, using the same embedder.

### 5. Onboarding deferred
On `Created` in `AskName` mode, `FinishRegistration` sets the new profile's `OnboardingProgress.State = "paused"`
instead of calling `StartOnboardingForNewProfileAsync`. The existing "unfinished onboarding offered again" path then
offers it the next time the person is recognised. No new onboarding code is needed.

### 6. Setting and control
- `UserPreferences.NewVoiceMode` is a string, `"ask_name"` (default) or `"sentences"`, shared by the computer like
  `OfferProfiles`.
- The view-model exposes `NewVoiceMode`, and the Réglages view shows a combo under « Proposer un profil aux nouvelles
  voix », enabled only when that option is on.
- Control: a `new_voice_mode` parameter on `set_options` (added to `OptionNames`), validated against the two values
  (case and spaces ignored), and `NewVoiceMode` and `NewVoiceModeOptions` in the state.
- `ControlCoverage` maps the `NewVoiceMode` setting to `Option("new_voice_mode")`.
- Events: `registration_offered` gains `mode`, `registration_step` can report `extra_sentence`, and
  `registration_ended` can report `question` and `not_enough_speech`. `ControlRegistrationInfo` maps the new step.

## Risks / Trade-offs

- [A print from 3 to 6 s of conversational speech is weaker than one from three read sentences, so it can be
  confused with a similar voice] → Refinement uses only clear matches (+0.2 margin). The user can switch to the
  sentence mode, re-enrol, or delete the profile in Voix reconnues.
- [A weak print could make a known voice, such as François, match the guest] → Identification already picks the best
  score among all profiles, and François's own print, from sentences, stays as it is. Refinement never uses a
  recording that matched another profile better.
- [A noisy room could make someone be asked twice, if their second recording falls below the threshold against their
  first] → The cost is one extra question. "Plus tard" adds the new print to the list too.
- [The web app reads the same profile file] → The new `source` field is optional, and existing readers ignore unknown
  JSON fields. Check the web app's reader before archiving.
- [« Elle s'appelle Marie » said by François is a valid name reply] → The name is taken from it, but François's audio
  is not used for the print. If only his audio was collected, the flow asks for the extra sentence from the guest.

## Migration Plan

- Existing installs have no `NewVoiceMode` in their preferences and get `ask_name`. This changes the default behaviour
  for existing users, which is what the user asked for. Rollback: set the choice back to « Proposer un profil (trois
  phrases) » in Réglages, or call `set_options new_voice_mode=sentences`.
- Profile files need no migration.
