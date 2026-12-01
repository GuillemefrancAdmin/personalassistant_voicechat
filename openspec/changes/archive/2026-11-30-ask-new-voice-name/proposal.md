# Proposal

## Why

When someone other than the usual user joins a conversation, the assistant should get to know them the way a person
would: ask their name and remember their voice. Today it only offers once per session, asks « Veux-tu créer un
profil ? » first, then makes the person read three sentences. That stops the conversation, and a second guest in
the same session is never asked.

## What Changes

- New way to greet a new voice, « Demander le prénom »: after answering a question from a voice it does not
  recognise, the assistant asks « Je ne reconnais pas ta voix. Comment t'appelles-tu ? » right away, with no yes/no
  question first, says the name back to confirm it, and saves a new profile.
- The voice print of that profile comes from what the person has already said (the question that started it, their
  name, their confirmation), with no sentences to read. If that is less than 3 seconds of speech, the assistant asks
  for one more short sentence. Later questions recognised as that person improve the print.
- Each new voice is asked once. A voice that declines, does not answer or cancels is remembered until the app closes
  and is not asked again. A different unknown voice is still asked. The once-per-session limit no longer applies in
  this mode.
- A reply to the name question that is an ordinary question (no name in it) ends the flow, and the question is
  answered.
- A profile made this way does not start the onboarding right away, so the conversation can go on. The onboarding is
  offered the next time that person is recognised in a later session, as a paused onboarding is.
- The current three-sentence offer stays available. A new Réglages choice, « Accueil d'une nouvelle voix », picks
  between « Demander le prénom » (default) and « Proposer un profil (trois phrases) ». « Proposer un profil aux
  nouvelles voix » still turns both off.
- The control point gets a new `set_options` option, `new_voice_mode` (`ask_name` | `sentences`), which `get_state`
  reports, plus the new step and outcome values in the registration events.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `voice-registration`: adds the « Demander le prénom » mode (direct name question, voice print from the
  conversation, one ask per new voice, a question as the reply) and the choice between the two modes.
- `speaker-recognition`: a profile built from the conversation is improved from that person's later recognised
  questions.
- `voice-onboarding`: a profile created in « Demander le prénom » mode does not start the onboarding right away. It is
  offered the next time the person is recognised.
- `local-control`: the `new_voice_mode` option, the state it reports, and the events of the new flow.

## Impact

- Core: `Speakers/VoiceRegistration.cs` (new mode, new step, new lines), `SpeakerIdentifier` (returns the print of
  the recording, builds a print from recordings of any length, refines a print), `SpeakerProfileStore` (updates a
  print, plus an optional `source` field on the profile), `Configuration/UserPreferences.cs` (new shared setting).
- App: `MainViewModel.Registration.cs` (trigger, the list of voices already asked, recordings collected from the
  conversation), the answer path in `MainViewModel.cs` (passing the recording to the offer, refining on recognition),
  the Réglages view (new combo), `Control/AssistantControlAdapter.cs`, `Control/ControlCoverage.cs`.
- Control: `ControlTools.cs` (`new_voice_mode`, `OptionNames`), `Contracts.cs` (state and options).
- Profile file: adds an optional `source` field and changes `samples` over time. The web app reads the same file and
  must ignore the unknown field.
- Tests: Core.Tests for the state machine, print refinement, the voices already asked and the control option against
  `FakeController`. The App `ControlCoverageTests` must pass.
