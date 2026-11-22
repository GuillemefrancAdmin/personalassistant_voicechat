# Tasks

## 1. Layout

- [x] 1.1 `MainWindow.xaml`: activity bar (48 px, four icon buttons with automation names and tooltips, active one marked), side bar with the four views (conversation list; Réglages: mode selector and options, left-aligned and wrapping; Voix reconnues; Serveur: active configuration and live preview), splitter, conversation pane without the folding Réglages panel. Styles `ActivityButton` and `SideCheck` in `Theme.xaml`.
- [x] 1.2 `MainViewModel`: `SideView`, `SideBarOpen`, `ShowSideViewCommand` (the active icon hides the side bar), `SideBarWidth` / `SideBarMinWidth` for the column; remove `SettingsExpanded`, `ShowSettings` and their commands. `UserPreferences`: `SideView`, `SideBarOpen`, default width 300 px.

- [x] 1.3 The round button (Enregistrer / Écouter) moves out of the record card into a window style `RecordButtonStyle` (drawing scaled with a Viewbox, `Tag="compact"` hides the label): 112 px at the bottom of the side bar, 46 px at the bottom of the activity bar while the side bar is hidden. Verify by running the app: start and discard a recording with the side-bar button, hide the side bar and see the small button.

- [x] 1.4 Centre pane with the head at 480 × 340 px (waveform 200 px high when the face is off), centred, with Arrêter, status line, configuration errors and the error message; history pane on the right (header with title, Tout lire and ✕; live preview, streaming answer, entries) with its splitter; `HistoryPaneWidth`, `HistoryOpen`, `ToggleHistoryCommand`, `HistoryToggleLabel` in `MainViewModel` and `UserPreferences`. Verify by running the app: open a conversation and see it in the history pane, hide and show it, and measure the CPU with the face visible (Release build).
- [x] 1.5 Right activity bar (48 px, right edge) with the Historique icon (`ToggleHistoryCommand`, marker on the outer edge through `HorizontalContentAlignment`), replacing the "Masquer l'historique" button. Verify by running the app: the icon opens and closes the history pane and shows it active.

## 2. Verify

- [x] 2.1 `dotnet test` (preferences round-trip and defaults with the new fields) and `openspec validate --all --strict`.
- [x] 2.2 Run the app: each icon shows its view; in Répondre mode every option fits the side bar (voice choices wrap); clicking the active icon hides the side bar; the view is restored after a restart.
- [x] 2.3 README: window layout and the Serveur view.

## Workflow follow-up

- Archive the change after review.
