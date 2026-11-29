# Design

## Context

See proposal.md for the motivation; the requirements are in this change's specs. What the code does today:

- **App startup.** `App.OnStartup` builds `MainViewModel`, shows `MainWindow` and starts the control point. `OnExit` disposes the control point and the view model. The default `ShutdownMode` ends the app when the window closes.
- **No icon anywhere.** There is no `ApplicationIcon` in the csproj, no `Icon` on the window, and no `.ico` in the repo. The installer (`installer/PersonalAssistantVoiceChat.iss`) uses the exe for `UninstallDisplayIcon`, so it shows the generic icon too.
- **Background rendering.** `Head3DView` already stops rendering when the window is minimized or not visible (`UpdateActive`). Hiding the window therefore costs no GPU time.
- **Control.** `ControlCoverage.cs` and `ControlCoverageTests` require a route or an exemption for every `[RelayCommand]` and every remembered setting.

## Goals / Non-Goals

**Goals:**
- One icon source, rendered to a multi-size `.ico` by a script anyone can rerun.
- Hiding to the notification area that never interrupts listening or speaking.
- A second launch that cannot start a second microphone user or control server.

**Non-Goals:**
- **Starting with Windows** (a separate setting if wanted later).
- **Light/dark variants** of the notification-area icon.
- **Notifications for answers** while hidden.
- **Changing what the window shows.**

## Decisions

### 1. The icon: drawn in code, rendered by a script, committed

`tools/make-icon.py` draws the icon with Pillow:
- a rounded square with the title's orange → pink → blue gradient;
- a white glyph of a microphone with two sound arcs.

**Two drawings, so small sizes stay sharp.** Sizes 16, 20, 24, 32, 48, 64, 128 and 256 come from two drawings: a simplified one for 16–24 px (no arcs, thicker strokes) and the full one for 32 px and up. The script writes `assets/icon/app.ico` and `assets/icon/app.png` (256 px, for the README).

**Committed, not built at compile time.** The `.ico` is committed, so the build needs no Python; the script is there to change it.

**Alternatives.** A hand-made `.ico` (no source to edit), or SVG plus an external converter (one more tool to install).

### 2. The notification-area icon: Windows Forms `NotifyIcon`

WPF has no notification-area icon.

**Setup.** `<UseWindowsForms>true</UseWindowsForms>`, with `<Using Remove="System.Windows.Forms" />` and `<Using Remove="System.Drawing" />`. Removing those global usings keeps WPF's `Application`, `MessageBox` and others unambiguous.

**`TrayIcon` (App).** It owns the `NotifyIcon`:
- **Icon:** loaded from the embedded `app.ico` at the system's small-icon size.
- **Tooltip:** the app's name plus `StatusText`, at most 63 characters, refreshed when it changes.
- **Menu:** a `ContextMenuStrip` with Afficher, Mains libres (checked = `HandsFree`) and Quitter.
- **Click:** a left click raises `ShowRequested`.
- **Disposal:** it is disposed in `OnExit`, so no ghost icon stays after quitting.

**Alternatives.**
- The H.NotifyIcon package: one more dependency for the same result.
- `Shell_NotifyIcon` by P/Invoke: more code, the same behaviour.

### 3. Window behaviour

- **`ShutdownMode.OnExplicitShutdown`.** Only Quitter (or the setting being off) ends the app.
- **Close.** In `MainWindow.OnClosing`, when `MinimizeToTray` is on and the app is not quitting, cancel the close and hide the window. The first time (a remembered flag, `TrayNoticeShown`), show a balloon tip: « L'assistant reste actif ici. Clic droit › Quitter pour le fermer. ». With the setting off, `OnClosing` lets the close go on and calls `Shutdown()`.
- **Minimize.** `StateChanged` → `Minimized` with the setting on hides the window (`Hide()`, so no taskbar button).
- **Show.** `Show()`, then `WindowState = Normal` if it was minimized, then `Activate()`, `Topmost` pulsed on and off (the standard way to come in front from the background), then `Focus()`.
- **Commands.** `ShowWindowCommand`, `HideWindowCommand` and `QuitCommand` on the view model raise events the window and the app handle. That keeps the actions as view-model commands (the AGENTS rule), with the window code only doing the WPF part.

### 4. Single instance

**The check.** At the very start of `OnStartup`, take a named mutex: `PersonalAssistantVoiceChat` (no prefix, so it is local to the user's session).

**When it is already held:**
1. Open the named `EventWaitHandle` `PersonalAssistantVoiceChat.Show`.
2. Set it.
3. `Shutdown()` before any window, microphone or control server exists.

**In the running app**, a background thread waits on that event and posts « show the window » to the dispatcher.

**The installer** uses the same mutex name in `AppMutex=`, so Inno Setup can tell the app is running.

**Alternative.** Named pipes carrying arguments: more than « show yourself » needs.

### 5. Setting and control

- **The setting.** `UserPreferences.MinimizeToTray` (default true) and `TrayNoticeShown` (an internal flag, not a user action) become the view-model property `MinimizeToTray`, shown as a Réglages checkbox.
- **Control:**
  - **New tools:** `show_window`, `hide_window`, `quit(confirm)`.
  - **New option:** `set_options minimize_to_tray`.
  - **New state:** `get_state.windowVisible` and `minimizeToTray`.
  - **Coverage:** `ControlCoverage` maps the three commands and the option. `TrayNoticeShown` is listed as an exemption: an internal flag, not a setting the user chooses.
- **Quit through control.** `quit` answers the call first, then shuts down on the dispatcher about 200 ms later, so the agent gets its reply.

## Risks / Trade-offs

- **[Users think ✕ quit, while the microphone keeps listening]** → The first-close notice says so. The tooltip shows the state. The setting brings back the old behaviour.
- **[Windows hides new notification icons in the overflow menu]** → The app still works, it can still be reached from the Start menu (single instance), and the README says how to pin it.
- **[A ghost icon after a crash]** → Windows removes it when the mouse passes over it. The icon is disposed on every normal exit path, including unhandled-exception shutdown.
- **[Windows Forms in a WPF app]** → Kept to one class. The global usings are removed so nothing else changes.
- **[A second instance during development]** (two builds side by side) → Same mutex: the second one only shows the first. Building with the app running is already blocked by the locked DLLs, so this changes nothing in practice.

## Migration Plan

- **Existing users:** they get the new default (minimize and close to the notification area). The release notes and README say so.
- **Rollback:** the setting off restores today's behaviour without a new build.
