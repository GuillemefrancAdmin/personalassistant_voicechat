# Web server as a Windows service

Runs `server.py` (the browser UI on port 8080) as the Windows service **PersonalAssistantVoiceChat**: it starts with Windows (delayed start), restarts itself after a crash, and needs nobody logged on. [WinSW](https://github.com/winsw/winsw) (v2.12.0, MIT) is the service wrapper. The install script downloads it into `bin/` and checks its SHA-256; nothing binary is committed.

The service runs the repo's own `.venv\Scripts\python.exe server.py` with auto-reload off, from the repo folder, reading the repo's `.env`. `uv run server.py` still works exactly as before.

## Install

From an **administrator** PowerShell, once:

```powershell
cd D:\Github\personalassistant_voicechat
uv sync                                    # creates .venv, if not done yet
copy .env.example .env                     # and fill it in, if not done yet
.\deploy\server-service\install.ps1
```

Stop any `uv run server.py` terminal first: only one process can hold port 8080.

The script is safe to run again (after a `git pull`, say): it replaces the service and starts it. Options:

| Option | Effect |
| --- | --- |
| `-Credential (Get-Credential)` | Run the service as that user instead of LocalSystem. Use it if the log shows access errors on the repo or on the Python install. The password goes to Windows only, not into any file |
| `-OpenFirewall` | Allow inbound TCP on the server port on the **Private** network profile (Tailscale, LAN clients). Without it the firewall is left alone |
| `-WinSWPath <file>` | Use a local `WinSW-x64.exe` (v2.12.0) instead of downloading it |

ffmpeg is looked up on your `PATH` at install time and its full path is given to the service, which cannot see your `PATH`. If ffmpeg is installed or moved later, run `install.ps1` again, or set `FFMPEG_BIN` in `.env`.

## Everyday use

```powershell
.\deploy\server-service\service.ps1 status          # installed? running? startup type, port, does it answer
.\deploy\server-service\service.ps1 logs            # last lines of both logs
.\deploy\server-service\service.ps1 logs -Follow    # follow new lines, Ctrl+C to stop
.\deploy\server-service\service.ps1 restart         # administrator
.\deploy\server-service\service.ps1 stop            # administrator
.\deploy\server-service\service.ps1 start           # administrator
```

`status` and `logs` work from a normal PowerShell.

**After editing `.env` or `server.py`, run `service.ps1 restart`**: the service does not auto-reload (`uv run server.py` does). Do not put `SERVER_RELOAD=1` in `.env` for the service: it is ignored there.

## Logs

In `deploy/server-service/logs/`, 10 MB per file, 5 files kept (older output is rotated out):

| File | Content |
| --- | --- |
| `PersonalAssistantVoiceChat.out.log` | The app's own lines (`[warm-up] ...`, `[LiteLLM ...]`, `[Voice Studio ...]`, `[history ignored]`) and uvicorn's access log (one line per request) |
| `PersonalAssistantVoiceChat.err.log` | uvicorn's startup, shutdown and errors (such as "address in use"), and Python tracebacks |
| `PersonalAssistantVoiceChat.wrapper.log` | The wrapper's start, stop and restart events |

## Good to know

- **Developing while the service runs.** `uv run server.py` fails with "address in use" on the service's port. Either `service.ps1 stop` first, or run the dev server elsewhere: `$env:SERVER_PORT = 8081; uv run server.py`.
- **`uv sync` and Python upgrades.** They rewrite `.venv`, which the service is using: `service.ps1 stop`, `uv sync`, `service.ps1 start`.
- **Backends.** Docker Desktop and LM Studio start when you log on, not at boot. If the service starts first, the warm-up logs the failed steps and the first real request is slower. Run [../warm-up.ps1](../warm-up.ps1) once the backends are up.
- **Port.** Set `SERVER_PORT` in `.env`, then run `install.ps1` again (the firewall rule and the service description follow it) or at least `service.ps1 restart`. `status` reads the port from `.env`.
- **Service won't start.** `service.ps1 logs`, then check that `.venv\Scripts\python.exe` and `.env` exist. Services and Task Manager (Details tab) show the real state.

## Uninstall

```powershell
.\deploy\server-service\uninstall.ps1      # administrator
```

Removes the service (and the firewall rule). The repo, `.env`, `bin/` and the logs stay; `uv run server.py` works as before.
