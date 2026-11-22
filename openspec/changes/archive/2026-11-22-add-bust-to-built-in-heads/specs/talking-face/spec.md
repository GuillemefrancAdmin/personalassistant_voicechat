## MODIFIED Requirements

### Requirement: Face in the record card
When the "Visage animé" option is on, the record card SHALL show a 3D head (see `face-avatar`) in its centre, in place of the level waveform, with the Arrêter button centred below. The view SHALL frame the model from the top of the head to the upper chest, so the shoulders are visible, for the built-in heads and for avatars alike. The head SHALL be rendered by the app on the CPU: it SHALL NOT use the graphics card to render it, a network service, or a model inference.

#### Scenario: Face shown at start
- **WHEN** the app starts with "Visage animé" on
- **THEN** the record card shows the 3D head with Arrêter below

#### Scenario: No graphics card work
- **WHEN** the head is animating while the assistant speaks
- **THEN** the graphics card's memory use does not grow because of the head

#### Scenario: Bust framing
- **WHEN** the built-in head or a VRM avatar is shown facing the user
- **THEN** the view shows it from the top of the head to the upper chest, with both shoulders inside the frame and the face no smaller than before this change

#### Scenario: Model without a neck bone
- **WHEN** a model without a neck bone is shown
- **THEN** it is framed as before this change, from its top down a quarter of its height
