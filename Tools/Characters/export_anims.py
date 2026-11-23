# Writes the armature's actions in a hand-animated model .blend to its Unity anims FBX (the path in the scene's
# "cc_fbx" property, relative to the project root).
#   blender -b Assets/Models/SHOGUN/SHOGUN_Lowpoly.blend --python Tools/Characters/export_anims.py
# Also used by enemy_anims.py, so the generated and the hand-edited FBX are written with the same settings.
import bpy, os

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))


def export(tgt, path):
    bpy.ops.object.select_all(action='DESELECT')
    tgt.select_set(True)
    bpy.context.view_layer.objects.active = tgt
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={'ARMATURE'}, add_leaf_bones=False,
                             primary_bone_axis='Y', secondary_bone_axis='X', armature_nodetype='NULL',
                             bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
                             bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0,
                             apply_scale_options='FBX_SCALE_NONE', use_armature_deform_only=False)
    print("wrote", path)


if __name__ == "__main__":
    sc = bpy.context.scene
    rig = next(o for o in sc.objects if o.type == 'ARMATURE')
    if bpy.context.object and bpy.context.object.mode != 'OBJECT':
        bpy.ops.object.mode_set(mode='OBJECT')
    export(rig, os.path.join(ROOT, sc["cc_fbx"]))
