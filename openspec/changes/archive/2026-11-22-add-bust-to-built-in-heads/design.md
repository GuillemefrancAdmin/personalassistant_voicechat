# Design

## Context

- `tools/head-asset/build_head.py` builds both heads in headless Blender with MPFB from the CC0 MakeHuman packs:
  - Clothes loading is off (`load_clothes = False`).
  - Every mesh is cut 0.10 m below the `neck01` bone.
  - There is a 30,000-triangle limit and textures are capped at 1024 px.
  - Materials are fixed up in the exported glTF (`write_extras`).
- `Poser` frames the model from the top of the head down to `head joint − 0.55 × (top − head joint)`. Models without a head bone fall back to the top quarter of their height.
- `HeadCamera.Frame` fits that height only.
- The renderer has no vertex colours, so per-vertex tints can't be used.
- `Head3DView` is 340 px high with a 480 px maximum width.

## Goals / Non-Goals

**Goals:**
- A bust (head to upper chest, clothed) for both built-in heads, and the same framing for VRM avatars.
- Original restyled woman's and man's heads, using only CC0 MakeHuman assets and material tweaks.
- The face stays at least as large on screen as today, and the frame cost stays in budget.

**Non-Goals:**
- Resembling any real person. No photo, scan or face reference is used, and no face-shape sliders are tuned toward a reference. The look stops at generic style choices: hair length and colour, eye colour, eyebrow fullness and skin tone.
- Arms, hands, breathing or shoulder animation. The torso is static.
- New clothing assets or textures beyond tinting existing CC0 ones.

## Decisions

### 1. Per-variant look in `VARIANTS`
New keys per variant: `hair`, `hair_tint`, `eyes_material`, `eyebrows`, `skin_tint`, `top` (a clothes `.mhclo`) and `phenotype`.
- **Woman:**
  - Hair: `long01/long01.mhclo`, eyebrows `eyebrow006` (fuller), eyes `brown.mhmat`.
  - Phenotype: age about 0.42 (a young adult) and slightly lower weight; race weights unchanged.
  - Top: `female_elegantsuit01` (a striped blouse). `female_casualsuit02`, first planned, has a large logo across the chest, right in the frame.
- **Man:**
  - Hair: `short02`, chosen on stills of `short01`–`short04` as the closest to a medium-short swept cut with strands over the forehead, tinted dark brown by the same recolour as decision 2 with no lighter lengths.
  - Eyebrows: `eyebrow010` (defined). Eyes: `grey.mhmat` (`bluegreen` read as a vivid cyan in the app's lighting).
  - Phenotype: age about 0.4, muscle about 0.55.
  - Top: `male_casualsuit01`, tinted dark navy through its `baseColorFactor`.
  - No stubble: the renderer has no detail maps, and painting it into the skin texture is out of scope.
- MPFB takes clothes as a list in the human info dict with `load_clothes = True`. Clothes use the same GAMEENGINE material type.
- *Alternative:* a VRM from VRoid or another source. This was rejected because licences vary, and the pipeline already gives CC0 assets with ARKit face units.

### 2. Hair colour by recolouring the hair texture in Blender
- The `long01` diffuse texture is recoloured before export: its luminance maps onto a warm-brown gradient, with a lighter caramel toward the strand tips.
- If `long01`'s UVs run root to tip along V (to be checked on the texture in task 1.2), the gradient follows V. Otherwise the whole texture gets a two-tone mix driven by luminance.
- *Alternative:* `baseColorFactor` in the glTF. This was rejected because it's a single multiply and can't give lighter lengths.

### 3. Skin tone through `baseColorFactor`
- The skin material keeps `young_caucasian_female`, with a warm factor of about (1.0, 0.90, 0.80) written in `write_extras`.
- It's a multiply, which the renderer already applies, and it's easy to tune by eye on stills.

### 4. Cut at the upper chest
- Cut height = `neck01` base − 0.32 m, replacing the 0.10 m cut: below the framing's bottom (about 0.24 m under the neck) plus the frame's margin, so the cut edge is never in the picture facing the user.
- The arms stay (MakeHuman's A-pose): removing them by bone weight left ragged sleeve pieces and a boxy outline. The sleeves leave the picture at the sides instead, as in a portrait photo. It applies to every mesh: body, top and hair, so long hair ends cleanly at the same line.
- The cut edge sits below the frame's bottom (decision 5), so the open edge is never visible facing the user, and only partly visible when tilted. That is acceptable because pitch is limited to 35°.
- Body faces fully hidden under the top are deleted with MPFB's clothes delete groups (helper masks baked). This saves triangles and stops skin poking through.

### 5. Framing from the neck bone
- When the model has a neck bone: `bottom = neckY − 0.9 × (top − neckY)`, clamped to the lowest vertex.
  - For MakeHuman, `top − neckY` is about 0.27 m, so the bottom lands about 0.24 m below the neck base, at the upper chest.
  - VRM avatars get the same proportion.
- The current rule stays for models without a neck bone.
- `HeadCamera.Frame` gains a width argument and fits `max(height, width / aspect)`.
- `FrameWidth` is measured from the rest vertices above the neck's base: the head and hair must fit side to side, but the arms may leave the frame. Measuring from `bottom` included the A-pose sleeves and made the face small; a T-pose VRM would have been worse.
- *Alternative:* framing from the lowest vertex. This was rejected because VRM avatars carry a full body.

### 6. Card size
- `Head3DView` grows from 340 to about 440 px high and from 480 to about 560 px max width (the centre panel is 580 wide). The face then keeps about the same pixel height in the taller frame.
- Pixels go up about 50%. At that size the adaptive 2×2 supersampling (on when a frame takes under 12 ms) rendered close to a million pixels per frame and the head cost about 0.95 of a core idle. Two changes bring it to about 0.4:
  - supersampling only while four times the view's pixels stay under 700,000 (it stays on for the old 480×340 card);
  - the head's rasterizer uses at most three threads: 4.6 ms per frame instead of 3.8 ms on eight, for about a third of the CPU.

### 7. Triangle limit 45,000
- The top and the visible chest add about 8–12k triangles after the hidden-body deletion.
- The rasteriser's cost is dominated by pixels, not triangles, at these counts. Task 4.2 re-runs the bench to confirm.

## Risks / Trade-offs

- [Long hair clips through the top or the shoulders] → MPFB fits hair and clothes to the same body. Check stills facing, at 45° and at 90°, and adjust the cut or use `long01`'s own delete group.
- [The restyle is read as an attempt at the requested person] → Only generic style attributes change, and the change records that no reference was used. Facial proportions come from MakeHuman's generic phenotype sliders.
- [VRM avatars with unusual proportions (chibi) get an odd crop] → The bottom is clamped to the lowest vertex. Proportional framing from the neck still works for big-head models: they just show less chest.
- [The open cut edge shows when the user tilts the head up 35° and turns it] → It is hidden under the top for most angles. If needed, the cut line can be capped with a fill. That's a small mesh op, done only if the stills show it.
- [Texture memory grows with the top] → It's capped at 1024 px like the rest, which adds about 4 MB at most.
