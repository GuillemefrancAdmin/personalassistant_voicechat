# Spec Delta: diagnostics

## MODIFIED Requirements

### Requirement: Run the checks on demand
The Tools window SHALL have a « Vérifications » view with an action that runs a check for every dependency the app needs to work, INCLUDING network connectivity to configured remote endpoints (LiteLLM, Whisper). A check that depends on a setting that is off or empty SHALL be reported as not applicable rather than failed. The action SHALL be usable at any time, SHALL NOT stop a question in progress, and SHALL report each result with its duration. Network checks SHALL report the endpoint URL being tested and distinguish between DNS failures, timeouts, and HTTP errors.

#### Scenario: Everything reachable
- **WHEN** the user runs the checks while every service answers
- **THEN** each line shows « ok » with its duration, and no line shows an error

#### Scenario: One service stopped
- **WHEN** the user runs the checks while Voice Studio is stopped
- **THEN** the voice line shows « échoué » with the reason (« injoignable »), the other lines keep their own result, and the app stays usable

#### Scenario: Optional dependency off
- **WHEN** `WEB_SEARCH_TOOL` is not set and the user runs the checks
- **THEN** the web search line says it is not configured, and is not counted as a failure

#### Scenario: LiteLLM unreachable with DNS failure
- **WHEN** the user runs checks and `LITELLM_BASE_URL` hostname cannot be resolved (e.g., `localaitools` on Tailscale without DNS magic)
- **THEN** the LiteLLM check shows « échoué » and names the hostname and "DNS resolution failed" reason

#### Scenario: Whisper endpoint reachable
- **WHEN** the user runs checks and Whisper is configured and responds
- **THEN** the Whisper check shows « ok » with endpoint and response time

### Requirement: Checks that need no server
Checks for something local (a model file, a setting) SHALL be answered locally, without a request: a missing file SHALL be reported with the path looked for, and an unset URL or key with the name of the setting to set. Network checks with failed DNS resolution SHALL be reported with the hostname and guidance to use an IP address for remote access.

#### Scenario: Model file missing
- **WHEN** the speaker-recognition model file is not where `SPEAKER_MODEL` points
- **THEN** that line shows « échoué » and names the path it looked for

#### Scenario: Bad host
- **WHEN** `LITELLM_BASE_URL` names a machine that does not answer
- **THEN** every line that needs LiteLLM reports it unreachable, naming the address tried

#### Scenario: Hostname not resolvable
- **WHEN** `LITELLM_BASE_URL=http://localaitools:4000/v1` and the hostname cannot be resolved
- **THEN** the LiteLLM check shows « échoué » with "DNS resolution failed for localaitools. For remote access via Tailscale, use IP address (100.x.x.x) instead of hostname."
