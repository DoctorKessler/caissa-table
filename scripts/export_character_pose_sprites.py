"""Render the approved QBX pose library as production silhouette sprites.

Run inside Blender from the repository root:

  blender --background --factory-startup \
    artifacts/qbx_talking_pose_library_2026-11-25.blend \
    --python scripts/export_character_pose_sprites.py

Every approved action is applied at the approved frame without saving the
source file. The scene is rendered with the fixed approved orthographic camera,
a 500x700 RGBA canvas, transparent film and a single unlit black emission
material. The canvas is never cropped or recentered, so world-space padding is
preserved across the whole set.

The script writes grouped PNGs and a manifest into the configured Godot asset
directory. It refuses to run if the source library hash, approved action set or
required action names do not match the approved library manifest.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import sys
import traceback
from pathlib import Path

import bpy
from mathutils import Matrix, Vector

ROOT = Path(__file__).resolve().parent.parent


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--config",
        default="config/character-pose-export.json",
        help="Export configuration path relative to the repository root.",
    )
    parser.add_argument(
        "--only",
        default="",
        help="Optional comma-separated pose ids for a focused local test.",
    )
    return parser.parse_args(argv)


def load_json(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8"))


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def relative_to_root(path: Path) -> str:
    return path.resolve().relative_to(ROOT).as_posix()


def open_source(source_path: Path) -> None:
    current = Path(bpy.data.filepath).resolve() if bpy.data.filepath else None
    if current != source_path:
        bpy.ops.wm.open_mainfile(filepath=str(source_path))


def make_silhouette_material() -> bpy.types.Material:
    material = bpy.data.materials.new("Pose Silhouette Black")
    material.use_nodes = True
    nodes = material.node_tree.nodes
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.name = "Silhouette Output"
    emission = nodes.new("ShaderNodeEmission")
    emission.name = "Unlit Black Emission"
    emission.inputs["Color"].default_value = (0.0, 0.0, 0.0, 1.0)
    emission.inputs["Strength"].default_value = 1.0
    material.node_tree.links.new(emission.outputs["Emission"], output.inputs["Surface"])
    material.diffuse_color = (0.0, 0.0, 0.0, 1.0)
    return material


def configure_render(scene: bpy.types.Scene, config: dict) -> None:
    render = config["render"]
    camera_config = render["camera"]

    scene.render.engine = render["engine"]
    scene.render.resolution_x = int(render["width"])
    scene.render.resolution_y = int(render["height"])
    scene.render.resolution_percentage = int(render["resolution_percentage"])
    scene.render.film_transparent = bool(render["film_transparent"])
    scene.render.use_stamp = False
    scene.render.dither_intensity = float(render["dither_intensity"])
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.render.image_settings.compression = int(render["png_compression"])
    scene.view_settings.view_transform = render["view_transform"]
    scene.view_settings.look = render["view_look"]
    scene.view_settings.exposure = 0.0
    scene.view_settings.gamma = 1.0

    if getattr(scene, "eevee", None) is not None:
        try:
            scene.eevee.taa_render_samples = 16
        except (AttributeError, TypeError):
            pass

    world = scene.world
    if world is None:
        world = bpy.data.worlds.new("Pose Export Transparent World")
        scene.world = world
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    if background is not None:
        background.inputs["Color"].default_value = (0.0, 0.0, 0.0, 1.0)
        background.inputs["Strength"].default_value = 0.0

    old_camera = bpy.data.objects.get("Pose Export Camera")
    if old_camera is not None:
        bpy.data.objects.remove(old_camera, do_unlink=True)
    camera_data = bpy.data.cameras.new("Pose Export Camera")
    camera = bpy.data.objects.new("Pose Export Camera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    camera_data.type = camera_config["type"]
    camera_data.ortho_scale = float(camera_config["ortho_scale"])
    camera_data.clip_start = float(camera_config["clip_start"])
    camera_data.clip_end = float(camera_config["clip_end"])
    camera.location = tuple(float(v) for v in camera_config["location"])
    target = Vector(tuple(float(v) for v in camera_config["target"]))
    camera.rotation_euler = (target - camera.location).to_track_quat(
        "-Z", "Y"
    ).to_euler()

    scene.frame_start = int(render["frame"])
    scene.frame_end = int(render["frame"])


def apply_material_override(material: bpy.types.Material) -> list[bpy.types.Object]:
    meshes = []
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        obj.data.materials.clear()
        obj.data.materials.append(material)
        obj.hide_render = False
        meshes.append(obj)
    if not meshes:
        raise RuntimeError("No mesh objects found for the silhouette override.")
    return meshes


def apply_action(rig: bpy.types.Object, action_name: str, frame: int) -> None:
    action = bpy.data.actions.get(action_name)
    if action is None:
        raise RuntimeError(f"Approved action is missing: {action_name!r}")

    animation = rig.animation_data_create()
    animation.action = None
    for track in list(animation.nla_tracks):
        animation.nla_tracks.remove(track)
    for bone in rig.pose.bones:
        bone.matrix_basis = Matrix.Identity(4)

    animation.action = action
    slots = getattr(action, "slots", None)
    if slots:
        animation.action_slot = slots[0]
    bpy.context.scene.frame_set(frame)
    bpy.context.view_layer.update()


def write_manifest(
    config: dict,
    config_path: Path,
    source_path: Path,
    source_hash: str,
    source_manifest_path: Path,
    source_manifest: dict,
    output_dir: Path,
    selected_poses: list[dict],
) -> Path:
    groups = []
    for group in config["groups"]:
        ids = [
            pose["id"]
            for pose in selected_poses
            if pose["group"] == group["id"]
        ]
        groups.append(
            {
                "id": group["id"],
                "label": group["label"],
                "directory": group["directory"],
                "poses": ids,
            }
        )

    poses = []
    for pose in selected_poses:
        group = next(
            group for group in config["groups"] if group["id"] == pose["group"]
        )
        approved = next(
            entry
            for entry in source_manifest["poses"]
            if entry["name"] == pose["action"]
        )
        poses.append(
            {
                "id": pose["id"],
                "action": pose["action"],
                "status": approved["status"],
                "group": pose["group"],
                "texture": f"{group['directory']}/{pose['id']}.png",
                "tags": list(pose.get("tags", [])),
            }
        )

    render = config["render"]
    payload = {
        "schema": "caissa/character-pose-manifest/v1",
        "character_id": config["character_id"],
        "source": {
            "config": relative_to_root(config_path),
            "library": {
                "file": relative_to_root(source_path),
                "sha256": source_hash,
                "bytes": source_path.stat().st_size,
            },
            "manifest": {
                "file": relative_to_root(source_manifest_path),
                "schema": source_manifest.get("schema"),
                "approved_poses": len(source_manifest["poses"]),
            },
        },
        "canvas": {
            "width": int(render["width"]),
            "height": int(render["height"]),
            "format": "PNG",
            "color_mode": "RGBA",
        },
        "camera": {
            **render["camera"],
            "frame": int(render["frame"]),
        },
        "anchor": {
            "mode": "world_origin",
            "pixel": [int(v) for v in render["world_origin_pixel"]],
            "pixels_per_meter": float(render["pixels_per_meter"]),
            "anchor_tolerance_px": int(render["anchor_tolerance_px"]),
        },
        "silhouette": {
            "material": "unlit_emission",
            "color": [0.0, 0.0, 0.0, 1.0],
            "background": "transparent",
            "cropping": "none",
        },
        "groups": groups,
        "poses": poses,
    }

    manifest_path = output_dir / config["manifest_file"]
    manifest_path.write_text(
        json.dumps(payload, indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8",
    )
    return manifest_path


def main() -> None:
    args = parse_args()
    config_path = (ROOT / args.config).resolve()
    config = load_json(config_path)
    source_path = (ROOT / config["source_library"]).resolve()
    source_manifest_path = (ROOT / config["source_manifest"]).resolve()
    output_dir = (ROOT / config["output_directory"]).resolve()

    if not source_path.is_file():
        raise FileNotFoundError(f"Pose library not found: {source_path}")
    if not source_manifest_path.is_file():
        raise FileNotFoundError(
            f"Pose library manifest not found: {source_manifest_path}"
        )

    source_manifest = load_json(source_manifest_path)
    source_hash = sha256(source_path)
    expected_hash = source_manifest.get("library", {}).get("sha256")
    if expected_hash and source_hash != expected_hash:
        raise RuntimeError(
            "Source pose library hash does not match its approved manifest "
            f"({source_hash} != {expected_hash})"
        )

    approved = {
        entry["name"]: entry
        for entry in source_manifest.get("poses", [])
        if entry.get("status") == "approved"
    }
    configured_actions = {pose["action"] for pose in config["poses"]}
    if set(approved) != configured_actions:
        missing = sorted(set(approved) - configured_actions)
        extra = sorted(configured_actions - set(approved))
        raise RuntimeError(
            "Configured actions must exactly match the approved pose set; "
            f"missing={missing}, extra={extra}"
        )

    group_ids = {group["id"] for group in config["groups"]}
    if len(group_ids) != len(config["groups"]):
        raise RuntimeError("Pose export group ids must be unique.")
    pose_ids = [pose["id"] for pose in config["poses"]]
    if len(set(pose_ids)) != len(pose_ids):
        raise RuntimeError("Pose export ids must be unique.")
    for pose in config["poses"]:
        if pose["group"] not in group_ids:
            raise RuntimeError(
                f"Pose {pose['id']!r} references unknown group {pose['group']!r}"
            )

    only = {value.strip() for value in args.only.split(",") if value.strip()}
    selected_poses = [
        pose for pose in config["poses"] if not only or pose["id"] in only
    ]
    unknown_only = only - {pose["id"] for pose in config["poses"]}
    if unknown_only:
        raise RuntimeError(f"Unknown --only pose ids: {sorted(unknown_only)}")
    if not selected_poses:
        raise RuntimeError("No poses selected for export.")

    open_source(source_path)
    scene = bpy.context.scene
    rig = bpy.data.objects.get(config["rig_object"])
    if rig is None or rig.type != "ARMATURE":
        raise RuntimeError(f"Armature rig not found: {config['rig_object']!r}")

    configure_render(scene, config)
    material = make_silhouette_material()
    meshes = apply_material_override(material)
    output_dir.mkdir(parents=True, exist_ok=True)
    for group in config["groups"]:
        (output_dir / group["directory"]).mkdir(parents=True, exist_ok=True)

    render = config["render"]
    for pose in selected_poses:
        apply_action(rig, pose["action"], int(render["frame"]))
        group = next(
            group for group in config["groups"] if group["id"] == pose["group"]
        )
        target = output_dir / group["directory"] / f"{pose['id']}.png"
        scene.render.filepath = str(target)
        bpy.ops.render.render(write_still=True)
        if not target.is_file() or target.stat().st_size == 0:
            raise RuntimeError(f"Render did not produce {target}")
        print(
            f"EXPORTED {pose['id']} action={pose['action']!r} "
            f"group={pose['group']} path={relative_to_root(target)}"
        )

    manifest_path = write_manifest(
        config,
        config_path,
        source_path,
        source_hash,
        source_manifest_path,
        source_manifest,
        output_dir,
        selected_poses,
    )
    print(
        f"EXPORTED {len(selected_poses)} poses with {len(meshes)} meshes; "
        f"manifest={relative_to_root(manifest_path)}"
    )


if __name__ == "__main__":
    try:
        main()
    except Exception:
        traceback.print_exc()
        sys.exit(1)
