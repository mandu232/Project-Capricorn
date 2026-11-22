# Retargets GEKKOU's takes (Idle / Walk / Run / KatanaCombo / YamatoComboA) onto every enemy rig (DRIZZLE gets
# staff takes instead, see staff_takes) and writes one
# armature-only FBX per enemy next to its model: Assets/Models/<DIR>/<NAME>_anims.fbx (takes "AN_Enemy_<take>", so the
# Unity builder's clip naming / YamatoComboA split work the same as for the player).
# All rigs share the mixamorig bone names and axis convention, so each mixamo bone simply copies GEKKOU's armature-space
# rotation (the limb points where GEKKOU's points, whatever the rest pose: A-pose, T-pose, arms down); joint positions
# follow the target's own proportions and the hips' travel is scaled by hip height.
# The weapon (root-level bone: Katana / Pipe / Stick) is carried exactly like GEKKOU's katana relative to the right hand:
# its rest geometry (handle point, blade direction) is first aligned onto GEKKOU's katana, then moved by the katana's
# per-frame motion and shifted to the enemy's hand. A scabbard follows GEKKOU's (left hand).
#   blender -b --factory-startup --python Tools/Characters/enemy_anims.py [-- --only DRIZZEL] [--render <dir>]
# --only <DIR> processes one rig; --render <dir> writes contact sheets of DRIZZLE's staff takes.
import bpy, sys, os, math, re, types
from mathutils import Matrix, Quaternion, Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
MODELS = os.path.join(ROOT, "Assets", "Models")
SRC = os.path.join(MODELS, "GEKKOU", "GEKKOU_lowpoly_shared.fbx")
SRC_EXTRA = os.path.join(MODELS, "GEKKOU", "GEKKOU_anims_extra.fbx")  # WalkBack / StrafeLeft / StrafeRight legs
EXTRA_TAKES = ["WalkBack", "StrafeLeft", "StrafeRight"]
# Run inside a live Blender (the MCP): no factory reset; everything goes into this collection and is cleared per run
LIVE = not bpy.app.background
WORK = "EnemyAnimWork"
# model file, weapon root bone, its handle bone, its tip bone (None: unarmed)
ENEMIES = [
    ("SAMIDALE/SAMIDALE_lowpoly", "Pipe", "Pipe_Handle", "Pipe_Ribon"),
    ("KASA/KASA_Lowpoly", "Katana", "Katana_Handle", "Katana_Bend.002"),
    ("KURENAI/KURENAI_lowpoly", None, None, None),
    ("SHOGUN/SHOGUN_Lowpoly", "Katana", "Katana_Handle", "Katana_Bend.002"),
    ("DRIZZEL/DRIZZLE_Lowpoly", "Stick", "Stick_Handle", "Stick_Bend.002"),
]
TAKES = ["Idle", "Walk", "Run", "KatanaCombo", "YamatoComboA"]
RENDER = sys.argv[sys.argv.index("--render") + 1] if "--render" in sys.argv else None
# e.g. DRIZZEL: just that rig (live: set CC_ONLY in the exec globals)
ONLY = globals().get("CC_ONLY") or (sys.argv[sys.argv.index("--only") + 1] if "--only" in sys.argv else None)


def import_fbx(path):
    before, acts = set(bpy.data.objects), set(bpy.data.actions)
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False)
    new = [o for o in bpy.data.objects if o not in before]
    for a in bpy.data.actions:
        if a not in acts:
            a["cc_work"] = True
    if LIVE:
        col = bpy.data.collections[WORK]
        for o in new:
            for c in o.users_collection:
                c.objects.unlink(o)
            col.objects.link(o)
    return next(o for o in new if o.type == 'ARMATURE'), new


def use(obj, act):
    if obj.animation_data is None:
        obj.animation_data_create()
    obj.animation_data.action = act
    try:
        obj.animation_data.action_slot = act.slots[0]
    except Exception:
        pass


def rest(obj, name):
    return obj.data.bones[name].matrix_local.copy()


def head(obj, name):
    return obj.data.bones[name].head_local.copy()


def tail(obj, name):
    return obj.data.bones[name].tail_local.copy()


def align(src_h, src_d, dst_h, dst_d):
    """Rigid transform (armature space) taking a rest piece at src_h pointing src_d onto dst_h pointing dst_d."""
    q = src_d.normalized().rotation_difference(dst_d.normalized())
    return Matrix.Translation(dst_h) @ q.to_matrix().to_4x4() @ Matrix.Translation(-src_h)


SOURCE_ALIAS = {  # GEKKOU's rig renamed its forearms; the enemies keep the mixamo names
    "mixamorig:RightForeArm": "ForeArm.R",
    "mixamorig:LeftForeArm": "ForeArm.L",
}


def source_pose(rig=None):
    """GEKKOU's armature-space pose this frame, also under the enemy rigs' bone names."""
    P = {pb.name: pb.matrix.copy() for pb in (rig or src).pose.bones}
    for dst, s in SOURCE_ALIAS.items():
        if s in P:
            P[dst] = P[s]
    return P


def piece(obj, first, last):
    return head(obj, first), tail(obj, last) - head(obj, first)


def take_of(action):  # "GEKKOU_Rig.001|...|AN_Gekkou_WalkBack.002" -> "...AN_Gekkou_WalkBack"
    return re.sub(r"\.\d{3}$", "", action.name)


def load_source():
    """Fresh scene (live: a cleared work collection) with GEKKOU, the source of every take. src_actions holds the
    shared takes; SOURCES maps every take name to (rig, action), the extra takes on their own armature (their keys are
    local to its rest pose, so they're read there, not applied to the shared rig)."""
    global sc, src, src_actions, SOURCES
    if LIVE:
        col = bpy.data.collections.get(WORK) or bpy.data.collections.new(WORK)
        if col.name not in bpy.context.scene.collection.children:
            bpy.context.scene.collection.children.link(col)
        for o in list(col.objects):
            bpy.data.objects.remove(o)
        for a in list(bpy.data.actions):
            if a.get("cc_work"):
                bpy.data.actions.remove(a)
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    before = set(bpy.data.actions)
    src, src_objs = import_fbx(SRC)
    shared = [a for a in bpy.data.actions if a not in before]
    src_actions = {t: next(a for a in shared if take_of(a).endswith(t)) for t in TAKES}
    before = set(bpy.data.actions)
    xsrc, x_objs = import_fbx(SRC_EXTRA)
    extra = [a for a in bpy.data.actions if a not in before]
    SOURCES = {t: (src, a) for t, a in src_actions.items()}
    SOURCES.update({t: (xsrc, next(a for a in extra if take_of(a).endswith(t))) for t in EXTRA_TAKES})
    for a in bpy.data.actions:
        if a.get("cc_work"):
            a.use_fake_user = True
    if LIVE:
        for o in src_objs + x_objs:
            o.hide_set(True)


def retarget(tgt, weapon, handle, tip):
    bones = tgt.data.bones
    W = tgt.matrix_world  # FBX rigs come in rotated (armature-space up is not z) and scaled 0.01

    def height(obj, name):
        return (obj.matrix_world @ head(obj, name)).z

    k = height(tgt, "mixamorig:Hips") / height(src, "mixamorig:Hips")
    k_rest, s_rest = rest(src, "Katana_Handle"), rest(src, "Scabbard")
    A = align(*piece(tgt, handle, tip), *piece(src, "Katana_Handle", "Katana_Bend.002")) if weapon else None
    A_s = align(*piece(tgt, "Scabbard", "Scabbard.002"), *piece(src, "Scabbard", "Scabbard.002")) \
        if "Scabbard" in bones and "Scabbard.002" in bones else None
    hips_rest = rest(tgt, "mixamorig:Hips")
    toes = ("mixamorig:LeftToeBase", "mixamorig:RightToeBase")
    lift = Vector((0, 0, 0))  # armature-space hips shift that puts the idle feet where the rest pose has them

    def solve(P, hip_off=None):
        T = {}

        def place(b):
            n, r, par = b.name, b.matrix_local, b.parent
            if n.startswith("mixamorig") and n in P:
                q = P[n].to_quaternion()
                pos = P[n].translation * k + lift + (hip_off if hip_off is not None else Vector()) if par is None \
                    else (T[par.name] @ par.matrix_local.inverted() @ r).translation
                T[n] = Matrix.LocRotScale(pos, q, None)
            elif n == weapon:
                shift = T["mixamorig:RightHand"] @ P["mixamorig:RightHand"].normalized().inverted()
                T[n] = shift @ P["Katana_Handle"] @ k_rest.inverted() @ A @ r
            elif n == "Scabbard" and A_s is not None:
                shift = T["mixamorig:LeftHand"] @ P["mixamorig:LeftHand"].normalized().inverted()
                T[n] = shift @ P["Scabbard"] @ s_rest.inverted() @ A_s @ r
            elif par is not None:
                T[n] = T[par.name] @ par.matrix_local.inverted() @ r
            else:  # loose root bone (cape pieces): rides on the hips
                T[n] = T["mixamorig:Hips"] @ hips_rest.inverted() @ r
            for c in b.children:
                place(c)

        place(bones["mixamorig:Hips"])
        for b in bones:
            if b.parent is None and b.name != "mixamorig:Hips":
                place(b)
        return T

    use(src, src_actions["Idle"])
    sc.frame_set(int(src_actions["Idle"].frame_range[0]))
    T = solve(source_pose())
    dz = min(height(tgt, t) for t in toes) - min((W @ T[t].translation).z for t in toes)
    lift[:] = W.inverted().to_3x3() @ Vector((0, 0, dz))
    print(f"{tgt.name}: hips scale {k:.3f}, floor lift {dz:+.3f} m")

    def bake(take, source, frames, post=None):
        """One output take: source frame per output frame; post(i, n, P) -> T replaces the plain retarget."""
        rig, act = SOURCES[source]
        use(rig, act)
        poses = []
        for i, f in enumerate(frames):
            sc.frame_set(f)
            P = source_pose(rig)
            T = post(i, len(frames), P) if post else solve(P)
            pose = {}
            for b in bones:
                r = b.matrix_local
                basis = (b.parent.matrix_local.inverted() @ r).inverted() @ T[b.parent.name].inverted() @ T[b.name] \
                    if b.parent else r.inverted() @ T[b.name]
                pose[b.name] = basis.decompose()
            poses.append(pose)
        dst = bpy.data.actions.new(f"{tgt.name}|AN_Enemy_{take}")
        dst.use_fake_user = True
        dst["cc_work"] = True
        use(tgt, dst)
        for pb in tgt.pose.bones:
            pb.rotation_mode = 'QUATERNION'
        for i, pose in enumerate(poses):
            for pb in tgt.pose.bones:
                loc, rot, _ = pose[pb.name]
                pb.location, pb.rotation_quaternion, pb.scale = loc, rot, Vector((1, 1, 1))
                for path in ("location", "rotation_quaternion", "scale"):
                    pb.keyframe_insert(path, frame=1 + i)
        print(f"{tgt.name} {take}: {len(poses)} frames")
        return dst

    def frames_of(take):
        f0, f1 = (int(round(v)) for v in SOURCES[take][1].frame_range)
        return list(range(f0, f1 + 1))

    if weapon == "Stick":
        return staff_takes(tgt, solve, bake, frames_of, W, hips_rest)
    if tgt.name.startswith("SHOGUN"):
        return kendo_takes(tgt, solve, bake, frames_of, W, hips_rest)
    return [bake(take, take, frames_of(take)) for take in TAKES]


# ---- DRIZZLE: a staff, not a sword. GEKKOU's legs / spine drive the body; the staff is posed directly (character
# space keys: grip point, staff axis, finger direction) and the arms reach it by two-bone IK. The right hand rests on
# the staff's top like on a cane; the left hand joins lower on the shaft for the two-handed moves. Spine lean / twist
# and a hip drop (legs IK'd back onto their planted feet) sell the weight.
#   Idle / Walk / Run   staff planted beside the body / carried / trailed back
#   StaffSlam (1.6 s)   raised two-handed, butt driven into the floor in front at STAFF_SLAM_IMPACT s (the cast)
#   StaffSwing (1.2 s)  wind up to the right, sweep the butt across the front (melee)
STAFF_SLAM_IMPACT = 0.70
STAFF_TAKES = ["Idle", "Walk", "Run", "StaffSlam", "StaffSwing"]


R, F, U = Vector((-1, 0, 0)), Vector((0, -1, 0)), Vector((0, 0, 1))  # character right / forward / up (world)
RH = ("mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand")
LH = ("mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand")
LEGS = [("mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot"),
        ("mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot")]


def loc(v):  # character-space (right, forward, up) metres -> world
    return R * v[0] + F * v[1] + U * v[2]


def set_rot(M, q):
    return Matrix.LocRotScale(M.translation, q, None)


def ease(t, kind):
    t = min(max(t, 0.0), 1.0)
    return t * t if kind == "in" else 1 - (1 - t) ** 2 if kind == "out" else t * t * (3 - 2 * t)


def track(keys, t):
    """keys: [(time, state, ease into this key)] -> interpolated state at t (tuples lerp component-wise)."""
    if t <= keys[0][0]:
        return keys[0][1]
    for (t0, a, _), (t1, b, kind) in zip(keys, keys[1:]):
        if t <= t1:
            x = ease((t - t0) / (t1 - t0), kind)
            return {key: tuple(p + (q - p) * x for p, q in zip(a[key], b[key])) if isinstance(a[key], tuple)
                    else a[key] + (b[key] - a[key]) * x for key in a}
    return keys[-1][1]


def make_poser(tgt, solve, W, hips_rest):
    """Shared posing tools for the hand-keyed takes: two-bone IK, spine bend, crouch with planted feet."""
    bones = tgt.data.bones
    Wi = W.inverted()

    def arm_dir(v):
        return (Wi.to_3x3() @ v).normalized()

    def ik(P, T, chain, target, pole_w, end_rot=None):
        up, lo, end = chain
        S, E0, H0 = T[up].translation, T[lo].translation, T[end].translation
        l1, l2 = (E0 - S).length, (H0 - E0).length
        dv = target - S
        d = min(max(dv.length, abs(l1 - l2) + 1e-3), (l1 + l2) * 0.999)
        n = dv.normalized()
        a = (l1 * l1 - l2 * l2 + d * d) / (2 * d)
        h = math.sqrt(max(l1 * l1 - a * a, 0.0))
        p = arm_dir(pole_w)
        p = (p - n * p.dot(n)).normalized()
        E, H = S + n * a + p * h, S + n * d
        r_up, r_lo, r_end = T[up].to_quaternion(), T[lo].to_quaternion(), T[end].to_quaternion()
        q_up = (r_up @ Vector((0, 1, 0))).rotation_difference(E - S) @ r_up
        r_lo2 = q_up @ r_up.inverted() @ r_lo
        q_lo = (r_lo2 @ Vector((0, 1, 0))).rotation_difference(H - E) @ r_lo2
        P[up], P[lo] = set_rot(P[up], q_up), set_rot(P[lo], q_lo)
        P[end] = set_rot(P[end], end_rot if end_rot is not None else q_lo @ r_lo.inverted() @ r_end)
        return (dv.length - d) * 0.01  # m the target stayed out of reach (0 = reached)

    children = {}
    for b in bones:
        children.setdefault(b.parent.name if b.parent else None, []).append(b.name)

    def subtree(name):
        out, stack = [], [name]
        while stack:
            n = stack.pop()
            out.append(n)
            stack.extend(children.get(n, []))
        return out

    def bend(P, deg_fwd, deg_left):
        """Spread a forward lean and a turn over Spine, Spine1, Spine2 (each rotates everything above it)."""
        q = Quaternion(arm_dir(-R), math.radians(deg_fwd / 3)) @ Quaternion(arm_dir(U), math.radians(deg_left / 3))
        for s in ("mixamorig:Spine", "mixamorig:Spine1", "mixamorig:Spine2"):
            for n in subtree(s):
                if n in P and n.startswith("mixamorig"):
                    P[n] = set_rot(P[n], q @ P[n].to_quaternion())

    def rigid(T, name):  # re-place a bone's children rigidly after it moved
        for c in children.get(name, []):
            T[c] = T[name] @ bones[name].matrix_local.inverted() @ bones[c].matrix_local
            rigid(T, c)

    hips_rest_w = W @ hips_rest.translation

    def body(P, s, planted):
        """The clip's body (hips sway / bob) plus the state's lean, turn and crouch (legs IK'd back onto their feet).
        Returns (T, hip offset for solve, body offset in world)."""
        T0 = solve(P)
        off = W @ T0["mixamorig:Hips"].translation - hips_rest_w
        off = Vector((off.x, off.y, 0 if planted else off.z))
        if s["lean"] or s["turn"]:
            bend(P, s["lean"], s["turn"])
        drop = Wi.to_3x3() @ Vector((0, 0, -s["drop"])) if s["drop"] else None
        if drop is not None:
            T = solve(P, drop)
            for chain in LEGS:
                ik(P, T, chain, T0[chain[2]].translation, F * 1.0 + R * (0.2 if "Right" in chain[0] else -0.2),
                   T0[chain[2]].to_quaternion())
        return solve(P, drop), drop, off

    return types.SimpleNamespace(Wi=Wi, arm_dir=arm_dir, ik=ik, bend=bend, rigid=rigid, body=body, bones=bones)


def staff_takes(tgt, solve, bake, frames_of, W, hips_rest):
    bones = tgt.data.bones
    pz = make_poser(tgt, solve, W, hips_rest)
    Wi, arm_dir, ik, rigid = pz.Wi, pz.arm_dir, pz.ik, pz.rigid

    staff_rest = bones["Stick"].matrix_local
    top = head(tgt, "Stick_Handle")
    axis_rest = (tail(tgt, "Stick_Bend.002") - top).normalized()
    length = (W @ tail(tgt, "Stick_Bend.002") - W @ top).length
    # the right hand rests on the staff's top as in the rest pose, pulled down onto it (the rest pose hovers above)
    off = bones["mixamorig:RightHand"].head_local - top
    hand_rel = staff_rest.inverted() @ Matrix.Translation(-off * 0.55) @ bones["mixamorig:RightHand"].matrix_local
    hand_y_rest = bones["mixamorig:RightHand"].matrix_local.to_3x3() @ Vector((0, 1, 0))

    def staff_T(grip_w, axis_w, fingers_w):
        a = arm_dir(axis_w)
        q1 = axis_rest.rotation_difference(a)
        hy, d = q1 @ hand_y_rest, arm_dir(fingers_w)

        def flat(v):
            v = v - a * v.dot(a)
            return v.normalized() if v.length > 1e-6 else v
        u, w = flat(hy), flat(d)
        q = Quaternion(a, math.atan2(a.dot(u.cross(w)), u.dot(w))) @ q1
        return Matrix.Translation(Wi @ grip_w) @ q.to_matrix().to_4x4() @ Matrix.Translation(-top) @ staff_rest

    def pose(P, s, planted=False, left_hang=None):
        """s: grip (r,f,u), axis (r,f,u), fingers (r,f,u), lean, turn, drop, two (0..1 left hand on the staff)."""
        T, drop, body = pz.body(P, s, planted)
        axis = loc(s["axis"]).normalized()
        grip = loc(s["grip"]) + body
        ST = staff_T(grip, axis, loc(s["fingers"]))
        HR = ST @ hand_rel
        ik(P, T, RH, HR.translation, R * 0.6 - F * 0.4 - U * 0.5, HR.to_quaternion())
        T = solve(P, drop)
        if s["two"] > 0.01:  # left fist lower on the shaft, opposite side of the staff
            o = W.to_3x3() @ (HR.translation - (Wi @ grip))
            o = -o + 2 * o.dot(axis) * axis
            want = Wi @ (grip + axis * 0.38 + o * 0.9)
            target = T[LH[2]].translation.lerp(want, s["two"])
            ik(P, T, LH, target, -R * 0.6 - F * 0.3 - U * 0.5)
            T = solve(P, drop)
        elif left_hang is not None:
            ik(P, T, LH, Wi @ (loc(left_hang) + body), -R * 0.3 - F * 0.6)
            T = solve(P, drop)
        T["Stick"] = ST
        rigid(T, "Stick")
        return T

    def S(grip, axis, fingers=(0, 1, 0), lean=0.0, turn=0.0, drop=0.0, two=0.0):
        return dict(grip=grip, axis=axis, fingers=fingers, lean=lean, turn=turn, drop=drop, two=two)

    rest_pose = S((0.32, 0.14, length + 0.02), (0, 0, -1))                 # planted beside the right foot
    HANG = (-0.26, 0.06, 0.98)
    idle_frames = frames_of("Idle")
    made = [
        bake("Idle", "Idle", idle_frames, lambda i, n, P: pose(P, rest_pose, planted=True, left_hang=HANG)),
        bake("Walk", "Walk", frames_of("Walk"), lambda i, n, P: pose(P, S((0.31, 0.18, length + 0.08), (0, 0.06, -1)))),
        bake("Run", "Run", frames_of("Run"), lambda i, n, P: pose(P, S((0.27, 0.2, 1.2), (0.05, -0.6, -0.8)))),
    ]
    raised = S((0.12, 0.30, 2.0), (0, 0.15, -1), lean=-12, two=1)
    struck = S((0.06, 0.62, length - 0.05), (0, 0.12, -1), lean=24, drop=0.2, two=1)
    slam = [(0.0, rest_pose, "smooth"),
            (0.22, S((0.22, 0.25, 1.45), (0, 0.1, -1), lean=-4, drop=0.02, two=0.6), "smooth"),
            (0.55, raised, "smooth"),
            (STAFF_SLAM_IMPACT, struck, "in"),                                   # accelerate into the floor
            (0.95, S((0.06, 0.62, length - 0.03), (0, 0.12, -1), lean=21, drop=0.17, two=1), "out"),
            (1.6, rest_pose, "smooth")]
    swing = [(0.0, rest_pose, "smooth"),
             (0.3, S((0.34, -0.02, 1.38), (0.8, -0.35, -0.45), lean=-3, turn=-30, two=1), "smooth"),
             (0.5, S((0.05, 0.42, 1.25), (-0.1, 1.0, -0.3), lean=12, turn=5, drop=0.08, two=1), "in"),
             (0.62, S((-0.22, 0.30, 1.2), (-0.9, 0.4, -0.3), lean=10, turn=30, drop=0.06, two=1), "out"),
             (0.82, S((-0.2, 0.28, 1.22), (-0.9, 0.4, -0.3), lean=8, turn=26, drop=0.04, two=1), "smooth"),
             (1.2, rest_pose, "smooth")]
    fps = sc.render.fps
    for name, keys in (("StaffSlam", slam), ("StaffSwing", swing)):
        n = int(round(keys[-1][0] * fps)) + 1
        frames = [idle_frames[i % len(idle_frames)] for i in range(n)]
        made.append(bake(name, "Idle", frames,
                         lambda i, n_, P, keys=keys: pose(P, track(keys, i / fps), planted=True,
                                                          left_hang=HANG if track(keys, i / fps)["two"] < 0.01 else None)))
    return made


# ---- SHOGUN: kendo. Both hands on the hilt (right just above the guard, left near the pommel); GEKKOU's legs give the
# footwork (Idle / Walk / WalkBack / StrafeLeft / StrafeRight: all four directions) and the sword is keyed in character
# space: guard point, blade direction (guard -> tip), lean / turn / crouch. The arms reach the hilt by two-bone IK with
# the elbows hanging down; each hand turns its fingers across the hilt. The scabbard rides at the left hip.
# Poses are sized for SHOGUN's own body (shoulders 1.12 m, arms ~0.46 m) so no arm is stretched straight.
#   KendoIdle, KendoWalkF/B/L/R  chudan: guard at the belly, blade raised steeply toward the opponent
#   KendoStrike (2.0 s)          slow raise overhead (jodan), a held beat, the cut down at KENDO_STRIKE_IMPACT s
#   KendoParry (1.6 s)           blade swept up across the face (uke) by KENDO_PARRY[0] s, held until KENDO_PARRY[1]
KENDO_STRIKE_IMPACT = 0.97
KENDO_PARRY = (0.2, 1.25)
KENDO_STRIKE_LEN, KENDO_PARRY_LEN = 2.0, 1.6
RIGHT_GRIP, LEFT_GRIP = 0.07, 0.25  # m from the guard back along the hilt


def kendo_takes(tgt, solve, bake, frames_of, W, hips_rest):
    bones = tgt.data.bones
    pz = make_poser(tgt, solve, W, hips_rest)
    Wi, arm_dir, ik, rigid = pz.Wi, pz.arm_dir, pz.ik, pz.rigid
    cm = 1.0 / W.to_scale()[0]  # armature units per metre
    sword_rest = bones["Katana"].matrix_local
    guard_rest = head(tgt, "Katana_Bend")                       # the tsuba: widest point of the mesh
    blade_rest = (tail(tgt, "Katana_Bend.002") - guard_rest).normalized()
    edge_rest = arm_dir(Vector((1, 0, 0)))                     # the blade's wide side lies along world x at rest

    def flat(v, a):
        v = v - a * v.dot(a)
        return v.normalized() if v.length > 1e-6 else v

    def sword_T(guard_w, blade_w):
        a = arm_dir(blade_w)
        q1 = blade_rest.rotation_difference(a)
        u, w = flat(q1 @ edge_rest, a), flat(arm_dir(blade_w.cross(R)), a)  # edge leads the cut (down when level)
        q = Quaternion(a, math.atan2(a.dot(u.cross(w)), u.dot(w))) @ q1
        return Matrix.Translation(Wi @ guard_w) @ q.to_matrix().to_4x4() @ Matrix.Translation(-guard_rest) @ sword_rest

    # scabbard: mouth at the left hip, pointing back and down; placed once in the rest pose, then carried by the hips
    scab_rest = bones["Scabbard"].matrix_local
    mouth_rest = head(tgt, "Scabbard")
    s_axis = (tail(tgt, "Scabbard.002") - mouth_rest).normalized()
    mouth_w = W @ hips_rest.translation + loc((-0.17, 0.08, 0.02))
    qs = s_axis.rotation_difference(arm_dir(loc((-0.25, -0.75, -0.6))))
    SCAB = Matrix.Translation(Wi @ mouth_w) @ qs.to_matrix().to_4x4() @ Matrix.Translation(-mouth_rest) @ scab_rest

    stat = {}

    def pose(P, s, planted=False):
        """s: guard (r,f,u) m, blade (r,f,u) direction, lean / turn degrees, drop m."""
        T, drop, body = pz.body(P, s, planted)
        blade = loc(s["blade"]).normalized()
        guard = loc(s["guard"]) + body
        a = arm_dir(blade)
        for chain, along, pole in ((RH, RIGHT_GRIP, R * 0.35 - U * 0.9 - F * 0.1),
                                   (LH, LEFT_GRIP, -R * 0.35 - U * 0.9 - F * 0.1)):
            g = Wi @ (guard - blade * along)
            n = flat(T[chain[0]].translation - g, a)             # from the hilt toward this shoulder
            stat["reach"] = max(stat.get("reach", 0.0), ik(P, T, chain, g + n * 0.045 * cm, pole))
            T = solve(P, drop)
            r = T[chain[2]].to_quaternion()
            P[chain[2]] = set_rot(P[chain[2]], (r @ Vector((0, 1, 0))).rotation_difference(-n) @ r)  # fingers across the hilt
            T = solve(P, drop)
            S_, E_, H_ = (T[b].translation for b in chain)
            elbow = math.degrees((E_ - S_).angle(H_ - E_))
            wrist = math.degrees((H_ - E_).angle(T[chain[2]].to_quaternion() @ Vector((0, 1, 0))))
            stat["elbow"] = (min(stat.get("elbow", (999, 0))[0], elbow), max(stat.get("elbow", (999, 0))[1], elbow))
            stat["wrist"] = max(stat.get("wrist", 0.0), wrist)
        T["Katana"] = sword_T(guard, blade)
        rigid(T, "Katana")
        T["Scabbard"] = T["mixamorig:Hips"] @ hips_rest.inverted() @ SCAB
        rigid(T, "Scabbard")
        return T

    def K(guard, blade, lean=0.0, turn=0.0, drop=0.0):
        return dict(guard=guard, blade=blade, lean=lean, turn=turn, drop=drop)

    chudan = K((0.0, 0.36, 1.0), (0.0, 0.6, 0.8))
    jodan = K((0.0, 0.05, 1.5), (0.0, -0.55, 0.83), lean=-4)
    jodan_hold = K((0.0, 0.02, 1.53), (0.0, -0.62, 0.78), lean=-6)
    cut = K((0.0, 0.48, 1.08), (0.0, 0.92, 0.38), lean=12, drop=0.1)
    follow = K((0.0, 0.42, 0.9), (0.0, 0.85, -0.5), lean=16, drop=0.12)
    uke = K((0.0, 0.3, 1.3), (-0.8, 0.2, 0.56), lean=-3, drop=0.04)
    strike = [(0.0, chudan, "smooth"), (0.6, jodan, "smooth"), (0.85, jodan_hold, "smooth"),
              (KENDO_STRIKE_IMPACT, cut, "in"), (1.12, follow, "out"), (1.45, follow, "smooth"),
              (KENDO_STRIKE_LEN, chudan, "smooth")]
    parry = [(0.0, chudan, "smooth"), (KENDO_PARRY[0], uke, "out"), (KENDO_PARRY[1], uke, "smooth"),
             (KENDO_PARRY_LEN, chudan, "smooth")]

    def baked(name, *args):
        stat.clear()
        act = bake(name, *args)
        print(f"  joints {name}: out of reach {stat.get('reach', 0):.3f} m, elbow bend {stat['elbow'][0]:.0f}-{stat['elbow'][1]:.0f} deg,"
              f" wrist bend max {stat['wrist']:.0f} deg")
        return act

    fps = sc.render.fps
    idle_frames = frames_of("Idle")
    made = [baked("KendoIdle", "Idle", idle_frames, lambda i, n, P: pose(P, chudan, planted=True))]
    for name, source in (("KendoWalkF", "Walk"), ("KendoWalkB", "WalkBack"),
                         ("KendoWalkL", "StrafeLeft"), ("KendoWalkR", "StrafeRight")):
        made.append(baked(name, source, frames_of(source), lambda i, n, P: pose(P, chudan)))
    for name, keys in (("KendoStrike", strike), ("KendoParry", parry)):
        frames = [idle_frames[i % len(idle_frames)] for i in range(int(round(keys[-1][0] * fps)) + 1)]
        made.append(baked(name, "Idle", frames, lambda i, n, P, keys=keys: pose(P, track(keys, i / fps), planted=True)))
    return made


def out_path(model):
    return os.path.join(MODELS, os.path.dirname(model), model.split("/")[1].split("_")[0] + "_anims.fbx")


def contact_sheet(tgt, made, shots, path, side=False):
    """Renders the rig at (take, seconds) shots, 3/4 front view, side by side into one PNG."""
    import numpy as np
    cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
    sc.collection.objects.link(cam)
    cam.data.type = 'ORTHO'
    cam.data.ortho_scale = 2.9
    cam.location = (10, -0.4, 1.15) if side else (-5.5, -8.5, 1.15)
    cam.rotation_euler = (math.radians(90), 0, math.radians(90 if side else -33))
    sc.camera = cam
    sc.render.engine = 'BLENDER_WORKBENCH'
    sc.render.resolution_x = sc.render.resolution_y = 520
    sc.display.shading.light = 'STUDIO'
    sc.display.shading.color_type = 'OBJECT'
    tiles = []
    for take, t in shots:
        act = next(a for a in made if a.name.endswith("AN_Enemy_" + take))
        use(tgt, act)
        sc.frame_set(1 + int(round(t * sc.render.fps)))
        tmp = path + ".tile.png"
        sc.render.filepath = tmp
        bpy.ops.render.render(write_still=True)
        img = bpy.data.images.load(tmp)
        px = np.array(img.pixels[:], dtype=np.float32).reshape(img.size[1], img.size[0], 4)
        tiles.append(px)
        bpy.data.images.remove(img)
    sheet = np.concatenate(tiles, axis=1)
    out = bpy.data.images.new("sheet", sheet.shape[1], sheet.shape[0], alpha=True)
    out.pixels = sheet.ravel()
    out.filepath_raw = path
    out.file_format = 'PNG'
    out.save()
    os.remove(tmp)
    bpy.data.objects.remove(cam)
    print("contact sheet", path)


if True:
    for model, weapon, handle, tip in ENEMIES:
        if ONLY and not model.startswith(ONLY):
            continue
        load_source()
        fps = (sc.render.fps, sc.render.fps_base)
        tgt, _ = import_fbx(os.path.join(MODELS, model + ".fbx"))
        print(f"fps: source {fps[0]}/{fps[1]:.3f}, after enemy import {sc.render.fps}/{sc.render.fps_base:.3f}")
        sc.render.fps, sc.render.fps_base = fps  # export the takes at GEKKOU's rate
        made = retarget(tgt, weapon, handle, tip)
        # foot check: lowest toe over the run (should sit near the floor, like GEKKOU's)
        use(tgt, made[2])
        lows = []
        for f in range(int(made[2].frame_range[0]), int(made[2].frame_range[1]) + 1, 2):
            sc.frame_set(f)
            lows.append(min((tgt.matrix_world @ tgt.pose.bones[b].head).z for b in ("mixamorig:LeftToeBase", "mixamorig:RightToeBase")))
        print(f"check {model}: run toe height min {min(lows):.3f} max {max(lows):.3f} m")
        if weapon == "Stick":  # the slam's staff butt should meet the floor at the impact time
            use(tgt, made[3])
            sc.frame_set(1 + int(round(STAFF_SLAM_IMPACT * sc.render.fps)))
            butt = tgt.matrix_world @ tgt.pose.bones["Stick_Bend.002"].tail
            print(f"check {model}: StaffSlam butt at impact {tuple(round(v, 2) for v in butt)} m")
            if RENDER:
                os.makedirs(RENDER, exist_ok=True)
                contact_sheet(tgt, made, [("Idle", 0.5), ("Walk", 0.4), ("Run", 0.2)], os.path.join(RENDER, "drizzle_move.png"))
                contact_sheet(tgt, made, [("StaffSlam", 0.22),
                                          ("StaffSlam", 0.55), ("StaffSlam", STAFF_SLAM_IMPACT), ("StaffSlam", 0.95)],
                              os.path.join(RENDER, "drizzle_slam.png"))
                contact_sheet(tgt, made, [("StaffSlam", 0.0), ("StaffSlam", 0.22), ("StaffSlam", 0.55), ("StaffSlam", 0.63),
                                          ("StaffSlam", STAFF_SLAM_IMPACT), ("StaffSwing", 0.3), ("StaffSwing", 0.5)],
                              os.path.join(RENDER, "drizzle_side.png"), side=True)
                contact_sheet(tgt, made, [("StaffSwing", 0.3),
                                          ("StaffSwing", 0.5), ("StaffSwing", 0.62)],
                              os.path.join(RENDER, "drizzle_swing.png"))
        for a in list(bpy.data.actions):  # only this rig's takes go into its file (live: only our own work actions)
            if a not in made and (not LIVE or a.get("cc_work")):
                bpy.data.actions.remove(a)
        bpy.data.objects.remove(src)
        use(tgt, made[0])
        bpy.ops.object.select_all(action='DESELECT')
        tgt.select_set(True)
        bpy.context.view_layer.objects.active = tgt
        bpy.ops.export_scene.fbx(filepath=out_path(model), use_selection=True, object_types={'ARMATURE'}, add_leaf_bones=False,
                                 primary_bone_axis='Y', secondary_bone_axis='X', armature_nodetype='NULL',
                                 bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
                                 bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0,
                                 apply_scale_options='FBX_SCALE_NONE', use_armature_deform_only=False)
        print("wrote", out_path(model))

