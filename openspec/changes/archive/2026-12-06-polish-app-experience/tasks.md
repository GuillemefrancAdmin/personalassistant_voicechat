# Tasks

## 1. Theme tokens and run-time theme

- [x] 1.1 Split `Themes/Theme.xaml` into `Tokens.Dark.xaml`, `Tokens.Light.xaml` and `Styles.xaml` with the semantic token names of design §1, keeping the old keys as aliases; verify the app builds and looks unchanged in dark (screenshot)
- [x] 1.2 Script-map every literal colour in `MainWindow.xaml`, `ToolsWindow.xaml` and the styles to tokens with `DynamicResource`, then review each view; add `UiTokensTests` (App.Tests) failing on a `#` colour literal in a view outside the allow-list, and verify it passes
- [x] 1.3 Add `ThemeService` (swap token dictionary, set `Application.ThemeMode`, follow Windows app mode through `UserPreferenceChanged`) and `UserPreferences.Theme`; verify switching dark/light at run time recolours both windows (screenshots in both themes)
- [x] 1.4 Add `WindowAppearance` (DWM dark caption, Mica, fallback when transparency is off or below build 22000) applied to every window and on theme change; verify Mica shows on Windows 11, and the solid fallback with transparency turned off
- [x] 1.5 Add the `theme` option: `ControlTools.OptionNames`, `IAssistantController`, `AssistantControlAdapter` on the window's path, `get_state` `theme`/`themeOptions`/`themeApplied`, `ControlCoverage.Preferences["Theme"]`; add Core.Tests against `FakeController` (accepted values, refused `sepia`); verify `ControlCoverageTests` passes
- [x] 1.6 Add `ThemeContrastTests` (App.Tests) checking every text token against its surfaces in both themes (4.5:1, 3:1 for large text, icons and focus), adjust the token values until it passes

## 2. Type ramp, spacing and surfaces

- [x] 2.1 Define the type ramp styles and `TextScale` (from the Windows text size, refreshed on change) and spacing resources in `Styles.xaml`; verify at 150 % Windows text size that text grows and nothing clips in the main window (screenshot)
- [x] 2.2 Replace the 37 `FontFamily` overrides and the Serif/Mono uses with ramp styles (Mono only for version, stats, log, keys); status line, Arrêter and Relances in sentence case; verify by `grep FontFamily=` returning only style definitions and by a screenshot
- [x] 2.3 Unify cards, groups and banners on the surface tokens, corner radii and 4 px spacing; verify a screenshot of the main window, Outils and a history entry in both themes

## 3. Strings in resources

- [x] 3.1 Add `Properties/Strings.resx` (public accessor) and script-extract the literal texts from every XAML view to keys; verify the app builds and the window text is unchanged (screenshot)
- [x] 3.2 Move the view-model strings shown in the window (errors, status, labels, tooltips) to `Strings`, translate the English ones (« Transcribing with Gemma 4… » → « Transcription en cours… »…); update tests that assert those texts; verify `dotnet test` passes
- [x] 3.3 Add `UiTextTests` (App.Tests) failing on a literal in `Content`, `Text`, `ToolTip`, `Header`, `Title` or `AutomationProperties.Name` of any view (glyphs, punctuation, bindings allowed); verify it passes, and fails when a test literal is added

## 4. Friendly errors

- [x] 4.1 Add `StatusCode` to `ModelException` (set in `LiteLlmClient`, `WhisperClient`) and a reason (denied or not found) to `MicrophoneUnavailableException`; verify the existing LLM/Whisper tests pass and new ones assert the code
- [x] 4.2 Add Core `FriendlyError` with `Errors.resx` (kinds, French title, hint, actions, redacted detail) and Core.Tests for each kind (401 → `key_refused`, timeout, unreachable, mic denied or missing, unknown → `generic`); verify they pass
- [x] 4.3 Route every `Error = …` site through `ShowError`, add `CurrentError`, the error card (title, hint, actions, « Détails », ×, live region) and `ErrorActionCommand` / `DismissErrorCommand` / `RetryCommand`; « Ouvrir les paramètres du micro » opens `ms-settings:privacy-microphone`; verify by denying the microphone in Windows and clicking Réessayer after allowing it
- [x] 4.4 Control: `get_state` `error`/`errorKind`/`errorDetail`/`errorActions`, the `retry` tool; `ControlCoverage` (Retry → `retry`, Dismiss and open-mic-settings exempt with reasons, open server/checks/journal → `side_view`); Core.Tests against `FakeController` (retry refused with no card); update `voice-capture` docs; verify `ControlCoverageTests` passes and a live `get_state` shows `errorKind` after a forced failure

## 5. Microphone choice

- [x] 5.1 Add `AudioDevices.ListCapture()` and `MicrophoneCapture.DeviceId` with fallback and `DeviceMissing`; `UserPreferences.Microphone`; use it for recording, hands-free, training and enrolment; verify recording from a non-default device (log line names the device)
- [x] 5.2 Add the « Micro » choice in Réglages › Écoute with the missing-device line; verify it is remembered after a restart
- [x] 5.3 Control: `microphone` option, `get_state` `microphone`/`microphones`/`microphoneMissing`, `ControlCoverage.Preferences["Microphone"]`, Core.Tests against `FakeController` (unknown id refused with the list); verify live through the control MCP

## 6. Réglages window

- [x] 6.1 Factor the Outils owned-window logic of `MainWindow.xaml.cs` into `OwnedWindowHost` and keep Outils on it; verify `ToolsWindowTests` still pass
- [x] 6.2 Add the `SettingsOption` control (label, description, disabled reason, tooltip) and `SettingsWindow` with pages Écoute, Réponse, Web, Apparence (Thème, notification area), Mises à jour, moving the Réglages content out of the side bar, with the header of whose settings are in force; verify every option of the old view is present (checklist against the old XAML) with its description
- [x] 6.3 View model: `SettingsWindowOpen`, `SettingsPage`, `OpenSettingsWindowCommand`, `ShowSettingsPageCommand`; side bar Réglages and the rail icon open the window; `ShowSideView("settings")` opens it without changing `MainSideView`; add `SettingsWindowTests` (App.Tests: one instance, hidden with owner, closed on quit); verify they pass
- [x] 6.4 Control: `settings_window` and `settings_page` options, `get_state` `settingsWindowOpen`/`settingsPage`, events without duplicates, `ControlCoverage` for the new commands; Core.Tests against `FakeController`; update `docs` for `side_view: "settings"`; verify live (open on `web`, close twice → one event)

## 7. Empty conversation

- [x] 7.1 Add Core `Suggestions.For(mode, options, name)` with Core.Tests (notebook sample only with notebooks on, none in Transcrire); verify they pass
- [x] 7.2 Add the empty state to the history pane (greeting, sample buttons, Transcrire sentence) and `AskSuggestionCommand` on the `ask_text` path; verify clicking a sample answers it aloud and it becomes the first entry
- [x] 7.3 Control: `get_state.suggestions`, `ControlCoverage` (`AskSuggestionCommand` → `ask_text`), Core.Tests against `FakeController`; verify live

## 8. Mise en route

- [x] 8.1 Add Core `SetupFlow` (steps, Google only with notebooks, next/back/skip/finish rules, statuses) with Core.Tests; verify they pass
- [x] 8.2 Add `SetupWindow` with the Micro (device list, level meter, denied help), Serveur (checks as four plain lines through `FriendlyError`, Relancer, open Outils › Serveur), Voix (choice, « Écouter un exemple »), Google (status, sign-in) and Terminé steps; verify each step by hand
- [x] 8.3 First start: `UserPreferences.SetupDone` (inferred true when preferences already exist), the greeting deferred until it ends, « Mise en route » entry in Outils; verify with an empty settings folder that it opens and nothing is spoken until closed, and that an existing install doesn't show it
- [x] 8.4 Control: the `setup` tool (open, next, back, skip, finish, close, play_sample, retry_microphone), `get_state.setup`, `setup_step` and `setup_ended` events, `ControlCoverage` (new commands, `SetupDone` exempt), Core.Tests against `FakeController`; verify live by walking the setup through the MCP

## 9. Crash handling

- [x] 9.1 Add Core `CrashReport` (write, redact, find unseen) with Core.Tests (no key or token in the report, one offer per report); verify they pass
- [x] 9.2 Handle dispatcher exceptions (handled, repeat limit), domain and unobserved-task exceptions, and add `CrashWindow` (Continuer, Redémarrer, Ouvrir le journal, Copier le rapport) and the next-start banner (Voir le rapport, Ignorer), with Journal able to show a report; verify with a temporary debug-only throwing command
- [x] 9.3 Control: `crash_reported` event, `get_state.lastCrash`, `get_crash_report` tool, `ControlCoverage` (Restart → `restart`, journal → `side_view`, Copier exempt clipboard, Continuer and Ignorer exempt), `LastCrashOffered` exempt; Core.Tests against `FakeController`; verify live

## 10. Œil, motion and accessibility

- [x] 10.1 Change the Auto colour of Œil to warm amber and lighten its housing in `VoiceDisplayColors` and `VoiceDisplayView`, and update the Auto swatch; update `VoiceDisplayTests`; verify by a screenshot of Œil Auto and Œil Rouge
- [x] 10.2 Add the `Motion` behaviour and storyboards (fade/slide banners, Écouter pulse while listening, typing dots before the first words), all off when Windows animations are off; verify both ways by hand
- [x] 10.3 Accessibility pass: a focus visual style for every button and toggle style, tab order across side bar, centre and history, accessible names on every control, live regions on status and error; verify a full keyboard walk-through and the names with the agent-desktop snapshot

## 11. Changelog, Nouveautés, À propos

- [x] 11.1 Write `CHANGELOG.md` from the git history of the 0.1.x releases plus this change, and `THIRD-PARTY-NOTICES.md`; copy both next to the exe (csproj) and in the installer; make `publish-release.ps1` refuse a version without a changelog section; verify by a publish dry run
- [x] 11.2 Add Core `ChangelogReader` with Core.Tests (section of a version, missing version, malformed lines); verify they pass
- [x] 11.3 Add `UserPreferences.LastSeenVersion`, the « Nouveautés » banner (not on first start, once per version) and the « À propos » view in Outils (version, licence, components, repository link, changelog); verify by faking a lower `LastSeenVersion`
- [x] 11.4 Control: `side_view: "about"`, `get_state.whatsNew`, `ControlCoverage` (banner close exempt, `LastSeenVersion` exempt, links exempt with reason); Core.Tests against `FakeController`; verify live

## 12. Documentation

- [x] 12.1 Move the technical README sections to `docs/features.md`, `docs/configuration.md` and `docs/architecture.md`, and rewrite README as a short user-facing page with screenshots in both themes (`assets/screenshots/`); verify that every link in README and docs resolves
- [x] 12.2 Document every new control option, tool and event in the control docs, and update the specs' wording where views moved; verify `openspec validate polish-app-experience --strict`

## 13. Integration

- [x] 13.1 Run `dotnet build` with warnings as errors and `dotnet test` for both test projects; verify all pass
- [x] 13.2 Publish and run the app, then walk through it live with the control MCP and screenshots: first start with « Mise en route », both themes, Réglages window, empty state sample, microphone error card, crash window, Nouveautés and À propos

## Workflow follow-up

- Commit each group on `main` and push to origin (never `.env`).
- Archive the change with `openspec archive polish-app-experience` once everything is done, then verify the main specs.
