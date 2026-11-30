# Proposal

## Why

When an agent's `set_server_settings` was refused, the problem also appeared in red in the window's Serveur view, and it stayed there until « Annuler ». The user saw « WHISPER_URL is not a setting of the app. » without having done anything: an agent's live check had caused it.

## What Changes

- An agent's refused `set_server_settings` returns its problems to the agent only. The Serveur view shows only the problems of the window's own saves.

## Capabilities

### New Capabilities

### Modified Capabilities
- `local-control`: an agent's refused server-settings save leaves the window unchanged.

## Impact

- **App:** `MainViewModel.SaveServerSettings` (a `fromWindow` flag) and `AssistantControlAdapter`.
