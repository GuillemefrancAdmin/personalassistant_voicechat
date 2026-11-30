# Proposal

## Why

Registering a new person today ends once their voice is saved: « C'est noté, Marie. ». The assistant then knows a first name and nothing else. It has the computer's name and character and a voice nobody chose, and the person has to discover the voice commands alone. The first minutes are when someone is most willing to talk about themselves and set things up, so the assistant should use them to get to know the person, let them shape their own assistant, and teach them the commands. All of it by voice, like the registration.

## What Changes

- **A spoken onboarding (« Faire connaissance ») after every new profile.** It runs right after a voice profile is created, by voice or in the window, as a series of steps. Each step can be skipped (« passer »), and the whole flow can be put off (« plus tard ») or stopped (« annuler »). Finished steps are remembered for each profile, and an unfinished onboarding is offered again the next time the person is recognised. The steps are an ordered list, so later steps can be added without reworking the flow.
  1. **About you:** whether they are a man or a woman (saved on the profile, so French agreement is right; « passer » leaves it unset), then a few short questions (what they do, where they live, what they like, anything that helps the assistant help them; the list can be changed in settings). Each answer is saved on the person's profile card (« À propos ») **and** sent to the long-term memory, naming the person.
  2. **Your assistant:** the assistant's name for this person, its sex (it speaks of itself with the matching agreement, matching voices are offered first, and the person's built-in face follows), its character (a few presets or the person's own words), « tu » or « vous », and the voice, chosen by hearing each available voice say a sample.
  3. **Voice commands:** the assistant explains the essential commands (stop, pause, continue, redis, and « quelles sont les commandes », the help command), has the person say each one twice to train them on their voice, and suggests a synonym when one is not recognised. Without the command model, it only explains them.
- **The assistant's name, sex, character and « tu »/« vous » become per-person settings**, like the voice. They apply at once, with no restart. The computer's values (`ASSISTANT_NAME`, the new `ASSISTANT_SEX` « homme » by default, `ASSISTANT_CHARACTER_PROMPT`, `ASSISTANT_TUTOIEMENT`) stay the defaults for the guest and for new profiles. The startup greeting still uses the computer's values, because nobody is recognised yet at launch.
- **A profile card.** Each recognised voice gets an « À propos » text and a sex (homme / femme / not said), editable in Voix reconnues and given to the models as context when that person speaks.
- **Date of entry into service.** The day a voice is enrolled is, automatically, the day the assistant entered that person's service. Existing profiles already record it. The models are told it (« au service de Marie depuis le 30 novembre 2026 »), Voix reconnues shows it, and `list_speakers` reports it.
- **In the window:** an onboarding banner (step, question, « Passer », « Plus tard », « Annuler »), and « Faire connaissance » on each profile in Voix reconnues to start or finish it later.
- **For agents:** `start_onboarding`, onboarding events and state, `set_options` for the assistant's name, sex, character and tu/vous, and `set_speaker_details` to set a profile's card and sex.

## Capabilities

### New Capabilities
- `voice-onboarding`: the spoken onboarding after a new profile: its steps, how replies are taken, skip / later / cancel, progress kept for each profile, resuming, the profile card, and the window's banner and button.

### Modified Capabilities
- `voice-registration`: a profile created by voice goes on to the onboarding instead of ending at the greeting.
- `user-profiles`: per-person settings gain the assistant's name, sex, character and tu/vous, the person's sex, the profile card and the onboarding progress.
- `spoken-answers`: the assistant's name, character and tu/vous come from the active person (the computer's values otherwise); the person's card, the assistant's sex, the speaker's sex and the date the assistant entered their service are given to the models.
- `app-window`: Identité gains the assistant's sex; its name, sex, character and tu/vous apply at once to the active person; only the identity sentence and Phrases still wait for a restart.
- `local-control`: onboarding tool, events and state; per-person assistant identity options (with `assistant_sex`); read and set a profile's card and sex.

## Impact

- **Core:** new `Onboarding/` (flow state machine, steps, phrases, reply parsing, memory note). `PersonalSettings` (assistant identity, card, onboarding progress). `SpeakerPrompts.WithAssistant` reads the active person's values. `AppSettings`/`SettingsCatalog` gain the onboarding questions and prompts. `CommandTraining` is reused.
- **App:** `MainViewModel.Onboarding.cs` (next to `.Registration.cs`), the banner in `MainWindow.xaml`, Voix reconnues (card and button), the Assistant view's Identité binding, `AssistantControlAdapter`, `ControlCoverage`.
- **Control:** `ControlTools` (`start_onboarding`, the profile card tool, `OptionNames`), `Contracts`, events.
- **Memory:** the app's one Mem0 user is shared by everyone, so the notes it stores name the person (« Marie est infirmière »), and stored facts can't be split by person. The memory proxy itself does not change.
- **Tests:** Core (flow, reply parsing, prompts with per-person identity, card in prompts, FakeController), App (`ControlCoverageTests`).
