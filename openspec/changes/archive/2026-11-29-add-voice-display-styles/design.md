# Design

## Context

The record card shows either `Head3DView` (the 3D head, CPU-rendered) or `WaveformView` (32 bars from the microphone spectrum, a sine wave when idle), switched by the per-person bool `FaceEnabled`.

**Inputs the new styles reuse:**
- **The assistant's voice in time with what is heard:** `PlaybackEngine.MouthTrack.Read(HeardClock, SampleRate)` gives a `MouthSnapshot` (viseme, `Openness` 0–1, `AssistantRecent`, `UserAudio`). The track is filled only after `PlaybackEngine.SetFace(true)`; the view model calls it with `FaceEnabled`.
- **The microphone:** `MicrophoneCapture.CopyRecent(samples)`, with `Spectrum.Compute`, as `WaveformView` does.
- **The state:** the view model's `IsRecording`, `IsSpeechDetected`, `IsProcessing` and `WaveformActive`, already bound on the head.
- **Animations setting:** `SystemParameters.ClientAreaAnimation`, which the head reads.
- **When to stop drawing:** the head stops while minimised or hidden (`UpdateActive`).

**Today's face setting and its route:** `UserPreferences.Face` and `PersonalSettings.Face`; the `face` option in `set_options`; `ControlCoverage` maps `FaceEnabled` to `face`.

## Goals / Non-Goals

**Goals:**
- Three new styles, each a recognisable presence that reacts to the conversation: Œil, Orbe, Anneau.
- One choice and one colour, per person, reachable by agents, keeping today's look for existing users.
- Cheaper than the head; no added latency.

**Non-Goals:**
- No GPU, shaders, WebView or new package: plain WPF `DrawingContext`.
- No lip shapes in the new styles: loudness only.
- No user-made styles or image files (the VRM avatar remains the custom option of Visage).
- No colour for Visage or Onde.

## Decisions

1. **Style and colour as strings with a Core catalog.**
   - `VoiceDisplays` holds the ids `face`, `eye`, `orb`, `ring` and `waveform`, with the French labels Visage, Œil, Orbe, Anneau and Onde, a `Parse` that ignores case and spaces, and the default `face`.
   - `VoiceDisplayColors` holds `auto`, `red`, `amber`, `blue`, `violet` and `green`, with each style's auto colour and the listening colour (a cool slate-cyan, distinct from all choices).
   - Strings, not enums, in preferences, so that an unknown value from a newer version falls back to the default.
2. **Migration from `Face`.**
   - `UserPreferences` and `PersonalSettings` gain `VoiceDisplay` (null when never set) and `VoiceDisplayColor` (`auto`).
   - On load, a null `VoiceDisplay` becomes `face` when `Face` is true and `waveform` otherwise.
   - On save, `Face` is still written as `VoiceDisplay == face`, so an older build reading the file sees a sensible bool.
   - `FaceEnabled` in the view model becomes a computed property over `VoiceDisplay`. Its setter keeps working (true chooses `face`, false chooses `waveform`) for the `face` option and existing bindings.
3. **Mouth analysis follows "any style but Onde".** `PlaybackEngine.SetFace(on)` is called with `VoiceDisplay != waveform`: Œil, Orbe and Anneau need `Openness`. It is renamed in comments only, to keep the change small. Onde keeps the "off costs nothing" path.
4. **One control, `VoiceDisplayView`**, a `FrameworkElement` drawn on `CompositionTarget.Rendering`, like `WaveformView`.
   - **Properties:** `Style` (`eye`, `orb` or `ring`), `Color`, `Playback`, `Microphone`, `IsRecording`, `IsSpeechDetected` and `IsProcessing`.
   - **Drawing:** it stops when unloaded, hidden or minimised, as the head does. Each frame reads one `MouthSnapshot` at `HeardClock` (plus the head's look-ahead), or the microphone spectrum when listening, and asks `VoiceDisplayMotion` for the shape.
   - **Brushes:** frozen and cached per colour, so a frame allocates almost nothing.
   - **Œil:** concentric ellipses. An outer brushed-metal ring (linear gradient, dark grey), a black glass disc, an iris (radial gradient: white-hot centre → colour → transparent) whose radius and opacity follow the light, and a small fixed specular highlight.
     - Listening narrows the iris and tints it with the listening colour.
     - Thinking moves a faint highlight arc around the lens.
   - **Orbe:** a closed `StreamGeometry` of 72 points on a circle. Each radius is offset by the level times smooth noise (sum of three sines of angle and time), so it ripples rather than jitters. It is filled with a radial gradient, with a softer, larger copy behind as the glow.
     - Thinking rotates the gradient's origin (swirl) and slows the ripple.
   - **Anneau:** 48 rounded bars on a circle around a dark disc.
     - Speaking: bars grow outward from `Openness`, spread across the bars with per-bar noise (the mouth track has no spectrum).
     - Listening: bars grow inward from the real microphone spectrum, in the listening colour.
     - Thinking: one bright 60° arc turns around the ring.
5. **Motion math in Core, tested.**
   - `VoiceDisplayMotion` is a small stateful class: it takes `(state, level, nowSeconds, animations)` and returns the smoothed `Light` (0–1), `Scale`, `Phase` and `Swirl`.
   - Light rises fast (about 40 ms) and falls slower (about 180 ms), so words read as pulses without flicker.
   - Idle breathing is a 4 s sine, disabled when animations are off.
   - State selection reuses the head's order: speaking > listening > thinking > idle.
   - Core tests cover the smoothing, the state order and reduced motion, without WPF.
6. **Window.**
   - In Assistant › Affichage de la voix, the « Visage animé » checkbox is replaced by five `ModeSegment`-style radio tiles (Visage, Œil, Orbe, Anneau, Onde), each with a glyph-like mini preview drawn in XAML.
   - Under it: the colour swatches (round buttons) when the style is Œil, Orbe or Anneau, and the face model block when it is Visage.
   - In the record card, three mutually exclusive areas bound to `VoiceDisplay`: the head with its small waveform, `VoiceDisplayView` at the head's size (440 px high), or the big waveform.
7. **Control.**
   - `ControlOptions` gains `VoiceDisplay` and `VoiceDisplayColor`. `ControlTools.set_options` validates them against the catalog (the error lists the accepted values), and `OptionNames` adds both.
   - `ControlState` reports both, with their option lists.
   - `AssistantControlAdapter` sets the view-model properties.
   - `ControlCoverage` maps `VoiceDisplay` to `voice_display` and `VoiceDisplayColor` to `voice_display_color`; `FaceEnabled` stays mapped to `face`.

## Risks / Trade-offs

- **Too close to a film prop.**
  - Risk: the red Œil could be read as a copy of a film prop.
  - Answer: the design is a generic glowing lens (no logo, frame or name from any film), red only in Auto, and recolourable.
- **CPU cost of the orb.**
  - Risk: geometry rebuilt each frame.
  - Answer: 72 points and frozen brushes are cheap next to the head's software 3D. Verified live with the 30 s speaking check against the head.
- **Loudness only for the ring.**
  - Trade-off: the ring's speaking bars use `Openness`, not a real spectrum, so they look musical rather than analytical. Adding a spectrum tap on the mixer is possible later without changing the spec.
- **Migration.**
  - Risk: an older build reading a newer `preferences.json` ignores `VoiceDisplay`.
  - Answer: it still reads `Face`, written to match, so downgrades lose only the new styles.
