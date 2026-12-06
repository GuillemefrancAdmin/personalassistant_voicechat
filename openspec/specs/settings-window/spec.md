# settings-window Specification

## Purpose
Gives the app's options a window of their own, organised in pages with a visible description for each option, so
they are easy to find and understand without hovering over tooltips.

## Requirements

### Requirement: Réglages window
« Réglages » in the side bar menu, and the rail's settings icon, SHALL open a separate, non-modal « Réglages » window
centred over the main window. Only one SHALL exist; opening it again SHALL bring it to the front. It SHALL hide and
come back with the main window, and close when the app quits. The side bar SHALL no longer have a Réglages view.

#### Scenario: Open twice
- **WHEN** the user clicks « Réglages » twice
- **THEN** one Réglages window is shown, brought to the front by the second click, and the side bar still shows the conversations

#### Scenario: Hidden with the app
- **WHEN** the main window is hidden to the notification area while Réglages is open
- **THEN** Réglages is hidden too, and comes back with the main window

### Requirement: Réglages pages
The Réglages window SHALL have a left menu with Écoute, Réponse, Web, Apparence and Mises à jour, holding the options
Réglages had before (and the new Thème and Micro). The selected page SHALL be remembered while the app runs. Options
shown only in Répondre mode or with web search SHALL keep their existing conditions.

#### Scenario: Web page
- **WHEN** the user selects Web
- **THEN** it shows Recherche web, Recherche automatique, Lire les pages web, Afficher la page web and Carnets NotebookLM, nested as before

### Requirement: Option descriptions
Each option in Réglages SHALL show a one- or two-line description under its label, in a quieter text style. A
disabled option SHALL show why under its label. The longer explanation SHALL stay in its tooltip.

#### Scenario: Disabled with its reason
- **WHEN** neither Edge nor Chrome is installed and the user opens Web
- **THEN** « Lire les pages web » is disabled and its line under the label says that Edge or Chrome is needed

### Requirement: Whose settings
The Réglages window SHALL show at the top whose settings are in force (the active profile or « Invité »), and update
when the active profile changes.

#### Scenario: Profile changes
- **WHEN** Marie becomes the active profile while Réglages is open
- **THEN** its header reads Marie's name and her settings are shown
