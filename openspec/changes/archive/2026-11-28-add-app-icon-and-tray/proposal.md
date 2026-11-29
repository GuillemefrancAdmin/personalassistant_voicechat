# Proposal

## Why

The app has no icon: the window, the taskbar button, the exe, the Start menu shortcut and the installer all show the generic Windows one. And it is a voice assistant meant to stay around and listen, yet closing the window ends it, and minimizing leaves a taskbar button. The usual Windows answer for an assistant running in the background is an icon in the notification area (next to the clock) that keeps it running out of the way.

## What Changes

- **An app icon.** A new icon in the app's colours (the orange-to-blue gradient of the title) with a voice glyph. It covers every size Windows uses (16–256 px) and is used by the exe, the window and taskbar button, the notification-area icon, the shortcuts and the installer. The source drawing and the script that renders the `.ico` are kept in the repo.
- **A notification-area icon** while the app runs:
  - Its tooltip shows the app's name and its state (« j'écoute », « en veille »…).
  - A click shows the window.
  - A right-click opens a menu: « Afficher », « Mains libres » (on/off), « Quitter ».
- **Minimize and close go to the notification area.**
  - Minimizing hides the window and removes its taskbar button.
  - Closing (✕, Alt+F4) also hides it instead of quitting.
  - The first time, a notice says that the assistant is still running there.
  - Hands-free listening, answers and their voice carry on while hidden.
  - Quitting is done from the menu, « Quitter ».
- **A second launch brings the running app back** instead of starting a second copy that would fight over the microphone and the control port.
- **A remembered setting**, « Réduire dans la zone de notification » (on by default). Off, minimizing and closing work as today.
- **Control.**
  - New MCP tools: `show_window`, `hide_window` and `quit` (which needs `confirm: true`).
  - New `set_options` option: `minimize_to_tray`.
  - `get_state` reports `windowVisible` and `minimizeToTray`.
- **Installer.**
  - It uses the icon.
  - It asks to close the running app before installing over it, since it may be hidden in the notification area.
- **BREAKING (behaviour):** with the setting on (the default), ✕ no longer quits the app.

Assumption, to confirm at review: « move the app in the taskbar » is read as the notification area, the icons next to the clock. The taskbar itself already holds minimized windows.

## Capabilities

### New Capabilities
- `app-window`: how the app presents itself in Windows. Covers its icon, the notification-area icon and menu, what minimizing and closing do, quitting, a second launch, and the setting.

### Modified Capabilities
- `local-control`: tools to show, hide and quit the app, the `minimize_to_tray` option, and the window state in `get_state`.

## Impact

- **App:**
  - `PersonalAssistant.VoiceChat.App.csproj`: application icon; Windows Forms enabled for the notification-area icon, with its global usings removed.
  - `App.xaml.cs`: single instance, explicit shutdown.
  - `MainWindow.xaml` and `.xaml.cs`: window icon; minimize and close handling.
  - New `TrayIcon` class.
  - `MainViewModel`: the setting, and the show, hide and quit commands.
  - Control files: `AssistantControlAdapter.cs`, `ControlCoverage.cs`.
- **Core:** `UserPreferences.MinimizeToTray`.
- **Control:** `Contracts.cs`, `ControlTools.cs`.
- **Assets:** `assets/icon/` (source and generated `app.ico`), plus a render script.
- **Installer:** `installer/PersonalAssistantVoiceChat.iss` (`SetupIconFile`, `AppMutex`).
- **Docs:** README.
- **No new NuGet package:** the notification-area icon uses Windows Forms' `NotifyIcon`, which is part of the .NET desktop runtime the app already needs.
