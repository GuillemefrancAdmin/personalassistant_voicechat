# Proposal

## Why

When the app recognises the user's voice, nothing clearly says so. The profile changes in the side bar, and the model is only asked to use the name, which it may not do. The user cannot tell whether they were recognised. A noise with no words also triggered the registration offer.

## What Changes

- When a voice is recognised, the assistant welcomes that person by name before the answer, for example « Content de te revoir, François ! ». The window shows the same welcome as a notice. A person is welcomed once until another person speaks or the app restarts.
- The welcome phrases are a setting the user edits (`WELCOME_TEXT`, phrases separated by « | », with {prenom}, {bonjour} and {nom}).
- When the welcome is said, Gemma does not get the name for that answer (it says it anyway when told not to), and the relay model gets it as context only, so the name is not said twice.
- The registration offer needs a question that was heard: a recording with no words never triggers it.
- A `welcomed` event for agents.

## Capabilities

### New Capabilities

### Modified Capabilities
- `user-profiles`: a spoken welcome when a voice is recognised.
- `voice-registration`: no offer for a recording with no words.
- `local-control`: the `welcomed` event.

## Impact

- **Core:** `AppSettings`, `SettingsCatalog`, `SettingsHelp`, and the phrase helper in `Text` (`StartupGreeting`, with a new `Welcome`). In `AnswerPipeline`, the greeting decision.
- **App:** `MainViewModel` (the welcome on `SpeakerIdentified`, and the offer condition).
- **Tests:** Core.
