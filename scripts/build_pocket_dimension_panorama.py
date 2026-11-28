"""Create a standalone procedural 360-degree Cycles sky and PNG bake.

Run Blender 5.3 in background with --python and pass ``-- BLEND PNG WIDTH``.
Writes a new editable source blend and an equirectangular PNG; no existing
scene or third-party images are read. Direction-based 3D noise and Voronoi
features keep the longitude seam and poles continuous. Fails on invalid paths,
unsupported panorama cameras, or an unsuccessful render.
"""
import math
import sys
from pathlib import Path

import bpy


def main():
    args = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    if len(args) != 3:
        raise ValueError("Expected -- SOURCE.blend OUTPUT.png WIDTH")
    blend_path, image_path = (str(Path(p).resolve()) for p in args[:2])
    width = int(args[2])
    if width < 512 or width % 2:
        raise ValueError("WIDTH must be an even integer of at least 512")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 8
    scene.render.resolution_x, scene.render.resolution_y = width, width // 2
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.image_settings.color_depth = "8"
    scene.render.filepath = image_path
    scene.view_settings.view_transform = "Standard"
    camera_data = bpy.data.cameras.new("PD_PanoramaCamera")
    camera_data.type = "PANO"
    if hasattr(camera_data, "panorama_type"):
        camera_data.panorama_type = "EQUIRECTANGULAR"
    elif hasattr(camera_data, "cycles") and hasattr(camera_data.cycles, "panorama_type"):
        camera_data.cycles.panorama_type = "EQUIRECTANGULAR"
    else:
        raise RuntimeError("This Blender version has no equirectangular camera")
    camera = bpy.data.objects.new("PD_PanoramaCamera", camera_data)
    scene.collection.objects.link(camera)
    camera.rotation_euler = (math.pi / 2, 0, 0)
    scene.camera = camera

    world = bpy.data.worlds.new("PD_DarkCosmos")
    world.use_nodes = True
    scene.world = world
    nodes = world.node_tree.nodes
    nodes.clear()
    links = world.node_tree.links
    coordinate = nodes.new("ShaderNodeTexCoord")
    noise = nodes.new("ShaderNodeTexNoise")
    noise.noise_dimensions = "3D"
    noise.inputs["Scale"].default_value = 3.4
    noise.inputs["Detail"].default_value = 5.0
    noise.inputs["Roughness"].default_value = 0.62
    links.new(coordinate.outputs["Normal"], noise.inputs["Vector"])
    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements.remove(ramp.color_ramp.elements[1])
    colors = [
        (0.0, (0.0008, 0.001, 0.004, 1)),
        (0.38, (0.001, 0.002, 0.008, 1)),
        (0.52, (0.008, 0.004, 0.025, 1)),
        (0.65, (0.035, 0.008, 0.095, 1)),
        (0.77, (0.02, 0.075, 0.13, 1)),
        (1.0, (0.12, 0.15, 0.25, 1)),
    ]
    first = ramp.color_ramp.elements[0]
    first.position, first.color = colors[0]
    for position, color in colors[1:]:
        element = ramp.color_ramp.elements.new(position)
        element.color = color
    links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
    stars = nodes.new("ShaderNodeTexVoronoi")
    stars.voronoi_dimensions = "3D"
    stars.distance = "EUCLIDEAN"
    stars.inputs["Scale"].default_value = 150.0
    links.new(coordinate.outputs["Normal"], stars.inputs["Vector"])
    star_ramp = nodes.new("ShaderNodeValToRGB")
    star_ramp.color_ramp.elements[0].position = 0.015
    star_ramp.color_ramp.elements[0].color = (0.55, 0.65, 0.8, 1)
    star_ramp.color_ramp.elements[1].position = 0.055
    star_ramp.color_ramp.elements[1].color = (0, 0, 0, 1)
    links.new(stars.outputs["Distance"], star_ramp.inputs["Fac"])
    mix = nodes.new("ShaderNodeMixRGB")
    mix.blend_type = "ADD"
    mix.inputs[0].default_value = 1.0
    links.new(ramp.outputs["Color"], mix.inputs[1])
    links.new(star_ramp.outputs["Color"], mix.inputs[2])
    background = nodes.new("ShaderNodeBackground")
    links.new(mix.outputs["Color"], background.inputs["Color"])
    output = nodes.new("ShaderNodeOutputWorld")
    links.new(background.outputs["Background"], output.inputs["Surface"])
    Path(blend_path).parent.mkdir(parents=True, exist_ok=True)
    Path(image_path).parent.mkdir(parents=True, exist_ok=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    bpy.ops.render.render(write_still=True)
    if not Path(image_path).is_file() or Path(image_path).stat().st_size == 0:
        raise RuntimeError("Panorama render did not produce an image")
    print(f"PANORAMA_OK {width}x{width // 2} {image_path}")


if __name__ == "__main__":
    main()
