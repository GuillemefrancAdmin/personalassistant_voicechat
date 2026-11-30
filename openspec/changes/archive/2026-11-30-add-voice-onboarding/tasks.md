# Tasks

## 1. Per-person assistant identity

- [x] 1.1 Add nullable `AssistantName`, `AssistantSex`, `AssistantCharacter`, `AssistantTutoiement` and the person's `Sex` to `PersonalSettings`, and `ASSISTANT_SEX` (default `homme`) to `AppSettings`/`SettingsCatalog`/`SettingsHelp` (round-trip in `profiles.json`, old files load as null). Verify: Core test loads an old `profiles.json` and saves/reloads the new fields.
- [x] 1.2 Add the `AssistantIdentity` resolver (active profile's values, else `AppSettings`). Make `SpeakerPrompts.WithAssistant` take it, and pass it from the opener, continuation, speculative, search continuation, nudge writer and welcome `{nom}`. Verify: Core tests show Léa for Marie and Georges for François in the opener and continuation prompts, « vous » vs « tu », the assistant's sex sentence (`ASSISTANT_SEX_PROMPT`) for Léa as a woman and the default man, and the computer's value followed when the profile has none.
- [x] 1.3 Add the sex selector (Homme / Femme) to Assistant › Identité, and bind Identité's name, sex, character and tu/vous to the active person, applied at once. For the guest, write `.env` and update the in-memory value. The name sentence and Phrases keep « Enregistrer » + restart. Verify: App run: change Marie's character, her next answer follows it without restart.
- [x] 1.4 Add `assistant_name`, `assistant_sex`, `assistant_character`, `tutoiement` to `set_options` (`ControlTools.OptionNames`), to `IAssistantController` and `AssistantControlAdapter`, and to `get_state`. Add `ControlCoverage` entries for the four Identité fields. Verify: Core.Tests against `FakeController`, `ControlCoverageTests` passes, and a live check through the control MCP (set Léa for Marie, switch to François, `get_state` shows Georges).
- [x] 1.5 Update the README (Assistant view, profiles, `.env` table notes). Verify: README describes per-person identity and the guest/computer fallback.

## 2. Profile card

- [x] 2.1 Add `About` to `PersonalSettings`. Add the card, and the speaker's sex sentence (`SPEAKER_SEX_PROMPT`, nothing when not said), to `SpeakerPrompts.Apply` after the speaker context (`SPEAKER_ABOUT_PROMPT` in `AppSettings`/`SettingsCatalog`/`SettingsHelp`, 600-character cap), for answers and relances. Verify: Core tests show Marie's card and « est une femme » in her prompts, no sex sentence for Paul (not said), none for the guest, François's absent when Marie speaks, and the cap applied.
- [x] 2.2 Add the date of entry into service: `SPEAKER_SINCE_PROMPT` in `SpeakerPrompts.Apply` from the voice profile's `created`, with the French date and the rounded duration. Verify: Core tests with a fixed clock for « aujourd'hui », days, weeks, months, years, and no date for the guest.
- [x] 2.3 Add the « À propos » editor and the sex selector (Homme / Femme / Non précisé), plus the read-only « Au service depuis le … », to each profile in Voix reconnues (a view-model command, saved to the profile). Verify: App run: edit François's card, restart, the text is kept.
- [x] 2.4 Add the `set_speaker_details(id, about?, sex?)` tool and `about`/`sex`/`in_service_since` in `list_speakers` (`IAssistantController`, adapter, `Contracts`), and the `ControlCoverage` entries for both editors. Verify: Core.Tests against `FakeController` (field left out unchanged, unknown sex refused), `ControlCoverageTests`, and a live check (set a card and a sex through the MCP, `list_speakers` shows it, the next answer's stats/log show it in the prompt).
- [x] 2.5 Update the README (Voix reconnues, card, sex and date of entry into service in prompts). Verify: README section present.

## 3. Onboarding engine, about-you step, and wiring

- [x] 3.1 Create `Core/Onboarding/` with `VoiceOnboarding`, `IOnboardingStep`, `OnboardingTurn`, `OnboardingLines`, `OnboardingReplies` (passer / plus tard / annuler / oui / non / ne plus demander, whole-reply match), and the `Onboarding` progress in `PersonalSettings`. Verify: Core tests cover step order, skip, pause keeps the steps done, cancel, timeout, and resuming at the first unfinished step.
- [x] 3.2 Implement `AboutYouStep`: first the sex question (homme / femme / passer, saved to `Sex`, never sent to memory), then `ONBOARDING_ABOUT_QUESTIONS` (`topic=question|…`, defaults built in, in `SettingsCatalog`). Answers go to the card as « topic : answer », with a short acknowledgement. Verify: Core tests for « une femme », « passer » on the sex, default and custom questions, skip saving nothing, the card lines, and no memory note for the sex.
- [x] 3.3 Add the memory note: a fire-and-forget relay-model request with `X-Mem0-Context` = question and the message « {Prénom} : {answer} », failures logged. Verify: Core test with a fake LLM client checks the headers and text, and that a failure does not stop the flow. Live check: after an onboarding answer, the proxy log shows the stored note.
- [x] 3.4 Add `MainViewModel.Onboarding.cs`: start after `RegistrationOutcome.Created` and after a window enrolment, route recordings to the onboarding (no exchange stored, commands suppressed), 60 s silence → pause, no relances or welcomes during it, and the resume offer after a welcome once per session. Verify: App run: register a new voice by voice, the onboarding starts, « plus tard » pauses, and the next recognition offers to resume.
- [x] 3.5 Add the banner (step, question, « Passer », « Plus tard », « Annuler » as `[RelayCommand]`s) and « Faire connaissance » on each Voix reconnues profile. Verify: App run: buttons act like the spoken replies. Checked live: the banner and its buttons render; a click was not exercised (mouse input is denied in this session), but each button calls the same flow as the spoken reply, which was driven live.
- [x] 3.6 Add `start_onboarding(id, step?)`, `get_state.onboarding`, the `onboarding_step` / `onboarding_answer` / `onboarding_ended` events, `onboarding` in `list_speakers`, and `ControlCoverage` entries for the banner buttons and « Faire connaissance ». Verify: Core.Tests against `FakeController` (unknown id/step refused), `ControlCoverageTests`, and a live check driving the about-you step with `ask_text` and reading the events.
- [x] 3.7 Update the README (onboarding section, settings table, control tools and events) and the voice-registration paragraph. Verify: README describes the flow and its agent tools.

## 4. Your-assistant step

- [x] 4.1 Implement the name part (current name said, `NameExtraction` plus a Gemma prompt variant, confirmation, « garde-le »/« passer » keeps it), saved to `AssistantName`. Verify: Core tests for « Appelle-toi Léa », confirm/deny, keep.
- [x] 4.2 Implement the assistant's sex part, right after the name: homme / femme / passer, saved to `AssistantSex`, setting this person's `FaceBuiltIn` to match. Verify: Core tests for « une femme » (sex and face set), « passer » (both unchanged).
- [x] 4.3 Implement the character part: four presets in `DefaultPrompts`, keyword match, otherwise Gemma rewrite (`ONBOARDING_CHARACTER_PROMPT`), saved to `AssistantCharacter`. Verify: Core tests for a preset match and a fake-Gemma rewrite.
- [x] 4.4 Implement the tu/vous part. Verify: Core tests for « vouvoie-moi », « tu », « passer ».
- [x] 4.5 Implement the voice part: voices matching the assistant's sex by name offered first (female/femme/woman, male/homme/man; `female` checked before `male`), samples « Voix N : … » in each voice (max 6), ordinal/number/« celle-là » choice, « répète », skipped with one voice or none, saved to `Voice`. Verify: Core tests for the order (female-standard first for a woman assistant), ordinals, numbers, agreement after a sample, and the one-voice skip. App run: the chosen voice says the next line.
- [x] 4.6 Live check through the control MCP: run the step with `ask_text`, then `get_state` shows the new name, sex, character, tutoiement, voice and built-in face for the profile only. Update the README for this step.

## 5. Voice-commands step

- [x] 5.1 Implement `CommandsStep` over stop, pause, continue, redis and « quelles sont les commandes »: an explanation line, two hands-free tries through the Vosk recognizer, `CommandTraining.Train`, one suggestion from `Suggestions` when not recognised, and a save at the end. Explain only when the option is off or the model is missing. Verify: Core tests with a fake recognizer for trained, not recognised (suggestion said once), and no model (no tries asked).
- [x] 5.2 Make sure a trained command does not act during its own training (« stop » must not stop the onboarding). Verify: Core test plus an App run: say « stop » when asked, the onboarding goes on. Checked live (a Core test cannot reach the view model's routing): « Stop. » said twice as samples trained stop and the onboarding went on.
- [x] 5.3 Live check: run the step through `ask_audio` with recorded samples, then `list_commands` shows the new thresholds. Update the README for this step.

## 6. Integration

- [x] 6.1 Full run in the real app with a new voice: registration → about you → assistant → commands, then ask « Comment tu t'appelles ? » and « Qu'est-ce que tu sais de moi ? ». Verify: the chosen name, the assistant's and the person's sex (agreement in the answers), character, tu/vous, voice, face and card are used, and François's profile is unchanged. Done with synthesised speech (a new female voice, Zoé, registered by voice, then every step): name, sex, « vous », voice, built-in face and card were used, and François's profile was unchanged. The test voice, its settings, its memory notes and the test thresholds were removed afterwards.
- [x] 6.2 Run all tests (`dotnet test PersonalAssistantVoiceChat.sln`) and bump the version in `Directory.Build.props`. Verify: all pass.

## Workflow follow-up

- Archive the change (sync the deltas into `openspec/specs/`), commit on `main` and push to origin.
