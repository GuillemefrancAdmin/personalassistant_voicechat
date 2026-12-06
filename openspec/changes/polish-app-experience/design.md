# Design

## Context

See proposal.md (Why) and the specs for the behaviour. Current state that shapes the approach:

- WPF on .NET 10 with `ThemeMode="Dark"` (Fluent) set in `App.xaml`. One `Themes/Theme.xaml` holds the palette, brushes
  and styles. The views use about 230 hard-coded colours (`MainWindow.xaml` 130, `ToolsWindow.xaml` 44, `Theme.xaml` 53)
  and 37 `FontFamily` overrides, all through `StaticResource`, so nothing can change at run time.
- One `MainViewModel` (partial files), shared by `MainWindow` and `ToolsWindow`. Outils is a non-modal owned window
  opened through `ToolsWindowRequested` / `NotifyToolsWindow`. That is the pattern to copy for Réglages.
- Remembered settings live in Core `UserPreferences` (the `prefs` record, saved by `QueueSave`). `ControlCoverage.Preferences`
  maps each property to an option or exemption, and `ControlCoverageTests` enforces it, together with `Commands`.
- Errors are plain strings: `MainViewModel.Error` (bound to a red monospace block), set from exception messages. Some
  come from Core in English (`LiteLLM unreachable: …`, `Whisper: timeout`, `MicrophoneCapture.DeniedMessage`).
- `MicrophoneCapture.Start` opens `GetDefaultAudioEndpoint(Capture, Console)`. There is no device choice.
- Unhandled exceptions are only logged (`App.xaml.cs:195`).

## Goals / Non-Goals

**Goals:**
- Change the theme at run time, with every view on tokens, so the light theme and the contrast test are possible.
- Keep each new behaviour testable in Core (error mapping, suggestions, changelog parsing, crash redaction), with the
  WPF layer kept thin.
- Keep the control surface rules: every new command and preference has a route.

**Non-Goals:**
- Code signing (the user declined it).
- A custom-drawn title bar (WindowChrome with our own caption buttons). We keep the system caption and colour it.
- Translating into another language. We only make the text translatable.
- Moving the Assistant or Voix reconnues views out of the side bar.
- Localising agent-facing control messages, which stay in English.

## Decisions

### 1. Theme: token dictionaries swapped at run time
Split `Theme.xaml` into `Themes/Tokens.Dark.xaml`, `Themes/Tokens.Light.xaml` (colours and brushes only, same keys)
and `Themes/Styles.xaml` (styles, which use `DynamicResource` to read the tokens). `App.xaml` merges one token
dictionary plus the styles. `ThemeService` (App) swaps the token dictionary and sets `Application.ThemeMode`
(Fluent's own controls follow it), then re-applies the DWM attributes to every open window. Système reads the
`AppsUseLightTheme` registry value and listens to `SystemEvents.UserPreferenceChanged`.

Token names are semantic: `Surface`, `SurfaceRaised`, `SurfaceSunken`, `Stroke`, `TextPrimary`, `TextSecondary`,
`TextTertiary`, `Accent`, `AccentText`, `Danger`, `DangerSurface`, `Success`, `Warning`, `Focus`, plus the brand
gradient. The old keys (`Text`, `TextMuted`, `CardBg`…) are kept as aliases during the move, then removed once no view
uses them.

*Alternative:* only Fluent's `ThemeMode` switch. We rejected it because our custom surfaces and text colours would not
follow. *Alternative:* a third-party theme library. We rejected it to avoid a new dependency on top of Fluent.

In practice the migration generated family-plus-alpha token names (`Ink99` = the ink colour at 0x99, `Veil14`,
`Accent1F`, `Danger1A`…) instead of hand-named semantic ones: the dark values are the original colours, so the dark theme
is unchanged, and the light values come from a per-family mapping. The few text tokens that missed WCAG AA were tuned
per theme by a script that mirrors `ThemeContrastTests`.

The literal colours are migrated with a script that maps each hex value to its nearest token. A person then reviews
the result view by view. The voice display and waveform keep their own colours (they are drawn in code), but their
card background comes from a token.

### 2. Mica and title bar through DWM
`WindowAppearance.Apply(Window, bool dark)` calls `DwmSetWindowAttribute`: `DWMWA_USE_IMMERSIVE_DARK_MODE` (20),
`DWMWA_SYSTEMBACKDROP_TYPE` (38) = Mica (2), and `DWMWA_CAPTION_COLOR` (35) as the fallback. With Mica, the window
background becomes transparent and the frame is extended (`DwmExtendFrameIntoClientArea` −1). The root surfaces then
use the semi-transparent `Surface` tokens. Mica is turned off (solid background) when the build is below 22000, when
`EnableTransparency` is 0, or when the call fails. Applied in `SourceInitialized` of each window and again on a theme
change.

### 3. Type ramp and spacing
`Styles.xaml` defines text styles `Caption` (12), `Body` (14), `BodyStrong`, `BodyLarge` (16, answers), `Subtitle`
(20), `Title` (28), and `Mono` (12, technical values), all Segoe UI Variable except Mono. Sizes are multiplied by
`TextScale`, a resource set at start from `UISettings.TextScaleFactor` (WinRT, read through the registry key
`HKCU\Software\Microsoft\Accessibility\TextScaleFactor` to avoid a WinRT reference) and refreshed on
`UserPreferenceChanged`. The status line, Arrêter and Relances move to `Caption` and sentence case. Spacing constants
(`Space1`=4 … `Space6`=24) are `Thickness` resources.

### 4. Strings in resources
`Properties/Strings.resx` (neutral = French) with the public strongly typed accessor (`PublicResXFileCodeGenerator`).
Views use `{x:Static p:Strings.Key}`, view models use `Strings.Key` and `string.Format`. A one-off script pulls the
literal `Content`, `Text`, `ToolTip`, `Header`, `Title` and `AutomationProperties.Name` values out of the XAML into the
resx, with keys named after view and purpose (`Settings_HandsFree`, `Settings_HandsFree_Desc`…). `UiTextTests`
(App.Tests) parses every `.xaml` and fails on a literal in those attributes, unless it is a binding, a glyph (Private
Use Area or a symbol such as ✕ or ↻), or punctuation. View-model strings shown in the window (errors, status, labels)
move to the resx too. Core's spoken phrases stay as they are, because they are `.env` settings.

*Alternative:* `{x:Static}` versus a markup extension with live language switching. `x:Static` is enough, since there
is no language switch, and it is checked at compile time.

### 5. Friendly errors: `FriendlyError` in Core
`FriendlyError.From(Exception)` and `From(string)` return a record with `Kind`, `Title`, `Hint`, `Detail` and `Actions`.
Kinds: `microphone_denied`, `microphone_missing`, `server_unreachable`, `server_timeout`, `key_refused`, `model_error`,
`voice_failed`, `transcription_failed`, `conversation_busy`, `generic`. Exceptions are classified by type and status:
`HttpRequestException.StatusCode`, `TaskCanceledException` for a timeout, `ModelException` with a new `StatusCode`
property set by `LiteLlmClient` and `WhisperClient`, `VoiceStudioException`, and `MicrophoneUnavailableException` with
a reason (denied or not found, from the COM HRESULT `E_ACCESSDENIED` versus `E_NOTFOUND`). Messages are classified as a
fallback, for errors that only arrive as strings through events. The detail text goes through `LogRedaction`. The
French text lives in a Core resource (`Core/Properties/Errors.resx`), so it is tested in Core.Tests.

`MainViewModel` keeps `Error` (string, now the friendly title and hint, so existing bindings and `get_state.error` stay
meaningful) and adds `CurrentError` (the record). Every `Error = …` site goes through `ShowError(FriendlyError)`. The
error card is a template on `CurrentError`, with action buttons bound to `ErrorActionCommand` and parameter = action
id. `Retry` remembers a delegate set by the failing operation (open microphone, or re-ask the last question).

Found while verifying: when Windows denies the microphone to desktop apps (Confidentialité › Microphone), WASAPI still
opens and delivers silence, so no exception reaches the app; `microphone_denied` shows when the device itself refuses
access (`E_ACCESSDENIED`). The control server's web host no longer watches its content root for configuration
reloads (a rename in the working directory could end the app inside `PhysicalFilesWatcher`).

### 6. Microphone choice
`MicrophoneCapture` gains `DeviceId` (null = default). `AudioDevices.ListCapture()` returns active capture endpoints
(id, friendly name). If `DeviceId` is not found, it falls back to the default and raises `DeviceMissing` once.
`UserPreferences.Microphone` (string, `""` = default). The Micro step's level meter reuses the capture's existing
`Level` computation, with a short preview session that is closed when leaving the step.

### 7. Réglages window
`SettingsWindow.xaml` copies the Outils shell: a left menu and a content area. The pages are `UserControl`s holding the
moved option groups. A new `SettingsOption` control (label, description, content, disabled reason) replaces the bare
`CheckBox` rows, so every option gets its visible description. View-model members: `SettingsWindowOpen`, `SettingsPage`,
`OpenSettingsWindowCommand`, `ShowSettingsPageCommand`, and the `SettingsWindowRequested` event, handled in
`MainWindow.xaml.cs` exactly like Outils, with the same hide/show-with-owner logic, factored into one `OwnedWindowHost`
helper used by both. `ShowSideView("settings")` now calls `SetSettingsWindow(true)` and leaves `MainSideView` unchanged.
This mirrors how `journal` is handled.
In the end the five pages stayed inline in `SettingsWindow.xaml` (one panel each, shown by `SettingsPage`): they are
small, and inline they share the window's resources. `settings_page` with `settings_window: false` chooses the page
without opening the window, so no opened/closed pair is reported.

### 8. Mise en route
Shown in a `SetupWindow` (modal-free, owned, centred, no taskbar button). It is a step state machine in Core
(`SetupFlow`: steps, current, statuses, next/back/skip/finish rules, step list depends on notebooks being offered), so
the transitions are tested in Core.Tests against the fake controller. The App side supplies the device list, the level
meter, the checks (`DiagnosticsRunner` results mapped to four plain service lines through `FriendlyError`), the voice
sample (the existing speech path with a fixed sentence from Strings) and the existing Google sign-in command.
`UserPreferences.SetupDone` (exempt: internal flag). For existing installs, it is set to true when a preferences file
already exists, so current users don't get the setup as if it were a first run. Startup: when `SetupDone` is false,
the greeting is deferred until `setup_ended`.
The Micro step's meter is a second capture of the chosen device, separate from the listening one. Windows refusing the
microphone to desktop apps gives silence rather than an error, so after six seconds with no sound the step shows the
« allow the microphone » help. The Google step appears when notebooks are configured (the catalog exists), not only
when signed in, since signing in is what that step is for. A legacy `Gemma4Transcribe` preferences file also counts
as an existing install.

### 9. Crash handling
`App.DispatcherUnhandledException` sets `Handled = true` (unless the same exception repeats more than 3 times in 10 s,
then it lets the app end), writes `crash-<timestamp>.txt` next to `app.log` through `CrashReport.Write` (Core: version,
OS, the exception chain, the last 50 log lines, all redacted), and shows `CrashWindow`. `AppDomain.UnhandledException`
and `TaskScheduler.UnobservedTaskException` (the second one only logged and reported, never fatal) write the report
too. At start, `CrashReport.FindUnseen(dir, lastOffered)` finds a newer report, shows the banner, and stores its name
in `UserPreferences.LastCrashOffered` (exempt). « Voir le rapport » opens Outils › Journal with the report loaded in
place of the log (a `JournalSource` switch).

### 10. Changelog, Nouveautés, À propos
`CHANGELOG.md` at the repository root, in a fixed format (`## 0.2.0 — 2026-12-06` followed by `- line`), copied next
to the exe by the csproj and included by the installer. `ChangelogReader` (Core) parses it and returns a version's
lines. The first version of the file is written from the git history of the 0.1.x releases. On start,
`UserPreferences.LastSeenVersion` (exempt) is compared with the running version. If the running version is newer and
`SetupDone` was already true, the banner shows. À propos is a new tool view in Outils (`toolsView: "about"`), with the
third-party list kept in `THIRD-PARTY-NOTICES.md`, copied with the app. `publish-release.ps1` refuses to publish a
version that has no changelog section.

### 11. Empty state and suggestions
`Suggestions.For(mode, options, assistantName)` (Core) returns the greeting and the list. It always has a fixed set of
three, plus one picked by option (web search: « Quel temps fera-t-il demain ? », notebooks: « Qu'y a-t-il dans mes
carnets ? »). The fallback is a fourth general one. Clicking calls the same method as `ask_text`
(`AskTextFromWindowAsync`).

### 12. Motion
A small set of `Storyboard` resources (`FadeIn`, `SlideFadeIn`, `Pulse`, `TypingDots`) is started through an attached
behaviour, `Motion.Appear="True"`, which checks `SystemParameters.ClientAreaAnimation` and does nothing when it is
off. The typing indicator shows while `IsGenerating && StreamingText == ""`.

### 13. README and docs
README is cut to: hero (icon, one-line pitch, screenshot, GIF), features list, install, first steps, links. The current
technical sections move unchanged to `docs/features.md`, `docs/configuration.md` and `docs/architecture.md`, and the
README links to them. Screenshots are taken from the running app through the control point plus a desktop
screenshot, in both themes, and stored in `assets/screenshots/`.

## Risks / Trade-offs

- [The colour migration misses or mis-maps a colour] → Script plus review per view. `UiTokensTests` fails on any `#`
  colour literal in views, apart from an allow-list (voice display files). Screenshots in both themes are checked by
  hand.
- [Mica makes text hard to read over a bright wallpaper] → Surfaces stay at least 80 % opaque over Mica, and the
  contrast test runs against the opaque fallback colour.
- [Breaking `side_view: "settings"` for agents] → It still works and opens the same options (in the window).
  Documented in the control docs and the changelog.
- [Existing users see « Mise en route » after updating] → `SetupDone` is inferred true when preferences already exist.
- [Catching dispatcher exceptions hides real corruption] → A repeat limit ends the app on an error loop, and every
  crash is logged and reported.
- [The resx extraction produces awkward keys or misses dynamic strings] → The literal-text test catches XAML. Strings
  built in view models are migrated by searching for French literals, and the test fixtures use the keys.
- [Size of the change] → Tasks are ordered so the app builds and the tests pass after each group, with a commit per
  group.

## Migration Plan

Preferences gain `Theme` (`system`), `Microphone` (`""`), `SetupDone`, `LastSeenVersion` and `LastCrashOffered`, with
defaults, so older files load unchanged. To roll back, install the previous version: the unknown fields are ignored
by it.
