# Spec Delta: speech-transcription

## MODIFIED Requirements

### Requirement: Model errors are reported
If LiteLLM cannot be reached, the app SHALL show an error message that includes the endpoint URL being attempted and SHALL distinguish between DNS failures ("could not resolve hostname"), connection timeouts ("connection timeout to <URL>"), and HTTP errors. If it answers with a non-200 status, the app SHALL show "LiteLLM <status>: <message>", where the message is taken from the JSON `error.message` when there is one and is the raw body otherwise. Nothing SHALL be added to the history. When a DNS resolution fails, the error SHALL suggest using an IP address instead of a hostname for remote access via Tailscale.

#### Scenario: Model rejects audio input
- **WHEN** LiteLLM answers 400 with `{"error": {"message": "audio not supported"}}`
- **THEN** the app shows "LiteLLM 400: audio not supported" and the history is unchanged

#### Scenario: Endpoint shown on network error
- **WHEN** LiteLLM unreachable (hostname cannot resolve, timeout, or connection refused)
- **THEN** error message includes the endpoint URL attempted, e.g. "LiteLLM unreachable: http://localaitools:4000/v1 (DNS resolution failed for localaitools)"

#### Scenario: DNS failure suggests IP address
- **WHEN** `LITELLM_BASE_URL=http://localaitools:4000/v1` and hostname cannot be resolved
- **THEN** error includes: "Could not resolve hostname 'localaitools'. For remote access via Tailscale, use IP address (100.x.x.x) instead."

#### Scenario: Timeout shows endpoint
- **WHEN** LiteLLM times out after 10 seconds of connection attempts
- **THEN** error includes: "LiteLLM: connection timeout to http://localaitools:4000/v1"
