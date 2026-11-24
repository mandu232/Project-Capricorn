# Writes the armature's actions in a hand-animated model .blend to its Unity anims FBX (the path in the scene's
# "cc_fbx" property, relative to the project root), and the rig + meshes to the model FBX ("cc_model_fbx"), so the
# model Unity spawns has the same bone hierarchy the clips' curve paths were written against (e.g. the scabbard
# under the hips, not under the katana).
#   blender -b Assets/Models/SHOGUN/SHOGUN_Lowpoly.blend --python Tools/Characters/export_anims.py
# Also used by enemy_anims.py, so the generated and the hand-edited FBX are written with the same settings.
import bpy, os

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
COMMON = dict(use_selection=True, add_leaf_bones=False, primary_bone_axis='Y', secondary_bone_axis='X',
              armature_nodetype='NULL', apply_scale_options='FBX_SCALE_NONE', use_armature_deform_only=False)


def select(tgt, with_children=False):
    bpy.ops.object.select_all(action='DESELECT')
    tgt.select_set(True)
    if with_children:
        for c in tgt.children:
            c.select_set(True)
    bpy.context.view_layer.objects.active = tgt


def export(tgt, path):
    select(tgt)
    bpy.ops.export_scene.fbx(filepath=path, object_types={'ARMATURE'}, **COMMON,
                             bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
                             bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0)
    print("wrote", path)


def export_model(tgt, path):
    # rest pose, no takes: the clips live in the anims FBX
    ad = tgt.animation_data
    act, slot, pos = (ad.action if ad else None), (ad.action_slot if ad else None), tgt.data.pose_position
    if ad:
        ad.action = None
    tgt.data.pose_position = 'REST'
    try:
        select(tgt, with_children=True)
        bpy.ops.export_scene.fbx(filepath=path, object_types={'ARMATURE', 'MESH'}, **COMMON, bake_anim=False)
    finally:
        tgt.data.pose_position = pos
        if ad:
            ad.action = act
            if slot:
                ad.action_slot = slot
    print("wrote", path)


if __name__ == "__main__":
    sc = bpy.context.scene
    rig = next(o for o in sc.objects if o.type == 'ARMATURE')
    if bpy.context.object and bpy.context.object.mode != 'OBJECT':
        bpy.ops.object.mode_set(mode='OBJECT')
    export(rig, os.path.join(ROOT, sc["cc_fbx"]))
    if "cc_model_fbx" in sc:
        export_model(rig, os.path.join(ROOT, sc["cc_model_fbx"]))
