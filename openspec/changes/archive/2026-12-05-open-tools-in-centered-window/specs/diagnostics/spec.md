# Spec Delta

## MODIFIED Requirements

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
