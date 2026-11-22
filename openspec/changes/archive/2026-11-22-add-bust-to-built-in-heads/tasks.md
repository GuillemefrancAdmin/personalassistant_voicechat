# Tasks

## 1. Asset build script

- [x] 1.1 Extend `VARIANTS` in `tools/head-asset/build_head.py` with `hair`, `hair_tint`, `eyes_material`, `eyebrows`, `skin_tint`, `top` and `phenotype` per design decision 1. Turn clothes loading on, with the top in the human info. Verify a headless run logs the top and the new hair.
- [x] 1.2 Inspect `long01`'s UV layout, then add the hair texture recolour (decision 2) and the skin `baseColorFactor` (decision 3). Verify on a facing still that the woman's hair is brown with lighter lengths and the skin is warmer.
- [x] 1.3 For the man, render `short01`–`short04` and keep the one closest to a medium-short swept-back cut. Tint it dark brown, set the eyes, eyebrows and phenotype, and tint the top dark navy. Verify on a facing still: dark swept-back hair, light eyes, dark top.
- [x] 1.4 Move the cut to `neck01 − 0.22 m` for every mesh. Delete body faces hidden by the top with its delete group. Raise `MAX_TRIANGLES` to 45,000. Verify the log shows the triangle count under the limit and no mesh left empty by mistake.
- [x] 1.5 Rebuild `assets/face/head-female.glb` and `head-male.glb`. Add the hair, eye, eyebrow and clothes assets used to `assets/face/CREDITS.md` (all CC0). Verify both files load in the app with every shape key.

## 2. Framing

- [x] 2.1 Change `Poser` framing to the neck-bone rule (decision 5): bottom clamped to the lowest vertex, the old rule kept for models without a neck bone, and a new `FrameWidth`. Unit tests:
  - a synthetic model with a neck bone gets a bottom at `neck − 0.9 × (top − neck)`;
  - a model without one keeps the old values.
  - Verify the tests pass.
- [x] 2.2 Give `HeadCamera.Frame` the width fit (`max(height, width / aspect)`) and pass `FrameWidth` from `Head3DView` and `HeadStills`. Add a render test: both shoulders of the built-in heads fall inside the image at the card's aspect. Verify it passes.
- [x] 2.3 Raise `Head3DView` to about 440 px high and 560 px max width in `MainWindow.xaml`. Verify in the running app that the face is no smaller than before and the shoulders are fully visible.

## 3. Look and motion checks

- [x] 3.1 Update `HeadStills` and render both heads facing, turned 45° and 90°, tilted ±20°, speaking (aa) and thinking. Verify:
  - the hair falls past the shoulders without clipping through the top;
  - the cut edge isn't visible facing the user;
  - the shoulders stay still while the head moves.
- [x] 3.2 Update `Face3DModelTests`: both heads have the 11 shape keys, are under 45,000 triangles and include a clothing material. Verify the tests pass.

## 4. Docs and budget

- [x] 4.1 Update the README's built-in head paragraph (bust, woman's look, original character, CC0). Verify it matches the app.
- [x] 4.2 Run the frame bench at the new card size and measure idle CPU in a Release build while speaking. Verify ≥ 24 fps and ≤ 1 logical processor on average.
- [x] 4.3 Run the full test suite and `openspec validate --all --strict`. Verify both are green.

## Workflow follow-up

- Archive the change after review.
- Commit on `main` and push to origin.
