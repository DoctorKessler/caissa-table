"""Create or refresh the workspace Blender staging file.

Run this with Blender, not the lab CPython:

    "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" \
        --background --factory-startup --python scripts/setup_blender_project.py

The file lives at ``blender/caissa_table.blend``. It is a deliberately empty
stage: collections, a camera, a three-point light rig, project-relative paths
and a PIPELINE text block that the next artist or agent can read inside Blender.

Existing files are opened and patched in place. Pass ``--force`` to discard the
current scene and rebuild it from factory settings; this destroys unsaved art,
so only use it on a file whose contents you do not need.

Outputs one ``BLENDER_SETUP {json}`` line. Exits non-zero on a missing directory
or a failed save, which ``--python-exit-code 1`` turns into a Blender failure.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[1]
BLEND = ROOT / "blender" / "caissa_table.blend"
EXPORT_DIR = ROOT / "blender" / "exports"
RENDER_DIR = ROOT / "blender" / "renders"
GODOT_ASSET_DIR = ROOT / "game" / "godot" / "assets" / "models"

COLLECTIONS = (
    "CHESSBOARD",
    "PIECES",
    "CHARACTERS",
    "PROPS",
    "LIGHTING",
    "CAMERAS",
    "EXPORT",
)

PIPELINE_NOTES = """A PIECE BETWEEN WORLDS - ART PIPELINE

Source of truth: this .blend. Export GLBs; never edit an imported GLB by hand.

Collections
  CHESSBOARD  board, squares, inlays
  PIECES      white and black chess pieces
  CHARACTERS  Caissa and the opponent busts / rigs
  PROPS       table, cloth, cups, set dressing
  LIGHTING    lights only
  CAMERAS     cameras only
  EXPORT      table origin and export helpers

Units and axes
  1 Blender unit = 1 metre. Blender is +Z up.
  glTF export uses +Y up (export_yup=True); Godot 4.x is +Y up, -Z forward.
  Model on the floor at the origin: the piece's base sits at Z=0.

Naming
  board_table.glb, piece_white_king.glb, char_caissa.glb, prop_cup.glb
  Lowercase snake_case, no spaces, no version suffixes in the filename.

Export
  Select an object (or use object_names through MCP export_scene), apply
  transforms and modifiers, then write to:
    game/godot/assets/models/<name>.glb
  Godot imports the GLB and stores its settings in a .import sidecar.

Safety
  The MCP listener is loopback-only. execute_code runs arbitrary Python inside
  Blender; never enable remote binding and never paste secrets into a prompt.
  Paid asset generators (Meshy, Tripo, Hyper3D, World Labs) are opt-in and are
  not part of this project's setup. Do not spend quota without approval.

Read blender/README.md for the MCP protocol and troubleshooting.
"""


def _force() -> bool:
    return "--force" in sys.argv


def _collection(name: str):
    collection = bpy.data.collections.get(name)
    if collection is None:
        collection = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(collection)
    return collection


def _look_at(obj, target) -> None:
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def _camera(scene) -> None:
    data = bpy.data.cameras.get("TableCamera") or bpy.data.cameras.new("TableCamera")
    data.lens = 50.0
    obj = bpy.data.objects.get("TableCamera")
    if obj is None:
        obj = bpy.data.objects.new("TableCamera", data)
        _collection("CAMERAS").objects.link(obj)
    obj.location = (0.0, -1.7, 1.35)
    _look_at(obj, (0.0, 0.0, 0.72))
    scene.camera = obj


def _area_light(name: str, location, energy: float, size: float, target) -> None:
    data = bpy.data.lights.get(name) or bpy.data.lights.new(name, "AREA")
    data.energy = energy
    data.shape = "DISK"
    data.size = size
    obj = bpy.data.objects.get(name)
    if obj is None:
        obj = bpy.data.objects.new(name, data)
        _collection("LIGHTING").objects.link(obj)
    obj.location = location
    _look_at(obj, target)


def _lighting() -> None:
    _area_light("Key", (-1.2, -1.4, 2.1), 420.0, 1.4, (0.0, 0.0, 0.7))
    _area_light("Fill", (1.5, -1.0, 1.7), 180.0, 1.8, (0.0, 0.0, 0.7))
    _area_light("Rim", (0.3, 1.8, 2.3), 320.0, 1.2, (0.0, 0.0, 0.8))


def _world(scene) -> None:
    world = bpy.data.worlds.get("CaissaWorld") or bpy.data.worlds.new("CaissaWorld")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    if background is not None:
        background.inputs["Color"].default_value = (0.025, 0.03, 0.04, 1.0)
        background.inputs["Strength"].default_value = 0.35
    scene.world = world


def _notes() -> None:
    notes = bpy.data.texts.get("PIPELINE") or bpy.data.texts.new("PIPELINE")
    notes.clear()
    notes.write(PIPELINE_NOTES)
    notes.use_fake_user = True


def main() -> int:
    for directory in (BLEND.parent, EXPORT_DIR, RENDER_DIR, GODOT_ASSET_DIR):
        directory.mkdir(parents=True, exist_ok=True)

    existed = BLEND.exists()
    if existed and not _force():
        bpy.ops.wm.open_mainfile(filepath=str(BLEND))
        action = "updated"
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        action = "rebuilt" if existed else "created"

    scene = bpy.context.scene
    scene.name = "CaissaTable"
    for name in COLLECTIONS:
        _collection(name)

    _camera(scene)
    _lighting()
    _world(scene)
    _notes()

    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    scene.render.fps = 30
    scene.render.fps_base = 1.0
    scene.render.resolution_x = 1920
    scene.render.resolution_y = 1080
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.filepath = "//renders/caissa_"

    # Relative to this .blend, so the project works on another drive or machine.
    scene["project_root"] = "//.."
    scene["godot_asset_dir"] = "//../game/godot/assets/models"
    scene["blender_export_dir"] = "//exports"
    scene["render_dir"] = "//renders"
    scene["pipeline"] = "Blender 5.2 LTS -> glTF 2.0 GLB -> Godot 4.7 .NET"
    scene["gltf_up_axis"] = "+Y"
    scene["blender_up_axis"] = "+Z"
    scene["unit_scale_m"] = 1.0
    scene["asset_contract"] = (
        "GLB 2.0, +Y up, metres, origin at floor, transforms and modifiers applied"
    )

    bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=str(BLEND))

    print(
        "BLENDER_SETUP "
        + json.dumps(
            {
                "action": action,
                "blend": str(BLEND),
                "blend_exists": BLEND.exists(),
                "collections": list(COLLECTIONS),
                "export_dir": str(EXPORT_DIR),
                "godot_asset_dir": str(GODOT_ASSET_DIR),
                "blender_version": bpy.app.version_string,
            },
            sort_keys=True,
        )
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
