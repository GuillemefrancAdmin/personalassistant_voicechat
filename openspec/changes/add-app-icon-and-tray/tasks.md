# Tasks

## 1. App icon

- [x] 1.1 Write `tools/make-icon/make_icon.py` (Pillow, run with `uv run --with pillow python tools/make-icon/make_icon.py`). It draws the full and simplified designs from design.md and writes `assets/icon/app.ico` (16, 20, 24, 32, 48, 64, 128, 256) and `assets/icon/app.png`. Verify by running it and opening the `.ico`: every size is present, and the 16 px one is the simplified drawing.
- [x] 1.2 Wire the icon in:
  - csproj: `ApplicationIcon`, plus the `.ico` as an embedded resource.
  - `MainWindow.xaml`: `Icon`.
  - Installer: `SetupIconFile`.

  Verify that the built exe, the window, the taskbar button and the installer show the icon.
  - Verified 2026-11-28: the exe's icon (read back from the file), the window's title bar and its taskbar button, and the test installer `PersonalAssistantVoiceChat-Setup-0.1.1-icon-test.exe` (the previous 0.1.0 installer had the generic icon).
- [x] 1.3 Docs: the README shows `assets/icon/app.png` and says how to regenerate the icon. Verify it renders.

## 2. Notification-area icon

- [x] 2.1 Enable Windows Forms (`UseWindowsForms`, with the `System.Windows.Forms` and `System.Drawing` global usings removed). Verify the build has no ambiguous-type errors and the App tests pass.
- [x] 2.2 Add `TrayIcon`: the icon at the small-icon size, a tooltip with the name and `StatusText` (63 characters at most, refreshed on change), a click that shows the window, a menu with Afficher, Mains libres (checked = `HandsFree`) and Quitter, disposed on exit. Verify by running the app: the icon appears, the tooltip follows the state, and each menu item works.
  - Done 2026-11-28. Windows registered the icon for the exe (`HKCU:\Control Panel\NotifyIconSettings`, tooltip « Personal Assistant Voicechat »). The tooltip follows the state (the app logs each change): prêt → à l'écoute (« Mains libres » checked) → réponse en cours… → à l'écoute → prêt. It shows a short state (`TrayState`), not `StatusText`, which is long and half English. « Mains libres » is the new `ToggleListening` command (stops listening, or turns hands-free on **and** starts listening: the window needs « Écouter » for that step, which a hidden app cannot offer), mapped to `set_options listening`.
  - **Not driven here:** the menu clicks and the left click (opening the notification-area flyout is blocked by the automation policy). Their handlers call `ShowMainWindow`, the `ToggleListening` command and `Shutdown`.

## 3. Window behaviour and setting

- [x] 3.1 Add `MinimizeToTray` (default true) and `TrayNoticeShown` to `UserPreferences`, saved and loaded. Verify with a Core test: round trip and defaults.
- [x] 3.2 Add the commands `ShowWindow`, `HideWindow` and `Quit` and the `MinimizeToTray` property, saved in the preferences, to `MainViewModel`, with the window and app handling them. Then:
  - `ShutdownMode.OnExplicitShutdown`.
  - `OnClosing` hides when the setting is on (first-time balloon notice) and quits when it is off.
  - Minimize hides when the setting is on.
  - Show restores and activates.

  Verify by running the app with hands-free on: minimize and ✕ hide it, a spoken question is still answered and heard, the icon click brings it back, Quitter ends it with no icon left, and with the setting off ✕ quits.
- [x] 3.3 Add the « Réduire dans la zone de notification » checkbox to Réglages. Verify it persists across a restart.

## 4. Single instance

- [x] 4.1 Add the named mutex and show event in `App.OnStartup`, before anything else starts. The second launch signals and exits; the first shows its window. Verify by starting the exe twice while hidden: one process, the window comes back, and no « port 8765 in use » error.
- [x] 4.2 Installer: `AppMutex=PersonalAssistantVoiceChat` (the same name as the app's mutex). Verify by running the installer while the app is hidden: it asks to close the app.
  - Verified 2026-11-28 with the app hidden in the notification area: « L'assistant d'installation a détecté que Personal Assistant Voicechat est actuellement en cours d'exécution. Veuillez fermer toutes les instances de cette application puis cliquer sur OK pour continuer, ou bien cliquer sur Annuler pour abandonner l'installation. » The installer was then closed without installing.

## 5. Control

- [x] 5.1 Add the tools `show_window`, `hide_window` and `quit` (refused without `confirm: true`, naming `confirm`; answers before shutting down), the `set_options minimize_to_tray` option, and `get_state` `windowVisible` and `minimizeToTray`, all through `IAssistantController` and `AssistantControlAdapter` on the window's paths. Map them in `ControlCoverage.cs`, with `TrayNoticeShown` listed as an internal flag. Verify with:
  - Core.Tests against `FakeController`: show and hide state, quit refused without confirm, the option round trip;
  - `ControlCoverageTests` passing;
  - a live check through the control MCP: `hide_window`, then `show_window`, then `set_options minimize_to_tray=false`.
- [x] 5.2 Docs: the README covers the notification area (minimize, close, Quitter, pinning the icon, the setting) and the new tools in the control table. Verify the rows exist.

## 6. Integration check

- [x] 6.1 Run the full suite (`dotnet test -c Release`, Core and App) with the app closed. Verify all tests pass.
- [ ] 6.2 Build the installer and install over a running hidden app. Verify that the icon shows in the installer, the Start menu and the taskbar, the running-app prompt appears, and after install the app starts with the remembered setting.
  - **Not done at archive (2026-11-28).** The installer was built (`0.1.1-icon-test`, keys stripped, 190.6 MB); its icon and the running-app prompt are verified (see 1.2 and 4.2). It was **not installed** on purpose: it would have replaced the installed copy in `%LOCALAPPDATA%\Programs\PersonalAssistantVoiceChat`, and the test build carries a `.env` without its keys. Left to check on the next real install: the Start menu icon, and the app starting with its remembered setting afterwards.

## Workflow follow-up

- When done: commit on `main` and push to origin; archive with the OpenSpec archive workflow.
