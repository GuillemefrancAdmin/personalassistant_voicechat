# Design: Add Remote Access Diagnostics

## Context

The Personal Assistant app connects to two external HTTP services that may be accessed over a local LAN or via Tailscale VPN:
- **LiteLLM**: Model inference endpoint (configured via `LITELLM_BASE_URL`)
- **Whisper**: Speech-to-text endpoint (configured via `WHISPER_URL`)

**Current state:**
- LiteLllmClient and WhisperClient catch HttpRequestException but show generic error messages that don't include the endpoint or error type
- DNS resolution failures, timeouts, and HTTP errors all report as "unreachable: timeout"
- No startup validation of configuration (users discover problems only after transcription fails)
- No network diagnostics checks in the Diagnostics panel
- No guidance for Tailscale users on using IP addresses instead of local hostnames

**Constraints:**
- .NET Framework must support HttpClient exception handling (HttpRequestException, TaskCanceledException, etc.)
- Diagnostic checks run on the UI thread; must complete in <500ms per check
- AppSettings is loaded once at startup; validation happens before UI renders
- Existing error messages must remain backward-compatible in structure (users may parse them)

## Goals

✓ Detect and report specific network failure types (DNS, timeout, connection refused, HTTP status)
✓ Show the endpoint URL in every network error message
✓ Warn users at startup if local hostnames are configured for remote access
✓ Add network connectivity checks to the Diagnostics panel
✓ Suggest Tailscale IP configuration when DNS resolution fails
✓ Provide users with a clear path to fix remote access issues

## Non-Goals

✗ Change HttpClient configuration (keep 10-second timeout)
✗ Automatically replace hostnames with IP addresses
✗ Add new settings; use existing config keys
✗ Support DNS fallback or retry logic
✗ Modify LiteLLM/Whisper API contracts

## Decisions

### Decision 1: Centralize network error handling in a new utility class
**Choice:** Create `NetworkErrorHelper.cs` with static methods for translating HttpClient exceptions into user-facing messages

**Rationale:**
- Reduces duplication between LiteLllmClient, WhisperClient, and future HTTP clients
- Centralizes logic for detecting DNS errors, timeouts, and HTTP errors
- Makes error message format and Tailscale guidance consistent across all endpoints

**Alternatives considered:**
- Catch exceptions in each client and format there → leads to duplication and inconsistency
- Base class for HTTP clients → adds abstraction complexity; a utility is simpler for 2-3 callers

### Decision 2: Hostname validation in AppSettings startup path
**Choice:** When AppSettings loads, validate `LITELLM_BASE_URL` and `WHISPER_URL` for local hostnames and log warnings before the app UI appears

**Rationale:**
- Warnings appear immediately, before the first failed transcription
- Users see configuration issues before trying to use the app
- Validation happens once at startup, not on every network call

**Alternatives considered:**
- Validate on first network call → too late; user sees empty error first
- Validate in a separate Settings screen → users never see it if they don't visit settings

### Decision 3: Diagnostic checks are synchronous, complete in <500ms
**Choice:** Network checks in DiagnosticsViewModel test connectivity by opening and immediately closing a connection (not sending full requests)

**Rationale:**
- Diagnostics panel is on the UI thread and must remain responsive
- Opening a connection is fast enough to show pass/fail in real time
- Full request would add 1-10 seconds per check and block the UI

**Alternatives considered:**
- Full HTTP request (GET /status or similar) → too slow for UI diagnostics
- Background async task → adds complexity; synchronous is acceptable for connection tests

### Decision 4: Error message format includes endpoint and error type
**Choice:** "LiteLLM: <error-type> to <URL>", e.g. "LiteLLM: DNS resolution failed for 'localaitools' to http://localaitools:4000/v1"

**Rationale:**
- Endpoint URL lets users verify which server configuration is wrong
- Error type (DNS, timeout, 400, etc.) guides troubleshooting
- Format is consistent across all network errors
- Tailscale suggestion appears in the error when DNS fails

**Alternatives considered:**
- Minimal message "LiteLLM error" + only the endpoint → loses error type, reduces debuggability
- Full exception stack trace → too technical for end users

### Decision 5: Distinguish DNS failures from other errors
**Choice:** Catch `HttpRequestException` with `InnerException is SocketException` to detect DNS; catch `TaskCanceledException` for timeouts

**Rationale:**
- DNS failures (SocketException) warrant a specific suggestion about Tailscale IPs
- Timeouts need a different message than connection refused or HTTP errors
- .NET exception hierarchy makes this distinction straightforward

**Alternatives considered:**
- Inspect error message string → fragile across .NET versions
- Use HttpClient.Timeout only for timeouts → misses other timeout sources

## Implementation Approach

### Phase 1: Error Handling (LiteLllmClient, WhisperClient)

1. **Create NetworkErrorHelper.cs**
   - Static method: `string DescribeNetworkError(Exception ex, string endpoint, string serviceName)`
   - Inspects exception type (SocketException, TaskCanceledException, HttpRequestException with status)
   - Returns formatted message with endpoint URL and error details
   - Includes Tailscale suggestion when DNS fails

2. **Update LiteLllmClient.cs**
   - Wrap existing try-catch blocks
   - Pass exception, endpoint URL, and "LiteLLM" to NetworkErrorHelper
   - Use returned message in user error display

3. **Update WhisperClient.cs**
   - Same pattern as LiteLllmClient

### Phase 2: Startup Validation (AppSettings)

4. **Add validation to AppSettings constructor or factory method**
   - Parse `LITELLM_BASE_URL` and `WHISPER_URL` as URLs
   - Check if hostname is a local name (heuristic: no dots, not localhost, or contains "local")
   - Log warning if local hostname detected and URL is configured for remote access
   - Continue startup normally (don't fail or block)

### Phase 3: Diagnostics (DiagnosticsViewModel)

5. **Create NetworkConnectivityCheck class**
   - Synchronous test for endpoint reachability (open connection, don't send data)
   - Timeout: 2 seconds
   - Return success/failure + endpoint attempted

6. **Add check to DiagnosticsViewModel**
   - For each of LiteLLM and Whisper endpoints, run NetworkConnectivityCheck
   - Display pass/fail in Diagnostics panel
   - If failed, show error message from NetworkErrorHelper

### Phase 4: Testing

7. **Create RemoteAccessTests.cs**
   - Unit tests for NetworkErrorHelper with mocked exceptions
   - Integration test: app starts with local hostname in .env, warning is logged
   - Integration test: app starts with Tailscale IP, no warning logged
   - Mock HttpClient with different failure modes (DNS, timeout, 400 response)

## Risks & Trade-offs

| Risk | Mitigation |
|------|-----------|
| **Hostname heuristic is imperfect** (e.g., custom TLD like `.internal` not detected) | Document the heuristic in code; add link to docs for manual override via comments in .env |
| **Diagnostics check is too slow** (network is very slow or endpoint is unresponsive) | Implement 2-second timeout; worst case diagnostics panel takes 2-4 seconds to populate |
| **Users ignore startup warning** | Warning is logged but doesn't block startup; consider also warning on first failed transcription |
| **DNS detection works only on Windows/.NET Framework** | Socket exception behavior is consistent; test on target platforms |
| **Tailscale IP suggestion assumes 100.x.x.x format** | Tailscale uses this format consistently; documented in error message and inline help |

## Migration Plan

1. Deploy code changes with feature flag (optional for first rollout)
   - New error messages are backward-compatible in content
   - Existing error handling remains unchanged (additive)
2. No database or config schema changes
3. No breaking changes to public APIs
4. Deployment order: Core → App → Tests (verify no regressions)

## Open Questions

None. Scope is clear and implementation approach is straightforward.
