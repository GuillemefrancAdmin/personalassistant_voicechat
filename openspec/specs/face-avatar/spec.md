# face-avatar Specification

## Purpose
Decides which 3D model the talking face uses: a human-looking head shipped with the app, or a VRM avatar file chosen by the user, and what happens when a chosen file cannot be used.

## Requirements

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

### Requirement: Choose a VRM avatar
The "Réglages" panel SHALL offer "Choisir un fichier VRM…", which opens a file picker for `.vrm` files, and "Femme" and "Homme", which return to that built-in head. A chosen file SHALL replace the head without restarting and SHALL be remembered between runs. VRM 0.x and VRM 1.0 files SHALL be accepted. Loading SHALL NOT freeze the window.

#### Scenario: Pick an avatar
- **WHEN** the user picks a valid VRM file
- **THEN** the face shows that avatar's head, and after a restart it is still used

#### Scenario: Back to the built-in head
- **WHEN** the user clicks "Femme" or "Homme"
- **THEN** that built-in head is shown and the file is no longer used

### Requirement: Mouth and blink from the avatar's expressions
An avatar's lips SHALL be driven by its standard mouth expressions (VRM 1.0 `aa`, `ih`, `ou`, `ee`, `oh`; VRM 0.x `A`, `I`, `U`, `E`, `O`) and its eyes by its `blink` expression. The shapes the face uses SHALL map to them: A→aa, I→ih, U→ou, E→ee, O→oh, F/V→a light ih, closed→none. An avatar with at least the five mouth expressions SHALL be accepted; a missing blink SHALL only disable blinking.

#### Scenario: Avatar speaks
- **WHEN** an answer is read aloud with a VRM avatar
- **THEN** the avatar's mouth expressions follow the same shapes as the built-in head would

### Requirement: Unusable avatar falls back
When the remembered or chosen file is missing, cannot be read, is not a VRM file, is larger than 200 MB, or lacks the five mouth expressions, the app SHALL show the built-in head and the message « Ce fichier VRM ne peut pas être utilisé : <raison> », and SHALL log it. The app SHALL keep working.

#### Scenario: File without mouth expressions
- **WHEN** the user picks a VRM file that has no mouth expressions
- **THEN** the built-in head stays, and the message names the missing expressions

#### Scenario: Remembered file deleted
- **WHEN** the remembered avatar file was deleted and the app starts
- **THEN** the built-in head is shown with the message saying the file is missing

### Requirement: Model shown with its author
The "Réglages" panel SHALL show which model is used: « Tête intégrée (femme) », « Tête intégrée (homme) », or the avatar's title and author from its file (its file name when it has none).

#### Scenario: Avatar named
- **WHEN** a VRM file whose title is « Aiko » by « Studio K » is used
- **THEN** Réglages shows « Aiko — Studio K »

### Requirement: Avatar files stay local
Avatar files SHALL only be read from the path the user chose; the app SHALL NOT send them anywhere, run anything they contain, or fetch anything they reference.

#### Scenario: Offline
- **WHEN** the PC has no network and the user picks a VRM file
- **THEN** the avatar loads and is shown
