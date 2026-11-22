# Proposal

## Why

The built-in heads stop just under the neck, so the face floats in the card and looks less like a person talking to you. The user also wants both heads restyled:
- Woman: long brown hair with lighter ends, warm skin, brown eyes and defined eyebrows.
- Man: a young adult with dark brown, medium-short swept-back hair, light eyes and a dark top.

Both heads stay original MakeHuman characters: they are not modelled on, and must not resemble, any real person. A talking likeness of a real person would be a deepfake, and it can't be shipped with the app under CC0.

## What Changes

- **Woman's head restyled** (`assets/face/head-female.glb`):
  - Hair: MakeHuman's `long01`, tinted brown with lighter lengths.
  - Skin: a warmer tone.
  - Eyes: `brown`.
  - Eyebrows: a fuller pair.
  - Face: a slightly younger adult phenotype.
  - Everything comes from the CC0 MakeHuman assets, with no photo, scan or face reference of any person.
- **Man's head restyled** (`assets/face/head-male.glb`):
  - Hair: one of MakeHuman's `short01`–`short04`, chosen on stills as the one closest to a medium-short, swept-back cut, tinted dark brown.
  - Eyes: `bluegreen` or `grey`.
  - Eyebrows: a defined pair.
  - Phenotype: a younger adult, age about 0.4.
  - Top: a `male_casualsuit` top tinted dark navy.
  - Like the woman's, an original MakeHuman character, not modelled on any real person, with no photo reference.
- **Upper body on both built-in heads**: the model is cut at the upper chest instead of under the neck. It shows the neck, shoulders and upper chest, clothed in a top from the CC0 MakeHuman clothes:
  - woman: `female_casualsuit02` top;
  - man: a dark `male_casualsuit` top.
- **Framing**: the face view frames from the top of the head to the upper chest, so the shoulders are visible. The card's face area grows a little to keep the face the same size as today.
  - The same framing applies to VRM avatars, which already carry a body.
- **Motion**: the shoulders and chest stay still. Only the neck and head follow the speaking and state looks. Turning with the mouse still turns the whole model, like a bust on a turntable.
- **Budget**: the triangle limit rises from 30,000 to 45,000. The frame cost must still meet "Light on resources" (≤ 1 logical processor on average, ≥ 24 fps).
- No new window action, so no new control tool. The control point's `face_model` option, planned in `complete-control-tools`, picks these models unchanged.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `face-avatar`: "Built-in head" now requires the upper body (neck, shoulders and upper chest, clothed), the woman's and the man's looks, and an original appearance not modelled on any real person.
- `talking-face`: "Face in the record card" now requires bust framing (head to upper chest) for every model.

## Impact

- `tools/head-asset/build_head.py`:
  - Per-variant hair, hair tint, eye material, eyebrows, phenotype and top garment.
  - Clothes loading on.
  - Cut moved to the upper chest.
  - New triangle limit.
- `assets/face/head-female.glb` and `head-male.glb` rebuilt; `assets/face/CREDITS.md` lists the added CC0 assets.
- `Core/Face3D/Poser.cs`: framing (`FrameCenter`/`FrameHeight`) from the head top down to the upper chest, measured from the neck bone, with the current fallback for models without one.
- `App/MainWindow.xaml`: the `Head3DView` height grows.
- `tools/head-asset/HeadStills`: new reference stills.
- Tests:
  - `Face3DModelTests`: both built-in heads load, have the shape keys, are under 45,000 triangles and have a clothing material.
  - `Face3DRenderTests` / framing tests: the shoulders are inside the frame.
- `README.md`: built-in head description.
- No new dependencies. Blender 5.3 and MPFB are needed only to rebuild the assets.
