# Spec Delta

## MODIFIED Requirements

### Requirement: Visage animé option
The 3D head SHALL be the « Visage » style of the voice display (Assistant › Affichage de la voix), the default style. Its model choice SHALL be shown only while Visage is chosen. When another style is chosen, no head SHALL be drawn. When Onde is chosen, the record card SHALL show the level waveform exactly as without this capability.

#### Scenario: Option off
- **WHEN** the user chooses « Onde » in Affichage de la voix
- **THEN** the record card shows the waveform instead of the face, and the choice is kept after a restart

#### Scenario: Model only for the face
- **WHEN** the user chooses « Orbe »
- **THEN** the Femme / Homme / Choisir un fichier VRM… buttons are hidden, and they come back with « Visage »
