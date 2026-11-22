# Proposal

## Why

The assistant answers out loud, but on screen nothing shows who is talking: the centre of the right pane is a level waveform that only moves with the microphone. A face whose lips follow the assistant's voice makes the dialog feel like talking to someone, shows at a glance whether the assistant is listening, thinking or speaking, and makes replays of a conversation easier to follow. It has to run locally without adding load to the GPUs, which are already near full with Gemma, the relay model and Voice Studio.

## What Changes

- **Talking face in the record card**: a stylised face drawn by the app (no model, no GPU, no network) takes the centre of the record card, where the waveform is now, with the round button still on its right and Arrêter below.
- **Lip sync from the voice itself**: the audio the app is about to play (the assistant's voice and replays) is analysed as it is rendered, and the face shows a mouth shape for each moment (closed, A, E, I, O, U, F/V, M/B/P), timed on the playback clock so the lips match what is heard. It works with any Voice Studio voice and stops the moment the voice stops.
- **Face states**: idle (breathing, blinking), listening (hands-free speech detected or recording: attentive look, the microphone waveform shown small under the face), thinking (an answer being generated), speaking (lip sync). Replay of the user's own recorded question does not move the lips; the answer part does.
- **New option "Visage animé"** in Réglages, on by default and remembered. Turned off, the record card is exactly today's waveform card. The control point's `set_options` / `get_state` gain `face`.
- **Reduced motion**: when Windows animations are turned off, the face does not blink or breathe; the lips still follow the voice.

## Capabilities

### New Capabilities
- `talking-face`: the animated face in the record card, its states, lip sync with the played voice, the "Visage animé" option and reduced-motion behaviour.

### Modified Capabilities
- `voice-capture`: the level waveform is shown small under the face while recording or listening when the face is on; the round button sits to the right of the face card.
- `local-control`: agents can read and change the "Visage animé" option like the others.

## Impact

- **Core**: a viseme analyser (loudness and spectral bands → mouth shape every 10 ms) and a tap on `ScheduledMixer` that records, per rendered block, the mouth shape with its timeline position.
- **App (WPF)**: a new `TalkingFaceView` control drawn with WPF geometry on `CompositionTarget.Rendering`; `MainWindow.xaml` record card; `MainViewModel` face state and option; `PlaybackEngine` exposes the tap and its output latency.
- **Control**: `ControlOptions`, `ControlState`, `ControlTools.set_options` (new `face` argument, added to the accepted names).
- **Preferences**: new `Face` field (default on).
- **No new dependency, model, service or GPU use.** CPU cost: one small analysis per 10 ms of played audio and one redraw per frame while the face is visible.
