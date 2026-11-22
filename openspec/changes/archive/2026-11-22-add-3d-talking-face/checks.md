# Checks

Run on 2026-11-22 against the real stack with the Release build, driven through the local control point
(`127.0.0.1:8765`) and the window (UI Automation and screenshots, in `screenshots/`). The machine has 32 logical
processors; "cores" below means logical processors used by the app's process on average.

## 5.1 Built-in head

Built with Blender 5.3 + MPFB 2.0.18 from `makehuman_system_assets_cc0.zip` and `faceunits01.zip` (both CC0).
Stills rendered by the Core renderer with `tools/head-asset/HeadStills` are in `stills/` (neutral, each mouth shape,
blink, thinking, listening; `sheet.png` shows them side by side).

Found and fixed while building it:
- Each mixed shape key first included all the keys made before it (Blender gives a new key a value of 1): offsets
  doubled down the list, up to 15 m for `lookRight`, so the mouth exploded in the stills. Every key is now zeroed before
  each mix; the largest offsets are now 1–22 mm (HeadStills prints them).
- MPFB exports every material as alpha-blended and double-sided, which left the scalp speckled through the hair and cost
  time. The script now sets skin, teeth and tongue opaque, hair cut out, and brows, lashes and eyes blended (the
  eyes' cornea is a transparent shell over the iris: made opaque, it hid the iris).
- The bob haircut hid one eye; the ponytail keeps the face clear.

Result: 12,800 vertices, about 16,800 triangles drawn, 7 textures of at most 1024 px, 7 MB.

## 7.1 Live checks

| Check | Result |
| --- | --- |
| Idle, built-in head | Head and shoulders in the record card, round button on the right, Arrêter below (`idle.png`). Log: `[face3d] render loop started`, `[face3d] model: Modèle intégré (BuiltIn, 14976 vertices)`. |
| Answer read aloud | Mouth open with teeth showing, orange rim light, in successive screenshots while the voice played (`s2.png`); closed in the screenshots taken between sentences. |
| Thinking | Not caught on screen: the answer's first sound came about 0.6 s after the question was sent, faster than a screenshot. Covered by `FaceRigTests.Thinking_turns_the_gaze_up_and_aside` and the `thinking` still. |
| Hands-free speech | Listening look: facing the camera, blue rim light, the small waveform under the head, « Je t'écoute… » (`listen.png`). |
| Arrêter mid-answer (`stop`) | Speaking and generating false 12 ms after the stop; the mouth closes within 0.1 s by `FaceRigTests.A_closed_snapshot_brings_every_mouth_weight_under_a_tenth_within_a_tenth_of_a_second`. |
| Hands-free barge-in over a long answer | Log `vad: speech confirmed, interrupting the assistant`; the voice stopped about 1 s after the speech WAV started (it opens with silence). |
| Replay of an exchange | During the replayed question: listening look with still lips, and the head stays in view while the exchange is scrolled into view below the pinned record card (`replay.png`). |
| Same question, face on and off (3 each, alternating) | Question sent → speaking: 616 / 620 / 639 ms on (median 620), 541 / 634 / 594 ms off (median 594). Within the spread. |
| Frames per second and CPU over 30 s of speech | Render loop log, three 30 s windows: `29.8 fps over 30 s, 4.1 / 4.5 / 3.8 ms per frame, supersampling 2×, 462×170 px, about 16,800 triangles` (before the view was narrowed to 240 px). Process CPU over 30 s of speech: 0.47 cores. Idle with the head visible: 0.36–0.41 cores. |
| Minimised / face off | Log `render loop stopped` when minimised and when « Visage animé » is turned off (and `started` again after); CPU 0.014 cores minimised, 0.05 with the face off. |
| Graphics memory (`nvidia-smi`) | Face off, then on for 20 s, then off, with nothing else running: 13,904 / 12,227 MiB every time on both GPUs. |

## 6.2 Avatars

Sample files (used locally, not redistributed):
- **Seed-san** (VRM 1.0) by VirtualCast, Inc., VRM Public License 1.0, avatar use allowed for everyone —
  <https://github.com/vrm-c/vrm-specification/tree/master/samples/Seed-san>.
- **Alicia Solid** (VRM 0.x, `AliciaSolid_vrm-0.51.vrm`) © DWANGO Co., Ltd., Alicia terms
  (<https://3d.nicovideo.jp/alicia/rule.html>), use allowed for everyone — from UniVRM's test models,
  <https://github.com/vrm-c/UniVRM/tree/master/Tests/Models/Alicia_vrm-0.51>.

| Check | Result |
| --- | --- |
| Pick Seed-san with « Choisir un fichier VRM… » | The avatar replaced the head without a restart; Réglages: « Seed-san — VirtualCast, Inc. » and « Modèle intégré » offered. |
| Restart | Still Seed-san (`faceModelPath` saved; log `model: Seed-san — VirtualCast, Inc. (Vrm1, 34059 vertices)`) (`vrm1b.png`). |
| Pick Alicia (VRM 0.x) | Shown facing the camera; « Alicia Solid — © DWANGO Co., Ltd. » (`vrm0.png`). Its mouth expressions and blink were checked in rendered stills. |
| Pick a non-VRM file (`CREDITS.md`) | Built-in head and « Ce fichier VRM ne peut pas être utilisé : ce n'est pas un fichier VRM ou glTF binaire. » (`refuse.png`). |
| Remembered file deleted, then restart | Built-in head and « Ce fichier VRM ne peut pas être utilisé : le fichier est introuvable. », logged; the path is forgotten (`missing.png`). |

Found and fixed: in a wide card a T-posed avatar showed its outstretched arms; the head view is now at most 240 px wide.
After the deleted-file fallback the « Modèle intégré » button still showed; it now follows the remembered path.

## 7.2 Build, tests, validation, publish

| Check | Result |
| --- | --- |
| `dotnet test` | 461 passed, 0 failed |
| `openspec validate --all --strict` | 15 passed, 0 failed |
| `dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true` | Succeeded; the output holds `assets/face/head.glb` and `CREDITS.md` next to the exe |
| Published exe started from that folder with only `.env` added | Built-in head shown (`published.png`); log `model: Modèle intégré (BuiltIn, 14976 vertices)`. With the 240 px view, a 30 s speaking window logged `29.8 fps, 4.1 ms per frame, supersampling 2×, 240×170 px`. |

## 7.3 Man's head

| Check | Result |
| --- | --- |
| `build_head.py --variant male` / `--variant female` | Both built: man 22,668 triangles before the cut to the head, 6.7 MB; woman 7.3 MB. No broken shape (largest offsets: teeth 16.6 mm on `aa`, lashes 15.5 mm on `blink`) |
| Stills of the man's head | `stills/male/` (neutral, each mouth shape, blink, thinking, listening, sheet) |
| `dotnet test` | 462 passed (the bundled-head test runs on both files) |
| App: "Homme", restart, "Femme" | The man's head replaced the woman's at once (`screenshots/male.png`); after a restart « Tête intégrée (homme) » was still used; "Femme" brought the woman's head back (`screenshots/female.png`) |
