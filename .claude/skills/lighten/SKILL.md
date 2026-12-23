---
name: lighten
description: Suggest or apply plate lightening (pockets) in an Onshape part studio using the team's Lighten Plate feature. Use when asked to lighten, pocket or reduce weight of plates.
---

# Plate lightening

`<design>` is the `design/` folder of the Orbit1690Claude repo (see CLAUDE.md for where to find it).

## Suggest mode (default)

1. `plate_report` on the part studio. Candidates: `isPlate` true, aluminum/polycarbonate,
   face area large enough for at least a few pockets.
2. `part_studio_summary` for current masses (needs materials — if missing, say so and offer
   the `materials` skill first; weight savings are meaningless without density).
3. Decide for each plate whether it is **high on the robot or fast-moving** (save weight hard) or **low
   structure** (can stay heavier), and ask if it isn't clear. Ask where the loads enter too. Then
   propose web, edge, hole ring and corner radius from `<design>/plates.md`; pocket size roughly
   3–6 × web width. Leave plates solid where LT-5 applies.
4. Estimate the saving (rough: removed area fraction ≈ (s / (s + w))² for pocket flat size s and
   web w, times usable area inside margins × thickness × density). Present a table and stop.

## Which feature

- Truss / Warren / grid / triangle-grid pockets (LT-0, LT-2, LT-3): **Lighten Plate (Ribs)**
  (`featurescript/part_lighten.fs`), Lightening type *Automatic*. Add it with `add_feature`
  (feature type `lighteningGen`) once its Feature Studio is published; start from the numbers in
  `<design>/plates.md`.
- Hexagon / circle lattices (LT-1, LT-4): **Lighten Plate** via `add_lighten_feature` (below).

## Do mode (only when the user asks to apply)

1. Confirm the URL is a `claude/` workspace (`list_workspaces`). If not, ask the user to branch
   from the latest version, name it `claude/lighten-<part>`, and paste the URL.
2. Check `featureLibrary.url` in `onshape.config.json` is set (Feature Studio with
   `featurescript/lighten_plate.fs`). If not, use the `new-feature` skill to publish it first.
3. Note the plate's mass, then call `add_lighten_feature` with its `faceId` and the agreed
   parameters — one plate per call, each approved by the user.
4. Check the result: feature status OK, `part_studio_summary` for new mass, one `render`.
   If the feature errors ("No pockets fit"), reduce pocket size or margins once, then ask.
5. Report per plate: before/after mass, pockets cut, parameters. Remind the user to review the
   branch in Onshape and merge it themselves.
