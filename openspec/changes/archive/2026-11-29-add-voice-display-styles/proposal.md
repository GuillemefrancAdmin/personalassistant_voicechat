# Proposal

## Why

« Affichage de la voix » offers only two looks: the 3D face (Visage animé) or the level waveform. The user wants more personality, something like the glowing computer eye of space-odyssey science fiction, or other ideas, so the assistant can look like a presence and not only like a head.

## What Changes

- « Affichage de la voix » becomes a choice among five styles, each following the same four states (idle, listening, thinking, speaking):
  - **Visage:** the 3D head, as today, with its model.
  - **Œil:** a glowing lens in a dark metal ring. Its light breathes when idle, brightens and swells with the assistant's voice, narrows and turns to the user's colour while listening, and sweeps slowly while thinking. It is an original design inspired by the science-fiction computer eye, not a copy of a film prop.
  - **Orbe:** a sphere of soft light, like an AI core. Its surface ripples with the voice and its colours swirl while thinking.
  - **Anneau:** a ring of spectrum bars around a dark centre. The bars follow the voice outward, the microphone inward, and a single arc turns around the ring while thinking.
  - **Onde:** the level waveform, as today.
- **Couleur:** a colour for Œil, Orbe and Anneau:
  - « Auto » gives each style its own colour (red eye, blue-violet orb, orange-magenta ring);
  - or Rouge, Ambre, Bleu, Violet or Vert.
- **The choice in the window:** the « Visage animé » checkbox is replaced by the style list. The face model buttons show only for Visage.
- **Remembered per person:** the style and the colour belong to each person, like the face today. Existing settings carry over: face on gives Visage, face off gives Onde.
- **For agents:**
  - `set_options` gains `voice_display` and `voice_display_color`, and `get_state` reports them with their options.
  - The `face` option keeps working: true chooses Visage, false chooses Onde.

## Capabilities

### New Capabilities
- `voice-display`: the styles of the voice display, their states, colours and resource limits.

### Modified Capabilities
- `talking-face`: « Visage animé option » becomes the Visage style of the voice display.
- `user-profiles`: the style and the colour are per-person settings.
- `local-control`: the `voice_display` and `voice_display_color` options, and what `face` now does.

## Impact

- **Core:**
  - a `VoiceDisplays` catalog (ids, French labels, parsing, colours);
  - a `VoiceDisplayMotion` that turns the voice level and state into smoothed light, size and movement, testable without WPF;
  - `UserPreferences` and `PersonalSettings`: the `VoiceDisplay` and `VoiceDisplayColor` fields, with a migration from `Face`.
- **App:**
  - a new `Controls/VoiceDisplayView.cs`, drawn on the processor with WPF drawing, like `WaveformView`;
  - `MainViewModel`, `MainWindow.xaml` (the record card and the « Affichage de la voix » section), `AssistantControlAdapter` and `ControlCoverage`.
- **Control:** the options and state in `ControlTools` and `Contracts`.
- **Tests:** Core (catalog, motion, migration, control options against `FakeController`) and the App coverage test.
- **README.**
- **Dependencies:** none, no new package.
