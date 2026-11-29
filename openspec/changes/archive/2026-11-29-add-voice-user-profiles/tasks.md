# Tasks

## 1. Profile settings storage (Core)

- [x] 1.1 Add `PersonalSettings` (the 15 per-person fields) and `UserPreferences.Personal` / `WithPersonal`. Add `OfferProfiles` (default true) to `UserPreferences`. Verify: a Core test shows an old `preferences.json` without the new fields loads with `OfferProfiles = true`, and its `Personal` matches its fields.
- [x] 1.2 Add `ProfileSettingsStore`, which reads and writes `profiles.json` next to the preferences, keyed by voice id. It provides `Get`, `Set`, `Remove` and `GetOrCopy(id, guest)`, with atomic writes; an unreadable file is set aside as `.broken-<time>`. Verify: Core tests for the round trip, settings kept across a rename (same id), removal, copy on first use, and the broken-file fallback.

## 2. Active profile in the app

- [x] 2.1 In `MainViewModel`:
  - add `ActiveProfileId` / `ActiveProfileName` and `ApplyProfile(id, cause)`;
  - guard the `On…Changed` handlers with `_applyingProfile`;
  - make `SavePreferences()` write the per-person fields to the guest or to the active profile in `ProfileSettingsStore`.

  Verify: an App test or a manual check through MCP shows that turning relay off for profile A leaves it on for B.
- [x] 2.2 Delete a voice → remove its settings; if it was active, apply the guest (cause `deletion`). Enrol in the window → store a copy of the current settings under the new id. Verify: a Core test against `FakeController` or a live MCP check with `delete_speaker`.
- [x] 2.3 Speech captures its voice and chunking for each message when its first chunk is queued, so a switch does not change an answer already being spoken. Verify: a Core test of the speech queue with a voice change between two messages.

## 3. Switch on a recognised voice (pipeline)

- [x] 3.1 Add `AnswerRequest.SettingsFor`. After identification, a known speaker other than the active one makes this answer use their relay, web search, page reading, automatic search and memory citation values. Keep the 50 ms grace unchanged. Verify: LlmTests show a known speaker with relay off produces no continuation request, a null callback keeps the request's values, and unknown or short recordings keep the request's values.
- [x] 3.2 Handle `SpeakerIdentified` in the view model: call `ApplyProfile(id, "voice")` before the first delta is spoken. Verify: a live check with `ask_audio` and two enrolled test voices shows `profile_changed` before `completed`, and the answer's voice is the second profile's.

## 4. Spoken registration (Core)

- [x] 4.1 Add the `VoiceRegistration` state machine (Idle → Offered → AskingName → ConfirmingName → Reading 1–3 → Done) with a 30 s reply timeout, at most 3 name attempts, and `cancel` at any step. Verify: Core tests for every transition and outcome (created, declined, never, cancelled, timeout, question instead).
- [x] 4.2 Extend `SearchReplies.Quick` (or add `RegistrationReplies.Quick`) with « ne plus demander » / « ne me le demande plus » → never and « annuler » → cancel. Add `RegistrationReplyPrompt` to `DefaultPrompts` and the settings catalog, with help text and a description. Verify: Core tests for the quick words, and `Every_setting_has_a_description` passes.
- [x] 4.3 Add first-name extraction (strip « je m'appelle », « moi c'est », « c'est », punctuation; Gemma fallback beyond three words), checked with `CleanName` and the duplicate rule. Verify: Core tests on « Je m'appelle Marie. », « C'est Jean-Pierre », a duplicate, and an empty name.
- [x] 4.4 Add the spoken lines (offer, ask name, confirm name, name taken, read sentence N, too short, done, declined) as constants in French. Verify: they appear in the state machine tests' expected outputs.

## 5. Spoken registration (App)

- [x] 5.1 Factor the window enrolment's recording check and `Enroll` call out of `HandleEnrollmentRecordingAsync` into a shared method used by both flows. Verify: the existing enrolment tests and a window enrolment still pass.
- [x] 5.2 The offer trigger: after an answer to an unknown compared voice (or no profile yet, with the model available), when `OfferProfiles` is on, no offer has been made this session, and there is no enrolment, start the offer once the answer's speech ends. Verify: a live check with `ask_audio` of an unknown voice gives `registration_offered` after `voice_stopped`, and a second unknown question in the same session gives none.
- [x] 5.3 Route recordings (hands-free and push-to-talk) and `ask_text` to `VoiceRegistration` while it is open. Say its lines with the active voice, and hand an « autre » reply back to the answer path. Verify: a live run through MCP of the whole flow (oui, « Je m'appelle Test », oui, three WAVs) ends with `registration_ended` created and `list_speakers` showing « Test ».
- [x] 5.4 After creation: store a copy of the settings, apply the new profile, and reset `_previousSpeakerId`. Verify: `get_state` reports the new active profile, and the next answer greets by name.

## 5b. Startup greeting

- [x] 5b.1 Add `StartupGreeting` (default true) and the internal `LastGreeting` to `UserPreferences`. Add Core `StartupGreeting.Pick(now, last)` with about eight phrases. Verify: Core tests show « Bonjour » at 9 h and « Bonsoir » at 20 h, never the same phrase twice in a row, and no phrase containing « ? ».
- [x] 5b.2 Pass `launchedByRestart` from `App.xaml.cs` to the view model. At the end of the warm-up, say the phrase through the answer speech path with no history entry, and with barge-in and echo rejection as for answers. Skip and log when the option is off, after `--restart`, or when speech fails. Verify: a live start shows the `greeted` event and the phrase in app.log, and `restart` through MCP gives a `greeted` event marked skipped (restart).
- [x] 5b.3 Add the « Saluer au démarrage » checkbox in Réglages › Écoute, with a tooltip. Verify: it is remembered after a restart.

## 6. Window

- [x] 6.1 Active-profile chip in the side bar header, with a menu of the voices, « Invité » and « Gérer les voix… » (`SetActiveProfileCommand`). Add a « Paramètres de <nom> » subtitle in Réglages. Verify: a screenshot through agent-desktop shows the chip, and picking a voice switches Réglages.
- [x] 6.2 Registration banner (step, name, sentence, « Créer un profil » / « Plus tard » / « Ne plus demander » / « Annuler ») bound to the Accept / Decline / Never / CancelRegistration commands. Verify: a screenshot while the offer is open, and clicking « Créer un profil » moves to the name step.
- [x] 6.3 Checkbox « Proposer un profil aux nouvelles voix » in Voix reconnues, with a tooltip, and help texts for the new controls. Verify: the checkbox is remembered after a restart.

## 7. Local control

- [x] 7.1 Contracts and adapter:
  - `ControlState`: ActiveProfileId, ActiveProfileName, Registration, OfferProfiles;
  - `IAssistantController.SetActiveProfileAsync`;
  - the adapter, on the same code path as the window.

  Verify: Core.Tests against `FakeController`.
- [x] 7.2 `ControlTools`:
  - the `set_active_profile(id?)` tool (an unknown id is refused, naming it);
  - the `offer_profiles` and `startup_greeting` options in `set_options` and `OptionNames`;
  - descriptions of the new events in `get_events`;
  - per-person options documented as applying to the active profile.

  Verify: control tool tests updated (expected tool list, option names).
- [x] 7.3 Events: `greeted`, `profile_changed` (id, name, cause), `registration_offered`, `registration_step`, `registration_ended`. Verify: Core tests on the event payloads, and a live `get_events` during 5.3.
- [x] 7.4 `ControlCoverage` entries:
  - SetActiveProfile → Tool `set_active_profile`;
  - Accept / Decline / Cancel registration → Tool `ask_text` (spoken flow);
  - Never → Option `offer_profiles`;
  - `OfferProfiles` setting → Option `offer_profiles`;
  - `StartupGreeting` setting → Option `startup_greeting`; `LastGreeting` → Exempt (internal, like `TrayNoticeShown`).

  Verify: `ControlCoverageTests` passes.

## 8. Docs and release

- [x] 8.1 Update README (the startup greeting, profiles, spoken registration, which settings are per person, the new tool, option and events). Verify: the README section exists and names `set_active_profile` and `offer_profiles`.
- [x] 8.2 Run the full test suites (Core and App) and `openspec validate add-voice-user-profiles --strict`. Verify: all green.
- [x] 8.3 Build the installer with the version bumped, install silently, and check live through MCP with two test voices: switching, per-person relay, the offer, and spoken enrolment. Verify: the results are recorded in the change log or in the commit message.

## Workflow follow-up

- Archive with `openspec archive add-voice-user-profiles -y`, then commit on `main` and push to origin (never `.env`).
