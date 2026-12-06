# about-and-changelog Specification

## Purpose
Tells people what the app is and what changed: an About page with the version, licence and third-party notices, a
changelog shipped with the app, and a short « Nouveautés » note after each update.

## Requirements

### Requirement: Changelog shipped with the app
The repository SHALL keep a `CHANGELOG.md`, newest version first, with one section per released version and short
user-facing lines. The release build SHALL place it next to the exe. Releasing a version SHALL add its section.

#### Scenario: Section per version
- **WHEN** version 0.2.0 is released
- **THEN** `CHANGELOG.md` next to the installed exe starts with a « 0.2.0 » section listing its changes

### Requirement: Nouveautés after an update
On the first start of a version newer than the last one started on this computer, the app SHALL show a « Nouveautés de
la version X » banner with that version's changelog lines and « Fermer ». It SHALL be shown once per version, and not on
the very first start (« Mise en route » shows instead).

#### Scenario: After an update
- **WHEN** the app was updated from 0.1.51 to 0.2.0 and starts
- **THEN** the banner shows the 0.2.0 lines once, and not again at the next start

### Requirement: À propos page
Outils SHALL have an « À propos » page with the app's name and icon, version, the licence, the third-party components
with their licences, the repository link, and the changelog. Links SHALL open in the default browser.

#### Scenario: Open À propos
- **WHEN** the user selects « À propos » in Outils
- **THEN** it shows the running version, the licence, the component list and the changelog
