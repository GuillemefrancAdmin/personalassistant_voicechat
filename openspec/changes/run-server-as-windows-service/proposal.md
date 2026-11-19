# Proposal

## Why

The Python web server (`server.py`) only runs while a terminal holds `uv run server.py`, so after a reboot, a logoff or a closed window the browser UI on port 8080 is gone until someone starts it again. The Docker backends restart on their own, but the server does not. Now that the C# desktop app isn't usable and the web UI is the working client, the server needs to be always on, like the backends.

## What Changes

- Add a way to install `server.py` as a Windows service that starts with the machine, restarts after a crash and runs without anyone logged on.
- Add PowerShell scripts to install, uninstall, start, stop and check the service, plus a way to see its logs.
- Make the server's host, port and auto-reload configurable (environment variables / `.env`). The service runs **without** auto-reload. The defaults stay as today (`0.0.0.0:8080`, reload on), so `uv run server.py` behaves exactly as it does now for development.
- Write the service's output (including the `[warm-up]` lines and error logs) to rotating log files, since there is no console.
- Document the service in the README and in `deploy/README.md`, including how to apply a `.env` change (restart the service) and how the service relates to the Docker stack.

Out of scope: packaging Python or the server into the Inno Setup installer (that installer stays client-only); running the server in Docker.

## Capabilities

### New Capabilities
- `server-hosting`: how the transcriber's web server is run and kept running on Windows: a development mode with auto-reload, and a Windows service mode (install/uninstall, automatic start, restart on failure, logs, configuration from `.env`).

### Modified Capabilities
<!-- None: openspec/specs/ has no existing capabilities, and the server's HTTP behavior does not change. -->

## Impact

- `server.py`: `main()` reads `SERVER_HOST`, `SERVER_PORT` and `SERVER_RELOAD` instead of hard-coded values. No change to the endpoints or the UI.
- New `deploy/server-service/` folder: install/uninstall/status scripts and a service wrapper config. The wrapper executable (WinSW) is downloaded by the install script, not committed.
- `.env.example`, `README.md`, `deploy/README.md`: new settings and service instructions.
- Installing the service needs an administrator PowerShell, once. Day-to-day use (restart, logs) is done through the scripts.
- Dependencies: no new Python package. One external tool (WinSW, MIT-licensed single executable) is downloaded at install time.
