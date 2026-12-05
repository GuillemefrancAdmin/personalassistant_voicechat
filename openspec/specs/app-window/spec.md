# app-window Specification

## Purpose
How the app presents itself in Windows: its icon, the icon in the notification area that keeps it reachable while it runs in the background, what minimizing, closing and quitting do, and what a second launch does.

## Requirements

### Requirement: App icon
The app SHALL have its own icon, readable from 16 to 256 pixels. It SHALL be shown by the exe file, the window's title bar and taskbar button, the notification-area icon, the Start menu and desktop shortcuts, and the installer.

#### Scenario: Installed app
- **WHEN** the user installs the app and looks at the Start menu, the taskbar and the installer window
- **THEN** each shows the app's icon, not the generic Windows one

#### Scenario: Small size
- **WHEN** Windows shows the icon at 16 pixels in the notification area
- **THEN** a size drawn for 16 pixels is used, not a blurred reduction of a large one

### Requirement: Notification-area icon
While the app runs, it SHALL show its icon in the notification area. Its tooltip SHALL give the app's name and its current state. A click SHALL show and activate the window. A right-click SHALL open a menu with « Afficher », « Mains libres » (checked while the app is listening) and « Quitter ». « Mains libres » SHALL stop listening when the app is listening, and otherwise turn hands-free on and start listening, so a hidden app can be made to listen without its window.

#### Scenario: Back from the notification area
- **WHEN** the window is hidden and the user clicks the notification-area icon
- **THEN** the window comes back where it was, in front, with its content as it was

#### Scenario: Hands-free from the menu
- **WHEN** the user right-clicks the icon and chooses « Mains libres » while the app is not listening
- **THEN** hands-free is turned on and the app starts listening, and choosing it again stops listening; the menu item shows the new state

#### Scenario: State in the tooltip
- **WHEN** the user points at the icon while the assistant is listening hands-free
- **THEN** the tooltip shows the app's name and that it is listening

### Requirement: Minimize to the notification area
When « Réduire dans la zone de notification » is on, minimizing the window SHALL hide it and remove its taskbar button. The app SHALL go on running: hands-free listening, an answer being generated and its voice SHALL carry on. When the setting is off, minimizing SHALL leave a taskbar button as before.

#### Scenario: Minimized while listening
- **WHEN** hands-free listening is on and the user minimizes the window
- **THEN** the window and its taskbar button disappear, the notification-area icon stays, and a question asked aloud is still answered and spoken

### Requirement: Close to the notification area
When the setting is on, closing the window (✕, Alt+F4) SHALL hide it to the notification area instead of quitting. The first time the window goes to the notification area, by minimizing or by closing, a notice SHALL say the assistant keeps running there and how to quit; it is shown once, and remembered. When the setting is off, closing SHALL quit as before.

#### Scenario: First close
- **WHEN** the setting is on and the user closes the window for the first time
- **THEN** the window hides, the app keeps running, and a notice from the notification-area icon says so and how to quit

#### Scenario: Setting off
- **WHEN** the setting is off and the user closes the window
- **THEN** the app quits and the notification-area icon goes away

### Requirement: Quit
« Quitter » from the notification-area menu SHALL end the app the way closing did before: the voice, an answer in progress, listening and the control point stop, settings and conversations are saved, and the notification-area icon is removed.

#### Scenario: Quit while hidden
- **WHEN** the window is hidden and the user chooses « Quitter »
- **THEN** the app ends, its icon disappears from the notification area, and the next launch starts it fresh with the remembered settings

### Requirement: Single running app
Launching the app while it is already running SHALL NOT start a second copy: the running app SHALL show and activate its window, and the new launch SHALL end.

#### Scenario: Launched again from the Start menu
- **WHEN** the app is hidden in the notification area and the user starts it again from the Start menu
- **THEN** the running app's window comes back in front, and only one copy runs (one microphone user, one control point)

### Requirement: Notification-area setting
The Réglages view SHALL offer « Réduire dans la zone de notification », on by default and remembered between runs, applying at once.

#### Scenario: Turned off
- **WHEN** the user turns the setting off and then closes the window
- **THEN** the app quits, and after a restart the setting is still off

### Requirement: Installer and a running app
The installer SHALL use the app's icon, and SHALL ask the user to quit the running app (even when it is hidden in the notification area) before it replaces its files.

#### Scenario: Update while hidden
- **WHEN** the app runs hidden in the notification area and the user runs a newer installer
- **THEN** the installer says the app is running and asks to quit it before going on

### Requirement: Restart from the side bar
The Outils window's left menu SHALL have « Redémarrer l'application ». It SHALL start a new copy of the app and end this one, without a confirmation. The new copy SHALL start as opening the app does: the guest is the active profile, and the greeting is said.

#### Scenario: Restart to test recognition
- **WHEN** François, whose voice is enrolled, clicks « Redémarrer l'application » and then asks a question aloud
- **THEN** the app starts again with « Invité » active, says the greeting, and François's question makes him the active profile

### Requirement: Assistant view
The side bar menu SHALL have an « Assistant » view with five sections:
- **Identité:** name, sex, character, tu / vous, identity prompts.
- **Phrases:** greeting and welcome phrases, onboarding questions.
- **Voix:** read aloud, voice, acknowledgement, expressions, chunking.
- **Affichage de la voix:** face or waveform, and the face model.
- **Façon de répondre:** relay, reactivity.

These details SHALL NOT also appear in Réglages. Serveur SHALL show only the computer's own identity values.

#### Scenario: Voice moved
- **WHEN** the user opens Réglages
- **THEN** it no longer shows the voice, the face, the relay, the reactivity, the acknowledgement or the greeting option, which are in Assistant

#### Scenario: Voice display section
- **WHEN** the user opens Assistant
- **THEN** the face and its model are under « Affichage de la voix »

#### Scenario: Assistant's sex shown
- **WHEN** the user opens Assistant › Identité
- **THEN** it shows the assistant's sex for the active person, Homme or Femme

### Requirement: When the Assistant settings apply
In Identité, the name, sex, character and « tu » / « vous » SHALL apply at once to the active person (for the guest, to the computer's values). The identity prompts and Phrases SHALL be saved with « Enregistrer » and applied after a restart. The other sections SHALL apply at once, to the active person.

#### Scenario: Set the character
- **WHEN** Marie is the active profile and the user writes a new character in Assistant › Identité
- **THEN** Marie's next answer follows that character, without a restart, and François's answers do not

#### Scenario: Guest's character
- **WHEN** nobody is recognised and the user changes the character
- **THEN** the computer's character changes, and people who never chose their own get it

#### Scenario: Identity shown for the active person
- **WHEN** Marie, who named her assistant Léa, becomes the active profile
- **THEN** Identité shows Léa

#### Scenario: Sex changed by hand
- **WHEN** Marie is active and the user sets the assistant's sex to Femme in Identité
- **THEN** Marie's next answer speaks of the assistant in the feminine; her built-in face is not changed by this edit

### Requirement: The computer's assistant defaults in Serveur
Serveur SHALL list the computer's assistant name, sex, character and « tu » or « vous » (`ASSISTANT_NAME`, `ASSISTANT_SEX`, `ASSISTANT_CHARACTER_PROMPT`, `ASSISTANT_TUTOIEMENT`) under « Assistant (valeurs de l'ordinateur) ». They SHALL be what a person who chose nothing gets when the guest chose nothing either; the guest's own choices in Assistant › Identité come before them.

#### Scenario: Defaults in Serveur
- **WHEN** the user opens Serveur
- **THEN** the group « Assistant (valeurs de l'ordinateur) » lists the four settings, and Assistant › Identité does not list them

#### Scenario: Guest's choice first
- **WHEN** nobody is recognised and the user sets the name « Jules » in Assistant › Identité while `ASSISTANT_NAME` is « Georges »
- **THEN** the guest and every person who chose no name are answered by Jules

### Requirement: Separate Tools window
Clicking the main window's wrench SHALL open a separate, non-modal « Outils » window centered over the main window. The main window SHALL remain usable. Only one Tools window SHALL exist; clicking the wrench again SHALL bring it to the front.

#### Scenario: Open and reopen Tools
- **WHEN** the user clicks the wrench and then clicks it again while Outils is open
- **THEN** one Outils window is shown, centered over the main window when first opened, and the second click activates it without creating another

#### Scenario: Close Tools
- **WHEN** the user closes Outils
- **THEN** the main window remains open and the assistant continues its current activity

#### Scenario: Owner hidden or closed
- **WHEN** the main window is hidden to the notification area or the application quits
- **THEN** Outils does not remain as an orphan window, and restoring the app makes its windows usable again

### Requirement: Tools window navigation
The Tools window SHALL have a left-hand menu with « Serveur », « Vérifications », « Journal », « Vérifier les mises à jour » and « Redémarrer l'application ». Selecting a view SHALL display it to the right and mark it selected; the last two entries SHALL run their existing actions. Menu items SHALL be keyboard accessible and remain usable at supported window sizes.

#### Scenario: Change tool without replacing the conversation
- **WHEN** the user selects « Journal » and then « Vérifications » in Outils
- **THEN** the selected tool is shown to the right of the menu and the main window retains its conversation and selected sidebar view

#### Scenario: Check for updates
- **WHEN** the user selects « Vérifier les mises à jour » in Outils
- **THEN** the existing manual check runs and Outils shows progress and the outcome without installing automatically
