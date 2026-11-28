"""Bake Zero's approved rig poses into a morphable GLB without saving the source.

Run Blender 5.3 in background with the approved pose-library blend open, then
``--python scripts/export_zero_3d_poses.py -- OUTPUT.glb``. This verifies the
source hash and pose list against the checked-in export config and library
manifest, evaluates both body meshes for every approved action, and requires
identical vertex topology before creating shape keys. Missing or inconsistent
inputs abort rather than exporting a partial character.
"""
import hashlib
import json
import sys
from pathlib import Path

import bpy
from mathutils import Matrix

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
from export_character_pose_sprites import apply_action


def main():
    args = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    if len(args) != 1:
        raise ValueError("Pass exactly one output GLB path after --")
    config = json.loads((ROOT / "config/character-pose-export.json").read_text(encoding="utf-8"))
    source = ROOT / config["source_library"]
    manifest = json.loads((ROOT / config["source_manifest"]).read_text(encoding="utf-8"))
    if Path(bpy.data.filepath).resolve() != source.resolve():
        raise RuntimeError("Open the configured approved pose library before exporting")
    digest = hashlib.sha256(source.read_bytes()).hexdigest()
    if digest != manifest["library"]["sha256"]:
        raise RuntimeError("Pose library hash does not match its approved manifest")
    poses = config["poses"]
    approved = {p["name"] for p in manifest["poses"] if p["status"] == "approved"}
    if {p["action"] for p in poses} != approved:
        raise RuntimeError("Configured and approved action sets differ")
    rig = bpy.data.objects.get(config["rig_object"])
    if rig is None or rig.type != "ARMATURE":
        raise RuntimeError("The approved Female armature is missing")
    sources = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not sources:
        raise RuntimeError("No source body meshes were found")
    basis = next(p for p in poses if p["id"] == "neutral_1")
    apply_action(rig, basis["action"], 0)
    depsgraph = bpy.context.evaluated_depsgraph_get()
    exported = []
    for source_object in sources:
        evaluated = source_object.evaluated_get(depsgraph)
        mesh = bpy.data.meshes.new_from_object(evaluated, depsgraph=depsgraph)
        obj = bpy.data.objects.new("Zero_" + source_object.name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        obj.matrix_world = source_object.matrix_world.copy()
        obj.shape_key_add(name="Basis")
        topology = tuple(tuple(polygon.vertices) for polygon in mesh.polygons)
        exported.append((source_object, obj, topology))
    for pose in poses:
        if pose["id"] == "neutral_1":
            continue
        apply_action(rig, pose["action"], 0)
        depsgraph = bpy.context.evaluated_depsgraph_get()
        max_displacement = 0.0
        for source_object, target, topology in exported:
            evaluated = source_object.evaluated_get(depsgraph)
            temp = bpy.data.meshes.new_from_object(evaluated, depsgraph=depsgraph)
            try:
                if len(temp.vertices) != len(target.data.vertices):
                    raise RuntimeError(f"Topology changed for {source_object.name} / {pose['id']}")
                if tuple(tuple(polygon.vertices) for polygon in temp.polygons) != topology:
                    raise RuntimeError(f"Vertex indices changed for {source_object.name} / {pose['id']}")
                shape = target.shape_key_add(name=pose["id"])
                for index, vertex in enumerate(temp.vertices):
                    shape.data[index].co = vertex.co
                    max_displacement = max(max_displacement, (vertex.co - target.data.vertices[index].co).length)
            finally:
                bpy.data.meshes.remove(temp)
        if max_displacement < 0.00001:
            raise RuntimeError(f"Pose {pose['id']} did not deform the model")
    bpy.ops.object.select_all(action="DESELECT")
    for _, obj, _ in exported:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = exported[0][1]
    result = bpy.ops.export_scene.gltf(filepath=str(Path(args[0]).resolve()), export_format="GLB",
        use_selection=True, export_materials="NONE", export_animations=False,
        export_morph=True, export_morph_normal=True, export_yup=True)
    if "FINISHED" not in result or not Path(args[0]).is_file():
        raise RuntimeError("glTF export did not finish")
    print(f"ZERO_3D_EXPORT meshes={len(exported)} poses={len(poses)} source_sha256={digest}")


if __name__ == "__main__":
    main()
