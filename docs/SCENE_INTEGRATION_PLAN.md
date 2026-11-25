# 3D scene integration plan

Status: **blockout implemented with the static placeholder trainer** (revised 2026-11-25).
The camera-only compact-room blockout is in `game/godot/src/Blockout.cs` and
loads the baked placeholder GLB from `game/godot/assets/models/`. The final
table, chess set and environment assets are still pending; the blockout uses
proxies. This revision supersedes the earlier player-body and tunnel plan.

## Goal

Put the playable table inside the 3D room as a **first-person camera at the
player's head**. There is no player avatar. The trainer is a real static 3D
character behind the table. The referee, UCI engine, LLM and rating contracts do
not change.

The three POV states are:

1. seated, looking at the board;
2. seated, looking at the trainer;
3. leaned forward, looking at the board for gameplay.

No character animation moves the pieces. Piece movement is board presentation,
not a hand animation. The trainer does not need an idle, speak or move clip in
this pass.

## Current decisions

- **No `PlayerAvatar`.** No second character instance, no `player_rest`,
  no `player_lean`, no head hiding, no body at the camera. `blender/pose_pass.blend`
  is a retired experiment and is not an input to the scene.
- **Compact room, not the long tunnel.** The blockout is a 3.30 × 4.00 m room
  with a back wall at `z = −2.70`; the table, board and trainer fill the POV.
  The long tunnel asset is a final-environment candidate, not the current stage.
- **One POV camera.** It occupies the player's head at the seated position and
  moves to the leaned position. The trainer view is a tilt from the same seated
  position, not a new eye position.
- **Static placeholder trainer.** A real rigged model stands on the floor behind
  the table. It is static at runtime; no skeleton or AnimationPlayer plays. The
  blockout loads the single baked `char_trainer.glb`; there is no pose library
  and no runtime pose switch.
- **Trainer source:** the `Female` + `mb_female.001` character in the supplied
  QBX Pose Asset Pack, baked once in `Idle 01 F`. This replaces the AlexanderLee
  woman; the QBX figure has the rig and pose data, the old figure has no actions.
- **Board picking only in the leaned view.** The seated board view is for
  observation and starting the lean. The trainer view swallows board clicks and
  returns to the seated board on the next click.
- **No edge pan, no mid-arc camera, no orbit, no first-person movement, no
  character animation.** Keep the three poses and the lean tween.

## Camera poses (Godot coordinates, metres)

Godot is +Y up, −Z forward. The table is at `(0, 0, −1.00)` and its top is
`0.753`. The board surface is at `y = 0.769`.

| Pose | Position | Rotation | FOV | Use |
| --- | --- | --- | ---: | --- |
| Seated board | `(0, 1.36, 0.02)` | yaw 0°, pitch −30.5° | 34° | Observation. Board ≈69% of the 780×650 width and ≈46% of its height. A board click starts the lean. |
| Seated trainer | `(0, 1.36, 0.02)` | yaw 0°, pitch +1.5° | 32° | Player-POV tilt up across the table. Head-to-waist framing while the trainer speaks. No board picking. |
| Leaned gameplay | `(0, 1.66, −0.20)` | yaw 0°, pitch −48° | 34° | Board ≈88% of the width and ≈49% of the height. Move picking is enabled only here, after the tween settles. |

The lean is a **0.7 s eased camera move** from the seated board pose to the
leaned pose. There is no body to blend, so the camera path is the whole tween.
A simple path is seated `(0, 1.36, 0.02)` → mid `(0, 1.52, −0.09)` → leaned
`(0, 1.66, −0.20)`, interpolating pitch from −30.5° to −48° and keeping yaw at
0°. The mid point only clears the table edge; it is not a selectable shot.

The trainer cut is a **cut**, not a tween: same seated eye position, pitch from
−30.5° to +1.5°. A click during the trainer shot returns to the seated board
without selecting a square. Leaning in during a trainer line dismisses the
trainer shot and returns to the leaned board; the line continues.

The seated board view is the only view with the whole board and the trainer's
lower body in frame. The trainer's head is outside the seated board view; this
is why the trainer cut exists.

## Trainer

**Selected candidate:** QBX Pose Asset Pack v1.1, `Female` armature and
the blank `mb_female.001` body mesh plus the supplied briefs shell.

Measured from the supplied file:

| Property | Measured |
| --- | --- |
| Armature | `Female`, 159 bones, scale 1.0, dimensions 1.58 m |
| Body mesh | `mb_female.001`, 18,210 verts / 17,288 polys, 1.614 m, skinned to `Female` |
| Briefs shell | `Underwear Female`, 3,443 verts / 3,228 polys, skinned to `Female` |
| Pose data | 482 single-frame pose actions, including `Idle 01 F`, `Relaxed 01 L F`, `Sit 13 Work Break F` |
| Materials | 9 skin/eye/teeth material slots; the source texture paths are not embedded, so the source renders red/blank |
| Current pose | `Idle 01 F` baked into `char_trainer.glb` as fallback; six-pose talking pack wired with one mesh visible; six-pose thinking pack built, not wired |
| Target scale | idle posed height 1.6898 m; common scale to 1.72 m; tallest talking mesh 1.72 m, feet at 0 |
| Placement | `(0, 0, −1.90)`, facing +Z toward the player |

For the trainer, keep the blank body and briefs shell, delete the male objects,
and replace all body materials with one matte black PBR material: base
`#050505`, roughness 1.0, metallic 0, specular 0. The missing source
textures are then irrelevant. The model stays a stylised dark figure in the
compact room, consistent with the earlier silhouette treatment.

The QBX file contains male and female bodies and hundreds of pose actions. Only
the female blank body, the briefs shell and the one selected standing pose are exported.
No action is authored or played at runtime; the exporter writes the posed mesh
with a single static pose (or a rest pose baked from `Idle 01 F`). The GLB does
not need an `AnimationPlayer`.

**Licence:** the QBX pack contains no licence file and does not name a licence.
The creator's public posts describe it as free: "A free Pose Asset Pack for
Blender" (https://qbx.gumroad.com/l/qbxpap), "The .blend file is up for free"
(Blender Artists, 2024-05-21, https://blenderartists.org/t/is-there-a-pose-library-where-i-can-download-and-install-poses-into-blender/590923/8),
and "freely available" (Reddit, 2024-05-21,
https://www.reddit.com/user/qbxpapreddit/comments/1cxau91/free_pose_asset_pack_for_blender).
This is a **licence pin**, not a named licence: capture the exact statements and
confirm redistribution terms for the exact v1.1 pack before release. The asset
and source hash are recorded in `docs/SOURCE_LEDGER.md`.

**Alternatives:**

- `ellie_animation/ellie_animation.blend` is a fully modeled, finished CC-BY
  character from Blender.org, but it carries a 1,867-bone production rig, a
  duplicated character set and a large helper/widget hierarchy. It is a
  fallback if a fully modeled trainer is required, not the current choice.
- `alexanderLee_riggedWoman_002.blend` is the old trainer. It is a 33-bone
  rigged base mesh with a stance but **no actions**, which is why the old pose
  pass became manual work. It is retired from the current scene. It is not the
  player body and not the trainer.

## Scene assets

| Asset | Source | Measured | Use |
| --- | --- | --- | --- |
| Tunnel | `Tunnel.blend` (Maxpath, CC-BY) | 2.0 m wide × 1.5 m high × 40 m; 58,810 tris; 97 mesh objects; 11.9 MB packed JPEGs | Final-environment candidate, not the current stage. If used, scale ×1.65 in X/Z only and remove the BioShock poster texture. |
| Table | `Simple Classic Table.blend` (Kuimi3D.com, CC-BY) | 1.1232 × 0.4803 × 0.5794 m; 35,718 tris; 3 × 4096² PNGs; 77.7 MB trial GLB | Scale ×1.30 to 0.753 m high; downscale textures to 2048. |
| Chess set | `Chess set.blend` (Phuong2647, CC-BY) | 0.704 m playing surface; 19.68 board; 4.374 king; 101,268 tris | Scale ×0.02236; 0.44 m board, 55 mm squares; 12 piece GLBs plus board. |
| Trainer | QBX `Female` (no formal licence; creator describes it as free) | 1.614 m rest; 1.6898 m posed; 159 bones; 17,288 polys; 482 pose actions | Static `Idle 01 F` baked to 1.72 m; one matte black material; `char_trainer.glb` placeholder. |

The table and final environment are not yet in the Godot stage; the blockout
uses box proxies and a compact room. The trainer is the baked QBX mesh loaded
from `game/godot/assets/models/char_trainer.glb`;
`blender/renders/blockout_trainer.png` is its seated-POV check.

## Godot integration

```
Main (Control, GameRoot.cs)
├─ SubViewportContainer (left column, 780×650, stretch)
│  └─ SubViewport (update always)
│     └─ Main3D.tscn (Node3D, Stage.cs)
│        ├─ WorldEnvironment
│        ├─ PovCamera                         one camera, three poses
│        ├─ PendantLamp (one spot, no shadows)
│        ├─ RoomBlockout (compact PBR room; final environment pending)
│        ├─ Table (table_classic.glb)
│        ├─ BoardRoot (Y=180°)
│        │  ├─ Board (board_table.glb)
│        │  ├─ Highlights (one MultiMesh, 64 instances)
│        │  └─ Pieces (BoardView3D.cs, 32 MeshInstances)
│        └─ Trainer (Node3D; no scale)
│           └─ char_trainer.glb (static placeholder)
└─ HUD (title, right panel, log, Lean button)
```

There is no `PlayerAvatar` node and no second character instance. The blockout
uses one pendant spot at `(0, 2.10, −0.95)`, shadows off, plus a low ambient
fill (`#6d6459`, energy 0.35). Only the trainer is an unshaded black silhouette;
the room, table, board, pieces and lamp use normal PBR lighting.

### Public surface

- `Stage.SetPov(PovPose pose)` where `PovPose` is `SeatedBoard`,
  `SeatedTrainer` or `LeanedGameplay`; only the trainer cut and lean transition
  call this.
- `Stage.SetLean(bool leaned)` and `Stage.ToggleLean()` run the 0.7 s camera
  tween. `Stage.IsLeaned` and `Stage.IsLeaning` expose state.
- `Stage.TryPickSquare(Vector2 viewportPoint, out int square)` is valid only in
  the leaned pose and only after the tween; it returns false in the seated board
  and trainer poses.
- `GameRoot.OnSquarePressed(int square)` remains the single game input seam.
  `BoardView3D` emits the same 0–63 square index.

### Picking

1. `SubViewportContainer.GuiInput` gives a local point.
2. `Camera3D.ProjectRayOrigin` / `ProjectRayNormal` build the ray.
3. Intersect the board plane at `y = 0.769`.
4. Convert to `BoardRoot` local with `ToLocal`; `file = floor(3.5 - x/0.055)`,
   `rank = floor(z/0.055 + 3.5)`; reject outside 0–7.
5. Emit `rank * 8 + file`.

The seated board click starts the lean; it does not pick a square. The trainer
shot swallows clicks and returns to the board. There is no body to occlude the
ray, so the ray is a clean board-plane intersection.

### POV and dialogue

- The trainer shot is live while the trainer speaks and is a **cut from the
  seated board pose**; it is not available while leaned.
- The trainer is static. Speaking changes the camera, not the model. No head
  turn, lip sync or hand gesture is required.
- A line that starts while leaned in is audio-only; the leaned board stays.
- The trainer shot returns to the seated board when the audio/text line ends.
  Input during the line returns to the seated board without selecting a square.
- No character animation is authored for moving pieces. The board pieces may
  tween as presentation, but no hand or arm performs the move.

## Per-asset conditioning

Build `scripts/build_scene_assets.py` to run Blender headless, open sources
read-only, never save them, and write both the GLBs and a manifest with source
and export SHA-256 values.

### Chess set

1. Keep one representative of each of the 12 piece types; delete the 34
   pre-placed objects.
2. Re-centre each piece mesh on its base centre (`x`/`y` bounding-box centre,
   base at `z = 0`).
3. Apply ×0.02236 and export 12 piece GLBs plus `board_table.glb` from the
   surface and outer frame. The board origin is the playing-surface centre.
4. Use ivory `#e9ddc6` and dark walnut `#241a13`; the light-square material slot
   must be assigned explicitly (it is empty in the source).
5. Verify the king is 0.098 m and the board is 0.44 m.

### Table

1. Scale ×1.30 and apply; top at 0.753 m.
2. Downscale the three 4096² maps to 2048 (JPEG colour/roughness, PNG normal);
   target ≤ 6 MB for the GLB.
3. No collision box until physics exists.

### Tunnel

1. Delete the embedded camera and lamp; delete `Paper.022`–`Paper.043` below
   the floor; remove or re-material the three BioShock poster planes.
2. Scale ×1.65 in X/Z and apply.
3. Convert curves to mesh where needed; join static meshes by material.
4. Downscale brick to 2048 and mosaic/props to 1024; clear absolute paths.
5. Recalculate outward shell normals and verify from inside in Godot.
6. Export at the mouth floor centre.

### Trainer

1. Open the QBX file read-only; keep `Female`, `mb_female.001` and the
   briefs shell; delete the male objects, all cameras, and every action
   except the one selected pose.
2. Apply `Idle 01 F` through its action slot; bake the pose into the mesh by
   applying the armature and corrective-smooth modifiers. Remove the armature
   and all actions after baking.
3. Remove the 482 pose actions from the export; no animation is needed.
4. Replace the nine source materials with one matte black material; do not
   depend on the missing skin textures.
5. Scale the posed mesh to 1.72 m (×1.0179 from its 1.6898 m posed height);
   apply transforms; place the feet at `z = 0`; face +Z.
6. Export `char_trainer.glb`. Verify 1.72 m height, no animation, no male mesh,
   no texture references, and the feet at the floor.

**Baked on 2026-11-24:** `blender/trainer_static.blend` contains only the joined
static mesh; `game/godot/assets/models/char_trainer.glb` is 1,763,776 bytes,
23,682 vertices / 41,032 triangles, one material, and has no skins or animations.
`Blockout.cs` loads it at the far side of the table. The source QBX file was
opened read-only and was not modified.

### Earlier pose pass (2026-11-24)

The first pass uses neutral silhouette renders so the pose is judged without
lighting or material detail. The sheet is
`blender/renders/trainer_pose_pass_sheet.png`. That pass was superseded by the
talking pack below; the active GLB still uses `Idle 01 F` until the pack is
wired.

- **A — `Idle 01 F`:** current export; neutral arms-down stance. Re-checked on
  2026-11-24 against an archived angle-defined neutral stand: the export keeps
  this pose, because the stand is a validation baseline (20° abduction for
  finger clearance, exact symmetry).
- **B — hands clasped:** custom IK on `Idle 01 F`; the first clear alternative,
  because the arms read across the torso even with no hand detail.
- **C — hands on hips:** rejected; one arm disappears behind the torso in the
  review view.
- **D — hands behind back:** rejected; asymmetric silhouette.

The GLB, `trainer_static.blend`, and the friend-test blockout still use
`Idle 01 F`. This earlier pass was superseded by the talking pack below; C and D
are not export candidates.

### Trainer pose libraries (archived 2026-11-25)

The six-pose talking and thinking libraries built on 2026-11-24/25 were archived
off-project on 2026-11-25 with their `.blend` sources, GLBs, review sheets and
manifests. They are not in the repository and are not loaded by the blockout.
The placeholder trainer is the single static `char_trainer.glb` described above.
The archive sits beside the project as
`_archive-caissa-hand-pipeline-2026-11-25/`; the hand solver, stick-skeleton
posing and neutral-stand records are archived there too.

## Phases

### Phase 0 — asset conditioning

Export 12 pieces, board, table, tunnel and trainer; write the manifest; verify
triangles, texture sizes, origins, no absolute paths, trainer height and no
animations. The trainer GLB has one static pose only.

Exit checks: 16 GLBs exist; total ≤ 20 MB; no texture > 2048; trainer is 1.72 m
and static; no player-body asset is produced; `python -m pytest tests -q` still
green.

### Phase 1 — camera-only stage

Create `Main3D.tscn` with the compact room, table, board and trainer, one
`PovCamera`, one pendant spot and the three POV poses. Tune the seated board
framing, trainer cut, leaned framing and 0.7 s lean. Verify:

- board ≈69% width / ≈46% height seated, ≈88% width / ≈49% height leaned;
- trainer is head-to-waist in the trainer cut, centered behind the table;
- only the trainer is an unlit silhouette; other surfaces use normal PBR;
- no player body, no hands and no camera-inside-head case;
- the lean clears the table edge;
- the trainer cut is a clean tilt from the seated board;
- 60 fps at 1280 × 820.

### Phase 2 — board and picking

Replace the 2D board with the SubViewportContainer and `BoardView3D`; add the
64-instance highlight MultiMesh, piece tweens, captures and promotion; enable
picking only in the leaned pose. The seated board click starts the lean. The
trainer shot swallows board clicks and returns to the seated board.

### Phase 3 — trainer presence

Place the static trainer model and wire the seated-only trainer cut to the
dialogue/TTS deadline. No animation; one talking-pack pose is visible at a time
and the pose only changes at deterministic conversation beats. When the line
ends, return to the seated board. A line while leaned in does not move the
camera.

### Phase 4 — finish and ship gate

Texture compression, draw-call count, shadow audit, Windows export, attribution
package. Before shipping, close the QBX licence pin by capturing the creator's
exact statements and redistribution terms; if they do not cover the release,
replace the trainer with a licensed fully modeled character (Ellie is the
fallback) or remove the model from the release.

## Budgets

| Budget | Target | Current estimate |
| --- | ---: | --- |
| Triangles | ≤ 220k | ≈237k (101k chess + 59k tunnel + 36k table + 41k trainer); trainer triangles exceed the earlier polygon-based estimate |
| Draw calls | ≤ 30 | tunnel joins to ~6–10; chess 12 pieces + board; table 1; trainer 1 |
| GLB on disk | ≤ 20 MB | table dominates until its textures are reduced |
| Texture memory | ≤ 40 MB | table 3 × 2048; tunnel ≤ 2048 |
| Frame | 60 fps at 1280 × 820 | not measured |

## Risks

1. **QBX licence pin.** The pack has no licence file and no named licence. The
   creator's public "free" statements are recorded as `QBX-LIC-PIN-01`; capture
   the exact statements and redistribution terms before release. Treat the
   trainer as development-only until then.
2. **QBX is a blank body mesh.** It is untextured and has no designed outfit;
   that is the intended treatment, not a missing asset. The black matte material
   makes it a stylised statue. If a fully modeled trainer is required later,
   use Ellie and accept its heavier rig.
3. **Missing QBX textures.** The source materials reference textures that are
   not embedded; the black override is mandatory for the current treatment.
4. **No player body.** This is intentional. There are no hands, forearms or
   seated pose to tune, and no camera-inside-head risk. Do not reintroduce the
   second instance to “fix” framing.
5. **Trainer cut and lean can fight.** The trainer cut is seated-only. A line
   while leaned in is audio-only; leaning in during a trainer line dismisses
   the cut. Preserve the lean target.
6. **Table textures** still make a 77.7 MB GLB until downscaled.
7. **Tunnel (if used).** It has mixed normals and 97 objects; join and verify
   inside faces before making it the final environment.
8. **Static trainer may read as a blank statue.** The pendant cone and matte
   black material are part of the look; review it before adding any animation.
9. **Camera-only POV means no visual hands.** If the game later needs a hand
   model, it is a separate local prop, not a full player avatar.

## Next step

The camera-only POV, compact-room blockout and static placeholder trainer are
wired together. The next step is to replace the blockout with the playable 3D
stage and move piece presentation and board picking into it. Then condition the
table, chess set and final environment. Nothing in `submission/`, `forge/` or the
contest gates is touched.
