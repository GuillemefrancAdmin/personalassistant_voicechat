# Tasks

## 1. Audio to mouth shapes (Core)

- [x] 1.1 Add `Core/Face/VisemeAnalyzer` (design decision 2): 10 ms frames, RMS, three band energies with one-pole/biquad filters, zero-crossing rate, shapes closed / A / E / I / O / U / F-V with a 40 ms hold, openness 0–1, no allocation per call. Verify with unit tests on synthetic 48 kHz signals: silence and a 30 dB dip give closed, a high-passed noise burst gives F/V, a dark low tone gives O or U, a loud mid-heavy signal gives A, a bright signal gives E or I, a one-frame change does not flip the shape before 40 ms, and the result is the same at 44.1 and 48 kHz.
- [x] 1.2 Add `IMixerTap` to `ScheduledMixer` (design decision 1): entries keep their message id; `Read` calls the tap once per block with the block's start clock, the samples and the id of the entry heard; no tap means today's behaviour. Add `MouthTrack`, the tap that runs the analyser and keeps `(start, end, shape, openness, flags)` frames in a preallocated ring, with `Read(heardClock, rate)` returning closed when nothing newer than 60 ms. Verify with unit tests: frames carry the right clock, `Stop()` makes the mouth closed within 0.1 s, entries tagged `replay:q:` give user-audio frames with a closed mouth, a replayed answer counts as the assistant speaking, and every existing `ScheduledMixerTests` test passes unchanged.
- [x] 1.3 Tag replays: `ReplayPlayer` schedules the question under `replay:q:<n>` and the answer under `replay:a:<n>`. Update `ReplayPlayerTests` for the new ids and verify they pass.

## 2. Face option and state (App, Control)

- [x] 2.1 Add `UserPreferences.Face` (default true), `MainViewModel.FaceEnabled` (saved like the other options) and the "Visage animé" checkbox in Réglages; `PlaybackEngine` installs the `MouthTrack` tap only while it is on. Verify with a `UserPreferences` round-trip/default test and by toggling the option in the running app (log line when the tap is installed and removed).
- [x] 2.2 Add `FaceState` (Idle, Listening, Thinking, Speaking) and the pure function `FaceStates.Choose` in Core: from the tap's snapshot (assistant audio recent, replayed question), `IsRecording`, speech detected and `IsProcessing`, with the precedence of design decision 4. Verify with tests covering each state and each precedence pair.
- [x] 2.3 Control point: `ControlOptions.Face`, `ControlState.Face`, `set_options(face=…)`, `"face"` in `ControlTools.OptionNames`, `AssistantControlAdapter`, and the README tool table. Verify with the SDK MCP client tests against the fake controller (face passed through, listed in the schema) and an updated unknown-option test.

## 3. Drawing the face (App)

- [x] 3.1 Add `Controls/TalkingFaceView` (design decision 5): head, eyes with random blink every 3–6 s, brows, mouth geometry per shape eased over ~50 ms, looks per state (attentive, eyes aside), breathing; reads `MouthTrack.Read(heard clock)` each frame and picks its state with `FaceStates.Choose` from that snapshot and the view model's recording, speech and processing flags (design decisions 3 and 4); redraws only while loaded, visible and not minimised; no blink, breathing or eye motion when `SystemParameters.ClientAreaAnimation` is false. Verify by running the app: screenshots of idle, listening, thinking and speaking, and that CPU use drops to idle levels when minimised.
- [x] 3.2 Record card in `MainWindow.xaml`: with the face on, the face in the centre, the small waveform under it shown only while recording or speech is detected, the round button on the right and Arrêter below; with the face off, today's waveform card unchanged. Verify by running the app with the option on and off, and with a push-to-record recording and hands-free speech.

## 4. Checks on the real stack

- [ ] 4.1 Through the control point and the window: ask a question read aloud and watch the lips (they move with syllables and close in pauses), press Arrêter mid-answer (mouth closed at once), barge in by speech in hands-free mode (mouth closes when the voice stops), replay an exchange (listening look during the question, lips during the answer), and compare the "Voix → voix" figure for the same question with the face on and off. Measure lips-vs-sound offset on the user's speakers by eye and adjust the latency constant if needed. Record the results in `checks.md` in this change.
- [x] 4.2 Update `README.md` (the face, the option, reduced motion, the Bluetooth/latency limitation), then run `dotnet test`, `openspec validate --all --strict` and a framework-dependent `dotnet publish`. Verify all succeed.

## Workflow follow-up

- Archive the change after review, then verify `openspec validate --all --strict` on the merged specs.
