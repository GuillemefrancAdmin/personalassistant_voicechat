# Tasks

## 1. Core

- [x] 1.1 Add `SettingsCatalog` (key, group, label, kind, value-in-force getter, secret flag); verify a Core test that every key `AppSettings.FromValues` reads is in it
- [x] 1.2 Add the overrides source: `AppSettings.Load(directory, overridesPath)` merges environment < `.env` < overrides, and `EnvFile.Write` writes the file with quoting; verify Core tests for precedence and a round trip with quotes and `#`
- [x] 1.3 Add `ServerSettingsEditor` (validate edits against the merged values, save, reset a key); verify Core tests that an invalid URL is refused with its key and nothing is written

## 2. Window

- [x] 2.1 Replace the « Serveur » summary with the grouped editable list (kinds, masked keys, modified marker, « Rétablir »), « Enregistrer » / « Annuler » and the restart banner; verify by editing a value in the running app
- [x] 2.2 Add « Redémarrer » (`--restart` waits for the mutex); verify the app comes back with the new value in force

## 3. Control point

- [x] 3.1 Add `get_server_settings`, `set_server_settings`, `restart` to `ControlTools`, backed by `IAssistantController` and `AssistantControlAdapter` on the window's code path; `get_state` reports `restart_needed`; event `server_settings_saved`
- [x] 3.2 Map the new commands in `ControlCoverage`; verify Core.Tests against `FakeController` and the App coverage test
