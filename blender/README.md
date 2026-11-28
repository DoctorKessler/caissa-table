# Blender art pipeline

# Blender art pipeline

> **Status (2026-11-25):** The hand/pose authoring pipeline and the trainer pose
> packs were archived off-project on 2026-11-25. This page covers what remains:
> the `caissa_table.blend` scaffold, the static placeholder trainer source
> (`trainer_static.blend`), the MCP listener and the GLB export contract. The
> archive beside the project is `_archive-caissa-hand-pipeline-2026-11-25/`.

`blender/caissa_table.blend` is the project scaffold: collections, a camera, a
light rig and relative export properties. It intentionally contains no geometry.
The trainer source is `blender/trainer_static.blend`; the original external QBX
pack stays outside the repository. Blender exports GLBs into
`game/godot/assets/models/`; Godot imports them and stores its settings in
`.import` sidecars. Each source `.blend` remains the source of truth for its
modelling, materials, rigs and animation.

This directory is development tooling, not game runtime.

## What is installed

| Piece | Value |
| --- | --- |
| Blender | 5.2.3 LTS (build 2026-10-22), `C:/Program Files/Blender Foundation/Blender 5.2` |
| MCP addon | **MCP for Blender** 2.0, protocol 16, by Siddharth Ahuja |
| Addon path | `%APPDATA%/Blender Foundation/Blender/5.2/scripts/addons/blender_mcp.py` |
| Addon listener | `127.0.0.1:9876` (loopback only) |
| Project file | `blender/caissa_table.blend` |
| GLB destination | `game/godot/assets/models/` |
| MCP server | installed and launched by the agent/client from https://mcp-for-blender.com/; **not** vendored or managed by this repo |

The add-on was already installed globally on this machine. It is not copied into
this repository and must not be redistributed with the game. Blender itself is a
GPL build tool; art assets are separate from Blender's code.

## Open the project

```bash
python scripts/open_blender.py
# or print the plan without launching or switching
python scripts/open_blender.py --print-only
```

The launcher reads `BLENDER_PATH` and `BLENDER_PROJECT` if set, otherwise uses
the paths above. It does not wait for Blender to close. Before launching, it
probes `BLENDER_HOST:BLENDER_PORT` (default `127.0.0.1:9876`) with the add-on
handshake and reuses the Blender process that already owns that listener.

### Reuse and safe scene switching

`open_blender.py` never starts a second Blender just because the project is not
already loaded. When the MCP owner is running:

- **Project already open** — it exits 0 and starts nothing. If that project has
  unsaved changes, it asks for Ctrl+S instead of reloading it.
- **Another clean file open** — it asks that process to open
  `blender/caissa_table.blend` with `wm.open_mainfile`; no second listener is
  created.
- **Unsaved changes in another file** (`bpy.data.is_dirty`) — it refuses to
  switch, exits 1, and changes nothing. The same check covers an untitled scene.
- **Port occupied by a non-MCP process or an unresponsive listener** — it exits
  1 and asks you to inspect or close that process. It does not gamble on a
  second listener.

The safe switch procedure for unsaved work is:

1. Switch to the running Blender window and read the title bar. If it is already
   `caissa_table.blend`, save it with **Ctrl+S**; it does not need to be reopened.
2. If it is another file, save it with **Ctrl+S**, or use **File > Save As** to
   write a separate copy when the original must remain unchanged. For an
   untitled/scratch scene, **Save As** is required.
3. Confirm the title bar no longer shows an unsaved-change marker.
4. Run `python scripts/open_blender.py` again. It reuses the same Blender process
   and opens the project; the MCP listener remains `127.0.0.1:9876`.

The equivalent manual route is **File > Open** after step 3. Do not use
`scripts/setup_blender_project.py --force` while unsaved work exists; it rebuilds
the staging file and intentionally discards the current scene. `--print-only`
shows what the launcher would do without launching or switching anything.

To rebuild the staging file after changing `scripts/setup_blender_project.py`:

```bash
"C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" \
  --background --factory-startup --python-exit-code 1 \
  --python scripts/setup_blender_project.py
```

The setup script **opens and patches an existing file**. `--force` discards the
current scene and rebuilds it from factory settings; do not use it on a file with
unsaved work.

The scene carries project-relative paths, so it survives a move to another drive:

| Scene property | Value |
| --- | --- |
| `project_root` | `//..` |
| `godot_asset_dir` | `//../game/godot/assets/models` |
| `blender_export_dir` | `//exports` |
| `render_dir` | `//renders` |
| `pipeline` | Blender 5.2 LTS → glTF 2.0 GLB → Godot 4.7 .NET |
| `unit_scale_m` | `1.0` |

Collections: `CHESSBOARD`, `PIECES`, `CHARACTERS`, `PROPS`, `LIGHTING`,
`CAMERAS`, `EXPORT`. A camera and a three-point area-light rig are included so a
new object is immediately renderable.

## MCP: two hops, not HTTP

There are two different things called "the MCP":

1. **The add-on's TCP listener** inside the open Blender process, on
   `127.0.0.1:9876`. It accepts JSON commands and executes them on Blender's main
   thread.
2. **The MCP server** that the agent/client launches. It speaks MCP (stdio) to the
   agent and JSON over TCP to the add-on. Its install and configuration belong to
   the client, not to this repository.

The listener does **not** speak HTTP. `curl http://127.0.0.1:9876` will time out;
that is expected. Use the project's small client instead:

```bash
python scripts/blender_mcp_ping.py
python scripts/blender_mcp_ping.py --command get_addon_info
python scripts/blender_mcp_ping.py --command get_scene_info
```

A healthy ping returns:

```json
{
  "result": { "pong": true },
  "status": "success"
}
```

`get_addon_info` was designed as the version/capability handshake. It reports
the add-on version, protocol version, Blender version and the always-available
capabilities.

### Wire format

- Connect to `127.0.0.1:9876`.
- Send one complete JSON object: `{"type": "<command>", "params": {...}}`.
- The reply is one JSON object with no message delimiter. Read until the buffer
  parses as JSON.
- Commands are queued and run one at a time on Blender's main thread. Keep the
  socket open while a slow command (import, boolean, export) runs; do not
  pipeline unrelated commands.
- A modal operator or a busy UI can delay execution until Blender is free.

### Commands useful for this project

| Command | Params | Use |
| --- | --- | --- |
| `ping` | `{}` | liveness; does not touch scene data |
| `get_addon_info` | `{}` | version/protocol handshake |
| `get_scene_info` | `{}` | scene name, object/material counts, first objects |
| `list_scene_items` | `{"query": "", "limit": 30}` | find objects, materials, collections |
| `get_object_info` | `{"name": "..."}` | transforms, bounds, materials |
| `get_world_state_snapshot` | `{}` | bounded scene snapshot for review |
| `get_viewport_screenshot` | `{}` | visual check of the current viewport |
| `export_scene` | see below | write GLB/FBX to the Godot asset directory |
| `execute_code` | `{"code": "..."}` | arbitrary Python; use sparingly |

The add-on also exposes asset-marketplace and paid-generation commands
(Poly Haven, Sketchfab, Hyper3D/Rodin, Meshy, Tripo, World Labs). They are off by
default and are **not** part of this setup. Do not enable or spend on them
without the user's approval, and record any imported asset's licence in
`docs/SOURCE_LEDGER.md`.

### Export a GLB

Use forward slashes in JSON paths. Export named objects together with their
children; apply modifiers unless the object is a rig or has shape keys.

```bash
python scripts/blender_mcp_ping.py --command export_scene --params-json \
  '{"filepath":"C:/path/to/repo/game/godot/assets/models/piece_white_king.glb","format":"glb","object_names":["piece_white_king"],"apply_modifiers":true}'
```

From inside Blender's Python console, the same operation is:

```python
bpy.ops.export_scene.gltf(
    filepath="//../game/godot/assets/models/piece_white_king.glb",
    export_format="GLB",
    use_selection=True,
    export_apply=True,
    export_animations=True,
    export_yup=True,
)
```

`export_scene` creates parent directories. A successful reply includes `path`,
`bytes`, `selection_only` and the exported object names. A 0-byte or unexpectedly
small GLB means the selection was empty or the export was cancelled; check
`bytes`, not just the status.

## Asset contract

- **Scale:** 1 Blender unit = 1 metre. A chessboard square is about 0.055 m;
  a king is about 0.09–0.10 m tall. Model at real scale and keep the table
  origin at `(0, 0, 0)`.
- **Axes:** Blender is +Z up; GLB is exported +Y up. Godot is +Y up, -Z forward.
  Do not rotate the model to compensate by hand; let `export_yup=True` do it.
- **Origin:** each piece's base sits on `Z=0`, centred on its own footprint, so
  Godot can place it on a square without an offset.
- **Transforms:** apply location/rotation/scale before export. Avoid negative
  scale; it flips normals.
- **Modifiers:** apply them for static meshes. Set `apply_modifiers=false` for
  rigged meshes with shape keys if applying would destroy the rig.
- **Naming:** lowercase snake_case, no version suffixes:
  `board_table.glb`, `piece_white_king.glb`, `char_caissa.glb`, `prop_cup.glb`.
- **Materials:** Principled BSDF, packed or project-relative textures, no
  absolute texture paths. One material per logical part; reuse shared materials.
- **Budget:** keep the whole table set lean enough for the 12 GB GPU to render
  alongside llama.cpp and Chatterbox. Prefer a few thousand triangles per piece
  and one 1K–2K texture atlas over per-piece 4K textures.
- **Animation:** name actions (`idle`, `speak`, `win`, `lose`) and keep the rig's
  rest pose neutral. Test the GLB in Godot before wiring it into `GameRoot.cs`.

Godot's importer writes `.import` files next to the GLB. Commit the GLB and its
`.import` sidecar together once the asset is accepted; do not commit temporary
exports or Blender backups.

## Static character posing (archived)

The stick-skeleton body route, the angle-defined neutral stand and the repeatable
hand/pose pipeline were archived off-project on 2026-11-25 together with the
trainer pose packs. They are not part of the current repository; the current
playable trainer is the separate 3D pose model described below.

## Current Zero and panoramic sky

The playable stage uses the approved QBX pose library at
`artifacts/qbx_talking_pose_library_2026-11-25.blend`. Run Blender 5.3 with
`scripts/export_zero_3d_poses.py` to bake the eleven approved actions into two
meshes with morph targets in `game/godot/assets/models/zero_3d_poses.glb`.
The exporter verifies the source hash, approved actions and mesh topology and
does not save the source. The earlier archived pose packs remain untouched.

`scripts/build_pocket_dimension_panorama.py` creates the independent editable
`blender/pocket_dimension_panorama.blend` and its 4K equirectangular PNG.
It uses direction-based procedural world nodes and a Cycles panoramic camera;
it does not change `caissa_table.blend` or depend on the earlier video.

## Phase 6 chess set

The release board is the project owner's chess set, copied from
`C:/Users/cvmat/Desktop/Chess Blender Assets/Chess set.blend` to
`blender/phase6_chess_set.blend`. The original desktop file is left untouched.
The source is normalized uniformly at `0.022357` m per Blender unit; the playing
surface is 0.44 m wide with 55 mm squares. A 180-degree in-plane rotation puts
a1 at the near left and h8 at the far right. Canonical piece node names are
recorded in `blender/phase6_chess_set_manifest.json`.

The Godot export is
`game/godot/assets/models/phase6_chess_set.glb`. Its 32 named piece meshes are
repositioned from referee occupancy at runtime. Keep this source separate from
`blender/caissa_table.blend`, which remains the original art-pipeline scene.
The source and export hashes are recorded in `docs/SOURCE_LEDGER.md`.

## Phase 6 chess set

The release board is the project owner's chess set, copied from
`C:/Users/cvmat/Desktop/Chess Blender Assets/Chess set.blend` to
`blender/phase6_chess_set.blend`. The original desktop file is left untouched.
The source is normalized uniformly at `0.022357` m per Blender unit; the playing
surface is 0.44 m wide with 55 mm squares. A 180-degree in-plane rotation puts
a1 at the near left and h8 at the far right. Canonical piece node names are
recorded in `blender/phase6_chess_set_manifest.json`.

The Godot export is
`game/godot/assets/models/phase6_chess_set.glb`. Its 32 named piece meshes are
repositioned from referee occupancy at runtime. Keep this source separate from
`blender/caissa_table.blend`, which remains the original art-pipeline scene.
The source and export hashes are recorded in `docs/SOURCE_LEDGER.md`.

## Review loop

1. Open `blender/caissa_table.blend`.
2. Model in the matching collection; keep the `EXPORT` collection for origin
   helpers only.
3. Save, then export one object to `game/godot/assets/models/`.
4. In Godot, let the editor import, open the model, check scale, origin, materials
   and animation.
5. If the asset will ship, add its source/licence to `docs/SOURCE_LEDGER.md` and
   record the exported file's hash if it is a pinned third-party asset.

Use `get_viewport_screenshot` only when a visual check is requested; it captures
the current viewport, not an arbitrary camera render.

## Troubleshooting

| Symptom | Cause | Fix |
| --- | --- | --- |
| `ConnectionRefusedError` / "not listening" | Blender closed, or the add-on's server is stopped | Open Blender, sidebar → **MCP for Blender** → **Connect** |
| `curl` to 9876 hangs | It is a raw TCP socket, not HTTP | Use `scripts/blender_mcp_ping.py` |
| Request times out | Modal operator, render, or a long import holds the main thread | Finish/cancel the modal, then retry |
| `cannot start server in background mode` | The add-on refuses to listen under `blender -b` | Run the GUI; use headless Blender only for the setup/export scripts |
| Reply is `Unknown command type` | Wrong command name or an integration that is disabled | Check `get_addon_info`; use a base command |
| Empty or tiny GLB | Nothing selected / export cancelled | Pass `object_names`, check `bytes` and Godot's import log |
| MCP client sees Blender but commands fail | Protocol mismatch | `get_addon_info` must report protocol 16; update the add-on/server together |

## Safety and licensing

- The listener is **loopback only**. Do not enable **Allow Remote Connections**;
  the add-on has no authentication or encryption and `execute_code` is arbitrary
  Python in the Blender process.
- Do not paste API keys, tokens or personal data into an MCP prompt. The add-on
  stores third-party keys in Blender preferences, outside this repo.
- Generated or marketplace assets have their own licences. Record the source,
  licence and hash before shipping. Do not assume an asset is CC0 because a
  search result says so.
- The local add-on copy declares no licence file; treat it as an unaudited
  development dependency. Audit it before redistributing anything from it.
- Blender is GPL-licensed software used as a build tool. That does not make the
  exported art GPL, but do not bundle Blender itself with the game without
  satisfying its licence.
