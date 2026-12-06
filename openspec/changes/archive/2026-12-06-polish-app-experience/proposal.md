# Proposal

## Why

The app works well underneath, but it still looks and behaves like a developer tool. Some errors are raw and in English
(« Microphone access denied… », « LiteLLM unreachable: … »), and the history pane is empty and blank on a first run.
Fonts are mixed (monospace caps, Georgia, Segoe), the red « Œil » looks like a well-known film computer, and there is
no light theme. Nothing guides a first run, and a crash is only written to the log. The options are tooltips in a
narrow side bar, and the README is a wall of technical detail. This change brings the app up to the level of a
polished Windows 11 product. Code signing is out of scope: the user accepts an unsigned app.

## What Changes

- **Friendly errors**: every error the window shows is in French, with a short title, what to do, and action
  buttons. Microphone denied gets « Ouvrir les paramètres du micro » and « Réessayer ». Server errors (401, timeout,
  unreachable) say which service failed and offer « Vérifications ». The technical text stays in a folded « Détails »
  section and in the log.
- **Empty conversation**: the history pane shows a greeting and clickable sample questions (Répondre), or a short
  explanation (Transcrire), until the first exchange. A sample asks its question as a typed question would.
- **One type system**: Segoe UI Variable for all interface text, with a named type ramp. Monospace only for technical
  values (version, stats, log, keys). Status line and buttons in sentence case.
- **Œil redesigned**: its Auto colour becomes the app's warm amber, with a lighter housing. Rouge stays available.
- **Windows 11 look**: Mica backdrop and a title bar that matches the window (dark or light), rounded cards on an
  8 px spacing grid, and a **theme choice**: Système (default), Sombre, Clair. The choice is remembered and applies
  at once.
- **Réglages in its own window**: the side bar's « Réglages » opens a separate « Réglages » window. It is laid out like
  Outils, with pages (Écoute, Réponse, Web, Apparence, Mises à jour), and each option shows its description under its
  label, not only in a tooltip. **BREAKING (agents)**: `set_options side_view: "settings"` now opens that window
  instead of a side bar view, as `journal` opens Outils.
- **First-run setup (« Mise en route »)**: shown on the first start and reopenable from Outils. Steps: microphone
  (choose the device, live level, permission check), server (the existing checks, with plain summaries), voice
  (choose and hear a sample), Google for notebooks (optional), done. The microphone choice is a new remembered
  setting.
- **Crash handling**: an unexpected error opens a « Un problème est survenu » window with « Continuer »,
  « Redémarrer », « Ouvrir le journal » and « Copier le rapport ». A fatal crash leaves a report, and the next start
  offers to look at it.
- **Microinteractions**: smooth state changes, a pulse on Écouter while listening, a typing indicator before an
  answer's first words, panel fades. All of them respect Windows « Effets d'animation ».
- **Accessibility**: every text colour meets WCAG AA contrast in both themes, focus rings are visible, the tab order is
  logical, every control has an accessible name, and the app follows Windows text size.
- **One language, ready for more**: all window text in French, held in resources (`Strings.resx`). A test refuses
  literal text in XAML. The status line's « Transcribing with Gemma 4… » and the other English UI strings become French.
- **Release presentation**: a short user-facing README with screenshots, the technical detail moved to `docs/`. Also a
  `CHANGELOG.md`, « Nouveautés » shown once after an update, and an « À propos » page in Outils (version, licence,
  third-party notices, changelog).
- Every new action and setting gets its control route: `theme`, `microphone`, `settings_window`, `settings_page`,
  the `setup` tool, suggestions through `ask_text`, crash state and events, and the `about` view.

## Capabilities

### New Capabilities
- `app-appearance`: theme choice, Mica and title bar, type ramp, spacing, motion, and accessibility of the window.
- `first-run-setup`: the « Mise en route » steps, when they show, and the microphone choice they set.
- `error-reporting`: friendly error cards with actions, and the crash window and report.
- `ui-text`: one language in the window, text kept in resources, and the test that enforces it.
- `settings-window`: the « Réglages » window, its pages and option descriptions.
- `about-and-changelog`: the À propos page, the changelog, and « Nouveautés » after an update.

### Modified Capabilities
- `voice-capture`: « Microphone unavailable » now shows the friendly error with its actions, and the capture uses the
  chosen microphone.
- `voice-display`: the Auto colour of Œil is amber, not red.
- `exchange-history`: an empty conversation shows a greeting and sample questions.
- `conversation-library`: Réglages no longer lives in the side bar.
- `interaction-control`: the status line texts are French and in sentence case.
- `local-control`: new options, tool, state and events, and `side_view: "settings"` opens the Réglages window.

## Impact

- **App** (`src/PersonalAssistant.VoiceChat.App`): `Themes/` split into tokens (dark and light) and styles. Every view
  moves to `DynamicResource`. New windows: `SettingsWindow`, `SetupWindow` content, `CrashWindow`, and the About page
  inside Outils. `Properties/Strings.resx`. `MicrophoneCapture` takes a device id. A DWM helper for Mica and the title
  bar. `MainViewModel` partials for appearance, setup, errors and the changelog.
- **Core**: `FriendlyError` (maps exceptions and messages to French title, hint and actions), a `Suggestions` list,
  `ChangelogReader`, and `CrashReport`, all unit-tested.
- **Control**: `ControlTools` options and tool, `IAssistantController`, `FakeController`, `ControlCoverage`, and docs.
- **Tests**: Core.Tests for the new Core pieces and the control surface. App.Tests for the coverage of the new
  commands, contrast of the theme tokens, no literal text in XAML, and the Réglages window lifecycle.
- **Docs**: README rewritten, `docs/` gains the moved sections, and `CHANGELOG.md` is added. The installer copies the
  changelog.
- No new NuGet dependency, and no server change.
