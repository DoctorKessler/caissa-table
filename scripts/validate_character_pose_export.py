"""Validate the exported character silhouette atlas.

Checks the generated manifest and every PNG against the approved export
contract:

- exact 500x700 RGBA canvas with a fully transparent background;
- every visible pixel is pure black (no shading, tint or edge color);
- no silhouette touches the canvas border (no accidental clipping);
- the fixed world-origin anchor sits within the silhouette and every foot
  baseline stays within the configured tolerance;
- all manifest assets exist and every configured pose/group is present;
- each silhouette remains aligned with the approved silhouette study render.

The validator uses a fixed alpha threshold for clipping and anchoring. The
approved-render comparison uses a slightly higher alpha threshold for the
anti-aliased silhouette edge, with a small geometric tolerance.

Run from the repository root. The Pillow-enabled virtual environment is the
recommended interpreter:

  ./.venv/Scripts/python.exe scripts/validate_character_pose_export.py
"""

from __future__ import annotations

import argparse
import hashlib
import json
import sys
from pathlib import Path

try:
    from PIL import Image, ImageChops
except ImportError as error:  # pragma: no cover - environment guard
    print(
        "Pillow is required for pose validation; run with the repository "
        f"virtual environment. Import error: {error}",
        file=sys.stderr,
    )
    raise SystemExit(2)

ROOT = Path(__file__).resolve().parent.parent
ALPHA_CLIP_THRESHOLD = 8
ALPHA_APPROVED_THRESHOLD = 128
APPROVED_DIFF_THRESHOLD = 25
APPROVED_IOU_MINIMUM = 0.97
APPROVED_BBOX_TOLERANCE_PX = 3
MIN_TRANSPARENT_FRACTION = 0.50
MIN_OPAQUE_PIXELS = 1000


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--config",
        default="config/character-pose-export.json",
        help="Export configuration path relative to the repository root.",
    )
    parser.add_argument(
        "--report",
        default="artifacts/character_pose_export_validation.json",
        help="Validation report path relative to the repository root.",
    )
    return parser.parse_args()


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


def mask_count(mask: Image.Image) -> int:
    return mask.histogram()[255]


def bbox_delta(left: tuple | None, right: tuple | None) -> int:
    if left is None or right is None:
        return 9999
    return max(abs(a - b) for a, b in zip(left, right))


def approved_foreground_mask(image: Image.Image) -> Image.Image:
    background = Image.new("RGB", image.size, image.convert("RGB").getpixel((0, 0)))
    difference = ImageChops.difference(image.convert("RGB"), background)
    return difference.convert("L").point(
        lambda value: 255 if value > APPROVED_DIFF_THRESHOLD else 0
    )


def validate_pose(
    pose: dict,
    manifest: dict,
    config: dict,
    output_dir: Path,
    approved: dict,
) -> dict:
    result = {
        "id": pose["id"],
        "action": pose["action"],
        "group": pose["group"],
        "texture": pose["texture"],
        "checks": {},
        "failures": [],
    }

    failures: list[str] = result["failures"]
    checks: dict = result["checks"]
    texture_path = (output_dir / pose["texture"]).resolve()
    if not texture_path.is_file():
        failures.append(f"missing texture {pose['texture']}")
        return result
    if texture_path.stat().st_size == 0:
        failures.append(f"empty texture {pose['texture']}")
        return result

    canvas_width = int(config["render"]["width"])
    canvas_height = int(config["render"]["height"])
    with Image.open(texture_path) as opened:
        source_mode = opened.mode
        source_format = opened.format
        image = opened.convert("RGBA")

    checks["file_bytes"] = texture_path.stat().st_size
    checks["size"] = list(image.size)
    checks["mode"] = source_mode
    checks["format"] = source_format
    if image.size != (canvas_width, canvas_height):
        failures.append(
            f"dimensions {image.size} do not match {(canvas_width, canvas_height)}"
        )
    if source_format != "PNG":
        failures.append(f"format {source_format!r} is not PNG")
    if source_mode != "RGBA":
        failures.append(f"mode {source_mode!r} is not RGBA")

    alpha = image.getchannel("A")
    alpha_histogram = alpha.histogram()
    transparent_pixels = alpha_histogram[0]
    opaque_pixels = alpha_histogram[255]
    partial_pixels = image.width * image.height - transparent_pixels - opaque_pixels
    checks["transparent_pixels"] = transparent_pixels
    checks["opaque_pixels"] = opaque_pixels
    checks["partial_pixels"] = partial_pixels
    checks["transparent_fraction"] = round(
        transparent_pixels / (image.width * image.height), 6
    )
    if checks["transparent_fraction"] < MIN_TRANSPARENT_FRACTION:
        failures.append("background is not sufficiently transparent")
    if opaque_pixels < MIN_OPAQUE_PIXELS:
        failures.append("silhouette has too few opaque pixels")
    corners = [
        image.getpixel((0, 0))[3],
        image.getpixel((image.width - 1, 0))[3],
        image.getpixel((0, image.height - 1))[3],
        image.getpixel((image.width - 1, image.height - 1))[3],
    ]
    checks["corner_alpha"] = corners
    if any(value != 0 for value in corners):
        failures.append("one or more canvas corners are not transparent")

    rgb_max = max(image.getchannel(channel).getextrema()[1] for channel in "RGB")
    checks["rgb_max"] = rgb_max
    if rgb_max != 0:
        failures.append(f"silhouette contains non-black color (max RGB {rgb_max})")

    clip_mask = alpha.point(
        lambda value: 255 if value >= ALPHA_CLIP_THRESHOLD else 0
    )
    clip_bbox = clip_mask.getbbox()
    checks["silhouette_bbox"] = list(clip_bbox) if clip_bbox else None
    if clip_bbox is None:
        failures.append("silhouette is empty")
        return result

    margins = {
        "left": clip_bbox[0],
        "top": clip_bbox[1],
        "right": canvas_width - clip_bbox[2],
        "bottom": canvas_height - clip_bbox[3],
    }
    checks["margins"] = margins
    if any(value < 2 for value in margins.values()):
        failures.append(f"silhouette may be clipped: margins={margins}")

    anchor_x, anchor_y = (int(value) for value in config["render"]["world_origin_pixel"])
    anchor_bottom_px = clip_bbox[3] - 1 - anchor_y
    checks["anchor_pixel"] = [anchor_x, anchor_y]
    checks["anchor_inside_x"] = clip_bbox[0] <= anchor_x < clip_bbox[2]
    checks["anchor_bottom_px"] = anchor_bottom_px
    if not checks["anchor_inside_x"]:
        failures.append("fixed world-origin anchor is outside the silhouette")
    tolerance = int(config["render"]["anchor_tolerance_px"])
    if anchor_bottom_px < 0 or anchor_bottom_px > tolerance:
        failures.append(
            "silhouette foot baseline is outside the fixed origin tolerance "
            f"({anchor_bottom_px}px, allowed 0..{tolerance}px)"
        )

    approved_render = approved.get("approved_render", {}).get("file")
    approved_silhouette = next(
        (
            path
            for path in approved.get("renders", [])
            if path.endswith("_silhouette.png")
        ),
        None,
    )
    checks["approved_render"] = approved_render
    checks["approved_silhouette"] = approved_silhouette
    if not approved_silhouette:
        failures.append("approved silhouette study render is not recorded in manifest")
    else:
        approved_path = (ROOT / approved_silhouette).resolve()
        if not approved_path.is_file():
            failures.append(f"missing approved silhouette study render {approved_silhouette}")
        else:
            with Image.open(approved_path) as opened_approved:
                approved_image = opened_approved.convert("RGB")
            approved_mask = approved_foreground_mask(approved_image)
            approved_bbox = approved_mask.getbbox()
            silhouette_mask = alpha.point(
                lambda value: 255 if value >= ALPHA_APPROVED_THRESHOLD else 0
            )
            silhouette_bbox = silhouette_mask.getbbox()
            checks["approved_bbox"] = list(approved_bbox) if approved_bbox else None
            checks["approved_bbox_delta_px"] = bbox_delta(
                approved_bbox, silhouette_bbox
            )
            if checks["approved_bbox_delta_px"] > APPROVED_BBOX_TOLERANCE_PX:
                failures.append(
                    "silhouette does not align with the approved silhouette "
                    f"study (bbox delta {checks['approved_bbox_delta_px']}px)"
                )

            intersection = ImageChops.multiply(silhouette_mask, approved_mask)
            union = ImageChops.lighter(silhouette_mask, approved_mask)
            intersection_pixels = mask_count(intersection)
            union_pixels = mask_count(union)
            iou = (
                round(intersection_pixels / union_pixels, 6)
                if union_pixels
                else 0.0
            )
            checks["approved_mask_iou"] = iou
            if iou < APPROVED_IOU_MINIMUM:
                failures.append(
                    f"approved silhouette overlap {iou:.4f} is below "
                    f"{APPROVED_IOU_MINIMUM:.2f}"
                )

    return result


def main() -> None:
    args = parse_args()
    config_path = (ROOT / args.config).resolve()
    config = load_json(config_path)
    source_library_path = (ROOT / config["source_library"]).resolve()
    source_manifest_path = (ROOT / config["source_manifest"]).resolve()
    output_dir = (ROOT / config["output_directory"]).resolve()
    manifest_path = output_dir / config["manifest_file"]
    report_path = (ROOT / args.report).resolve()

    failures: list[str] = []
    if not source_library_path.is_file():
        failures.append(f"missing source library {config['source_library']}")
    if not source_manifest_path.is_file():
        failures.append(f"missing source manifest {config['source_manifest']}")
    if not manifest_path.is_file():
        failures.append(f"missing export manifest {relative_to_root(manifest_path)}")
    if failures:
        for failure in failures:
            print(f"FAILED {failure}", file=sys.stderr)
        raise SystemExit(1)

    source_manifest = load_json(source_manifest_path)
    manifest = load_json(manifest_path)
    approved = {
        entry["name"]: entry
        for entry in source_manifest.get("poses", [])
        if entry.get("status") == "approved"
    }

    expected_hash = source_manifest.get("library", {}).get("sha256")
    actual_hash = sha256(source_library_path)
    if expected_hash and actual_hash != expected_hash:
        failures.append(
            "source library hash does not match approved manifest "
            f"({actual_hash} != {expected_hash})"
        )

    required_schema = "caissa/character-pose-manifest/v1"
    if manifest.get("schema") != required_schema:
        failures.append(f"manifest schema is not {required_schema!r}")
    if manifest.get("character_id") != config["character_id"]:
        failures.append("manifest character id does not match configuration")
    if manifest.get("canvas", {}).get("width") != config["render"]["width"]:
        failures.append("manifest canvas width does not match configuration")
    if manifest.get("canvas", {}).get("height") != config["render"]["height"]:
        failures.append("manifest canvas height does not match configuration")
    if manifest.get("anchor", {}).get("pixel") != config["render"]["world_origin_pixel"]:
        failures.append("manifest anchor does not match configuration")
    if manifest.get("source", {}).get("library", {}).get("sha256") != actual_hash:
        failures.append("manifest source hash does not match the source library")

    configured_by_id = {pose["id"]: pose for pose in config["poses"]}
    manifest_poses = manifest.get("poses", [])
    manifest_by_id = {pose.get("id"): pose for pose in manifest_poses}
    if len(manifest_by_id) != len(manifest_poses):
        failures.append("manifest contains duplicate pose ids")
    if set(manifest_by_id) != set(configured_by_id):
        missing = sorted(set(configured_by_id) - set(manifest_by_id))
        extra = sorted(set(manifest_by_id) - set(configured_by_id))
        failures.append(f"manifest pose set mismatch; missing={missing}, extra={extra}")

    groups_by_id = {group["id"]: group for group in config["groups"]}
    manifest_groups = {group.get("id"): group for group in manifest.get("groups", [])}
    if set(manifest_groups) != set(groups_by_id):
        failures.append("manifest group set does not match configuration")
    for group_id, group in groups_by_id.items():
        entry = manifest_groups.get(group_id)
        if entry is None:
            continue
        if entry.get("directory") != group["directory"]:
            failures.append(f"manifest group {group_id!r} has the wrong directory")
        expected_ids = [
            pose["id"] for pose in config["poses"] if pose["group"] == group_id
        ]
        if entry.get("poses") != expected_ids:
            failures.append(f"manifest group {group_id!r} has the wrong poses")

    results = []
    for pose_id, config_pose in configured_by_id.items():
        manifest_pose = manifest_by_id.get(pose_id)
        if manifest_pose is None:
            continue
        expected_group = groups_by_id[config_pose["group"]]
        expected_texture = f"{expected_group['directory']}/{pose_id}.png"
        if manifest_pose.get("action") != config_pose["action"]:
            failures.append(f"{pose_id}: manifest action does not match config")
        if manifest_pose.get("group") != config_pose["group"]:
            failures.append(f"{pose_id}: manifest group does not match config")
        if manifest_pose.get("texture") != expected_texture:
            failures.append(f"{pose_id}: manifest texture path is not canonical")
        if list(manifest_pose.get("tags", [])) != list(config_pose.get("tags", [])):
            failures.append(f"{pose_id}: manifest tags do not match config")
        approved_entry = approved.get(config_pose["action"])
        if approved_entry is None:
            failures.append(f"{pose_id}: action is not in the approved manifest")
            continue
        result = validate_pose(
            manifest_pose,
            manifest,
            config,
            output_dir,
            approved_entry,
        )
        results.append(result)
        if result["failures"]:
            for failure in result["failures"]:
                failures.append(f"{pose_id}: {failure}")
            print(f"FAILED {pose_id}: {'; '.join(result['failures'])}")
        else:
            checks = result["checks"]
            print(
                f"PASS {pose_id}: {checks['size'][0]}x{checks['size'][1]} "
                f"bbox={checks['silhouette_bbox']} "
                f"bottom+{checks['anchor_bottom_px']}px "
                f"iou={checks.get('approved_mask_iou', 0):.4f}"
            )

    expected_pngs = {
        (output_dir / pose["texture"]).resolve() for pose in manifest_poses
    }
    actual_pngs = {path.resolve() for path in output_dir.rglob("*.png")}
    unreferenced = sorted(
        path.relative_to(output_dir).as_posix()
        for path in actual_pngs - expected_pngs
    )
    if unreferenced:
        failures.append(f"unreferenced PNGs in export directory: {unreferenced}")

    report = {
        "schema": "caissa/character-pose-export-validation/v1",
        "config": relative_to_root(config_path),
        "manifest": relative_to_root(manifest_path),
        "manifest_sha256": sha256(manifest_path),
        "source_library": {
            "file": relative_to_root(source_library_path),
            "sha256": actual_hash,
        },
        "summary": {
            "poses": len(results),
            "groups": len(manifest_groups),
            "failures": len(failures),
            "unreferenced_pngs": unreferenced,
        },
        "poses": results,
        "failures": failures,
    }
    report_path.parent.mkdir(parents=True, exist_ok=True)
    report_path.write_text(
        json.dumps(report, indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8",
    )

    if failures:
        print(f"FAILED character-pose-export: {len(failures)} issue(s)")
        for failure in failures:
            print(f"  - {failure}")
        print(f"REPORT {relative_to_root(report_path)}")
        raise SystemExit(1)
    print(
        f"PASSED character-pose-export: {len(results)} poses, "
        f"{len(manifest_groups)} groups"
    )
    print(f"REPORT {relative_to_root(report_path)}")


if __name__ == "__main__":
    main()
