# Design

## Context

See proposal.md - Why. What this plugs into today:

- All sound the app plays goes through one `ScheduledMixer` (Core) behind `PlaybackEngine` (App): the assistant's voice from `SpeechQueue` (Voice Studio's 24 kHz PCM resampled to the device rate, scheduled per chunk with a message id) and replays from `ReplayPlayer` (question then answer, scheduled under `replay:<n>`). `ScheduledMixer.Read` renders the timeline on the WASAPI thread; `Clock` counts rendered samples; `PlaybackEngine` opens the device with a 50 ms shared-mode buffer and sets `OutputLatencyS` to it.
- The record card in `MainWindow.xaml` is a `Grid`: the `WaveformView` card (a `FrameworkElement` redrawn on `CompositionTarget.Rendering`, 120 px high) and the round button on its right; Arrêter and the status line below.
- `MainViewModel` already exposes `IsRecording`, `IsProcessing`, `IsSpeaking`, `VadState`, `IsReplaying`; options are `[ObservableProperty]` saved through `UserPreferences` and mapped to the control point in `AssistantControlAdapter` and `ControlTools.OptionNames`.
- Voice Studio returns audio only: no phoneme or word timings. Both GPUs are at 12–14 GB of 16 GB.

## Goals / Non-Goals

**Goals:**
- The mouth matches what is heard, not what was synthesised: same clock as the speaker, including replays, stops and barge-in.
- Nothing on the voice path waits for the face; the face can be turned off and then costs nothing.
- Pure, testable Core code for the audio-to-mouth part; the WPF part only draws.

**Non-Goals:**
- A realistic or photographic face, user-supplied face images, 3D, head movement driven by the audio.
- Emotions from the answer's text or sound tags (laughter etc. are lip-synced like speech).
- Phoneme-accurate lip sync (no text alignment); shapes are chosen from the sound.
- A face for the user's own voice while they speak live.

## Decisions

### 1. Analyse the audio as the mixer renders it
`ScheduledMixer` gets an optional `IMixerTap` called from `Read` once per block with the block's start clock, the rendered samples, the sample rate and the id of the entry that covers most of the block (plus whether any entry is part of it). Entries keep their message id (today they only keep start and data). `PlaybackEngine` installs the tap only while "Visage animé" is on.

*Why:* what `Read` renders is exactly what reaches the device ~one buffer later, so timing, `Stop()`, barge-in and replays are all right by construction, with one code path.
*Alternatives:* analysing each chunk when it is scheduled and storing a viseme track per entry (more state to keep in step with `Stop()` and entry removal, and the same result); TTS phoneme timings (Voice Studio has none); a neural talking-head model (GPU we do not have, and latency).

Replays schedule the question under `replay:q:<n>` and the answer under `replay:a:<n>` (today both use `replay:<n>`), so the tap can tell the user's own recording (face listens, lips still) from the assistant's voice.

### 2. Mouth shapes from loudness and three bands, every 10 ms (`VisemeAnalyzer`, Core)
For each 10 ms of tapped audio the analyser computes RMS level, energy in three bands (below ~800 Hz, ~800–2500 Hz, above ~3500 Hz, with one-pole/biquad filters, no FFT on the audio thread) and the zero-crossing rate, then picks:
- **closed** (silence, M/B/P): level more than ~30 dB under the recent peak, or a short dip between two louder frames;
- **F/V**: high band dominant with high zero-crossing rate and moderate level;
- vowels by the low/mid balance and brightness: **O** and **U** (dark, U quieter and narrower), **A** (loud, mid strong), **E** and **I** (bright, I quieter);
plus an openness 0–1 from the smoothed level. A shape is held at least 40 ms and replaced only by one seen in two frames in a row, to avoid flicker (the very first sound opens the mouth after 20 ms). Output: `(start, end, shape, openness, flags)` frames on the mixer's clock in a preallocated ring behind a very short lock (the mixer already takes a lock for every block it renders; the reader is the UI thread, at most once per frame).

*Why:* a few multiply-adds per sample keep the WASAPI callback safe; the result is speaker- and language-independent. Unit tests use synthetic signals (silence, noise bursts, low and bright tones, a level dip) to pin the classification rules.
*Alternative:* FFT per frame (heavier on the audio thread for little gain in a stylised face).

### 3. Show the frame that is being heard
On each `CompositionTarget.Rendering`, `TalkingFaceView` asks for the frame at `heard = mixer.Clock - OutputLatencyS × rate` and draws it; mouth geometry eases between shapes over ~50 ms. When no frame is newer than 60 ms the mouth closes; after a stop the silent frames close it within about 40 ms (two-frame confirmation and hold). This keeps the "within 0.1 s" requirement with the 50 ms buffer; the latency constant stays in `PlaybackEngine`.

### 4. Face state from the view model, speaking from the tap
`FaceStates.Choose` (a pure function in Core, called by the view on each frame with the tap's snapshot and the view model's flags) gives Speaking when the tap saw assistant audio within the last 0.5 s (so the gaps between sentences stay speaking); else Listening when `IsRecording`, `VadState == Speech`, or the replayed question is playing; else Thinking when `IsProcessing`; else Idle. Using the tap (not `IsSpeaking`, which is also true while chunks are still being synthesised) makes "thinking → speaking at the first sound" exact.

### 5. Drawing
`TalkingFaceView` (App, `FrameworkElement`, like `WaveformView`) draws with `DrawingContext`: head, eyes with lids (blink every 3–6 s, random), brows, and a mouth `PathGeometry` per shape (closed line, A tall oval, E/I wide, O/U round, F/V upper teeth on lower lip), using the theme's orange/magenta gradient on the dark card. Idle breathing is a 1–2 px scale at ~0.2 Hz. It subscribes to `CompositionTarget.Rendering` only while loaded, visible and the window is not minimised. With `SystemParameters.ClientAreaAnimation` false, blink, breathing and eye movement are off. The existing `WaveformView` is reused small (~28 px) under the face for the listening state.

### 6. Option and control point
`UserPreferences.Face` (default true) → `MainViewModel.FaceEnabled` (checkbox "Visage animé" in Réglages) → `PlaybackEngine` tap on/off and the record card's template switch. Control point: `ControlOptions.Face`, `ControlState.Face`, `set_options(face=…)` and `"face"` added to `ControlTools.OptionNames`.

## Risks / Trade-offs

- [The real device latency differs from 50 ms (Bluetooth, some USB DACs)] → Lips would lead the sound. Mitigation: the offset is one constant; the live check measures it on the user's output; a Bluetooth delay is a known limitation listed in the README.
- [Heuristic shapes look wrong on some voices] → Shapes are stylised and eased; the analyser's thresholds are constants with tests, tunable without touching the spec.
- [Work on the audio thread could cause glitches] → Filters only, no allocation in `Read` (ring buffer preallocated); tap off when the face is off.
- [Constant redraw costs CPU] → Only while visible and not minimised; same mechanism the waveform already uses.

## Migration Plan

New preference defaults to on; older preference files load with the face on. Turning the option off restores today's card. No data to migrate; rollback is an older build (it ignores the new preference key).
