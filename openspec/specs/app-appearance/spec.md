# app-appearance Specification

## Purpose
Defines how the window looks and moves: its theme, Windows 11 backdrop and title bar, type and spacing system, motion,
and the accessibility every view must meet.

## Requirements

### Requirement: Theme choice
Réglages › Apparence SHALL offer « Thème » with Système, Sombre and Clair. Système SHALL be the default and follow the
Windows app mode, including when Windows changes it while the app runs. The choice SHALL apply at once to every open
window, be shared by the computer and be remembered between runs.

#### Scenario: Light theme
- **WHEN** the user chooses Clair
- **THEN** the main window, Outils and Réglages switch to light colours at once, and the app starts in light after a restart

#### Scenario: Follow Windows
- **WHEN** the theme is Système and the user switches Windows from dark to light mode while the app runs
- **THEN** the app switches to light without a restart

### Requirement: Windows 11 backdrop and title bar
On Windows 11, every app window SHALL use the Mica backdrop, and its title bar SHALL match the theme (dark caption in
Sombre, light in Clair). When Windows transparency effects are off, or on Windows 10, the windows SHALL use a solid
background of the same theme instead. Text SHALL stay readable on any backdrop.

#### Scenario: Mica on Windows 11
- **WHEN** the app runs on Windows 11 with transparency effects on
- **THEN** the windows show the Mica backdrop and a title bar in the theme's colours

#### Scenario: Transparency off
- **WHEN** Windows transparency effects are off
- **THEN** the windows use a solid themed background and no backdrop

### Requirement: One type system
All interface text SHALL use one font family (Segoe UI Variable) from a fixed ramp of named sizes. A monospace font
SHALL be used only for technical values: version, stats chips, log lines, setting keys and values. Buttons, labels
and the status line SHALL use sentence case, not capitals.

#### Scenario: Status line
- **WHEN** hands-free listening is waiting for speech
- **THEN** the status line reads « Mains libres — parle quand tu veux » in the interface font, in sentence case

#### Scenario: Stats stay monospace
- **WHEN** an answer's stats chips are shown
- **THEN** their figures use the monospace font

### Requirement: Consistent surfaces
Cards, groups and panels SHALL use the theme's surface colours, one corner radius per element kind, and spacing on a
4 px grid (8 px between controls in a group, 16 px between groups). No view SHALL use a colour outside the theme's
tokens, except the voice display and the brand gradient.

#### Scenario: Same card look
- **WHEN** the user compares a settings group, an error card and a history entry
- **THEN** they share the same surface colour family, border and corner radius for their kind

### Requirement: Motion
State changes SHALL be animated briefly (150–250 ms): panels and banners fade and slide in, the Écouter button pulses
gently while listening, and a typing indicator shows in the history pane between sending a question and the answer's
first words. When Windows animation effects are off, none of these SHALL move; the states SHALL still be shown.

#### Scenario: Typing indicator
- **WHEN** a question is sent and the answer has no text yet
- **THEN** the streaming card shows three animated dots, replaced by the text when it starts

#### Scenario: Animations off
- **WHEN** Windows animation effects are off and the app listens hands-free
- **THEN** the Écouter button does not pulse, and banners appear without sliding

### Requirement: Text contrast
Every text colour of each theme SHALL have a contrast ratio of at least 4.5:1 against the surface it is shown on
(3:1 for text of 18 px or more, and for icons and focus rings). A test SHALL check every text token of both themes.

#### Scenario: Faint text readable
- **WHEN** the contrast test checks the faint and muted text tokens of the light and dark themes
- **THEN** every pair reaches the required ratio, or the test fails naming the token

### Requirement: Keyboard and screen reader use
Every interactive control SHALL be reachable with Tab in reading order, show a visible focus ring when focused from
the keyboard, and have an accessible name. The status line and the error card SHALL be announced to screen readers
when they change.

#### Scenario: Keyboard only
- **WHEN** a user moves through the main window with Tab
- **THEN** focus goes through the side bar, the centre and the history pane in order, and the focused control shows a ring

#### Scenario: Error announced
- **WHEN** an error card appears while a screen reader runs
- **THEN** the screen reader reads its title and hint

### Requirement: Windows text size
The app SHALL follow Windows « Taille du texte »: at a larger text size, all interface text SHALL grow in the same
proportion, and layouts SHALL wrap or scroll rather than clip.

#### Scenario: Larger text
- **WHEN** Windows text size is 150 % and the app starts
- **THEN** interface text is 1.5 times its normal size and no label is cut off in Réglages
