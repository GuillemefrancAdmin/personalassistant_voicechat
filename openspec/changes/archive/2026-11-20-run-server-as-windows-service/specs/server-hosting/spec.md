## ADDED Requirements

### Requirement: Configurable listen address and reload

The web server SHALL read its listen host, listen port and auto-reload setting from the environment (including `.env`): `SERVER_HOST` (default `0.0.0.0`), `SERVER_PORT` (default `8080`) and `SERVER_RELOAD` (default on; `0`, `false`, `no` or empty turn it off). With none of them set, the server SHALL behave as before this change.

#### Scenario: Development defaults unchanged
- **WHEN** a developer runs `uv run server.py` with none of the three settings in the environment or `.env`
- **THEN** the server listens on `0.0.0.0:8080` and restarts on its own when `server.py` or `.env` changes

#### Scenario: Custom port
- **WHEN** `SERVER_PORT=8081` is set in `.env` and the server starts
- **THEN** the UI and the API answer on port 8081 and nothing listens on 8080 for this process

#### Scenario: Reload off
- **WHEN** `SERVER_RELOAD=0` is set and the server starts
- **THEN** a single server process runs and editing `server.py` or `.env` does not restart it

#### Scenario: Invalid port
- **WHEN** `SERVER_PORT` is not a whole number between 1 and 65535
- **THEN** the server does not start and prints a message naming `SERVER_PORT` and the value it received

### Requirement: Windows service installation

The project SHALL provide a script, run once from an administrator PowerShell, that installs the web server as a Windows service named `PersonalAssistantVoiceChat` (display name "Personal Assistant Voicechat"), set to start automatically (delayed) with Windows, and starts it. The script SHALL be safe to run again: on a machine where the service already exists, it SHALL update the service's configuration and restart it instead of failing.

#### Scenario: First install
- **GIVEN** the repo's Python environment is installed (`uv sync`) and `.env` exists
- **WHEN** the user runs the install script as administrator
- **THEN** the `PersonalAssistantVoiceChat` service exists with startup type Automatic (Delayed Start), is running, and http://localhost:8080 serves the UI

#### Scenario: Run without administrator rights
- **WHEN** the user runs the install script from a non-elevated PowerShell
- **THEN** the script stops before changing anything and says that it must be run as administrator

#### Scenario: Missing prerequisites
- **WHEN** the repo's Python environment or `.env` is missing
- **THEN** the script stops before installing and names what is missing and the command that creates it

#### Scenario: Reinstall
- **GIVEN** the service is already installed
- **WHEN** the user runs the install script again
- **THEN** the service is updated and restarted, and there is still exactly one `PersonalAssistantVoiceChat` service

### Requirement: Service runs headless and survives reboots and crashes

The installed service SHALL run the web server without auto-reload, with the repo folder as its working directory and the repo's `.env` as its configuration, whether or not a user is logged on. It SHALL start again on its own after a reboot and after the server process exits unexpectedly.

#### Scenario: After a reboot
- **WHEN** the machine restarts and nobody logs on
- **THEN** the service is running within a few minutes of boot and serves the UI on the configured port

#### Scenario: After a crash
- **WHEN** the server process is killed or exits with an error
- **THEN** the service starts it again within one minute

#### Scenario: Backends not ready at start
- **WHEN** the service starts before LiteLLM, Voice Studio or LM Studio answer
- **THEN** the server still starts and serves the UI; the warm-up logs the failed steps and requests succeed once the backends are up

#### Scenario: ffmpeg found without the user's PATH
- **GIVEN** ffmpeg is on the installing user's `PATH` but not on the system `PATH`
- **WHEN** the service converts a recording
- **THEN** the conversion works, because the install recorded ffmpeg's full path for the service

### Requirement: Service control and configuration changes

The project SHALL provide commands to start, stop, restart and show the status of the service, and to uninstall it. Since the service does not auto-reload, a change to `.env` or `server.py` SHALL take effect when the service is restarted.

#### Scenario: Apply a .env change
- **WHEN** the user edits `.env` and restarts the service
- **THEN** the server uses the new values

#### Scenario: Status
- **WHEN** the user asks for the status
- **THEN** it shows whether the service is installed and running, its startup type, the port it serves, and whether that port answers

#### Scenario: Uninstall
- **WHEN** the user runs the uninstall script as administrator
- **THEN** the service is stopped and removed, the repo, `.env` and log files are left in place, and `uv run server.py` still works

#### Scenario: Port already in use by the development server
- **GIVEN** the service is running on port 8080
- **WHEN** a developer starts `uv run server.py` with the same port
- **THEN** the development server fails to bind with an "address in use" error and the service keeps serving; the documentation tells the developer to stop the service or set a different `SERVER_PORT` for development

### Requirement: Service logs

The service SHALL write everything the server prints (startup, `[warm-up]` lines, error lines such as `[LiteLLM ...]` and `[Voice Studio ...]`, and access logs) to log files in a `logs` folder of the service, and rotate them so they cannot grow without bound. The project SHALL provide a command that shows the latest log lines and can follow new ones.

#### Scenario: Warm-up visible in the log
- **WHEN** the service starts with the backends up
- **THEN** the log contains the `[warm-up] ... ok` lines and `[warm-up] done in ...`

#### Scenario: Bounded log size
- **WHEN** the service has run long enough to write more than the configured size limit
- **THEN** older output is rotated into a limited number of archived files and the total stays bounded

#### Scenario: Follow the log
- **WHEN** the user runs the log command with the follow option
- **THEN** new lines appear as the server writes them until the user presses Ctrl+C
