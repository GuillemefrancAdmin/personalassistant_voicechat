## MODIFIED Requirements

### Requirement: Speaker named with each request
With each answer stream, relance and onboarding answer, the app SHALL send in `X-Mem0-Speaker` the voice profile id of the
speaker recognised in the question, else of the person who asked the pending search or notebook question, else `guest`
when the voice was analysed and matched nobody, else the active profile's id. With recognition on and a voice enrolled, the
guest profile SHALL be named `guest`; otherwise it SHALL name nobody. The answer's stats SHALL report it as `memorySpeaker`.

#### Scenario: Text question
- **WHEN** the active profile is Maxime and a question is typed
- **THEN** the request names Maxime as the speaker

#### Scenario: Reply to a proposed search
- **WHEN** Maxime asked a question, a search was proposed, and a « oui » too short to identify answers it
- **THEN** the request names Maxime as the speaker

#### Scenario: Unrecognised voice
- **WHEN** Maxime is the active profile and a voice that matches nobody asks a question
- **THEN** the request names `guest`, and every unrecognised person's memories share that one store

#### Scenario: Guest profile
- **WHEN** speaker recognition is on, a voice is enrolled, the active profile is « Invité » and a question is typed
- **THEN** the request names `guest`

#### Scenario: Recognition off
- **WHEN** speaker recognition is off and the active profile is « Invité »
- **THEN** no speaker is named and the account's memory is used, as before
