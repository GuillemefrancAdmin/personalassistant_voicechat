# Proposal

## Why

The talking face from `add-talking-face` is a flat drawing. The user wants a three-dimensional, human-looking head whose lips and expressions do exactly what the drawn face does today (lip sync with the heard voice, idle / listening / thinking / speaking looks), and the ability to use their own avatar. The GPUs are already near full with Gemma, the relay model and Voice Studio, so the head must be rendered on the CPU.

## What Changes

- **3D head replaces the 2D face** in the record card (**BREAKING** for the look: the drawn face is removed, as the user chose; "Visage animé" off still shows the waveform). This is an explicit exception to the project's usual "add an option, keep the old path" rule, decided by the user for this change.
- **Rendered on the CPU**: the head is drawn by the app's own software renderer into an image (depth buffer, textures, lighting), so it uses no GPU memory and no graphics card time beyond showing the picture in the window.
- **Same behaviour as the current face**: the mouth takes the same shapes from the same analysis of the heard voice (closed, A, E, I, O, U, F/V), timed on the playback clock; the same states (idle: breathing and blinking; listening: attentive with the small waveform; thinking: eyes aside; speaking: lip sync), the same replay behaviour and reduced-motion behaviour, and the same "no delay to the voice" rule.
- **Built-in realistic head**: the app ships a human-looking head model with mouth shapes and blinks, made from a free-to-use (CC0) source, so it works with no setup.
- **Your own avatar**: "Choisir un fichier VRM…" in Réglages loads a VRM avatar (the standard format for VTuber avatars, VRM 0.x or 1.0) whose standard mouth and blink expressions drive the lips; the choice is remembered, and the built-in head is used again when the file is missing, invalid or lacks mouth expressions (with a message). The model's title and author are shown.

## Capabilities

### New Capabilities
- `face-avatar`: choosing and loading the 3D model of the face (built-in head or a VRM file), what a usable model must provide, how errors fall back to the built-in head, and what is shown about the model.

### Modified Capabilities
- `talking-face`: the face becomes a CPU-rendered 3D head instead of a 2D drawing; the states are expressed on the 3D head; a frame-rate and CPU budget is added. Depends on `add-talking-face` being archived first, since `talking-face` is created by that change.

## Impact

- **Core**: a software 3D renderer (triangles, perspective, depth buffer, texture sampling, simple skin-like lighting, multi-threaded), a model loader for glTF binary / VRM 0.x and 1.0 (meshes, morph targets, textures, skin and the VRM expression tables), and the mapping from mouth shapes and states to expression weights and head/eye movement. Reuses `VisemeAnalyzer`, `MouthTrack` and `FaceStates` unchanged.
- **App (WPF)**: `Head3DView` showing the rendered image (replaces `TalkingFaceView`), image decoding for textures, the file picker and model line in Réglages, preferences.
- **Dependency**: one NuGet package to read glTF files (SharpGLTF, MIT licence).
- **Asset**: a built-in head model file (CC0) bundled with the app, authored once in Blender with the MakeHuman plugin; the authoring script is kept in the repository. Blender is needed only to rebuild the asset, never at run time.
- **CPU**: about one logical processor while the face is visible and animating; nothing when minimised or when "Visage animé" is off.
