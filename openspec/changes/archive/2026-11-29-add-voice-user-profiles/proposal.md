# Proposal

## Why

The app already recognises enrolled voices, but the only effect is that the assistant greets the speaker by first name. Everything else is shared: one voice, one reactivity, one set of choices for the whole household. A new person also has to find « Voix reconnues » and enrol with the mouse. The user wants the app to know who is talking from their voice, to offer a newcomer a profile by voice, and to remember each person's own settings.

## What Changes

- **Speaker = active profile.** When the speaker of a question is recognised, the app switches to that person's profile and applies their settings, starting with the first question after launch. The window shows who is active. An unknown voice keeps the current profile.
- **Per-person settings.** These assistant-behaviour preferences are remembered per profile: voice, chunking, reactivity, expressive, relay, web search, page reading, automatic search, memory citations, conversation mode, acknowledgement, transcriber, face, avatar and built-in head. The rest stays shared by the computer: window layout (pane widths, side bar, history pane), hands-free and live, notification area, voice list address, voice commands, « Reconnaître les voix », and the server settings. A new profile starts from a copy of the settings in force. Changing a per-person setting changes it for the active profile only.
- **Guest settings.** With no profile active (no profile at all, recognition off, or nobody recognised yet), the settings are the computer's own ones, as today.
- **Spoken greeting at launch.** When the app is ready after starting, the assistant says a short introduction that invites the person to talk, for example « Bonsoir, je suis là. Dis-moi ce que je peux faire pour toi. ». The voice of the first reply then identifies the speaker. The phrase varies, uses « Bonjour » or « Bonsoir » depending on the hour, and is never a question. It is not said after a restart the app made itself (« Redémarrer » in Serveur). A « Saluer au démarrage » option controls it, on by default and shared by the computer.
- **Spoken offer to register.** The first time in a session that an unknown voice asks a question, the assistant answers it, then says « Je ne reconnais pas ta voix. Veux-tu créer un profil ? ». A « oui » leads into enrolment by voice: the assistant asks for the first name, repeats it for confirmation, then asks the person to read the three sentences, without the mouse. A « non » stops the offer until the next start, and « ne plus demander » stops it for good (a shared setting). A banner in the window offers the same thing, with buttons. Recognition must be on, and the speaker model available.
- **Local control.** Agents get:
  - the active profile in `get_state` and a `profile_changed` event;
  - `set_active_profile` (a profile id, or none for the guest);
  - the `offer_profiles` and `startup_greeting` options in `set_options`;
  - a `greeted` event with the phrase said at launch;
  - `registration_offered` and `registration_ended` events.

  Per-person options set through `set_options` apply to the active profile. Answering the offer goes through the existing `ask_audio`, `ask_text` and `record`.
- No **BREAKING** changes. Existing `preferences.json` files load unchanged, and their behaviour settings become the guest settings. A voice profile with no settings yet gets a copy of the guest settings the first time it is recognised.

## Capabilities

### New Capabilities
- `user-profiles`: per-person settings tied to a recognised voice, and the spoken greeting at launch that invites the first speaker to talk. Covers which settings are per person and which are shared, switching the active profile when the speaker changes, guest settings, how profile settings are stored, and what happens when a voice profile is deleted.
- `voice-registration`: offering registration to an unrecognised voice and the spoken enrolment flow. Covers when the offer is made, how often, and the yes / no / « ne plus demander » replies; asking for and confirming the first name, reading the sentences, and cancelling; and the window banner.

### Modified Capabilities
- `speaker-recognition`: identification now also chooses the active profile. A profile's name greeting stays as it is. Deleting a voice profile also deletes its settings.
- `local-control`: the active profile in the state, a tool to change it, the registration offer option and events, and per-person options applied to the active profile.

## Impact

- **Core:**
  - `Configuration/UserPreferences.cs`: splits the shared and per-person parts. A new per-profile settings store is kept next to `preferences.json`.
  - `Speakers/*`: the active profile follows the identification result.
  - New registration state machine and name confirmation. They reuse `SearchReplies.Quick` and the Gemma yes/no classifier.
  - `DefaultPrompts`: the spoken offer lines.
- **App:**
  - `MainViewModel`: applying a profile's settings; the registration flow by voice; the banner; the active profile shown at the top of the window.
  - `MainWindow.xaml`.
  - `Control/AssistantControlAdapter.cs` and `Control/ControlCoverage.cs`.
- **Control:** `Contracts.cs` (state, events, interface) and `ControlTools.cs` (`set_active_profile`, the `offer_profiles` option).
- **Tests:**
  - Core.Tests: the profile settings store, switching, the registration flow and the control tools against `FakeController`.
  - App.Tests: coverage.
- **No new dependency, no server change.** Voice prints still never leave the PC.
