# Proposal

## Why

To check that the app recognises them after a restart, the user has to quit from the notification area and open the app again. « Redémarrer » exists only in the Serveur view, after a server setting was saved, and it skips the greeting.

## What Changes

- An « Redémarrer l'application » item in the side bar's Outils menu. It starts the app over the way opening it does: guest settings, the greeting said, and the first spoken question identifying the speaker again.
- « Redémarrer » in Serveur keeps its current behaviour, with no greeting.
- The `restart` tool gains `greet` (default false) to restart like the new item.
- The greeting says the assistant's name (a new `ASSISTANT_NAME` setting, « Georges » by default) and that it is waiting for questions. Its phrases are a setting the user edits (`STARTUP_GREETING_TEXT`, phrases separated by « | », with {bonjour} and {nom}).

## Capabilities

### New Capabilities

### Modified Capabilities
- `app-window`: a restart item in the side bar.
- `user-profiles`: the greeting is skipped only after a restart that applies server settings.
- `local-control`: `restart` takes `greet`.

## Impact

- **App:** `MainViewModel` (a new command, and the restart event carries whether to greet), `App.xaml.cs` (a `--greet` argument), `MainWindow.xaml` and `ControlCoverage`.
- **Control:** `Contracts`, `ControlTools` and the adapter.
- **Tests:** the control tests.
