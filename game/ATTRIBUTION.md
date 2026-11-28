# Scene asset attribution

A Piece Between Worlds includes modified versions of three 3D assets published on
[BlendSwap](https://blendswap.com/) and the QBX Pose Asset Pack. This notice is
shipped beside `CaissaGame.exe` as `ATTRIBUTION.md`.

The game's source code, UI, audio and other original content are not covered by
the scene-asset licences and permission below. Each entry identifies the
original work, its author, the licence or permission recorded for it, and the
changes made for this game.

## Metro Tunnel — Maxpath

- Source: https://blendswap.com/blend/10986
- Author: Maxpath — https://blendswap.com/profile/19439
- Licence: CC-BY, as published on the source page.
- Changes: scaled ×1.65 on X/Z only; meshes joined by material; the embedded
  camera and lamp removed; 22 sub-floor paper objects removed; textures
  downscaled. The third-party BioShock poster texture on three small planes was
  removed and is not redistributed; those planes use a replacement material.

## Chess set — Phuong2647

- Source: https://blendswap.com/blend/29244
- Author: Phuong2647 — https://blendswap.com/profile/1521418
- Licence: CC-BY, as published on the source page.
- Changes: board and pieces re-origined and scaled ×0.02236 (0.44 m board,
  55 mm squares); materials rebuilt; exported as a board and 12 piece GLBs.

## Project chess set — project owner

- Source: `blender/phase6_chess_set.blend`, authored for this project by its owner.
- Export: `game/godot/assets/models/phase6_chess_set.glb`.
- Changes: normalized to a 0.44 m playing surface with 55 mm squares; rotated
  180° in-plane so a1 is light at the near left; exported with canonical piece
  node names for referee-driven placement. The source hash and export hash are
  recorded in `docs/SOURCE_LEDGER.md`.

## Simple Classic Table — Kuimi3D.com

- Source: https://blendswap.com/blend/27509
- Author: Kuimi3D.com — https://blendswap.com/profile/1349338
- Licence: CC-BY, as published on the source page.
- Changes: scaled ×1.30 (0.753 m high); the three 4096² textures downscaled to
  2048²; exported as one GLB.

## Trainer — QBX Pose Asset Pack v1.1

- Source: https://qbx.gumroad.com/l/qbxpap
- Author: QBX — https://qbx.gumroad.com/
- Permission (`QBX-LIC-PIN-01`): **closed** (recorded 2026-11-25). QBX's exact
  written response was:
  > "Yeah, man, you can use it however you'd like. I haven't touched it in a long
  > time."
  No CC0/CC-BY licence has been agreed, so the pack is not labelled as one.
  QBX is credited here.
- Changes: selected the `Female` blank body and `Idle 01 F` pose; applied the
  armature and corrective-smooth modifiers to bake the pose; removed the
  armature, male meshes, cameras and all pose actions; joined the blank body and
  briefs shell; replaced all nine materials with one matte black PBR material;
  applied transforms and scaled to 1.72 m; exported as one static
  `char_trainer.glb` with no animations or skins.
- The six-pose talking and thinking packs built during development were archived
  off-project on 2026-11-25 and are not used by the game. The current Zero pose
  model below is a separate morph-target export.

## Zero presentation poses — QBX Pose Asset Pack v1.1

- Source and author: the QBX pack and permission recorded in the Trainer section
  above. No CC0 or CC-BY licence is claimed.
- Included artifact: `game/godot/assets/models/zero_3d_poses.glb`.
- Changes: exported two untextured meshes with a neutral basis and ten morph
  targets from the approved pose library. It uses the same QBX source and
  permission as the trainer silhouette; the source and artifact hashes are
  recorded in `docs/SOURCE_LEDGER.md`.

## Licence notes

- Conversation memory uses `all-MiniLM-L6-v2` by sentence-transformers,
  converted to GGUF by second-state, revision
  `544f204f2eaa2d71361ffc74d6df7170285b286a`, Apache-2.0. The model SHA-256 is
  `797b70c4edf85907fe0a49eb85811256f65fa0f7bf52166b147fd16be2be4662`.
  Sources: https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2 and
  https://huggingface.co/second-state/All-MiniLM-L6-v2-Embedding-GGUF .
  The Apache licence text is included as `licenses/Apache-2.0.txt`.

- The three CC-BY entries use the licence published on their BlendSwap pages.
  Those pages label it "CC-BY" without a version number, so no version is
  asserted here.
- CC-BY requires credit, a licence link and an indication of changes; this file
  provides them for the three BlendSwap scene assets. The trainer is not labelled
  CC0 or CC-BY until a licence is agreed.
- The third-party source `.blend` files are not redistributed. The project
  owner's chess-set source is included with this repository; its hashes are
  recorded in `docs/SOURCE_LEDGER.md`.
