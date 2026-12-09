# Tasks

## 1. Project storage and documentation

- [x] 1.1 Add a persistent project registry and conversation associations with stable ids and original absolute paths; test restart, root changes, duplicate association and unavailable project paths.
- [x] 1.2 Implement validation and exclusive folder creation under the configured root; test Windows reserved names, traversal, existing destinations, reparse points, inaccessible roots and concurrent creation.
- [x] 1.3 Generate chronological UTF-8 conversation documents from saved entries and maintain them on completed changes; test initial export, later exchanges, distinct conversations and captured in-flight conversation ids.
- [x] 1.4 Protect externally edited files and reconcile interrupted writes without losing the last successful document; test concurrent/external edits, write failure, restart recovery and retained exports after conversation deletion.
- [x] 1.5 Document the folder layout, retained copies, privacy implications and failure/conflict recovery; verify the documentation matches the implemented behavior.

## 2. User interaction and setting

- [x] 2.1 Add a French, remembered projects-root setting with an unset default and existing absolute-directory validation; test persistence, invalid paths, root changes and ordinary behavior without a root.
- [x] 2.2 Implement the spoken and text project-creation flow, asking for the folder name and allowing cancellation or retry; test valid names, unrelated questions, invalid names, name collisions, originating conversation changes and existing pending flows.
- [x] 2.3 Support explicitly adding the current conversation to a known project and reporting the outcome; test successful association, unknown projects and already-associated conversations.

## 3. Local control parity

- [x] 3.1 Add `projects_root` to `set_options`, `ControlTools.OptionNames`, `IAssistantController`, `AssistantControlAdapter` and `ControlCoverage`; test valid, invalid and unset values with `FakeController` and run `ControlCoverageTests`.
- [x] 3.2 Add list, create and associate project tools on the shared service path; test results, existing-folder refusal, missing roots and duplicate associations with `FakeController`.
- [x] 3.3 Expose the current association and pending naming in `get_state`, and creation, association and save-failure events; test event correlation and state from both user and agent paths.
- [x] 3.4 Update control and settings documentation for the new options, tools, events and retention behavior; verify each description matches the actual control contract.

## 4. Integration verification

- [x] 4.1 Run focused Core and App tests covering project persistence, voice flow, settings and control coverage, and build the affected projects; resolve regressions caused by the change.
- [x] 4.2 Exercise the live local control MCP with a disposable root: configure it, create a project, verify the transcript and state/events, add a second conversation and verify its document and duplicate-name refusal.

## Workflow follow-up

- Review and archive the change after implementation and verification.
