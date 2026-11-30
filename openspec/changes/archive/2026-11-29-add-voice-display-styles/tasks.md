# Tasks

## 1. Core

- [x] 1.1 Add `VoiceDisplays` and `VoiceDisplayColors`: ids, French labels, `Parse` ignoring case and spaces, defaults, each style's auto colour and the listening colour. Verify: Core tests for parsing, unknown values and auto colours.
- [x] 1.2 Add `VoiceDisplay` and `VoiceDisplayColor` to `UserPreferences` and `PersonalSettings`, with the migration from `Face` on load and `Face` written to match on save. Verify: ProfileSettingsTests and preferences tests, where an old file with face off gives `waveform`, face on gives `face`, and an unknown style gives `face`.
- [x] 1.3 Add `VoiceDisplayMotion` (state order, fast-rise / slow-fall light, idle breathing, swirl phase, reduced motion). Verify: Core tests for the state order, the smoothing time constants and the stillness when animations are off.

## 2. Drawing

- [x] 2.1 Add `Controls/VoiceDisplayView.cs` with the Œil, Orbe and Anneau drawings, frozen cached brushes, and stopping when hidden or minimised, as `Head3DView` does. Verify: the app runs each style. The 30 s speaking check uses less processor than the head and draws at 24 frames per second or more.
- [x] 2.2 Make mouth analysis follow "any style but Onde" (`PlaybackEngine.SetFace(VoiceDisplay != waveform)`). Verify: the eye pulses with the voice; with Onde, the log shows mouth analysis off.

## 3. Window

- [x] 3.1 In the view model, make `VoiceDisplay` and `VoiceDisplayColor` per-person properties, with `FaceEnabled` computed from them (its setter: true chooses face, false chooses waveform). Wire them through `CurrentPersonal`, `ApplyPersonal` and `SavePreferences`. Verify: switching profiles switches the display.
- [x] 3.2 Replace the « Visage animé » checkbox in Assistant › Affichage de la voix with the five style tiles, the colour swatches (Œil, Orbe, Anneau only) and the face model block (Visage only). Switch the record card between head, `VoiceDisplayView` and waveform. Verify: a screenshot of each style in the live app.

## 4. Control

- [x] 4.1 Add `voice_display` and `voice_display_color` to `set_options` (validation listing the accepted values, `OptionNames`) and to `get_state` with their option lists. Implement them in `AssistantControlAdapter`, and keep `face` mapped to the same code path. Verify: Core ControlTests against `FakeController` for valid values, an unknown value naming the option, and `face: true` choosing "face".
- [x] 4.2 Map `VoiceDisplay` and `VoiceDisplayColor` in `ControlCoverage`. Verify: ControlCoverageTests pass.
- [x] 4.3 Live check through the control MCP: `set_options voice_display: "eye"`, then "orb" with "violet", "ring" and "waveform", each confirmed by `get_state` and a screenshot. Ask a question with Œil and compare the « Voix → voix » figure with Onde. Restart and confirm the choice is kept.

## 5. Docs and release

- [x] 5.1 Update the README (the Talking face section, Assistant view, the control options) and the control tool descriptions.
- [x] 5.2 Bump the version, build the installer, install, then commit and push.
