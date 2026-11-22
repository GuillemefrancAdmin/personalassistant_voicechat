# Proposal

## Why

The options, the mode selector, the server settings and the voice profiles sat in a folding "Réglages" panel above the conversation, pushing the dialog down and mixing controls with content. The user wants every setting and control in the left zone, with a row of icons on the left edge to choose what it shows, as in VS Code.

## What Changes

- **Activity bar**: a narrow column of four icons on the far left of the window: Conversations, Réglages, Voix reconnues, Serveur. The active icon is marked; clicking it again hides the side bar, and clicking any icon shows it again.
- **Side bar**: the old left pane now shows the view chosen in the activity bar: the conversation list, the options (mode, hands-free, face and model, speech options, voice, chunking), the voice profiles, or the active configuration with the live-preview toggle.
- **Enregistrer / Écouter**: the round button moves to the bottom of the side bar, under every view; while the side bar is hidden, a small copy sits at the bottom of the activity bar.
- **Centre pane**: the talking head, larger (480 × 340 px instead of 240 × 170) and centred, with Arrêter, the status line and any error under it.
- **History pane (right)**: the selected conversation's title, Tout lire, the live preview, the answer being written and the past exchanges. A right activity bar on the window's right edge, mirroring the left one, controls it: its Historique icon shows the pane and, when active, hides it (✕ in the pane too); its width (default 420 px, at least 300 px) and open state are remembered. The window opens 1440 px wide (at least 1000 px). The folding "Réglages" panel and the "▸ Server Settings" toggle are removed.
- **Remembered**: the view shown, whether the side bar is open, and its width (default 300 px, at least 220 px). `UserPreferences.SettingsExpanded` is replaced by `SideView`, `SideBarOpen`, `HistoryPaneWidth` and `HistoryOpen`.

## Capabilities

### Modified Capabilities
- `conversation-library`: the two-pane window becomes activity bar + side bar + conversation pane.
- `app-configuration`: the active configuration is shown in the Serveur view instead of the "▸ Server Settings" panel.
- `voice-capture`: the round button's placement.
- `interaction-control`: Arrêter is centred below the face or waveform (no longer below the round button).

## Impact

- **App (WPF)**: `MainWindow.xaml` layout, two styles in `Theme.xaml` (`ActivityButton`, `SideCheck`), side bar state and command in `MainViewModel`.
- **Core**: `UserPreferences` fields.
- **CPU**: the larger head costs about 0.8 of a logical processor while visible (about 0.4 before), within the `talking-face` budget of one.
- Nothing changes in behaviour, the control MCP tools, or the speech pipeline.
