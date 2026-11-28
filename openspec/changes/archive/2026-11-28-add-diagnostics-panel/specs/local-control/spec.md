# Spec Delta

## ADDED Requirements

### Requirement: Run the checks and read the log
An agent SHALL be able to run the « Vérifications » checks and read their results, with the same wording and summary as the
window, and SHALL be able to read the app log. The log content SHALL NOT contain a key value. Running checks while another
run is in progress SHALL return the run in progress rather than starting a second one.

#### Scenario: Agent runs the checks
- **WHEN** an agent asks for the checks on a machine where the speaker model file is missing
- **THEN** the reply lists that check as failed with the path looked for, the other results, and the summary counts

#### Scenario: Agent reads the log tail
- **WHEN** an agent asks for the log without saying how many lines
- **THEN** it receives the most recent lines, newest first, and can ask for a given number of them

#### Scenario: Agent reads failed lines only
- **WHEN** an agent asks for the log with failures only
- **THEN** it receives only the lines the window would draw in red, newest first

#### Scenario: Run started by an agent shows in the window
- **WHEN** an agent runs the checks
- **THEN** the « Vérifications » view shows that run as if the user had clicked the button

#### Scenario: Run already going
- **WHEN** an agent asks for the checks while the user's run is still going
- **THEN** no second run starts and the reply says a run is in progress

### Requirement: Check results in the state
The state SHALL report that a check run is in progress, when the last run finished, how many of its checks failed, and which
ones, so an agent can follow a diagnosis without reading the log. A failed check SHALL also be an event.

#### Scenario: Follow a failing check
- **WHEN** a check run fails on Whisper
- **THEN** an agent reading the events after the last number it saw receives that failure with its reason

## MODIFIED Requirements

### Requirement: Control coverage
Every action a user can take in the window SHALL also be available through the control point, as a tool or an option of
`set_options`, with the same effect and the same refusals. The only exceptions SHALL be listed with their reason: copying to
the clipboard, dragging a divider or resizing the window, and keyboard focus. A new window action SHALL be added to the
control point in the same change that adds it to the window.

#### Scenario: New window action without a tool
- **WHEN** a developer adds a button to the window and gives it no control tool, option or listed exception
- **THEN** the automated test suite fails and names that action

#### Scenario: New remembered setting without an option
- **WHEN** a developer adds a setting that is remembered between runs and gives it no `set_options` option or listed exception
- **THEN** the automated test suite fails and names that setting

#### Scenario: Every action covered
- **WHEN** the test suite runs on a build where every window action has a tool, an option or a listed exception
- **THEN** the coverage test passes

#### Scenario: Log copy button
- **WHEN** the coverage test meets the log view's « Copier » button
- **THEN** it accepts it as a clipboard exception and does not ask for a tool
