# Spec Delta

## ADDED Requirements

### Requirement: Start the onboarding through the control point
The tool `start_onboarding` SHALL start the onboarding for a voice id from `list_speakers`, making it the active profile, as « Faire connaissance » does. It SHALL accept an optional step (`about`, `assistant`, `commands`) to start from. An unknown id or step SHALL be refused with a message naming it. An agent SHALL reply to the onboarding the way a user does, with `ask_text`, `ask_audio` or `record`, including « passer », « plus tard » and « annuler ».

#### Scenario: Agent runs the onboarding
- **WHEN** an agent calls `start_onboarding` for Marie and answers each question with `ask_text`
- **THEN** Marie is the active profile, each answer goes to the onboarding instead of being answered, and `get_state` shows the step moving on

#### Scenario: Unknown step
- **WHEN** an agent calls `start_onboarding` with step `hobbies`
- **THEN** the call is refused with a message naming `hobbies` and the valid steps

### Requirement: Onboarding in the state and events
`get_state` SHALL report whether an onboarding is open, for which profile, its step and its current question or command. Events SHALL follow it: `onboarding_step` (step and question), `onboarding_answer` (step, question, whether it was saved or skipped), and `onboarding_ended` (outcome: completed, paused, cancelled or timeout, and the steps done).

#### Scenario: Agent follows an onboarding
- **WHEN** Marie completes the onboarding by voice while an agent reads `get_events`
- **THEN** the agent receives an `onboarding_step` for each question, an `onboarding_answer` for each reply, and `onboarding_ended` with outcome completed

### Requirement: Assistant identity options for the active person
`set_options` SHALL accept `assistant_name`, `assistant_sex` (`homme` or `femme`), `assistant_character` and `tutoiement`, changing the active person's values as Assistant › Identité does (the computer's values for the guest), and `get_state` SHALL report the active person's values.

#### Scenario: Agent sets the assistant's sex
- **WHEN** Marie is active and an agent sets `assistant_sex` to `femme`
- **THEN** `get_state` reports `femme` for Marie, Assistant › Identité shows Femme, and François's value is unchanged

#### Scenario: Agent renames Marie's assistant
- **WHEN** Marie is active and an agent sets `assistant_name` to « Léa », then sets the active profile to François
- **THEN** `get_state` reports Georges for François, and Léa again after Marie is set back

### Requirement: Read and set a profile's details
`list_speakers` SHALL report each voice's card, sex, onboarding progress and `in_service_since` (the day it was enrolled). The tool `set_speaker_details` SHALL change a voice's card (`about`) and/or sex (`sex`: `homme`, `femme` or empty for not said), as editing them in Voix reconnues does; a field left out SHALL stay unchanged, and an empty `about` SHALL clear the card. An unknown id or sex SHALL be refused with a message naming it.

#### Scenario: Agent fills a card
- **WHEN** an agent calls `set_speaker_details` for François with `about` « J'ai deux chats. »
- **THEN** Voix reconnues shows that card, `list_speakers` reports it, and François's next answer's prompt holds it

#### Scenario: Agent sets the sex
- **WHEN** an agent calls `set_speaker_details` for Marie with `sex` `femme`
- **THEN** `list_speakers` reports Marie as a woman, her card is unchanged, and her next answer's prompt says the speaker is a woman

#### Scenario: Unknown sex
- **WHEN** an agent calls `set_speaker_details` with `sex` `autre`
- **THEN** the call is refused with a message naming `autre` and the valid values
