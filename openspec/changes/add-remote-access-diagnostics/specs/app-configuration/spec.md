# Spec Delta: app-configuration

## ADDED Requirements

### Requirement: Hostname validation for remote access
When the app starts, if `LITELLM_BASE_URL` or `WHISPER_URL` contains a local network hostname (e.g., names containing "local" or names without dots that are not "localhost"), the app SHALL log a warning suggesting the use of IP addresses (100.x.x.x format for Tailscale) for reliable remote access.

#### Scenario: Local hostname warning
- **WHEN** `.env` has `LITELLM_BASE_URL=http://localaitools:4000/v1` and the app starts
- **THEN** a warning is logged: "LITELLM_BASE_URL hostname 'localaitools' may not resolve via Tailscale. For remote access, use Tailscale IP address (100.x.x.x) instead."

#### Scenario: IP address no warning
- **WHEN** `.env` has `LITELLM_BASE_URL=http://100.65.123.45:4000/v1`
- **THEN** no warning is logged

#### Scenario: Localhost exception
- **WHEN** `.env` has `LITELLM_BASE_URL=http://localhost:4000/v1`
- **THEN** no warning is logged (localhost works locally on all networks)

### Requirement: Error messages include endpoint details
When configuration is loaded and validated, URL settings that fail validation SHALL report not just the error but also the setting name and the actual value attempted, to help users diagnose misconfiguration.

#### Scenario: Invalid URL reported with setting name
- **WHEN** `LITELLM_BASE_URL` is set to an invalid URL like `not-a-url`
- **THEN** error message includes: "LITELLM_BASE_URL is not a valid URL: not-a-url"

#### Scenario: HTTP not HTTPS
- **WHEN** `LITELLM_BASE_URL` is set to `ftp://host:4000/v1`
- **THEN** error message includes: "LITELLM_BASE_URL must be http or https: ftp://host:4000/v1"
