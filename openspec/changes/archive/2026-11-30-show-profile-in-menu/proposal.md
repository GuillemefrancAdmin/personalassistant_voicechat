# Proposal

## Why

The active profile is shown only as a small chip under the title, at the top of the side bar. The user wants to see
whose settings are in force where the other menus are: at the bottom of the side bar, above « Assistant », as the
account sits in ChatGPT's side bar.

## What Changes

- The bottom menu of the side bar starts with the active profile: a person icon and the first name, or « Invité ».
- Clicking it unfolds, just above it, the same choices as the top chip: « Invité » and the recognised voices. Picking
  one makes it the active profile and folds the menu.
- The chip at the top stays.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `user-profiles`: the active profile is also shown, and can be chosen, at the bottom of the side bar.

## Impact

- `MainWindow.xaml` (the bottom menu), `MainViewModel.Profiles.cs` (the fold state of the bottom menu and its toggle
  command), `Control/ControlCoverage.cs` (the toggle exempted like the top one: it only unfolds a menu on screen, and
  `set_active_profile` chooses directly), README.
