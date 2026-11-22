# Proposal

## Why

The round Enregistrer / Écouter button sits at the bottom of the side bar, away from the talking head. When the side
bar is hidden, it shrinks to a small copy in the activity bar. The user wants it under the avatar, in the centre
pane, where they look while talking.

## What Changes

- The round button moves to the centre pane, centred under the talking head (or the waveform when the face is off).
  Arrêter and the status line follow under it.
- The side bar no longer holds the button. The small copy in the activity bar is removed: the centre button is
  always visible.
- The button's behaviour, labels, command and control route (`record` tool) are unchanged.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `conversation-library`: the centre pane holds the round button under the head.

## Impact

- `MainWindow.xaml` only. No view-model, setting or control change: the button keeps `RecordButtonCommand`, already
  mapped to the `record` tool in `ControlCoverage`.
