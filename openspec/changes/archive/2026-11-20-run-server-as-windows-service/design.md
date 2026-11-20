# Design

## Context

- `server.py` `main()` calls `uvicorn.run("server:app", host="0.0.0.0", port=8080, reload=True, reload_includes=[".env"])`. Reload starts a watcher process plus a worker process. That suits development, but a service manager would supervise the watcher, not the worker.
- Settings come from `.env` through `load_dotenv(override=True)`, found next to `server.py`. The UI is read from `STATIC_DIR = Path(__file__).parent`, so the working directory doesn't matter much, but the service will still use the repo root.
- The Python environment is the repo's `.venv`, created by `uv sync`. Its base interpreter is a uv-managed Python under the user's profile.
- ffmpeg comes from a per-user winget install that is on the user's `PATH` only (`FFMPEG_BIN` defaults to `ffmpeg`).
- The server reports everything with `print()`: warm-up, upstream errors. Redirected to a file, Python block-buffers stdout and encodes with the ANSI code page, and the messages contain French text.
- The backends (Docker Desktop containers, LM Studio) start with the user's session. The warm-up already tolerates failures (it only logs them).
- `.gitignore` already ignores `bin/`.

## Goals / Non-Goals

**Goals:**
- One admin command installs or updates the service; plain commands handle status, restart and logs.
- The service and `uv run server.py` share the same code and `.env`. Development keeps auto-reload.

**Non-Goals:**
- Making the backends start before the user logs on (Docker Desktop and LM Studio stay user-session apps).
- A Python-native service (pywin32) or a frozen executable.
- HTTPS, authentication, or changing what the server listens on beyond host and port.

## Decisions

### 1. Service wrapper: WinSW, not NSSM, pywin32 or a scheduled task
WinSW v2 (stable, MIT) is a single executable configured by an XML file next to it. It supports delayed auto-start, restart-on-failure with a delay, environment variables, and size-based log rotation of stdout/stderr, which covers every requirement with config alone.
- *NSSM*: has the same features, but hasn't been maintained since 2017 and is configured through registry commands rather than a reviewable file.
- *pywin32 `ServiceFramework`*: needs a new dependency, service code inside the app, and the `pythonservice.exe` registration quirks under a venv.
- *Scheduled task "at startup"*: no restart-on-crash supervision, no log rotation, and it's harder to see in `services.msc`.

The install script downloads a pinned WinSW release (`WinSW-x64.exe` v2.12.0) into `deploy/server-service/bin/`, checks it against a SHA-256 hash recorded in the script, and renames it `PersonalAssistantVoiceChat.exe`. WinSW finds `PersonalAssistantVoiceChat.xml` by name. Nothing binary is committed.

### 2. The service runs the venv's Python directly with reload off
The executable is `<repo>\.venv\Scripts\python.exe server.py`, with `SERVER_RELOAD=0` set in the service environment and the working directory set to the repo root. It doesn't go through `uv run`, because `uv` is on the user's `PATH` only and would try to sync or lock under the service account. `main()` changes to read `SERVER_HOST`/`SERVER_PORT`/`SERVER_RELOAD`. With reload off it passes the `app` object directly, so there is one process for WinSW to supervise and stop. A bad `SERVER_PORT` exits with a clear message before uvicorn starts.

`.env` still wins over the service environment (`override=True`). That is intended: `.env` is the single place to configure the server. So `SERVER_RELOAD` is the one setting the docs tell users **not** to put in `.env`. If they do, the service's own `SERVER_RELOAD=0` is overridden. To guard against that, `main()` also honors a `GEMMA4_SERVICE=1` marker that the service sets, and forces reload off when it is present.

### 3. Service account: LocalSystem by default, user account optional
LocalSystem needs no password, can read the user profile (the uv base interpreter) and the repo on `D:`, and can bind the port. The install script accepts `-Credential` to run as the user instead (WinSW `<serviceaccount>` with `allowservicelogon`). That option is for setups where the repo or interpreter isn't readable by SYSTEM.

### 4. Environment fixed up for running without a console
The service sets `PYTHONUNBUFFERED=1` (log lines appear right away) and `PYTHONUTF8=1` (French text in the logs doesn't crash or turn into mojibake). At install time the script resolves `ffmpeg` with `Get-Command` in the installing user's session and sets `FFMPEG_BIN` to that full path. If ffmpeg isn't found, it warns, and `.env`'s `FFMPEG_BIN` is the fallback.

### 5. Start, restart and logs
- Startup type Automatic (Delayed Start), so it starts after the boot rush. Restart on failure after 10 s, then 30 s, then 60 s, with the failure counter reset after one day.
- WinSW log mode `roll-by-size`: 10 MB per file, 5 files kept, in `deploy/server-service/logs/` (added to `.gitignore`). WinSW writes `PersonalAssistantVoiceChat.out.log` and `.err.log`, and uvicorn's access and error logs go to stderr.
- Scripts in `deploy/server-service/`: `install.ps1` (admin, idempotent: if the service exists it stops and uninstalls it, then writes the XML, installs and starts it; replacing rather than refreshing means a `-Credential` password is passed to Windows once and removed from the XML afterwards), `uninstall.ps1` (admin), and `service.ps1 status|start|stop|restart|logs [-Follow]`. The script checks for elevation where needed and says so. `status` reads the configured port from `.env` (default 8080) and calls `GET /` to check that it answers.

### 6. Firewall
The server already binds `0.0.0.0`, and the existing inbound rules (if any) are tied to the venv's `python.exe` path, which doesn't change. `install.ps1 -OpenFirewall` adds an inbound TCP rule for the configured port on the Private profile (for Tailscale or LAN clients). By default the firewall is left alone.

## Risks / Trade-offs

- [The developer runs `uv run server.py` while the service holds port 8080] → They get an "address in use" error. The README says to run `service.ps1 stop` first or set `SERVER_PORT=8081` in the shell for development.
- [`.env` edits no longer apply on their own in service mode] → Documented, and `service.ps1 restart` is a single command.
- [`uv sync` or a Python upgrade rewrites `.venv` while the service runs] → Files can be locked or mismatched. The docs say to stop the service before `uv sync`, then start it.
- [LocalSystem can't read the uv-managed interpreter on a locked-down profile] → after starting the service, `install.ps1` waits up to 60 s for the port to answer. If it doesn't, the script prints the last lines of the error log and suggests `-Credential`.
- [Downloading WinSW from GitHub at install time] → The release is pinned and the hash checked. A `-WinSWPath` parameter accepts a local copy for offline installs.
- [The service starts before Docker Desktop and LM Studio are up] → The warm-up fails and logs it, and the first real request is slower. Accepted. `deploy/warm-up.ps1` can be run after login to load the models.

## Migration Plan

1. Merge. `uv run server.py` behaves as before (all new settings have the old defaults).
2. On the server machine: stop any `uv run server.py` terminal, then from an admin PowerShell run `.\deploy\server-service\install.ps1`.
3. Check with `.\deploy\server-service\service.ps1 status` and by opening http://localhost:8080.
4. Rollback: run `.\deploy\server-service\uninstall.ps1` and go back to `uv run server.py`.
