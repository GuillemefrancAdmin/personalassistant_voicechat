# ui-text Specification

## Purpose
Keeps all the window's text in one language (French) and in one place, so the interface reads consistently and could
be translated later without touching the views.

## Requirements

### Requirement: One language in the window
Every text the windows show (labels, buttons, tooltips, status, errors, accessible names) SHALL be in French. Messages
returned to agents through the control point MAY stay in English. Model output and user content are not concerned.

#### Scenario: Processing status
- **WHEN** a recording is being transcribed
- **THEN** the status line reads « Transcription en cours… », not an English text

### Requirement: Text kept in resources
The windows' text SHALL come from the app's string resources, not from literals written in the views or view models.
A test SHALL fail, naming the file and text, when a view sets a literal text on a visible text property (other than
icon glyphs, punctuation and bindings).

#### Scenario: Literal label added
- **WHEN** a developer adds a button with Content="Envoyer" to a view
- **THEN** the test suite fails and names the view and « Envoyer »
