# Tasks

## 1. Configurable server startup

- [x] 1.1 In `server.py` `main()`, read `SERVER_HOST` (default `0.0.0.0`), `SERVER_PORT` (default `8080`) and `SERVER_RELOAD` (default on; `0/false/no/empty` = off), and force reload off when `GEMMA4_SERVICE=1`. With reload on, keep `uvicorn.run("server:app", ..., reload=True, reload_includes=[".env"])`. With reload off, pass the `app` object. Verify that `uv run server.py` with no new settings still serves on 8080 and restarts after a `.env` edit.
- [x] 1.2 Validate `SERVER_PORT` (whole number 1–65535). If it's invalid, exit with a message naming `SERVER_PORT` and the value. Put the parsing in a small helper and add `tests_py/test_server_settings.py` covering defaults, a custom port, reload off, the `GEMMA4_SERVICE` override and an invalid port. Verify `uv run pytest tests_py/test_server_settings.py` passes.
- [x] 1.3 Add `SERVER_HOST`, `SERVER_PORT` and `SERVER_RELOAD` to `.env.example` and the README settings table, noting that `SERVER_RELOAD` is for development and the service forces it off. Verify that `SERVER_PORT=8081 SERVER_RELOAD=0 uv run server.py` serves on 8081 with a single process.

## 2. Service wrapper and install

- [x] 2.1 Create `deploy/server-service/PersonalAssistantVoiceChat.xml.template` (WinSW v2): id `PersonalAssistantVoiceChat`, name "Personal Assistant Voicechat", executable `{{REPO}}\.venv\Scripts\python.exe` with argument `server.py`, workingdirectory `{{REPO}}`, startmode Automatic + delayedAutoStart, onfailure restart 10 s/30 s/60 s with resetfailure 1 day, env `GEMMA4_SERVICE=1`, `SERVER_RELOAD=0`, `PYTHONUNBUFFERED=1`, `PYTHONUTF8=1`, `FFMPEG_BIN={{FFMPEG}}` (left out if empty), log mode roll-by-size with 10 MB × 5 in `logs\`, and stopparentprocessfirst. Verify the generated XML loads with `[xml](Get-Content ...)`.
- [ ] 2.2 Write `deploy/server-service/install.ps1`. It requires elevation (otherwise it stops with a message), checks that `.venv\Scripts\python.exe` and `.env` exist (otherwise it names `uv sync` or `copy .env.example .env`), downloads WinSW-x64 v2.12.0 into `bin\PersonalAssistantVoiceChat.exe` and checks the pinned SHA-256 (or copies from `-WinSWPath`), resolves ffmpeg with `Get-Command`, renders the XML, and runs `install` (or `stop` + `refresh` when the service exists), then `start`. Optional parameters: `-Credential` (user account with allowservicelogon) and `-OpenFirewall` (inbound TCP rule for the configured port on the Private profile). Finally it waits up to 60 s for `GET /` to answer, and on failure prints the tail of the error log and the `-Credential` hint. Verify that running it twice leaves exactly one running `PersonalAssistantVoiceChat` service (`Get-Service PersonalAssistantVoiceChat`) with Automatic (Delayed Start) startup.
- [x] 2.3 Add `deploy/server-service/bin/` (already covered by `bin/`) and `deploy/server-service/logs/` to `.gitignore`. Verify with `git status`: neither the wrapper exe nor the logs show up after an install.

## 3. Control, logs and uninstall

- [ ] 3.1 Write `deploy/server-service/service.ps1` with `status|start|stop|restart|logs [-Follow] [-Lines N]`. `status` shows installed or not, state, startup type, port (from `.env`, default 8080) and whether `GET /` answers. `logs` tails `PersonalAssistantVoiceChat.out.log` and `.err.log`. It elevates or explains for start, stop and restart. Verify that `service.ps1 restart` after a `.env` change shows the new value in effect, and that `service.ps1 logs` shows the `[warm-up] done in` line.
- [ ] 3.2 Write `deploy/server-service/uninstall.ps1` (admin): stop and uninstall through the wrapper, leaving the repo, `.env` and `logs\` in place. Verify that `Get-Service PersonalAssistantVoiceChat` then fails and `uv run server.py` still serves on 8080.
- [ ] 3.3 Write `deploy/server-service/README.md` (install, update, control, logs, applying `.env` changes, stopping the service before `uv sync` or before running the dev server on the same port, `-Credential`, `-OpenFirewall`, uninstall) and link it from `deploy/README.md` (services table and "First deployment" step 5) and the main README's run section. Verify that the documented commands run as written.

## 4. System checks

- [ ] 4.1 Crash recovery: `Stop-Process` the service's `python.exe`, then verify the service is running again and the UI answers within one minute.
- [ ] 4.2 Reboot: restart Windows without logging on, then verify from another device (or after logging on) that the service started on its own and the log shows startup and warm-up lines. Failed warm-up steps are acceptable if the backends weren't up yet.
- [ ] 4.3 End-to-end in the browser against the service: one transcription, one answer read aloud and one relay question with web search. Verify that all three work and that the log contains no Unicode or ffmpeg errors.

## Workflow follow-up

- Archive the change once the system checks pass.
