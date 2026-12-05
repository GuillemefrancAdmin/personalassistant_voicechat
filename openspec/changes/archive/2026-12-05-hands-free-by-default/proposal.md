# Proposal

## Why

On a fresh install (another PC, no saved preferences) the app opens in push-to-record mode, « Enregistrer »: « Mains
libres » is off by default. The user expects the assistant to be listening as soon as it starts. Once hands-free is
remembered on, the app already starts listening at launch; only the default is wrong. The spec also still says the
microphone stays closed at startup, which the app stopped doing on 2026-11-29.

## What Changes

- « Mains libres » is on by default, so a first start listens at once (« Écouter » state), as later starts already do.
- A hands-free choice saved by the user is kept: turning it off still opens later runs in « Enregistrer ».
- The spec says what the app does: with hands-free on, listening starts at launch; a missing microphone shows its error
  and leaves listening off.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `voice-capture`: hands-free on by default, and listening starts at launch when it is on.

## Impact

- `UserPreferences.HandsFree` default, the preferences defaults test. The `hands_free` and `listening` options of
  `set_options` and their routes are unchanged (only the default moves), so no new control tool.
