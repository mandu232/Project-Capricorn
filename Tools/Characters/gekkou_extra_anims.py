# Authors two extra GEKKOU clips from the existing takes in GEKKOU_lowpoly_shared.fbx and writes them to
# Assets/Models/GEKKOU/GEKKOU_anims_extra.fbx (armature only, same rig/bone names, so Unity binds them to the player):
#   AN_Gekkou_RunNinja  - the Run cycle with the upper body pitched forward (head kept level): ninja run
#   AN_Gekkou_RunSlash  - dash slash: KatanaCombo's opening horizontal sweep (frames 1-24) leaning forward with the
#                        sword arm raised, over run-cycle legs that brake to a planted stride
#   AN_Gekkou_WalkBack  - the walk cycle reversed
#   AN_Gekkou_StrafeLeft / StrafeRight - the walk with hips turned 90 deg (crossing forward), chest turned to the front
#   AN_Gekkou_BackLeft / BackRight - the reversed walk with hips turned 45 deg, chest turned to the front
#   AN_Gekkou_Roll      - procedural forward roll from the idle pose (curl into a ball that turns 360 deg about its
#                        own centre, low enough to roll over the back)
# The katana is a root-level bone keyed in armature space, so after changing the spine it is re-keyed every frame to
# keep its original offset from the right hand; the scabbard (its child in the rig) is put back in the left hand.
#   blender -b --factory-startup --python Tools/Characters/gekkou_extra_anims.py [-- --check]
# --check also writes AN_Gekkou_Check (an untouched copy of Run) to verify the round trip in Unity.
import bpy, sys, os, math
from mathutils import Matrix, Quaternion, Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SRC = os.path.join(ROOT, "Assets", "Models", "GEKKOU", "GEKKOU_lowpoly_shared.fbx")
OUT = os.path.join(ROOT, "Assets", "Models", "GEKKOU", "GEKKOU_anims_extra.fbx")
CHECK = "--check" in sys.argv

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SRC, automatic_bone_orientation=False)
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
for o in list(bpy.data.objects):
    if o is not arm:
        bpy.data.objects.remove(o)
sc = bpy.context.scene
pbs = arm.pose.bones
for pb in pbs:
    pb.rotation_mode = 'QUATERNION'

def action(part):
    return next(a for a in bpy.data.actions if a.name.endswith(part))

def use(act):
    arm.animation_data.action = act
    try:
        arm.animation_data.action_slot = act.slots[0]
    except Exception:
        pass

def ws(name):
    return arm.matrix_world @ pbs[name].head

def head_top():
    return arm.matrix_world @ pbs["mixamorig:Head"].tail

# character forward (world): heel -> toe, horizontal
use(action("AN_Gekkou_Idle"))
sc.frame_set(1)
fwd = ws("mixamorig:LeftToeBase") - ws("mixamorig:LeftFoot")
fwd.z = 0
fwd.normalize()

def shoulder_yaw():
    s = ws("mixamorig:RightArm") - ws("mixamorig:LeftArm")
    return math.atan2(s.y, s.x)

def axis_sign(bone, axis):
    """+1 if rotating `bone` about local `axis` ('X': pitch, 'Y': twist) by + tips the head forward ('X')
    or turns the shoulders counter-clockwise seen from above, i.e. to the character's left ('Y')."""
    pb = pbs[bone]
    q0 = pb.rotation_quaternion.copy()
    h0, y0 = head_top(), shoulder_yaw()
    pb.rotation_quaternion = q0 @ Quaternion(AXES[axis], 0.2)
    bpy.context.view_layer.update()
    moved = (head_top() - h0).dot(fwd) if axis == 'X' else math.remainder(shoulder_yaw() - y0, math.tau)
    pb.rotation_quaternion = q0
    bpy.context.view_layer.update()
    return 1.0 if moved > 0 else -1.0

AXES = {'X': (1, 0, 0), 'Y': (0, 1, 0)}
SIGN = {}

def lift_right_arm(deg):
    """Swing the upper arm up toward world up by `deg` (never past vertical), about its shoulder joint."""
    pb = pbs["mixamorig:RightArm"]
    up = (arm.matrix_world.inverted().to_3x3() @ Vector((0, 0, 1))).normalized()
    d = (pb.tail - pb.head).normalized()
    ang = min(math.radians(deg), d.angle(up) - math.radians(10))
    axis = d.cross(up)
    if ang <= 0 or axis.length < 1e-4:
        return
    h = pb.head.copy()
    pb.matrix = Matrix.Translation(h) @ Matrix.Rotation(ang, 4, axis.normalized()) @ Matrix.Translation(-h) @ pb.matrix

def bake(src, frames, lean, name, arm_lift=0.0, pose_fn=None):
    """frames: source frame per output frame. lean: {bone: (axis, degrees)}: 'X' + = forward, 'Y' + = turn left.
    arm_lift: degrees the right upper arm is raised (the katana follows the hand).
    pose_fn(i, n): extra per-frame posing (the roll)."""
    use(src)
    poses = []
    for i, f in enumerate(frames):
        sc.frame_set(f)
        hand_old = pbs["mixamorig:RightHand"].matrix.copy()
        kat_old = pbs["Katana"].matrix.copy()
        lhand_old = pbs["mixamorig:LeftHand"].matrix.copy()
        scab_old = pbs["Scabbard"].matrix.copy()
        for b, (axis, deg) in lean.items():
            pb = pbs[b]
            pb.rotation_quaternion = pb.rotation_quaternion @ Quaternion(AXES[axis], math.radians(deg) * SIGN[(b, axis)])
        bpy.context.view_layer.update()
        if pose_fn:
            pose_fn(i, len(frames))
            bpy.context.view_layer.update()
        if arm_lift:
            lift_right_arm(arm_lift)
            bpy.context.view_layer.update()
        pbs["Katana"].matrix = pbs["mixamorig:RightHand"].matrix @ hand_old.inverted() @ kat_old
        bpy.context.view_layer.update()
        # the scabbard hangs under Katana_Handle in the rig but is held in the left hand: re-keying the katana dragged
        # it along with the sword arm, so put it back where it was relative to the left hand
        pbs["Scabbard"].matrix = pbs["mixamorig:LeftHand"].matrix @ lhand_old.inverted() @ scab_old
        bpy.context.view_layer.update()
        poses.append({pb.name: (pb.location.copy(), pb.rotation_quaternion.copy(), pb.scale.copy()) for pb in pbs})
    dst = bpy.data.actions.new("GEKKOU_Rig|" + name)
    use(dst)
    for i, pose in enumerate(poses):
        for pb in pbs:
            loc, rot, scl = pose[pb.name]
            pb.location, pb.rotation_quaternion, pb.scale = loc, rot, scl
            for path in ("location", "rotation_quaternion", "scale"):
                pb.keyframe_insert(path, frame=i + 1)
    print(f"{name}: {len(poses)} frames")
    return dst

SPINE = ("mixamorig:Spine", "mixamorig:Spine1", "mixamorig:Spine2", "mixamorig:Neck", "mixamorig:Head")
for b in SPINE + ("mixamorig:Hips",):
    for ax in AXES:
        SIGN[(b, ax)] = axis_sign(b, ax)

def blade_height(act, frames):
    """Mean height of the blade's middle above the toes over `frames`, and the chest / head heights for scale."""
    use(act)
    z = chest = head = 0.0
    for f in frames:
        sc.frame_set(f)
        floor = min(ws("mixamorig:LeftToeBase").z, ws("mixamorig:RightToeBase").z)
        mid = (ws("Katana_Handle") + arm.matrix_world @ pbs["Katana_Bend.002"].tail) / 2
        z += mid.z - floor
        chest += ws("mixamorig:Spine2").z - floor
        head += ws("mixamorig:Head").z - floor
    n = len(frames)
    return f"blade {z / n:.2f} m, chest {chest / n:.2f} m, head {head / n:.2f} m"

run = action("AN_Gekkou_Run")
walk = action("AN_Gekkou_Walk")
combo = action("AN_Gekkou_Attack_KatanaCombo")
r0, r1 = int(run.frame_range[0]), int(run.frame_range[1])
w0, w1 = int(walk.frame_range[0]), int(walk.frame_range[1])
SWEEP = list(range(5, 17))  # KatanaCombo frames with the horizontal cut

# ninja run: ~27 deg forward through the spine, neck and head pulled back so the eyes stay on the road
ninja = {"mixamorig:Spine": ('X', 10), "mixamorig:Spine1": ('X', 9), "mixamorig:Spine2": ('X', 8),
         "mixamorig:Neck": ('X', -10), "mixamorig:Head": ('X', -12)}
made = [bake(run, list(range(r0, r1 + 1)), ninja, "AN_Gekkou_RunNinja")]
# running (dash) slash: upper body = the opening horizontal sweep of KatanaCombo (frames 1-24, held 3 frames), bent
# forward into the cut with the sword arm raised; lower body = the run cycle still stepping while the body brakes
# (CCPlayerController: ~5 m/s, attackDeceleration 10 m/s^2), so the feet don't skate under a frozen stance, ending
# on the stride where both feet are planted.
DASH_V0, DASH_DECEL = 5.0, 10.0
DASH_FRAMES = list(range(1, 25)) + [24, 24, 24]
RUN_CYCLE_FRAMES = r1 - r0                      # the last frame repeats the first
RUN_CYCLE_M = 4.54 * RUN_CYCLE_FRAMES / 30.0    # ground covered per run cycle
LEGS = [f"mixamorig:{s}{b}" for s in ("Left", "Right") for b in ("UpLeg", "Leg", "Foot", "ToeBase")]
use(run)
def toes_up(f):
    sc.frame_set(f)
    return max(ws("mixamorig:LeftToeBase").z, ws("mixamorig:RightToeBase").z)
planted = min(range(r0, r1), key=toes_up)       # run frame with both feet closest to the floor
brake_s = DASH_V0 ** 2 / (2 * DASH_DECEL)
start = planted - brake_s / RUN_CYCLE_M * RUN_CYCLE_FRAMES
RUN_HIPS, RUN_LEGS = [], []
for i in range(len(DASH_FRAMES)):
    t = i / 30.0
    s = DASH_V0 * t - 0.5 * DASH_DECEL * t * t if t < DASH_V0 / DASH_DECEL else brake_s
    rf = r0 + (start - r0 + s / RUN_CYCLE_M * RUN_CYCLE_FRAMES) % RUN_CYCLE_FRAMES
    sc.frame_set(int(rf), subframe=rf - int(rf))
    RUN_HIPS.append(pbs["mixamorig:Hips"].matrix.copy())
    RUN_LEGS.append({b: (pbs[b].location.copy(), pbs[b].rotation_quaternion.copy()) for b in LEGS})

def dash_legs(i, n):
    spine = pbs["mixamorig:Spine"].matrix.to_3x3()   # the combo's (leaned) torso orientation
    pbs["mixamorig:Hips"].matrix = RUN_HIPS[i]
    bpy.context.view_layer.update()
    m = spine.to_4x4()
    m.translation = pbs["mixamorig:Spine"].matrix.translation
    pbs["mixamorig:Spine"].matrix = m
    for b in LEGS:
        pbs[b].location, pbs[b].rotation_quaternion = RUN_LEGS[i][b]

# the run legs drop the hips ~0.2 m, so a half lean plus a 90 deg arm raise keeps the cut between chest and head
# with the upper arm at ~60 deg (the old 110 deg raise held the sword almost straight overhead)
slash = {"mixamorig:Spine": ('X', 6), "mixamorig:Spine1": ('X', 5), "mixamorig:Spine2": ('X', 4),
         "mixamorig:Neck": ('X', -4), "mixamorig:Head": ('X', -6)}
made.append(bake(combo, DASH_FRAMES, slash, "AN_Gekkou_RunSlash", 90, pose_fn=dash_legs))

def arm_elevation(act, frames):
    use(act)
    e = 0.0
    for f in frames:
        sc.frame_set(f)
        d = (arm.matrix_world @ pbs["mixamorig:RightArm"].tail) - ws("mixamorig:RightArm")
        e += math.degrees(math.asin(max(-1.0, min(1.0, d.normalized().z))))
    return e / len(frames)
print("KatanaCombo cut:", blade_height(combo, SWEEP), f"upper arm {arm_elevation(combo, SWEEP):+.0f} deg")
print("RunSlash cut:   ", blade_height(made[-1], SWEEP), f"upper arm {arm_elevation(made[-1], SWEEP):+.0f} deg",
      f"| legs from run frame {start:.1f} -> planted frame {planted}")
# walking backward: the walk cycle played in reverse
back = list(range(w1, w0 - 1, -1))
made.append(bake(walk, back, {}, "AN_Gekkou_WalkBack"))
# side steps: the walk with the hips (legs) turned 90 deg toward the step, crossing forward, and the spine / neck / head
# turned back so the chest faces front
def strafe(deg):
    return {"mixamorig:Hips": ('Y', deg), "mixamorig:Spine": ('Y', -deg * 0.28), "mixamorig:Spine1": ('Y', -deg * 0.28),
            "mixamorig:Spine2": ('Y', -deg * 0.28), "mixamorig:Neck": ('Y', -deg * 0.08), "mixamorig:Head": ('Y', -deg * 0.08)}
made.append(bake(walk, list(range(w0, w1 + 1)), strafe(90), "AN_Gekkou_StrafeLeft"))
made.append(bake(walk, list(range(w0, w1 + 1)), strafe(-90), "AN_Gekkou_StrafeRight"))
# back diagonals get their own clip (the reversed walk turned 45 deg): blending back + side strides 90 deg apart
# shortens the step and the feet slide
made.append(bake(walk, back, strafe(-45), "AN_Gekkou_BackLeft"))
made.append(bake(walk, back, strafe(45), "AN_Gekkou_BackRight"))

# forward roll (procedural, from the idle pose): tuck spine / legs, drop the hips to 0.72 m and spin the body 360 deg
# about its left-right axis through the hips. The clip stays in place; CCPlayerController moves the player.
def probe_sign(bone, probe, direction):
    """+1 if rotating `bone` about local X by + moves `probe` along `direction`."""
    pb = pbs[bone]
    q0 = pb.rotation_quaternion.copy()
    p0 = ws(probe)
    pb.rotation_quaternion = q0 @ Quaternion((1, 0, 0), 0.2)
    bpy.context.view_layer.update()
    moved = (ws(probe) - p0).dot(direction)
    pb.rotation_quaternion = q0
    bpy.context.view_layer.update()
    return 1.0 if moved > 0 else -1.0

idle = action("AN_Gekkou_Idle")
use(idle); sc.frame_set(1)
up = Vector((0, 0, 1))
LEG = {}
for side in ("Left", "Right"):
    LEG[f"mixamorig:{side}UpLeg"] = 100 * probe_sign(f"mixamorig:{side}UpLeg", f"mixamorig:{side}Leg", fwd)   # thigh up
    LEG[f"mixamorig:{side}Leg"] = 120 * probe_sign(f"mixamorig:{side}Leg", f"mixamorig:{side}Foot", -fwd)     # knee folds
CURL = {"mixamorig:Spine": 35, "mixamorig:Spine1": 35, "mixamorig:Spine2": 30, "mixamorig:Neck": 25, "mixamorig:Head": 20}
ROLL_FRAMES = 20  # 0.63 s at 30 fps
# m: height of the curled body's centre mid-roll. The ball turns about its own centre, low enough that the back rolls
# along the floor (spinning about the hips held at 0.72 m read as a flip in the air)
ROLL_CENTER = 0.42

def smooth(e0, e1, x):
    t = min(1.0, max(0.0, (x - e0) / (e1 - e0)))
    return t * t * (3 - 2 * t)

def roll_pose(i, n):
    t = i / (n - 1)
    tuck = smooth(0.0, 0.25, t) * (1 - smooth(0.75, 1.0, t))
    spin = math.tau * smooth(0.12, 0.88, t)   # + about the left axis tips the head forward
    for b, deg in CURL.items():
        pbs[b].rotation_quaternion = pbs[b].rotation_quaternion @ Quaternion((1, 0, 0), math.radians(deg) * tuck * SIGN[(b, 'X')])
    for b, deg in LEG.items():
        pbs[b].rotation_quaternion = pbs[b].rotation_quaternion @ Quaternion((1, 0, 0), math.radians(deg) * tuck)
    bpy.context.view_layer.update()
    pts = [ws(b) for b in ("mixamorig:Hips", "mixamorig:Spine2", "mixamorig:Head", "mixamorig:LeftLeg", "mixamorig:RightLeg")]
    centre = sum(pts, Vector()) / len(pts)   # of the curled body
    target = centre.copy()
    target.z += (ROLL_CENTER - centre.z) * tuck
    hb = pbs["mixamorig:Hips"]
    mw = arm.matrix_world @ hb.matrix
    left = up.cross(fwd)
    hb.matrix = arm.matrix_world.inverted() @ (Matrix.Translation(target) @ Matrix.Rotation(spin, 4, left) @ Matrix.Translation(-centre) @ mw)

made.append(bake(idle, [1] * ROLL_FRAMES, {}, "AN_Gekkou_Roll", pose_fn=roll_pose))

# self-checks: the scabbard keeps its place in the left hand; the roll turns over once and stays above the floor
def scab_in_lhand(act, f):
    use(act); sc.frame_set(f)
    return pbs["mixamorig:LeftHand"].matrix.inverted() @ pbs["Scabbard"].matrix.translation
err = max((scab_in_lhand(combo, f) - scab_in_lhand(made[1], f)).length * 0.01 for f in range(1, 25))
print(f"check RunSlash scabbard vs KatanaCombo, relative to the left hand: max {err:.4f} m")
roll = made[-1]
use(roll)
BODY = [f"mixamorig:{b}" for b in ("Head", "Neck", "Spine2", "LeftHand", "RightHand", "LeftForeArm", "RightForeArm",
                                     "LeftLeg", "RightLeg", "LeftFoot", "RightFoot", "LeftToeBase", "RightToeBase")]
BODY = [b for b in BODY if b in pbs] + ["ForeArm.L", "ForeArm.R"]
low = {}
flipped = False
for f in range(1, ROLL_FRAMES + 1):
    sc.frame_set(f)
    for b in BODY:
        low[b] = min(low.get(b, 9.0), ws(b).z)
    flipped |= head_top().z < ws("mixamorig:Hips").z
worst = sorted(low.items(), key=lambda kv: kv[1])[:4]
print("check Roll: lowest joints " + ", ".join(f"{k.split(':')[-1]} {v:.2f} m" for k, v in worst) + f"; head went below hips: {flipped}")
if CHECK:
    made.append(bake(run, list(range(r0, r1 + 1)), {}, "AN_Gekkou_Check"))

for a in list(bpy.data.actions):
    if a not in made:
        bpy.data.actions.remove(a)
use(made[0])
for o in bpy.context.view_layer.objects:
    o.select_set(o is arm)
bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.fbx(filepath=OUT, use_selection=True, object_types={'ARMATURE'}, add_leaf_bones=False,
                         primary_bone_axis='Y', secondary_bone_axis='X', armature_nodetype='NULL',
                         bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
                         bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0,
                         apply_scale_options='FBX_SCALE_NONE', use_armature_deform_only=False)
print("wrote", OUT)
