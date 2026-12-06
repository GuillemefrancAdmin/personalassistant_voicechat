## MODIFIED Requirements

### Requirement: Microphone unavailable
If the microphone cannot be opened, the app SHALL stay idle and show the error card « Le micro n'est pas accessible »
with a hint saying how to allow desktop apps to use the microphone in Windows, and the actions « Ouvrir les paramètres
du micro » and « Réessayer ». When no capture device exists at all, the card SHALL say « Aucun micro trouvé » and ask to
plug one in.

#### Scenario: No microphone
- **WHEN** the user presses "Enregistrer" and no capture device can be opened
- **THEN** the error card is shown in French with its actions, and no recording starts

#### Scenario: Access blocked by Windows
- **WHEN** Windows privacy settings deny microphone access to desktop apps and the user presses Écouter
- **THEN** the card reads « Le micro n'est pas accessible », and « Ouvrir les paramètres du micro » opens the Windows microphone privacy page

## ADDED Requirements

### Requirement: Capture from the chosen microphone
Recording, hands-free listening, command training and enrolment SHALL capture from the microphone chosen in
Réglages › Écoute or « Mise en route ». « Par défaut (Windows) » SHALL follow the Windows default capture device.

#### Scenario: Chosen device used
- **WHEN** the user chose a USB microphone that is not the Windows default and starts hands-free listening
- **THEN** speech is detected from the USB microphone
