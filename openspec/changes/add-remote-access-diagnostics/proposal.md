# Proposal

## Why

Users accessing the Personal Assistant app remotely via Tailscale VPN experience silent transcription failures with the generic error "LiteLLM unreachable: timeout". The root cause is misconfigured hostnames in `LITELLM_BASE_URL` and `WHISPER_URL`: local network names like `localaitools` are not resolvable across Tailscale. 

The app currently provides no remote-access diagnostics, no guidance on network configuration, and error messages that don't show which endpoint is being contacted. This blocks remote voice workflows entirely while providing no path to resolution.

This change adds network-aware diagnostics, better error messages that show endpoints and suggest remote access configuration, and validation warnings for misconfigured hostnames detected at startup.

## What Changes

- **Better error messages**: LiteLllmClient, WhisperClient, and other network calls now report the actual endpoint being contacted and distinguish between DNS failures, timeouts, and HTTP errors
- **Network connectivity checks**: New diagnostics checks verify that LiteLLM and Whisper endpoints are reachable via HTTP before model failures occur
- **Configuration validation**: AppSettings validates URLs for Tailscale/remote access misconfigurations and warns users about local hostnames
- **Remote access guidance**: New diagnostic check messages guide users toward Tailscale IP configuration
- **Documentation**: New spec and inline help explain remote access setup with examples

The app enables voice transcription over Tailscale by detecting misconfiguration and providing clear guidance to fix it.

## Capabilities

### New Capabilities

- `remote-access-diagnostics`: Network connectivity checks for LiteLLM and Whisper endpoints, with warnings for misconfigured local hostnames; ensures errors are actionable and guidance is clear

### Modified Capabilities

- `diagnostics`: Extends checks to include network connectivity verification for all remote services
- `app-configuration`: Adds hostname validation and Tailscale-aware warnings at startup for misconfigured URLs
- `speech-transcription`: Enhanced error messages showing the endpoint attempted and suggesting remote access configuration

## Impact

**Affected code:**
- `src/PersonalAssistant.VoiceChat.Core/Llm/LiteLlmClient.cs` - better error messages
- `src/PersonalAssistant.VoiceChat.Core/Stt/WhisperClient.cs` - better error messages  
- `src/PersonalAssistant.VoiceChat.Core/Checks/NetworkChecks.cs` (new) - network connectivity diagnostics
- `src/PersonalAssistant.VoiceChat.Core/Configuration/AppSettings.cs` - validation and warnings
- `src/PersonalAssistant.VoiceChat.App/ViewModels/DiagnosticsViewModel.cs` - integrate checks
- Tests in `tests/PersonalAssistant.VoiceChat.Core.Tests/Network/RemoteAccessTests.cs` (new)

**Affected features:**
- Error reporting on transcription failures
- Diagnostics panel (Vérifications)
- Application startup (validation warnings)

**Breaking changes:** None. This is additive; existing error handling remains, with enhanced messages.

**New settings:** None required; uses existing `LITELLM_BASE_URL`, `WHISPER_URL`, etc.

**New dependencies:** None.
