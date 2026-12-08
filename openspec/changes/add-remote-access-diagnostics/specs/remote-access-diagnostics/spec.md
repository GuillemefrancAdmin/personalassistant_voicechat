# Spec Delta: remote-access-diagnostics

## Purpose

Verifies that LiteLLM and Whisper endpoints are reachable and reports detailed network diagnostics to help users configure remote access over Tailscale or VPN correctly.

## ADDED Requirements

### Requirement: Network endpoint reachability check
The app SHALL have a diagnostics check that verifies LiteLLM and Whisper endpoints are reachable via HTTP before model failures occur. The check SHALL report the endpoint URL being tested and distinguish between DNS resolution failures, connection timeouts, and HTTP errors.

#### Scenario: LiteLLM endpoint reachable
- **WHEN** the user runs checks and LiteLLM endpoint responds to a health request
- **THEN** the check shows "ok" with the endpoint URL and response time

#### Scenario: LiteLLM unreachable with timeout
- **WHEN** the user runs checks and LiteLLM endpoint does not respond within 10 seconds
- **THEN** the check shows "failed" with the endpoint URL and "connection timeout" reason

#### Scenario: LiteLLM unreachable with DNS failure
- **WHEN** the user runs checks and LiteLLM hostname cannot be resolved (e.g., `localaitools` on Tailscale)
- **THEN** the check shows "failed" with the hostname and "DNS resolution failed" reason

#### Scenario: Whisper endpoint reachable
- **WHEN** the user runs checks and Whisper endpoint is configured and responds
- **THEN** the check shows "ok" with the Whisper endpoint URL

### Requirement: Remote access configuration warnings
When the app detects a local network hostname in LITELLM_BASE_URL or WHISPER_URL and Tailscale is active, it SHALL warn the user at startup that hostnames may not resolve over the VPN and suggest using Tailscale IP addresses (100.x.x.x format) instead.

#### Scenario: Hostname warning on startup
- **WHEN** the app starts with `LITELLM_BASE_URL=http://localaitools:4000/v1` and Tailscale is active
- **THEN** the diagnostics check includes a warning: "Tailscale detected. Hostname 'localaitools' may not resolve. Use Tailscale IP instead (100.x.x.x)."

#### Scenario: IP address no warning
- **WHEN** the app starts with `LITELLM_BASE_URL=http://100.65.123.45:4000/v1`
- **THEN** no hostname warning is shown

#### Scenario: Local hostname with localhost exception
- **WHEN** the app starts with `LITELLM_BASE_URL=http://localhost:4000/v1`
- **THEN** no warning is shown (localhost works locally on Tailscale loopback)

### Requirement: Endpoint details in error messages
When a transcription or model request fails due to network errors, the error message SHALL include the endpoint URL that was attempted and SHALL distinguish between DNS failures, connection timeouts, and HTTP errors.

#### Scenario: Error shows endpoint on timeout
- **WHEN** LiteLllmClient times out connecting to LiteLLM for transcription
- **THEN** error shown is: "LiteLLM: connection timeout to http://localaitools:4000/v1" (or the configured URL)

#### Scenario: Error shows endpoint on DNS failure
- **WHEN** Whisper endpoint hostname cannot be resolved
- **THEN** error shown is: "Whisper: DNS resolution failed for hostname (http://whisper-host:7000)" with guidance to use IP address

#### Scenario: Error shows endpoint on HTTP error
- **WHEN** LiteLLM responds with HTTP 403 Forbidden
- **THEN** error shown includes the endpoint URL and the HTTP status
