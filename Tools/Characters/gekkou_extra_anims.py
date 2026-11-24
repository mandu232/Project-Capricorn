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
#   AN_Gekkou_Guard     - block: the idle stance with SHOGUN's parry angle (arm placed by two-bone IK)
#   AN_Gekkou_GuardWalkF / B / L / R - stepping forward / back / sideways while holding that block
#   AN_Gekkou_YamatoCombo - YamatoComboA (3 hits + sheath) with the katana held rigidly in the hand and hit 2's
#                        one-frame body snap spread over three frames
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

if bpy.app.background:
    bpy.ops.wm.read_factory_settings(use_empty=True)
else:  # run in the user's live Blender: work in a scene of its own and leave the open file's data alone
    bpy.context.window.scene = bpy.data.scenes.new("GEKKOU_Extra")
OBJS0, ACTS0 = set(bpy.data.objects), set(bpy.data.actions)
bpy.ops.import_scene.fbx(filepath=SRC, automatic_bone_orientation=False)
arm = next(o for o in bpy.data.objects if o not in OBJS0 and o.type == 'ARMATURE')
for o in list(bpy.data.objects):
    if o not in OBJS0 and o is not arm:
        bpy.data.objects.remove(o)
sc = bpy.context.scene
pbs = arm.pose.bones
for pb in pbs:
    pb.rotation_mode = 'QUATERNION'

def action(part):
    return next(a for a in bpy.data.actions if a not in ACTS0 and a.name.endswith(part))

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

def bake(src, frames, lean, name, arm_lift=0.0, pose_fn=None, carry=True):
    """frames: source frame per output frame. lean: {bone: (axis, degrees)}: 'X' + = forward, 'Y' + = turn left.
    arm_lift: degrees the right upper arm is raised (the katana follows the hand).
    pose_fn(i, n): extra per-frame posing (the roll). carry=False: pose_fn places the katana itself."""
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
        if carry:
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

# ---- posing helpers for the guard and the combo fix. The katana is placed rigidly in the right hand with the grip it
# has while the YamatoComboA cut is held (frame 16); BLADE / EDGE are its blade and cutting-edge axes in the Katana
# bone's own space (edge measured from the mesh: the kissaki's point sits on the back, so the edge is the other side;
# during a cut it leads the swing).
BLADE_AXIS, EDGE_AXIS = Vector((0.0854, 0.0, 0.9963)), Vector((-0.9963, 0.0, 0.0854))
yamato = action("AN_Gekkou_Attack_YamatoComboA")
use(yamato)
sc.frame_set(16)
GRIP = pbs["mixamorig:RightHand"].matrix.inverted() @ pbs["Katana"].matrix
W3 = arm.matrix_world.to_3x3().normalized()

def hold_katana():
    pbs["Katana"].matrix = pbs["mixamorig:RightHand"].matrix @ GRIP
    bpy.context.view_layer.update()

def aim_bone(bone, child, target):
    """Turn `bone` about its head so its child's head points at world `target`."""
    pb = pbs[bone]
    h = ws(bone)
    q = (ws(child) - h).rotation_difference(target - h)
    a = pb.head.copy()
    pb.matrix = Matrix.Translation(a) @ (W3.inverted() @ q.to_matrix() @ W3).to_4x4() @ Matrix.Translation(-a) @ pb.matrix
    bpy.context.view_layer.update()

def reach_right_hand(target, pole):
    """Two-bone IK: shoulder -> elbow -> wrist onto world `target`, the elbow bent toward world direction `pole`."""
    S, E0, H0 = ws("mixamorig:RightArm"), ws("ForeArm.R"), ws("mixamorig:RightHand")
    l1, l2 = (E0 - S).length, (H0 - E0).length
    n = (target - S).normalized()
    d = min((target - S).length, (l1 + l2) * 0.999)
    a = (l1 * l1 - l2 * l2 + d * d) / (2 * d)
    p = (pole - n * pole.dot(n)).normalized()
    aim_bone("mixamorig:RightArm", "ForeArm.R", S + n * a + p * math.sqrt(max(l1 * l1 - a * a, 0.0)))
    aim_bone("ForeArm.R", "mixamorig:RightHand", S + n * d)

def point_katana(blade, edge):
    """Turn the right hand so the held katana's blade points along world `blade` with the edge toward `edge`."""
    blade = blade.normalized()
    edge = (edge - blade * edge.dot(blade)).normalized()
    world = Matrix((blade, edge, blade.cross(edge))).transposed() @ \
        Matrix((BLADE_AXIS, EDGE_AXIS, BLADE_AXIS.cross(EDGE_AXIS))).transposed().inverted()
    pb = pbs["mixamorig:RightHand"]
    loc = pb.matrix.translation.copy()
    pb.matrix = Matrix.Translation(loc) @ (W3.inverted() @ world @ GRIP.to_3x3().inverted()).to_4x4()
    bpy.context.view_layer.update()
    hold_katana()

def body_axes():
    up = Vector((0, 0, 1))
    s = ws("mixamorig:RightArm") - ws("mixamorig:LeftArm")
    s.z = 0
    face = up.cross(s).normalized()
    return face, up.cross(face).normalized(), up   # forward, left, up

# block (still pose) on the idle stance, copying SHOGUN's KendoParry hold (its frames 7-37, measured in
# SHOGUN_Lowpoly.blend): the sword arm reaches almost straight out, hand in front of the face, and the blade rises across
# the body to the character's left at ~34 deg, edge out toward the attacker. Body-relative, so it fits GEKKOU's size:
# hand / elbow are given from the right shoulder in units of the arm's length, the blade and edge as directions. The
# left hand keeps the scabbard at the hip.
# SHOGUN's hand is (0.779, 0.347, 0.451): up at face height and in toward the middle. GEKKOU's sits lower, just under
# the shoulder, and well out to the right with the elbow open, so the blade, not the hand, covers the body: the middle
# of the blade crosses the body's centre line in front of the chest / face. The blade keeps SHOGUN's angle.
GUARD_HAND = (0.62, -0.56, -0.10)      # right hand from the right shoulder / arm length: forward, left, up
GUARD_ELBOW = (0.0, -0.20, -0.10)      # the elbow's bend off the shoulder-hand line (down and out to the right)
GUARD_BLADE = (0.12, 0.82, 0.56)       # blade direction: forward, left, up
GUARD_EDGE = (0.94, 0.10, -0.34)       # cutting edge direction

def guard_pose(i, n):
    face, left, up = body_axes()
    S = ws("mixamorig:RightArm")
    reach = (ws("ForeArm.R") - S).length + (ws("mixamorig:RightHand") - ws("ForeArm.R")).length
    body = lambda v: face * v[0] + left * v[1] + up * v[2]
    reach_right_hand(S + body(GUARD_HAND) * reach, body(GUARD_ELBOW))
    point_katana(body(GUARD_BLADE), body(GUARD_EDGE))

made.append(bake(idle, [1, 1], {}, "AN_Gekkou_Guard", pose_fn=guard_pose, carry=False))
# stepping while guarding: the walk cycles (forward, reversed, hips turned for the side steps) with the guard arm and
# blade posed on every frame against the chest, so the block holds while the legs walk
for name, frames, lean in (("F", list(range(w0, w1 + 1)), {}), ("B", back, {}),
                           ("L", list(range(w0, w1 + 1)), strafe(90)), ("R", list(range(w0, w1 + 1)), strafe(-90))):
    made.append(bake(walk, frames, lean, "AN_Gekkou_GuardWalk" + name, pose_fn=guard_pose, carry=False))

# ---- execution (a perfect guard, then the attack button: CCExecution): one huge horizontal cut, the whole body in it.
# From the guard: coil (hips and shoulders wound to the right, the sword drawn back past the right hip, weight on the
# back foot), then uncoil from the ground up: the front (left) foot steps in and plants, the body sinks into a lunge,
# hips lead, the spine and shoulders whip after them, and the arm carries the blade flat across the front from right
# to left; follow through with the shoulders turned past the target, hold (zanshin), and rise back into a stance.
# Every key is a whole-body pose: hips (yaw / drop / forward), spine (yaw on top of the hips, forward lean), the feet
# (two-bone IK onto the floor, toes turned), the sword hand (on a circle around the chest) and the blade (yaw / pitch).
EXEC_IMPACT = 11   # frame the blade passes straight ahead (CCExecution cuts the target then)
EXEC_KEYS = [
    #  f   hips yaw, spine yaw, lean, drop,  fwd | left foot f, l, lift, yaw | right foot f, l, lift, yaw | hand phi, r, h | blade yaw, pitch
    (1,  (0,   0,   0,  0.00,  0.00,   0.00, 0.00, 0.00,  0,  0.00,  0.00, 0.00,   0,  -47, 0.66, 1.28,   82,  34)),
    (4,  (-15, -15, -2, 0.04, -0.02,   0.03, 0.00, 0.00,  0, -0.06,  0.00, 0.00,  -5,  -85, 0.55, 1.26,  -60,  28)),
    (7,  (-35, -35, -6, 0.10, -0.05,   0.10, 0.00, 0.00,  0, -0.15, -0.04, 0.00, -10, -115, 0.42, 1.22, -155,  15)),
    (9,  (-30, -30, -2, 0.12,  0.02,   0.30, 0.03, 0.10,  8, -0.17, -0.04, 0.00,  -5, -100, 0.48, 1.22, -140,  10)),
    (11, (5,   15,  10, 0.18,  0.18,   0.55, 0.05, 0.00, 15, -0.18, -0.05, 0.00,  10,  -20, 0.62, 1.22,   -5,   0)),
    (13, (30,  35,  15, 0.21,  0.27,   0.55, 0.05, 0.00, 18, -0.20, -0.05, 0.00,  25,   45, 0.60, 1.18,   80,  -4)),
    (16, (45,  50,  18, 0.23,  0.31,   0.55, 0.05, 0.00, 20, -0.20, -0.04, 0.02,  35,   80, 0.55, 1.12,  130, -10)),
    (26, (42,  48,  16, 0.24,  0.31,   0.55, 0.05, 0.00, 20, -0.20, -0.04, 0.02,  35,   78, 0.52, 1.08,  128, -12)),
    (34, (20,  20,   8, 0.14,  0.18,   0.30, 0.04, 0.05, 10, -0.10, -0.03, 0.00,  15,   20, 0.48, 1.02,   60, -25)),
    (40, (0,   5,    2, 0.04,  0.03,   0.05, 0.00, 0.00,  0, -0.03,  0.00, 0.00,   0,  -20, 0.45, 1.00,   10, -35)),
]
EXEC_FRAMES = EXEC_KEYS[-1][0]

def exec_params(f, ks=None):
    """Catmull-Rom through the keys (velocity carries through the swing instead of stopping at every key)."""
    ks = ks or EXEC_KEYS
    i = max(k for k in range(len(ks) - 1) if ks[k][0] <= f) if f < ks[-1][0] else len(ks) - 2
    (f1, p1), (f2, p2) = ks[i], ks[i + 1]
    p0 = ks[i - 1][1] if i > 0 else p1
    p3 = ks[i + 2][1] if i + 2 < len(ks) else p2
    t = min(max((f - f1) / (f2 - f1), 0.0), 1.0)
    return [0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3)
            for a, b, c, d in zip(p0, p1, p2, p3)]

def two_bone(upper, mid, end, target, pole):
    S, E0, H0 = ws(upper), ws(mid), ws(end)
    l1, l2 = (E0 - S).length, (H0 - E0).length
    n = (target - S).normalized()
    d = min((target - S).length, (l1 + l2) * 0.999)
    a = (l1 * l1 - l2 * l2 + d * d) / (2 * d)
    p = (pole - n * pole.dot(n)).normalized()
    aim_bone(upper, mid, S + n * a + p * math.sqrt(max(l1 * l1 - a * a, 0.0)))
    aim_bone(mid, end, S + n * d)

use(idle)
sc.frame_set(1)
X_F, X_L, X_U = body_axes()
X_FLOOR = min(ws("mixamorig:LeftToeBase").z, ws("mixamorig:RightToeBase").z)
X_CHEST = ws("mixamorig:Spine2")
X_FEET = {s: (ws(f"mixamorig:{s}Foot"), (arm.matrix_world @ pbs[f"mixamorig:{s}Foot"].matrix).to_3x3().normalized())
          for s in ("Left", "Right")}

def yaw(deg):
    return Matrix.Rotation(math.radians(deg), 3, X_U)

def turn_world(bone, R):
    pb = pbs[bone]
    a = pb.head.copy()
    pb.matrix = Matrix.Translation(a) @ (W3.inverted() @ R @ W3).to_4x4() @ Matrix.Translation(-a) @ pb.matrix
    bpy.context.view_layer.update()

def exec_pose(i, n, keys=None):
    (hy, sy, lean, drop, fwd, lff, lfl, lfz, lfy, rff, rfl, rfz, rfy, phi, r, h, by, bp) = exec_params(i + 1, keys)
    # hips: turned, sunk and carried forward (everything above and the legs follow; the feet are put back below)
    hb = pbs["mixamorig:Hips"]
    hp = ws("mixamorig:Hips")
    mw = arm.matrix_world @ hb.matrix
    hb.matrix = arm.matrix_world.inverted() @ (Matrix.Translation(X_F * fwd - X_U * drop) @ Matrix.Translation(hp)
                                               @ yaw(hy).to_4x4() @ Matrix.Translation(-hp) @ mw)
    bpy.context.view_layer.update()
    # spine: the shoulders wind further than the hips, and lean into the lunge; neck and head keep the eyes on the target
    facing = yaw(hy + sy * 0.5) @ X_F
    lean_axis = X_U.cross(facing).normalized()
    for b, ws_, wl in (("mixamorig:Spine", 0.30, 0.40), ("mixamorig:Spine1", 0.35, 0.30), ("mixamorig:Spine2", 0.35, 0.30)):
        turn_world(b, yaw(sy * ws_) @ Matrix.Rotation(math.radians(lean * wl), 3, lean_axis))
    for b in ("mixamorig:Neck", "mixamorig:Head"):
        turn_world(b, yaw(-(hy + sy) * 0.38) @ Matrix.Rotation(math.radians(-lean * 0.45), 3, lean_axis))
    # feet: planted on the floor where the key puts them, knees bent forward and a little out
    for side, (ff, fl, fz, fy), out in (("Left", (lff, lfl, lfz, lfy), X_L), ("Right", (rff, rfl, rfz, rfy), -X_L)):
        foot0, rot0 = X_FEET[side]
        two_bone(f"mixamorig:{side}UpLeg", f"mixamorig:{side}Leg", f"mixamorig:{side}Foot",
                 foot0 + X_F * ff + X_L * fl + X_U * fz, yaw(hy * 0.5) @ X_F + out * 0.3)
        fb = pbs[f"mixamorig:{side}Foot"]
        loc = fb.matrix.translation.copy()
        fb.matrix = Matrix.Translation(loc) @ (W3.inverted() @ yaw(fy) @ rot0).to_4x4()
        bpy.context.view_layer.update()
    # sword hand on a circle around the chest (carried with the lunge), the elbow down and away from the body
    centre = X_CHEST + X_F * fwd
    radial = yaw(phi) @ X_F
    hand = centre + radial * r + X_U * (h - (X_CHEST.z - X_FLOOR))
    reach_right_hand(hand, -X_U + radial * 0.6)
    blade = yaw(by) @ (X_F * math.cos(math.radians(bp)) + X_U * math.sin(math.radians(bp)))
    point_katana(blade, X_U.cross(blade))   # the edge leads the right-to-left sweep

made.append(bake(idle, [1] * EXEC_FRAMES, {}, "AN_Gekkou_Execute", pose_fn=exec_pose, carry=False))

def execute_check(act):
    """At the impact frame: blade direction / tip speed; planted feet sliding; closest blade-to-torso distance."""
    use(act)
    tips, feet, clear = {}, {"Left": [], "Right": []}, 9.0
    for f in range(1, EXEC_FRAMES + 1):
        sc.frame_set(f)
        g, t = ws("Katana_Bend"), arm.matrix_world @ pbs["Katana_Bend.002"].tail
        tips[f] = (g, t)
        for s in feet:
            feet[s].append(ws(f"mixamorig:{s}Foot"))
        a, b = ws("mixamorig:Hips"), ws("mixamorig:Neck")
        for k in range(1, 11):
            p = g + (t - g) * (k / 10)
            q = a + (b - a) * min(max((p - a).dot(b - a) / (b - a).length_squared, 0.0), 1.0)
            clear = min(clear, (p - q).length)
    g, t = tips[EXEC_IMPACT]
    d = (t - g).normalized()
    speed = max(((tips[f][1] - tips[f - 1][1]).length * 30) for f in range(EXEC_IMPACT - 2, EXEC_IMPACT + 3))
    slide = {s: max((feet[s][f] - feet[s][f0]).length for f in range(f0, 26)) for s, f0 in (("Left", EXEC_IMPACT - 1), ("Right", 6))}
    print(f"check Execute: impact frame {EXEC_IMPACT}: blade {d.dot(X_F):+.2f} fwd {d.dot(X_L):+.2f} left {d.z:+.2f} up, "
          f"{(g + t).z / 2 - X_FLOOR:.2f} m high, tip up to {speed:.0f} m/s; planted feet slide L {slide['Left'] * 100:.1f} cm "
          f"R {slide['Right'] * 100:.1f} cm; blade keeps {clear:.2f} m off the spine")
execute_check(made[-1])

# ---- blade mode (CCExecution): after a perfect guard the player draws cuts with the mouse during the slow motion, then
# performs them one after another.
#   AN_Gekkou_BladeReady    - the entry into blade mode: a drop into a deep iai stance, its last frame held (READY_KEYS)
#   AN_Gekkou_BladeSlash0-7 - a fast cut in one of 8 directions across the plane facing the target, k * 45 deg
#                            counter-clockwise from the character's right (0 right, 2 up, 4 left, 6 down): the hand
#                            crosses the chest along the stroke while the blade sweeps from trailing to past it, edge
#                            leading; the shoulders turn with it. Straight ahead (impact) on SLASH_IMPACT.
# entering blade mode (non-looping: Unity holds its last frame while the cuts are drawn), the whole body in it: from the
# guard, a small rise as the sword is pulled back, then a drop into a deep, wide iai stance - front (left) foot thrust
# forward, back foot planted far behind, hips sunk and wound right, the shoulders wound further, the body leaning in -
# overshooting a little lower before settling. The blade ends angled down behind the right hip (the blade-mode camera
# looks over the right shoulder). Same key layout as EXEC_KEYS.
READY_KEYS = [
    #  f   hips yaw, spine yaw, lean, drop,  fwd | left foot f, l, lift, yaw | right foot f, l, lift, yaw | hand phi, r, h | blade yaw, pitch
    (1,  (0,    0,   0, 0.00,  0.00,   0.00, 0.00, 0.00,  0,  0.00,  0.00, 0.00,   0,  -47, 0.66, 1.28,   82,  34)),
    (4,  (-18, -22, -5, -0.02, -0.04,  0.04, 0.00, 0.08,  5, -0.06, -0.02, 0.00,  -8, -100, 0.50, 1.32, -90,  35)),
    (7,  (-42, -40, 16, 0.32,  0.06,   0.48, 0.10, 0.00, 22, -0.38, -0.12, 0.00, -35, -140, 0.46, 0.98, -150, -40)),
    (10, (-38, -36, 13, 0.27,  0.05,   0.48, 0.10, 0.00, 22, -0.38, -0.12, 0.00, -35, -136, 0.47, 1.02, -150, -45)),
    (12, (-38, -36, 13, 0.27,  0.05,   0.48, 0.10, 0.00, 22, -0.38, -0.12, 0.00, -35, -136, 0.47, 1.02, -150, -45)),
]
made.append(bake(idle, [1] * READY_KEYS[-1][0], {}, "AN_Gekkou_BladeReady",
                 pose_fn=lambda i, n: exec_pose(i, n, READY_KEYS), carry=False))
SLASH_P = [0.0, 0.04, 0.22, 0.5, 0.78, 0.95, 1.0, 1.0]   # sweep progress per frame
SLASH_IMPACT = 4

def slash_pose(k):
    a = math.radians(45 * k)
    d = -X_L * math.cos(a) + X_U * math.sin(a)
    def pose(i, n):
        s = 2 * SLASH_P[i] - 1
        for b, w in (("mixamorig:Spine", 0.3), ("mixamorig:Spine1", 0.35), ("mixamorig:Spine2", 0.35)):
            turn_world(b, yaw(-28 * math.cos(a) * s * w) @ Matrix.Rotation(math.radians(6 * w), 3, X_U.cross(X_F)))
        S = ws("mixamorig:RightArm")
        reach = (ws("ForeArm.R") - S).length + (ws("mixamorig:RightHand") - ws("ForeArm.R")).length
        mid = (S + ws("mixamorig:LeftArm")) / 2
        reach_right_hand(mid + X_F * (0.8 * reach) + d * (0.6 * reach * s) - X_U * (0.2 * reach), -X_U - X_L * 0.5)
        phi = math.radians(75 * s)
        point_katana(X_F * math.cos(phi) + d * math.sin(phi), d)
    return pose

for k in range(8):
    made.append(bake(idle, [1] * len(SLASH_P), {}, f"AN_Gekkou_BladeSlash{k}", pose_fn=slash_pose(k), carry=False))
    use(made[-1])
    sc.frame_set(SLASH_IMPACT)
    g, t = ws("Katana_Bend"), arm.matrix_world @ pbs["Katana_Bend.002"].tail
    print(f"check BladeSlash{k}: impact blade {(t - g).normalized().dot(X_F):+.2f} fwd, {(g + t).z / 2 - X_FLOOR:.2f} m high")

# YamatoComboA, cleaned up (hits 1-3 + sheath, as AN_Gekkou_YamatoCombo):
# - frames 20-43 (hit 2 and the start of hit 3): the source spins the katana up to 175 deg inside the hand and lets the
#   grip drift 16 cm off the palm; the sword is held rigidly instead (its blade path stays clear of the body)
# - hit 2 turns the whole body 91 deg between frames 23 and 24: two in-between frames (slerped) spread that snap
RIGID = range(20, 44)
SNAP = 23                         # source frame the snap starts on
INSERT = (1 / 3, 2 / 3)
use(yamato)
pose_at = {}
for f in (SNAP, SNAP + 1):
    sc.frame_set(f)
    pose_at[f] = {pb.name: (pb.location.copy(), pb.rotation_quaternion.copy(), pb.scale.copy()) for pb in pbs}
y0, y1 = int(yamato.frame_range[0]), int(yamato.frame_range[1])
SRC_FRAMES = list(range(y0, SNAP + 1)) + [SNAP] * len(INSERT) + list(range(SNAP + 1, y1 + 1))
INSERT_AT = {SNAP - y0 + 1 + k: t for k, t in enumerate(INSERT)}   # output index -> blend toward SNAP + 1

def yamato_pose(i, n):
    if i in INSERT_AT:
        t = INSERT_AT[i]
        for pb in pbs:
            (l0, q0, s0), (l1, q1, s1) = pose_at[SNAP][pb.name], pose_at[SNAP + 1][pb.name]
            if q0.dot(q1) < 0:
                q1 = -q1
            pb.location, pb.rotation_quaternion, pb.scale = l0.lerp(l1, t), q0.slerp(q1, t), s0.lerp(s1, t)
        bpy.context.view_layer.update()
    if SRC_FRAMES[i] in RIGID:
        hold_katana()

made.append(bake(yamato, SRC_FRAMES, {}, "AN_Gekkou_YamatoCombo", pose_fn=yamato_pose, carry=False))

def grip_drift(act, frames):
    use(act)
    worst = 0.0
    for f in frames:
        sc.frame_set(f)
        r = pbs["mixamorig:RightHand"].matrix.inverted() @ pbs["Katana"].matrix
        worst = max(worst, math.degrees(GRIP.to_quaternion().rotation_difference(r.to_quaternion()).angle))
    return worst
use(next(a for a in made if a.name.endswith("AN_Gekkou_Guard")))
sc.frame_set(1)
g, t = ws("Katana_Bend"), arm.matrix_world @ pbs["Katana_Bend.002"].tail
print(f"check Guard: blade {math.degrees(math.asin((t - g).normalized().z)):+.0f} deg up, "
      f"guard {g.z - min(ws('mixamorig:LeftToeBase').z, ws('mixamorig:RightToeBase').z):.2f} m high, "
      f"blade {(t - g).normalized().dot(body_axes()[0]):+.2f} forward")
print(f"check YamatoCombo: katana turned in the hand over hits 2-3 at most {grip_drift(made[-1], range(20, 46)):.0f} deg "
      f"(source {grip_drift(yamato, range(20, 44)):.0f} deg), {len(SRC_FRAMES)} frames")

# self-checks: the scabbard keeps its place in the left hand; the roll turns over once and stays above the floor
def scab_in_lhand(act, f):
    use(act); sc.frame_set(f)
    return pbs["mixamorig:LeftHand"].matrix.inverted() @ pbs["Scabbard"].matrix.translation
err = max((scab_in_lhand(combo, f) - scab_in_lhand(made[1], f)).length * 0.01 for f in range(1, 25))
print(f"check RunSlash scabbard vs KatanaCombo, relative to the left hand: max {err:.4f} m")
roll = next(a for a in made if a.name.endswith("AN_Gekkou_Roll"))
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
    if a not in made and a not in ACTS0:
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
