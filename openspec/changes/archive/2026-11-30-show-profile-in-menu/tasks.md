# Tasks

## 1. Bottom menu

- [x] 1.1 Add `BottomProfileMenuOpen` and the `ToggleBottomProfileMenu` command to `MainViewModel.Profiles.cs`, and fold it in `SetActiveProfile`. Map the command in `ControlCoverage` as exempt (it only unfolds a menu on screen; `set_active_profile` chooses directly). Verify: `ControlCoverageTests` passes.
- [x] 1.2 Add the profile item (person icon, `ActiveProfileLabel`) at the top of the bottom menu in `MainWindow.xaml`, with the choices (« Invité » and `ProfileChoices`) unfolding above it. Verify: an app run (screenshot) shows the name above « Assistant ». Checked live on 0.1.42: « Invité », then « François » after set_active_profile; the unfold was not clicked (no mouse input in this session), it uses the top menu's command.
- [x] 1.3 Update the README side bar paragraph. Verify: it names the profile at the bottom of the menu.

## Workflow follow-up

- Archive, commit on `main` and push.
