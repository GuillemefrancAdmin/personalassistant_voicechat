# Spec Delta

## MODIFIED Requirements

### Requirement: Registration offer reachable by an agent
`set_options` SHALL accept `offer_profiles` (on/off) and `new_voice_mode` (`ask_name` or `sentences`, case and spaces ignored), both remembered as the Réglages options are, and `get_state` SHALL report `newVoiceMode` and `newVoiceModeOptions`. Any other `new_voice_mode` value SHALL be refused with nothing changed. An agent SHALL answer an open offer or enrolment step the way a user does, with `ask_audio`, `ask_text` or `record`. Events SHALL follow the flow:
- `registration_offered`, with the mode;
- `registration_step`, with the step (`offer`, `name`, `confirm_name`, `extra_sentence`, `sentence` or `saving`) and, for the sentences, the sentence to read;
- `registration_ended`, with its outcome: created (with the voice id and name), declined, never, cancelled, timeout, question or not_enough_speech.

#### Scenario: Agent turns the offer off
- **WHEN** an agent sets `offer_profiles` off
- **THEN** the Réglages option is unchecked, no offer is made to an unknown voice, and it is still off after a restart

#### Scenario: Agent follows a registration
- **WHEN** `new_voice_mode` is `sentences`, an unknown voice asked through `ask_audio` gets the offer, and the agent answers « oui », a first name, « oui », and three recordings through `ask_audio`
- **THEN** the agent receives `registration_offered`, a `registration_step` for each step, and `registration_ended` with outcome created, and `list_speakers` shows the new voice

#### Scenario: Agent picks the mode
- **WHEN** an agent calls `set_options` with `new_voice_mode: "sentences"`
- **THEN** the Réglages choice shows « Proposer un profil (trois phrases) », `get_state` reports `newVoiceMode: "sentences"`, and it is kept after a restart

#### Scenario: Unknown mode
- **WHEN** an agent calls `set_options` with `new_voice_mode: "always"`
- **THEN** the call fails naming `new_voice_mode` and its accepted values, and nothing changes

#### Scenario: Agent follows a name asked directly
- **WHEN** `new_voice_mode` is `ask_name`, an unknown voice asks a 3-second question through `ask_audio`, and the agent answers « Je m'appelle Marie » then « Oui » through `ask_audio` in the same voice
- **THEN** the agent receives `registration_offered` with mode `ask_name`, `registration_step` `name` then `confirm_name`, and `registration_ended` with outcome created and the name « Marie », and `list_speakers` shows her
