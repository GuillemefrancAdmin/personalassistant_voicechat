# Tasks

## 1. Default

- [x] 1.1 Make `UserPreferences.HandsFree` default to true and update the preferences defaults test. Verify: `ConfigurationTests` passes with hands-free on for empty preferences, and a saved `false` still loads as off.
- [x] 1.2 Build the installer, install it on a PC without saved preferences (or with the preferences file moved aside), and start the app. Verify: the round button reads « Arrêter » / the app is listening without pressing « Écouter », and `get_state` reports `hands_free` true and `listening` "listening".
