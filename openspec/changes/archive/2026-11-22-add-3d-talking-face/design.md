# Design

## Context

See proposal.md - Why. What exists after `add-talking-face`:

- `VisemeAnalyzer`, `MouthTrack` (the mixer tap: mouth shape, openness and "assistant / user audio" frames on the playback clock) and `FaceStates.Choose` are pure Core code with tests; `PlaybackEngine` exposes `MouthTrack`, `HeardClock` and `SampleRate`, and installs the tap only while "Visage animé" is on.
- `TalkingFaceView` (App) reads `MouthTrack.Read(HeardClock)` on every `CompositionTarget.Rendering`, picks the state, eases a mouth shape (width, height, teeth), eyes, brows and gaze, and draws vectors. It stops drawing when hidden or minimised and honours `SystemParameters.ClientAreaAnimation`.
- The record card shows the face (170 px high, up to 480 px wide) with a reserved 38 px row for the small waveform.
- No 3D code or glTF reader exists; Core has no UI dependency (image decoding is WPF-only). Blender is not installed on this PC. Both GPUs are at 12–14 GB of 16 GB.

## Goals / Non-Goals

**Goals:**
- A human-looking head whose mouth, eyes and head do what the 2D face does, driven by the same `MouthTrack` and `FaceStates`, so the timing behaviour and its tests carry over unchanged.
- All 3D work on the CPU, off the UI thread, within about one logical processor at 24–30 frames per second.
- One model path for the built-in head and VRM avatars (both are glTF binaries with named mouth expressions).

**Non-Goals:**
- MToon / toon shading fidelity for VRM avatars (they are lit with the app's own lighting), spring bones (hair physics), full-body animation, hand or body poses.
- Facial animation from text or emotion; arbitrary blend-shape authoring in the app.
- Loading glTF files other than the built-in head and `.vrm` files; downloading avatars.

## Decisions

### 1. Our own software rasteriser in Core
`Core/Face3D/Rasterizer` draws triangles into a BGRA32 colour buffer with a float depth buffer: perspective projection, near-plane clipping, back-face culling, edge-function rasterisation with the top-left rule, perspective-correct interpolation of UVs and normals, bilinear texture sampling, alpha-mask (cut-out) in the opaque pass and alpha-blended triangles in a second pass sorted back to front without depth writes. The frame is split into horizontal bands rendered in parallel (triangles binned to bands first), so the result is identical whatever the thread count.

Shading per pixel: base colour texture × (wrap-lit key light + soft fill + small Blinn specular) + a rim light whose colour shows the state (blue listening, amber thinking, orange speaking/idle, like the 2D outline), with a slight warm tint in the shadow terminator for skin.

*Why not WPF `Viewport3D`:* it renders on the GPU. Rendering it into a `RenderTargetBitmap` is software but single-threaded, Gouraud-only and slow for tens of thousands of triangles. *Why not a GPU API:* the requirement is CPU rendering, and the GPUs are full.

Quality is adaptive: the head is rendered at the view's device-pixel size; when the average frame time over the last second is under 12 ms, 2×2 supersampling is turned on, and off again above 25 ms.

### 2. A render thread, one frame ahead
`Head3DView` (App) runs a background render loop at 30 Hz while visible and not minimised (same conditions as today). Each frame it reads `MouthTrack.Read(HeardClock + one frame)` (the mixer renders ~50 ms ahead, so the frame exists), advances the face rig, renders into its own buffer, then hands the buffer to the UI thread, which only copies it into a `WriteableBitmap` shown by an `Image`. Reading one frame ahead compensates the frame shown ~33 ms after it is rendered, keeping the lips within the 0.1 s bound. The loop measures frame time and frames per second and logs them every 30 s of speech (for the budget check). It waits on a high-resolution waitable timer, since the default 15.6 ms timer tick would not keep 30 Hz.

### 3. Model loading: SharpGLTF for geometry, our parser for VRM
`Core/Face3D/ModelLoader` reads `.glb` / `.vrm` (VRM files are glTF binaries) with SharpGLTF (MIT): meshes, positions, normals, UVs, morph targets, materials (base colour factor and texture, alpha mode, double-sided), skins and the node hierarchy. The VRM extension JSON is read from the GLB JSON chunk with `System.Text.Json`:
- VRM 1.0 `VRMC_vrm`: `expressions.preset` (`aa`, `ih`, `ou`, `ee`, `oh`, `blink`, `lookUp`, `lookDown`, `lookLeft`, `lookRight`) with `morphTargetBinds` (node, index, weight 0–1), `humanoid.humanBones` (`head`, `neck`, `leftEye`, `rightEye`), `meta.name` / `meta.authors`;
- VRM 0.x `VRM`: `blendShapeMaster.blendShapeGroups` (`presetName` a, i, u, e, o, blink, lookup…; binds with mesh index, morph index, weight 0–100), `humanoid.humanBones`, `meta.title` / `meta.author`.
The built-in head is a plain glTF whose morph targets are named (`mesh.extras.targetNames`, as Blender exports) `aa`, `ih`, `ou`, `ee`, `oh`, `fv`, `blink`, `lookLeft`, `lookRight`, `lookUp`, with title, author and licence in `asset.extras`.

Image bytes go through an `ITextureDecoder` implemented in App with WPF's `BitmapDecoder` (Core stays UI-free; tests use a fake). Textures are downscaled to at most 1024 px on load. Limits: file ≤ 200 MB, ≤ 500,000 vertices; loading runs off the UI thread and the previous model stays on screen until the new one is ready. Errors map to the spec's messages (missing file, not glTF/VRM, too large, missing mouth expressions with their names).

*Alternative:* a full VRM library (UniVRM is Unity-only; none is maintained for .NET desktop). Parsing the extension JSON ourselves is small and testable.

### 4. Face rig: from mouth shape and state to expression weights and pose
`Core/Face3D/FaceRig` (pure, tested) turns each frame's `MouthSnapshot` + `FaceState` + time into: expression weights (A→aa, E→ee, I→ih, O→oh, U→ou, F/V→ih 0.3 (or `fv` on the built-in head), closed→0; scaled by openness, eased with τ = 40 ms (as the 2D mouth, and short enough to close under 0.1 within 0.1 s)), blink (every 3–6 s, 160 ms), gaze (thinking: up and aside ~15°; idle: slow drift), head rotation (idle: ±2° breathing sway; listening: turn to the camera and tilt 4°; speaking: small nods following openness). Gaze uses eye bones when the model has them, else the `look*` expressions. With `ClientAreaAnimation` off: no blink, sway or drift; state poses still apply.

Pose application: morph targets blended on the CPU (only targets with non-zero weight), then linear-blend skinning where only the head, neck and eye joints get the extra rotations (other joints keep their bind pose, so their skin matrices are identity and are skipped). Models without a skin rotate rigidly around the head pivot.

Camera: framed on the head bone (or the model's top 25 % for unrigged models), field of view 25°, distance chosen so the head and neck fill about 85 % of the view height; VRM units are metres.

### 5. Built-in head: authored once from MakeHuman (CC0)
The asset is generated by a script in the repository, `tools/head-asset/build_head.py`, run with Blender (headless) and the MakeHuman extension MPFB 2: an adult woman (the default, matching the default voice) or man (`--variant`; the man has `young_caucasian_male` skin, `eyebrow009` brows and `short02` hair) with skin, eyes, eyebrows, eyelashes, teeth, tongue and a ponytail (which keeps the face clear) from MakeHuman's CC0 system assets, MPFB's simple "game engine" materials, and the default MakeHuman rig without toes (`head`, `neck01`, `eye.L`, `eye.R`). MakeHuman's CC0 ARKit face units (the `faceunits01` pack) are loaded, copied to the eyes, brows, lashes, teeth, tongue and hair by MPFB, and mixed into the named shape keys the app uses (`aa`: jaw open with lips parted; `ou`: pucker; `fv`: lower lip rolled in; `blink`: both eyelids; …). Helper geometry is removed, the body is cut 10 cm below the neck's base, textures are scaled to at most 1024 px, and the glTF binary is exported to `assets/face/head-female.glb` or `head-male.glb`. MPFB exports every material as alpha-blended and double-sided, so the script then sets skin, teeth and tongue opaque and single-sided, hair cut out, and brows, lashes and eyes (whose cornea is a transparent shell) blended, and writes title, author and licence into `asset.extras`. `assets/face/CREDITS.md` lists the assets. The result: about 16,800 triangles drawn, 12,800 vertices, 7 textures, 7 MB. `tools/head-asset/HeadStills` renders stills of each shape with the Core renderer for review and prints each morph target's largest offset (a broken shape shows up as one that reaches far). Blender and MPFB are installed only on the developer machine; the app only reads the `.glb`.

*Why MakeHuman:* realistic humans whose output is CC0 (bundling is allowed) and a face rig with visemes. *Alternative:* a procedural head in code (cannot look realistic), or a third-party head model (licences rarely allow redistribution with morph targets).

### 6. App changes
`Head3DView` replaces `TalkingFaceView` (deleted) at the same place in the record card, 170 px high and at most 240 px wide (a wider view showed a T-posed avatar's arms); `add-activity-bar` later moved it to the centre pane at 480 × 340 px. Réglages under "Visage animé": the model line (« Tête intégrée (femme) », « (homme) » or « title — author »), "Choisir un fichier VRM…" (`OpenFileDialog`, `*.vrm`), "Femme" and "Homme". `UserPreferences.FaceModelPath` (null = built-in) and `FaceBuiltIn` ("female" or "male"). Load errors set `Error` with the spec's message and fall back to the built-in head.

## Risks / Trade-offs

- [Realism on a CPU budget] → ≤ 30k triangles, 1024² textures, per-pixel lighting at the card's small size, adaptive supersampling; the budget is measured live (frames per second and CPU over 30 s of speech) before calling the task done.
- [MPFB's face poses may not script cleanly headless] → The shape keys are mixed from the CC0 ARKit face units, which MPFB loads headless; the result is checked by loading the asset in a unit test (every expression and bone present, an open mouth moves vertices by millimetres, not metres) and by rendered stills of each mouth shape saved in the change for review (`stills/`).
- [VRM avatars vary: toon materials, alpha-sorted hair, huge meshes] → Our lighting instead of MToon (avatars look less "anime-flat"), triangle-level back-to-front sorting for blended materials, limits on size and vertex count with a clear message.
- [Expression timing vs rendering] → Rendering one frame ahead on the playback clock; the same unit tests on `MouthTrack` keep the timing contract.
- [Removing the 2D face] → User decision for this change; "Visage animé" off still gives the waveform card. The 2D code stays in git history.

## Migration Plan

Archive `add-talking-face` first (its `talking-face` spec becomes the base this change modifies). The `face` preference keeps its meaning; the new `faceModelPath` preference is empty by default (built-in head). Rollback: an older build ignores `faceModelPath` and shows the 2D face.
