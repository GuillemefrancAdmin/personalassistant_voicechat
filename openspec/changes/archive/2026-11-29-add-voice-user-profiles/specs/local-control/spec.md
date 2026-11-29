# Spec Delta

## ADDED Requirements

### Requirement: Active profile reachable by an agent
`get_state` SHALL report the active profile (its id and first name, or the guest) and whether a registration offer or spoken enrolment is open, with its step. An agent SHALL be able to choose the active profile with `set_active_profile`, giving a voice id from `list_speakers`, or nothing for the guest. An unknown id SHALL be refused with a message naming it. A `profile_changed` event SHALL report every switch and its cause: voice, window, control or deletion.

#### Scenario: Agent picks a profile
- **WHEN** an agent calls `set_active_profile` with Marie's id
- **THEN** the window shows « Marie » as the active profile, `get_state` reports her, and a `profile_changed` event with cause `control` is sent

#### Scenario: Unknown id
- **WHEN** an agent calls `set_active_profile` with an id no voice has
- **THEN** the request is refused with a message naming the id, and the active profile does not change

#### Scenario: Switch by voice followed
- **WHEN** François is recognised on a question asked through `ask_audio` while the guest is active
- **THEN** a `profile_changed` event with cause `voice` is sent before the question's `completed` event

### Requirement: Per-person options through the control point
Options changed with `set_options` that are per-person settings SHALL change the active profile's settings only, as the same change in the window does. `get_state` SHALL report the active profile's values.

#### Scenario: Relay for the active profile
- **WHEN** Marie is active and an agent turns relay off, then sets the active profile to François
- **THEN** `get_state` reports relay on for François, and off again after Marie is set back

### Requirement: Startup greeting reachable by an agent
`set_options` SHALL accept `startup_greeting` (on/off), remembered as the Réglages option is, and `get_state` SHALL report it. A `greeted` event SHALL report the phrase said at launch, or that it was skipped and why: option off, restart, or speech unavailable.

#### Scenario: Agent turns the greeting off
- **WHEN** an agent sets `startup_greeting` off and calls `restart` with confirmation
- **THEN** the Réglages option is unchecked and the new copy starts without saying anything

#### Scenario: Agent reads the greeting
- **WHEN** the app starts with the option on and an agent reads `get_events`
- **THEN** a `greeted` event carries the sentence that was said

### Requirement: Registration offer reachable by an agent
`set_options` SHALL accept `offer_profiles` (on/off), remembered as the Réglages option is. An agent SHALL answer an open offer or enrolment step the way a user does, with `ask_audio`, `ask_text` or `record`. Events SHALL follow the flow:
- `registration_offered`;
- `registration_step`, with the step and, for the sentences, the sentence to read;
- `registration_ended`, with its outcome: created (with the voice id and name), declined, never, cancelled or timeout.

#### Scenario: Agent turns the offer off
- **WHEN** an agent sets `offer_profiles` off
- **THEN** the Réglages option is unchecked, no offer is made to an unknown voice, and it is still off after a restart

#### Scenario: Agent follows a registration
- **WHEN** an unknown voice asked through `ask_audio` gets the offer, and the agent answers « oui », a first name, « oui », and three recordings through `ask_audio`
- **THEN** the agent receives `registration_offered`, a `registration_step` for each step, and `registration_ended` with outcome created, and `list_speakers` shows the new voice
