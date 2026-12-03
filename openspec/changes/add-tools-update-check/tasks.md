# Tasks

## 1. Outils update check

- [x] 1.1 Add « Vérifier les mises à jour » to Outils using the existing `CheckUpdatesCommand`; verify that the Settings action still invokes the same check and that automatic checks can remain off.
- [x] 1.2 Show checking progress and the existing result or error in Outils, including wrapping and keyboard access; verify the in-progress, current, ready, missing-token and failure states in focused App tests and a window check.
- [x] 1.3 Preserve the update banner and explicit installation approval; verify a ready update is offered without launching the installer.
- [x] 1.4 Update the remote-client update-check instructions in the README and verify they name the Outils entry and local token prerequisite.

## 2. Local control and integration

- [x] 2.1 Preserve the existing `check_updates` tool and `ControlCoverage` mapping for the shared command; run `ControlCoverageTests` and verify the tool's state and event behavior.
- [x] 2.2 Verify ready and not-configured results through `check_updates` in Core.Tests using `FakeController`, adding focused tests only where coverage is missing.
- [x] 2.3 Perform a live local MCP check with `check_updates` and `get_state`, confirming its result matches the window without approving installation; record the observed outcome.
  - The isolated WPF window and loopback MCP server reported the same ready version from a fake release; `update_available` was observed and installation was not requested. No remote client or real GitHub release was tested.
- [x] 2.4 Run the relevant App and Core test suites and check compatibility with the pending `auto-update-from-github` deltas.
