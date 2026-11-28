"""Export the owner's complete white knight from the open Blender scene.

Run Blender in background with the original chess-set blend open, followed by
``--python scripts/export_original_knight.py -- OUTPUT.glb``. The original
scene is never saved. The export applies its mirror, bevel and subdivision
modifiers and leaves the geometry in object-local coordinates, in glTF Y-up.
The script exits with an error if the knight or output path is missing.
"""

import sys

import bpy
from mathutils import Matrix

if "--" not in sys.argv or len(sys.argv[sys.argv.index("--") + 1 :]) != 1:
    raise ValueError("Pass exactly one output GLB path after --")
output_path = sys.argv[sys.argv.index("--") + 1]
knight = bpy.data.objects.get("White knight")
if knight is None or knight.type != "MESH":
    raise ValueError("The open source scene must contain the White knight mesh")
bpy.ops.object.select_all(action="DESELECT")
knight.select_set(True)
bpy.context.view_layer.objects.active = knight
knight.matrix_world = Matrix.Identity(4)
bpy.ops.export_scene.gltf(
    filepath=output_path,
    export_format="GLB",
    use_selection=True,
    export_apply=True,
    export_materials="NONE",
    export_animations=False,
    export_yup=True,
)
