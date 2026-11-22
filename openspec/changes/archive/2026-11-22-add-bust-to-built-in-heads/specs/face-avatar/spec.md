## MODIFIED Requirements

### Requirement: Built-in head
The app SHALL ship two human-looking 3D heads, a woman's and a man's; the chosen one is used whenever no avatar file is chosen, and the woman's head is the default. Each SHALL show the head, neck, shoulders and upper chest, clothed. Each SHALL have the mouth shapes closed, A, E, I, O, U and F/V and a blink, SHALL be an original character not modelled on any real person, and SHALL be distributed under a licence that allows it to be bundled with the app (CC0 or equivalent).

#### Scenario: First start
- **WHEN** the app starts for the first time with "Visage animé" on
- **THEN** the record card shows the woman's built-in 3D head

#### Scenario: Man's head chosen
- **WHEN** the user clicks "Homme" in Réglages
- **THEN** the man's head replaces the current model without restarting, and after a restart it is still used

#### Scenario: Upper body shown
- **WHEN** either built-in head is shown facing the user
- **THEN** its shoulders and upper chest are visible below the neck, wearing a top, and no skin or clothing edge is cut open at the sides

#### Scenario: Woman's look
- **WHEN** the woman's head is shown
- **THEN** it has long brown hair with lighter lengths falling past the shoulders, brown eyes and defined eyebrows

#### Scenario: Man's look
- **WHEN** the man's head is shown
- **THEN** it is a young adult with dark brown, medium-short hair swept back with a few strands over the forehead, light grey-green eyes, defined eyebrows and a dark top

#### Scenario: Body stays still while speaking
- **WHEN** the head speaks and looks around in the thinking state
- **THEN** the neck and head move, and the shoulders and chest stay where they are
