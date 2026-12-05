"""Renders the deformed test meshes written by the solver checks, for visual inspection without Unity.

    /Applications/Blender.app/Contents/MacOS/Blender -b -P tools/render_meshes.py -- results/meshes results/renders
"""
import math
import os
import sys

import bpy
from mathutils import Vector

src, dst = sys.argv[sys.argv.index("--") + 1:][:2]
os.makedirs(dst, exist_ok=True)

for name in sorted(f for f in os.listdir(src) if f.endswith(".obj")):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.wm.obj_import(filepath=os.path.join(src, name))
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]

    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for i, o in enumerate(meshes):
        mat = bpy.data.materials.new("paint%d" % i)
        mat.diffuse_color = (0.75, 0.13, 0.1, 1) if i == 0 else (0.15, 0.3, 0.7, 1)
        o.data.materials.append(mat)
        for poly in o.data.polygons:
            poly.use_smooth = False
        for corner in o.bound_box:
            p = o.matrix_world @ Vector(corner)
            lo = Vector(map(min, lo, p))
            hi = Vector(map(max, hi, p))
    centre = (lo + hi) / 2
    radius = (hi - lo).length / 2

    bpy.ops.mesh.primitive_plane_add(size=60, location=(centre.x, centre.y, 0))
    ground = bpy.context.object
    gmat = bpy.data.materials.new("ground")
    gmat.diffuse_color = (0.35, 0.36, 0.38, 1)
    ground.data.materials.append(gmat)

    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    bpy.context.scene.collection.objects.link(cam)
    cam.data.lens = 50
    direction = Vector((1.0, -0.9, 0.75)).normalized()
    cam.location = centre + direction * radius * 3.4
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = cam

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    scene.display.shading.show_shadows = True
    scene.display.shading.show_cavity = True
    scene.render.resolution_x, scene.render.resolution_y = 1100, 620
    scene.render.filepath = os.path.join(dst, name[:-4] + ".png")
    bpy.ops.render.render(write_still=True)
    print("rendered", scene.render.filepath)
