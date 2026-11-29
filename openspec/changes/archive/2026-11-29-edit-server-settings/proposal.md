# Proposal

## Why

The « Serveur » view only shows a few settings read from `.env`. To change a server address, a model or a prompt, the user
must find `.env` in the install folder, edit it in Notepad and restart the app, and a reinstall then replaces that file with
the installer's copy, losing the edit.

## What Changes

- The « Serveur » view lists every `.env` setting, grouped (Connexions, Modèles, Voix, Écoute, Réponse, Recherche et pages
  web, Reconnaissance, Contrôle IA, Prompts), each with its French label, its value in force, and an editor fitting its kind
  (text, number, on/off, long prompt). Keys are masked until shown.
- « Enregistrer » checks the edits with the same rules as startup and refuses invalid ones, naming each problem; valid ones
  are written to a user file, `%APPDATA%\PersonalAssistantVoiceChat\settings.env`, that overrides `.env` and survives a
  reinstall. « Rétablir » on a setting drops its override (back to `.env` or the default).
- Settings are read at startup: the view says a restart is needed, and « Redémarrer » restarts the app.
- The control point gets `get_server_settings`, `set_server_settings` and `restart`, and `get_state` reports a pending
  restart.

## Capabilities

### Modified Capabilities

- `app-configuration`: a third settings source (the user's overrides) and an editable « Serveur » view.
- `local-control`: tools to read and change the server settings and to restart the app.
