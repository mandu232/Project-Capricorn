# Bakes GEKKOU's procedural "smoke" material (noise x gradient alpha, see GEKKOU_lowpoly.blend) into a UV texture,
# because FBX can't carry Blender shader nodes. Unity's CyberCity/CharacterSmoke shader reads it as alpha.
#   blender -b Assets/Models/GEKKOU/GEKKOU_lowpoly.blend --python Tools/Characters/bake_gekkou_smoke.py
# The .blend is opened read-only (never saved).
import bpy, os

OUT = os.path.join(os.path.dirname(bpy.data.filepath), "T_GekkouSmoke.png")
W, H = 512, 256

sc = bpy.context.scene
sc.render.engine = 'CYCLES'
sc.cycles.samples = 64
sc.cycles.device = 'CPU'

obj = bpy.data.objects["Smoke_Geo"]
for m in obj.modifiers:  # bake on the rest shape: the wave/armature only move it, the pattern sits in object space
    m.show_render = False
    m.show_viewport = False

mat = bpy.data.materials["smoke"]
nt = mat.node_tree
alpha_src = nt.nodes["Mix.001"]  # noise ramp x inverted gradient -> Principled Alpha
alpha_out = next(s for s in alpha_src.outputs if s.is_linked)
emit = nt.nodes.new("ShaderNodeEmission")
nt.links.new(alpha_out, emit.inputs["Color"])
out = next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL')
nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])

img = bpy.data.images.new("T_GekkouSmoke", W, H, alpha=False, float_buffer=True)
img.colorspace_settings.name = 'Non-Color'
tex = nt.nodes.new("ShaderNodeTexImage")
tex.image = img
nt.nodes.active = tex

vl = bpy.context.view_layer
for o in vl.objects:
    o.select_set(False)
obj.hide_render = False
obj.hide_set(False)
obj.select_set(True)
vl.objects.active = obj
with bpy.context.temp_override(view_layer=vl, active_object=obj, object=obj, selected_objects=[obj], selected_editable_objects=[obj]):
    bpy.ops.object.bake(type='EMIT', margin=16, use_clear=True)

img.filepath_raw = OUT
img.file_format = 'PNG'
sc.render.image_settings.color_depth = '16'
img.save_render(OUT, scene=sc)
px = list(img.pixels)
vals = px[0::4]
print(f"baked {OUT}: min {min(vals):.3f} max {max(vals):.3f} mean {sum(vals) / len(vals):.3f}")
