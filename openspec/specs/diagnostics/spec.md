# diagnostics Specification

## Purpose
Lets the user find out, from the window, whether everything the app needs to run is present and reachable, and read or share
the app log without leaving the app.

## Requirements

### Requirement: Run the checks on demand
The Tools window SHALL have a « Vérifications » view with an action that runs a check for every dependency the app needs to work. A check that
depends on a setting that is off or empty SHALL be reported as not applicable rather than failed. The action SHALL be usable
at any time, SHALL NOT stop a question in progress, and SHALL report each result with its duration.

#### Scenario: Everything reachable
- **WHEN** the user runs the checks while every service answers
- **THEN** each line shows « ok » with its duration, and no line shows an error

#### Scenario: One service stopped
- **WHEN** the user runs the checks while Voice Studio is stopped
- **THEN** the voice line shows « échoué » with the reason (« injoignable »), the other lines keep their own result, and the
  app stays usable

#### Scenario: Optional dependency off
- **WHEN** `WEB_SEARCH_TOOL` is not set and the user runs the checks
- **THEN** the web search line says it is not configured, and is not counted as a failure

### Requirement: Checks that need no server
Checks for something local (a model file, a setting) SHALL be answered locally, without a request: a missing file SHALL be
reported with the path looked for, and an unset URL or key with the name of the setting to set.

#### Scenario: Model file missing
- **WHEN** the speaker-recognition model file is not where `SPEAKER_MODEL` points
- **THEN** that line shows « échoué » and names the path it looked for

#### Scenario: Bad host
- **WHEN** `LITELLM_BASE_URL` names a machine that does not answer
- **THEN** every line that needs LiteLLM reports it unreachable, naming the address tried

### Requirement: Summary of the run
After the checks, the view SHALL show one summary line: how many lines are ok, how many failed and how many do not apply, and
when the run was made. A failing check SHALL be recognisable without reading its text (a red line), and the summary SHALL say
whether the app can transcribe and answer.

#### Scenario: Usable despite a failure
- **WHEN** only Voice Studio failed
- **THEN** the summary says the app can transcribe and answer, and counts one failure

### Requirement: Log file shown in the window
The Tools window SHALL have a « Journal » view that shows the content of the app log, newest line first, with
the full path of the file above it. Lines the app wrote as failures SHALL be drawn in red; other lines keep the normal colour.
The view SHALL show at most the most recent part of the file so a long log stays readable, and SHALL say how many lines are
not shown.

#### Scenario: An error line stands out
- **WHEN** the user opens the log view after a failed request
- **THEN** the failure line is red and the lines around it are not

#### Scenario: Long log
- **WHEN** the log holds more lines than the view shows
- **THEN** the newest lines are shown and the view says how many older lines are hidden

### Requirement: Copy the log for help
The log view SHALL have a « Copier » button that puts the log on the clipboard as plain text, ready to paste into another
program. When the file is larger than 200 ko, it SHALL copy the most recent part and say so in the first line copied. The
clipboard SHALL never receive an API key: any value the app treats as a key SHALL be replaced by `…` in what it copies and in
what it shows.

#### Scenario: Paste into another chat
- **WHEN** the user clicks « Copier » and pastes into another program
- **THEN** the clipboard holds the log text, newest part first, with each line on its own line

#### Scenario: Keys hidden
- **WHEN** the log contains a request that carried `LITELLM_API_KEY`
- **THEN** neither the shown lines nor the copied text contain the key's value

### Requirement: Checks and log reachable by an agent
An agent SHALL be able to run the same checks and read their results through the control point, with the same wording as the
window, and SHALL be able to read the log file's content (its tail by default) with keys hidden. The window's « Copier »
button is a clipboard action and needs no route of its own.

#### Scenario: Agent diagnoses a machine
- **WHEN** an agent asks for the checks on a machine where Whisper is unreachable
- **THEN** the reply names that check as failed with its reason, and the other results

#### Scenario: Agent reads the log
- **WHEN** an agent asks for the log
- **THEN** it gets the most recent lines, and no key value
