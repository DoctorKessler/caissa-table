# Scene asset attribution

Caissa's Table includes modified versions of three 3D assets published on
[BlendSwap](https://blendswap.com/) and the QBX Pose Asset Pack. This notice is
shipped beside `CaissaGame.exe` as `ATTRIBUTION.md`.

The game's source code, UI, audio and other original content are not covered by
the scene-asset licences below. Each entry identifies the original work, its
author, the licence published with it, and the changes made for this game.

## Licence pin — QBX trainer (QBX-LIC-PIN-01)

Status: **open**.

The trainer is the QBX Pose Asset Pack v1.1. The pack contains no licence file
and does not name a licence. The creator's public posts describe it as free:

- "A free Pose Asset Pack for Blender." — https://qbx.gumroad.com/l/qbxpap
- "The .blend file is up for free..." — Blender Artists, 2024-05-21,
  https://blenderartists.org/t/is-there-a-pose-library-where-i-can-download-and-install-poses-into-blender/590923/8
- "freely available QBX Pose Asset Pack for Blender." — Reddit, 2024-05-21,
  https://www.reddit.com/user/qbxpapreddit/comments/1cxau91/free_pose_asset_pack_for_blender

**Pin:** capture the exact statements and confirm redistribution/commercial
terms for the v1.1 pack before release. This is a development-use note, not a
named licence.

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

## Simple Classic Table — Kuimi3D.com

- Source: https://blendswap.com/blend/27509
- Author: Kuimi3D.com — https://blendswap.com/profile/1349338
- Licence: CC-BY, as published on the source page.
- Changes: scaled ×1.30 (0.753 m high); the three 4096² textures downscaled to
  2048²; exported as one GLB.

## Trainer — QBX Pose Asset Pack v1.1

- Source: https://qbx.gumroad.com/l/qbxpap
- Author: QBX — https://qbx.gumroad.com/
- Licence: no formal licence text; the creator publicly describes the pack as
  free. See `QBX-LIC-PIN-01`, status **open**.
- Changes: selected the `Female` blank body and `Idle 01 F` pose; applied the
  armature and corrective-smooth modifiers to bake the pose; removed the
  armature, male meshes, cameras and all pose actions; joined the blank body and
  briefs shell; replaced all nine materials with one matte black PBR material;
  applied transforms and scaled to 1.72 m; exported as one static
  `char_trainer.glb` with no animations or skins.
- The six-pose talking and thinking packs built during development were archived
  off-project on 2026-11-25 and are not part of this release.

## Licence notes

- The three CC-BY entries use the licence published on their BlendSwap pages.
  Those pages label it "CC-BY" without a version number, so no version is
  asserted here.
- The trainer has no formal licence. The creator's public free statements are
  recorded in the open `QBX-LIC-PIN-01`; the pin is not a licence grant.
- CC-BY requires credit, a licence link and an indication of changes; this file
  provides them for the three BlendSwap scene assets. The trainer remains
  development-only until the pin is closed.
- The source `.blend` files are not redistributed. Their hashes are recorded in
  the project's `docs/SOURCE_LEDGER.md`.
