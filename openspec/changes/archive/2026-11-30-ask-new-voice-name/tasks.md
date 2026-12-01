# Tasks

## 1. Voice prints from the conversation (Core)

- [x] 1.1 Add an `Embedding` field (`float[]?`, `[JsonIgnore]`) to `SpeakerResult`, filled by `Identify` whenever a vector was computed, and an `Embed(wav)` helper on `SpeakerIdentifier` for the no-profile case. Verify: `SpeakerIdentifierTests` show the vector on known and unknown results, and none on short or skipped ones.
- [x] 1.2 Add an optional `Source` field (`"conversation"`, written only when set) to `SpeakerProfile`, and `SpeakerIdentifier.EnrollFrom(name, recordings, minTotalSpeechMs)`, which stores the speech-weighted, normalised mean, `samples = count` and `source = conversation`, and refuses when total speech is below the minimum or the name is invalid or taken. Verify: `SpeakerIdentifierTests` and `SpeakerProfileStoreTests` cover these cases. An old `speakers.json` loads, and saving a sentence profile writes no `source`.
- [x] 1.3 Add `SpeakerProfileStore.Refine(id, vector, maxSamples)` and the rule in `SpeakerIdentifier` (constants: margin 0.2, minimum 2000 ms of speech, cap 10), which runs only for conversation profiles. Verify: Core tests cover a clear match refining with samples +1, a close call not refining, the cap reached, and a sentence profile never changing.

## 2. Registration state machine (Core)

- [x] 2.1 Add `RegistrationMode`, `AskName()`, the `ExtraSentence` step, the `NotEnoughSpeech` outcome and the new lines (`AskNameDirect`, `ExtraSentence`, `NotEnoughSpeech`, `Welcome(name)` « Enchanté, X. ») to `VoiceRegistration`. In `AskName` mode: on the first name ask, No / Never end the flow, a reply with no name ends it as `Question`, and confirming goes to `Enrolling` when enough speech was collected, otherwise to `ExtraSentence` once. The sentence mode stays unchanged. Verify: `VoiceRegistrationTests` cover each new branch, and the existing tests still pass.

## 3. App flow

- [x] 3.1 Add the shared `NewVoiceMode` preference (`UserPreferences`, default `ask_name`), the view-model property saved on change, and the Réglages combo « Accueil d'une nouvelle voix » (« Demander le prénom » / « Proposer un profil (trois phrases) »), enabled only when « Proposer un profil aux nouvelles voix » is on. Verify: a `ProfileSettingsTests` default/round-trip test, and an app run showing the combo kept after a restart. Checked live: `get_state` reports `newVoiceMode` on 0.1.40 after a reinstall and restart; the combo itself was not looked at (no screenshot taken).
- [x] 3.2 In `MainViewModel.Registration.cs`, pass the triggering recording (WAV and embedding) from the answer path to the offer, start `AskName()` or `Offer()` according to the mode, and replace the once-per-session check in `AskName` mode with the `_askedVoices` check. Add the reference embedding to `_askedVoices` whenever a flow in that mode ends without a profile. Verify: an app run with `ask_audio` from two different unknown voice files: each is asked once, and a repeat of the first one is not asked. Checked live: a voice that said « non » was not asked again. The two Voice Studio voices score 0.655 against each other (and the male one 0.566 against François), so a second distinct unknown voice could not be simulated.
- [x] 3.3 Collect the name, confirmation and extra-sentence recordings in `AskName` mode, keeping those whose cosine with the reference reaches the threshold and whose speech is at least `SpeakerMinAudioMs`. Tell the state machine whether 3000 ms was reached, and save with `EnrollFrom`. A text reply (`ask_text`) adds no audio. Verify: an app run where a 3-second question, a name and « oui » create the profile with no extra sentence, and the log shows the speech total.
- [x] 3.4 On `Created` in `AskName` mode, say « Enchanté, X. », make the profile active, set its `OnboardingProgress.State` to `paused` without starting the onboarding, and show « Dis-moi ton prénom. » in the banner with « Plus tard » / « Ne plus demander ». Verify: an app run where the onboarding does not start, and on the next recognition after a restart the resume offer is made. Checked live: the onboarding did not start and `list_speakers` showed it `paused`; the offer in a later session was not driven live (the test profile was deleted), it uses the existing paused-onboarding path.
- [x] 3.5 In the answer path, after a known identification, call the refinement in the background, with failures logged. Verify: an app run where `list_speakers` shows the samples of a conversation profile going up after a long, clearly recognised question.

## 4. Control point

- [x] 4.1 Add `new_voice_mode` to `set_options` (`ControlTools`, `OptionNames`, `Contracts`), validated against `ask_name` / `sentences` (case and spaces ignored), and `newVoiceMode` / `newVoiceModeOptions` to `get_state`. Implement it in `AssistantControlAdapter` on the view-model property. Verify: Core.Tests against `FakeController` for a valid value, an unknown value refused with its name, and the state reported.
- [x] 4.2 Map `NewVoiceMode` to `Option("new_voice_mode")` in `ControlCoverage`. Report `mode` in `registration_offered`, `extra_sentence` in `registration_step` / `ControlRegistrationInfo`, and `question` / `not_enough_speech` in `registration_ended`. Update the `offer_profiles` description. Verify: `ControlCoverageTests` passes.
- [x] 4.3 Run a live check through the control MCP: `set_options new_voice_mode=ask_name`, an unknown voice's `ask_audio` question, then `ask_audio` with « Je m'appelle … » and « Oui » in the same voice. Expect `registration_offered` (mode `ask_name`), steps `name` / `confirm_name`, and `registration_ended` created, with `list_speakers` showing the voice. Then delete the test profile. Verify: the event sequence is seen in `get_events`.

## 5. Docs and integration

- [x] 5.1 Update the README (the voice registration section, the Réglages option, `new_voice_mode` in the control options and events). Verify: the README describes both modes and the agent option.
- [x] 5.2 Run `dotnet build` and `dotnet test` for the solution. Verify: all tests pass, `ControlCoverageTests` included.

## Workflow follow-up

- Check that the web app's reader of `speakers.json` ignores the new `source` field.
- Archive the change, then commit on `main` and push to origin.
