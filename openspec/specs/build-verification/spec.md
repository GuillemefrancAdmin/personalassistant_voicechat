# build-verification Specification

## Purpose
Keeps the solution provably working before a change reaches `main`: one Windows GitHub Actions job builds the whole
solution with warnings treated as errors, runs both test projects, and reports the line coverage the Core tests reach
across `src/`. A failing build or a failing test is therefore visible on the commit itself, and a test that only passes
on one machine is caught rather than discovered after the merge. The gate runs on direct pushes to `main`: the branch is
deliberately not protected, so a red run does not stop a push — it marks that commit failed, and the fix goes in as the
next push.

## Requirements

### Requirement: Automated build and test verification
The project SHALL build and run both test projects automatically on every push and every pull request, on a Windows
runner, and a failing build or a failing test SHALL block the change. The verification SHALL cover the whole solution
(`PersonalAssistantVoiceChat.sln`), so the Core, App, Control and Browser projects and both test projects are included.

#### Scenario: Push with a failing test
- **WHEN** a branch is pushed whose `dotnet test` result has at least one failure
- **THEN** the verification reports a failure and the change is not mergeable

#### Scenario: Push with a clean build
- **WHEN** a branch is pushed that builds without warnings and whose tests all pass
- **THEN** the verification reports success

#### Scenario: A new test project is added to the solution
- **WHEN** a project is added to `PersonalAssistantVoiceChat.sln`
- **THEN** the verification runs it without the workflow being edited

### Requirement: Test coverage is reported
The verification SHALL collect line coverage for the Core project with `coverlet.collector` and SHALL publish the
measured total as a comment or summary, without setting a blocking threshold.

#### Scenario: Coverage run
- **WHEN** the verification runs the Core tests
- **THEN** a coverage total is reported alongside the test result

### Requirement: Local-only artefacts stay out of the repository
The repository SHALL declare its local-only directories in `.gitignore` (the Python environment, the pytest cache,
the test results folder, the local work directories) and SHALL NOT track machine-generated run logs or model caches.

#### Scenario: A test run leaves results behind
- **WHEN** `dotnet test` writes the `TestResults` directory at the repository root
- **THEN** `git status` shows nothing for it

#### Scenario: An OpenSpec run log is written locally
- **WHEN** the OpenSpec UI writes a run log under `.openspec-ui`
- **THEN** the file is not tracked by git
