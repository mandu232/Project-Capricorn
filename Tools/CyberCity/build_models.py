# Builds every modeled asset of the CyberCity test environment and exports one FBX per asset.
# Run headless:
#   blender -b --factory-startup --python Tools/CyberCity/build_models.py
# Conventions: Blender Z-up, metres, the "front" of an asset faces -Y (arrives in Unity facing +Z).
# Material names are placeholders that the Unity builder remaps to toon materials by name.
import bpy, bmesh, math, os, random
from mathutils import Vector, Matrix

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Environment", "CyberCity", "Models")
BLEND = os.path.join(ROOT, "Tools", "CyberCity", "CyberCity_Props.blend")
os.makedirs(OUT, exist_ok=True)

FONT_KR = "C:/Windows/Fonts/malgunbd.ttf"
FONT_EN = "C:/Windows/Fonts/bahnschrift.ttf"
FONT_JP = "C:/Windows/Fonts/YuGothB.ttc"

# metres per texture tile, per material (box-mapped UVs)
UV_SCALE = {
    "M_Concrete": 4.0, "M_ConcreteDark": 4.0, "M_ConcretePatch": 2.0,
    "M_MetalPlate": 2.0, "M_TreadPlate": 2.0, "M_MetalDark": 2.0,
    "M_Facade": 4.0, "M_FacadeWarm": 4.0, "M_FacadeDark": 4.0,
    "M_Grate": 0.6, "M_Painted": 2.0, "M_PaintedTeal": 2.0, "M_PaintedRed": 2.0,
    "M_Hazard": 0.8, "M_Shutter": 2.0, "M_BusPaint": 3.0, "M_BarrelPaint": 1.5, "M_CratePaint": 1.5,
}
PLANAR = {"M_ScreenA", "M_ScreenB", "M_HoloPanel", "M_HoloPanelRed"}  # 0..1 UV per face

for o in list(bpy.data.objects):
    bpy.data.objects.remove(o, do_unlink=True)

_fonts = {}
def font(path):
    if path not in _fonts:
        _fonts[path] = bpy.data.fonts.load(path)
    return _fonts[path]

_mats = {}
def material(name):
    if name not in _mats:
        _mats[name] = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    return _mats[name]


def T(x=0, y=0, z=0):
    return Matrix.Translation(Vector((x, y, z)))


def RZ(a):
    return Matrix.Rotation(a, 4, "Z")


def RX(a):
    return Matrix.Rotation(a, 4, "X")


def RY(a):
    return Matrix.Rotation(a, 4, "Y")


def align_z(d):
    """Rotation matrix taking +Z onto direction d."""
    d = Vector(d).normalized()
    return Vector((0, 0, 1)).rotation_difference(d).to_matrix().to_4x4()


class Asset:
    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.mats = []

    def _mi(self, mat):
        if mat not in self.mats:
            self.mats.append(mat)
        return self.mats.index(mat)

    def merge(self, tmp, mat, m=None, smooth=False):
        if m is not None:
            bmesh.ops.transform(tmp, matrix=m, verts=tmp.verts)
        idx = self._mi(mat)
        vmap = {v: self.bm.verts.new(v.co) for v in tmp.verts}
        for f in tmp.faces:
            try:
                nf = self.bm.faces.new([vmap[v] for v in f.verts])
            except ValueError:
                continue
            nf.material_index = idx
            nf.smooth = smooth and f.smooth
        tmp.free()

    # ---------------------------------------------------------------- primitives
    def box(self, c, s, mat, bevel=0.0, m=None):
        tmp = bmesh.new()
        bmesh.ops.create_cube(tmp, size=1.0)
        bmesh.ops.scale(tmp, vec=Vector(s), verts=tmp.verts)
        if bevel > 0:
            b = min(bevel, min(s) * 0.45)
            bmesh.ops.bevel(tmp, geom=list(tmp.edges), offset=b, segments=1, profile=0.5, affect="EDGES", clamp_overlap=True)
        mm = T(*c) if m is None else m @ T(*c)
        self.merge(tmp, mat, mm)

    def beam(self, p0, p1, t, mat, t2=None, roll=0.0):
        p0, p1 = Vector(p0), Vector(p1)
        d = p1 - p0
        L = d.length
        if L < 1e-5:
            return
        tmp = bmesh.new()
        bmesh.ops.create_cube(tmp, size=1.0)
        bmesh.ops.scale(tmp, vec=Vector((t, t2 or t, L)), verts=tmp.verts)
        self.merge(tmp, mat, T(*((p0 + p1) / 2)) @ align_z(d) @ RZ(roll))

    def cyl(self, p0, p1, r, mat, seg=12, r2=None, caps=True, smooth=True):
        p0, p1 = Vector(p0), Vector(p1)
        d = p1 - p0
        L = d.length
        tmp = bmesh.new()
        bmesh.ops.create_cone(tmp, cap_ends=caps, cap_tris=False, segments=seg, radius1=r, radius2=r if r2 is None else r2, depth=L)
        for f in tmp.faces:
            f.smooth = abs(f.normal.z) < 0.9
        self.merge(tmp, mat, T(*((p0 + p1) / 2)) @ align_z(d), smooth=smooth)

    def tube(self, pts, r, mat, seg=8, closed=False):
        pts = [Vector(p) for p in pts]
        tmp = bmesh.new()
        rings = []
        n = len(pts)
        prev_side = None
        for i, p in enumerate(pts):
            if closed:
                t = (pts[(i + 1) % n] - pts[i - 1]).normalized()
            else:
                t = (pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)]).normalized()
            if prev_side is None:
                ref = Vector((0, 0, 1)) if abs(t.z) < 0.9 else Vector((1, 0, 0))
                side = t.cross(ref).normalized()
            else:
                side = (prev_side - t * prev_side.dot(t)).normalized()
            prev_side = side
            up = side.cross(t)
            rings.append([tmp.verts.new(p + (side * math.cos(a) + up * math.sin(a)) * r)
                          for a in (2 * math.pi * k / seg for k in range(seg))])
        count = n if closed else n - 1
        for i in range(count):
            r0, r1 = rings[i], rings[(i + 1) % n]
            for k in range(seg):
                f = tmp.faces.new((r0[k], r0[(k + 1) % seg], r1[(k + 1) % seg], r1[k]))
                f.smooth = True
        if not closed:
            tmp.faces.new(list(reversed(rings[0])))
            tmp.faces.new(rings[-1])
        bmesh.ops.recalc_face_normals(tmp, faces=tmp.faces)
        self.merge(tmp, mat, smooth=True)

    def ring(self, c, radius, r, mat, seg=24, m=None, tube_seg=6):
        pts = [Vector((math.cos(a) * radius, math.sin(a) * radius, 0)) for a in (2 * math.pi * k / seg for k in range(seg))]
        mm = (T(*c) if m is None else m @ T(*c))
        self.tube([mm @ p for p in pts], r, mat, seg=tube_seg, closed=True)

    def prism(self, prof, x0, x1, mat, m=None, bevel=0.0):
        """Extrude a closed (y, z) profile along X from x0 to x1."""
        tmp = bmesh.new()
        a = [tmp.verts.new((x0, y, z)) for y, z in prof]
        b = [tmp.verts.new((x1, y, z)) for y, z in prof]
        n = len(prof)
        for i in range(n):
            tmp.faces.new((a[i], a[(i + 1) % n], b[(i + 1) % n], b[i]))
        caps = [tmp.faces.new(a), tmp.faces.new(list(reversed(b)))]
        bmesh.ops.recalc_face_normals(tmp, faces=tmp.faces)
        if bevel > 0:
            bmesh.ops.bevel(tmp, geom=list(tmp.edges), offset=bevel, segments=1, profile=0.5, affect="EDGES", clamp_overlap=True)
        bmesh.ops.triangulate(tmp, faces=[f for f in tmp.faces if len(f.verts) > 4])
        self.merge(tmp, mat, m)

    def slab(self, poly, z0, z1, mat, m=None):
        """Extrude a closed (x, y) polygon between heights z0..z1."""
        tmp = bmesh.new()
        a = [tmp.verts.new((x, y, z0)) for x, y in poly]
        b = [tmp.verts.new((x, y, z1)) for x, y in poly]
        n = len(poly)
        for i in range(n):
            tmp.faces.new((a[i], a[(i + 1) % n], b[(i + 1) % n], b[i]))
        tmp.faces.new(a)
        tmp.faces.new(list(reversed(b)))
        bmesh.ops.recalc_face_normals(tmp, faces=tmp.faces)
        bmesh.ops.triangulate(tmp, faces=[f for f in tmp.faces if len(f.verts) > 4])
        self.merge(tmp, mat, m)

    def quad(self, c, normal, w, h, mat, up=(0, 0, 1)):
        n = Vector(normal).normalized()
        u = Vector(up)
        if abs(n.dot(u)) > 0.99:
            u = Vector((0, 1, 0))
        right = u.cross(n).normalized()
        upv = n.cross(right).normalized()
        c = Vector(c)
        tmp = bmesh.new()
        vs = [tmp.verts.new(c + right * sx * w / 2 + upv * sy * h / 2) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        f = tmp.faces.new(vs)
        if f.normal.dot(n) < 0:
            f.normal_flip()
        self.merge(tmp, mat)

    def text(self, body, fnt, size, mat, m, extrude=0.03, align="CENTER", bevel=0.0, spacing=1.0):
        cu = bpy.data.curves.new("txt", "FONT")
        cu.body = body
        cu.font = font(fnt)
        cu.size = size
        cu.extrude = extrude
        cu.bevel_depth = bevel
        cu.align_x = align
        cu.align_y = "CENTER"
        cu.space_line = spacing
        ob = bpy.data.objects.new("txt", cu)
        bpy.context.scene.collection.objects.link(ob)
        bpy.context.view_layer.update()
        me = bpy.data.meshes.new_from_object(ob.evaluated_get(bpy.context.evaluated_depsgraph_get()))
        tmp = bmesh.new()
        tmp.from_mesh(me)
        # text is built in XY facing +Z: stand it up to face -Y
        self.merge(tmp, mat, m @ RX(math.pi / 2))
        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.curves.remove(cu)
        bpy.data.meshes.remove(me)

    # ---------------------------------------------------------------- finish
    def finish(self):
        bm = self.bm
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0005)
        bm.normal_update()
        uv = bm.loops.layers.uv.new("UVMap")
        for f in bm.faces:
            mat = self.mats[f.material_index]
            if mat in PLANAR:
                co = [l.vert.co for l in f.loops]
                n = f.normal
                ax = max(range(3), key=lambda i: abs(n[i]))
                a, b = [(1, 2), (0, 2), (0, 1)][ax]
                mn_a, mx_a = min(c[a] for c in co), max(c[a] for c in co)
                mn_b, mx_b = min(c[b] for c in co), max(c[b] for c in co)
                flip = (n[ax] > 0) if ax == 1 else (n[ax] < 0)
                for l in f.loops:
                    ua = (l.vert.co[a] - mn_a) / max(mx_a - mn_a, 1e-6)
                    l[uv].uv = ((1 - ua) if flip else ua, (l.vert.co[b] - mn_b) / max(mx_b - mn_b, 1e-6))
                continue
            s = UV_SCALE.get(mat, 2.0)
            n = f.normal
            ax = max(range(3), key=lambda i: abs(n[i]))
            for l in f.loops:
                c = l.vert.co
                if ax == 0:
                    l[uv].uv = (c.y / s * (1 if n.x > 0 else -1), c.z / s)
                elif ax == 1:
                    l[uv].uv = (c.x / s * (-1 if n.y > 0 else 1), c.z / s)
                else:
                    l[uv].uv = (c.x / s, c.y / s)
        me = bpy.data.meshes.new(self.name)
        bm.to_mesh(me)
        bm.free()
        for mname in self.mats:
            me.materials.append(material(mname))
        ob = bpy.data.objects.new(self.name, me)
        bpy.context.scene.collection.objects.link(ob)
        return ob


EXPORTED = []

def export(asset):
    ob = asset.finish()
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(OUT, asset.name + ".fbx"), use_selection=True, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
        bake_space_transform=True, mesh_smooth_type="FACE", use_mesh_modifiers=True,
        add_leaf_bones=False, bake_anim=False, path_mode="AUTO")
    EXPORTED.append(ob)
    print(f"exported {asset.name}: {len(ob.data.vertices)} verts, {len(ob.data.polygons)} faces, mats={asset.mats}")


# ===================================================================== buildings
LIT_MATS = (["E_WinWarm", "E_WinWarmDim", "E_WinCool", "E_WinCoolDim", "E_WinTV", "E_WinPink"],
            [3.0, 3.0, 2.0, 2.0, 1.0, 0.3])
OFFICE_MATS = (["E_WinCool", "E_WinCoolDim", "E_WinWarmDim"], [3.0, 2.0, 1.0])


def pick_layout(R, force=None):
    """Window layout for one building block: each block gets its own size, rhythm and floor height."""
    kind = force or R.choices(["punched", "pairs", "tall", "tiny", "band", "mixed"], [3, 2, 2, 2, 1, 2])[0]
    fh = R.uniform(2.9, 3.7)
    lay = {"kind": kind, "fh": fh}
    if kind == "punched":
        lay.update(ww=R.uniform(0.9, 1.7), wh=R.uniform(1.1, 1.7), gap=R.uniform(0.6, 1.6))
    elif kind == "pairs":
        lay.update(ww=R.uniform(0.6, 0.9), wh=R.uniform(1.2, 1.6), gap=R.uniform(1.2, 2.2))
    elif kind == "tall":
        lay.update(ww=R.uniform(0.55, 0.8), wh=min(fh - 0.7, R.uniform(1.9, 2.5)), gap=R.uniform(0.5, 1.1))
    elif kind == "tiny":
        fh = R.uniform(2.6, 3.0)
        lay.update(fh=fh, ww=R.uniform(0.45, 0.7), wh=R.uniform(0.55, 0.85), gap=R.uniform(0.35, 0.7))
    elif kind == "band":
        lay.update(wh=R.uniform(1.0, 1.6), pane=R.uniform(1.0, 2.0))
    else:  # mixed: every floor re-rolls between the punched styles
        lay.update(ww=1.2, wh=1.4, gap=1.0)
    lay["office"] = R.random() < 0.3
    lay["pier_p"] = R.choice([0.0, 0.0, 0.12, 0.2])     # chance a column is a blank structural pier
    lay["stair"] = R.random() < 0.35                     # one column of half-floor stairwell windows
    return lay


def window_dressing(a, R, at, normal, axis, u, zc, ww, wh, mat, detail, low):
    """Curtains / blinds / frames / security grilles around one window (zc = window centre height)."""
    lit = mat.startswith("E_") and mat != "E_WinDim"
    if lit and detail >= 1 and ww > 0.5:
        kind = R.choices(["none", "blind", "curtains", "split"], [0.35, 0.25, 0.3, 0.1])[0]
        if kind == "blind":  # roller blind pulled part way down, backlit
            k = R.uniform(0.2, 0.65)
            a.quad(at(u, zc + wh / 2 - wh * k / 2, 0.028), normal, ww, wh * k, R.choice(["E_BlindWarm", "E_BlindCool"]))
        elif kind == "curtains":
            cm = R.choice(["E_CurtainWarm", "E_CurtainRed", "E_CurtainWarm"])
            for s in (-1, 1):
                k = R.uniform(0.12, 0.32)
                a.quad(at(u + s * (ww / 2 - ww * k / 2), zc, 0.028), normal, ww * k, wh, cm)
        elif kind == "split":  # half the window dark (cupboard / wall behind)
            a.quad(at(u - ww / 4, zc, 0.028), normal, ww / 2, wh, "M_GlassDark")
    if detail >= 1:
        a.box(at(u, zc - wh / 2 - 0.06, 0.07), (0.14, ww + 0.2, 0.08) if axis == 0 else (ww + 0.2, 0.14, 0.08), "M_ConcreteDark")
    if detail >= 2:
        a.box(at(u, zc + wh / 2 + 0.04, 0.05), (0.1, ww + 0.1, 0.08) if axis == 0 else (ww + 0.1, 0.1, 0.08), "M_MetalDark")
        for s in (-1, 1):
            a.box(at(u + s * (ww / 2 + 0.03), zc, 0.05), (0.1, 0.06, wh + 0.1) if axis == 0 else (0.06, 0.1, wh + 0.1), "M_MetalDark")
        if ww > 0.9:
            a.box(at(u, zc, 0.04), (0.05, 0.04, wh) if axis == 0 else (0.04, 0.05, wh), "M_MetalDark")
        if low and R.random() < 0.35:  # 방범창: welded bars in front of low windows
            n = max(3, int(ww / 0.13))
            for k in range(n + 1):
                uu = u - ww / 2 + k * ww / n
                a.box(at(uu, zc, 0.13), (0.03, 0.03, wh + 0.1), "M_MetalDark")
            for zz in (zc - wh / 2, zc + wh / 2):
                a.box(at(u, zz, 0.13), (0.04, ww + 0.06, 0.04) if axis == 0 else (ww + 0.06, 0.04, 0.04), "M_MetalDark")


def facade_windows(a, R, face, x0, x1, z0, z1, depth_half, detail, lay, offset_xy=(0, 0)):
    """face: (axis, sign). Windows on the plane at +/- depth_half along axis, laid out per `lay`."""
    axis, sgn = face
    ox, oy = offset_xy
    width = x1 - x0
    normal = Vector((sgn, 0, 0)) if axis == 0 else Vector((0, sgn, 0))

    def at(u, z, out=0.0):
        if axis == 0:
            return Vector((ox + sgn * (depth_half + out), oy + u, z))
        return Vector((ox + u, oy + sgn * (depth_half + out), z))

    def columns(kind, ww, gap):
        unit = ww * 2 + 0.22 if kind == "pairs" else ww
        n = max(1, int((width + gap) / (unit + gap)))
        span = n * unit + (n - 1) * gap
        start = x0 + (width - span) / 2 + unit / 2
        cols = []
        for i in range(n):
            c = start + i * (unit + gap)
            cols.extend([c - ww / 2 - 0.11, c + ww / 2 + 0.11] if kind == "pairs" else [c])
        return cols

    piers = set()
    stair_col = None
    base_cols = columns(lay["kind"] if lay["kind"] != "mixed" else "punched", lay.get("ww", 1.0), lay.get("gap", 1.0))
    if lay["kind"] != "band":
        for i in range(len(base_cols)):
            if R.random() < lay["pier_p"]:
                piers.add(i)
        if lay["stair"] and len(base_cols) > 2:
            stair_col = R.randrange(len(base_cols))

    fh = lay["fh"]
    z = z0 + 0.9
    while z + fh * 0.8 < z1:
        deep = z < -6
        lived = R.random() < (0.4 if deep else 0.6)
        office = lay["office"]
        kind = lay["kind"]
        if kind == "mixed":
            kind = R.choice(["punched", "tiny", "pairs"])
            ww = {"punched": 1.3, "tiny": 0.6, "pairs": 0.75}[kind] * R.uniform(0.85, 1.15)
            wh = {"punched": 1.4, "tiny": 0.75, "pairs": 1.35}[kind]
            cols = columns(kind, ww, {"punched": 1.0, "tiny": 0.5, "pairs": 1.6}[kind])
        elif kind != "band":
            ww, wh, cols = lay["ww"], lay["wh"], base_cols

        def pick():
            if R.random() < (0.6 if lived else 0.1):
                pool = OFFICE_MATS if office else LIT_MATS
                return R.choices(pool[0], pool[1])[0]
            return "M_GlassDark" if R.random() < 0.85 else "E_WinDim"

        if kind == "band":
            wh = lay["wh"]
            zc = z + 0.9 + wh / 2 - 0.4
            pane = lay["pane"]
            n = max(1, int((width - 0.6) / pane))
            pw = (width - 0.6) / n
            for k in range(n):
                u = x0 + 0.3 + pw * (k + 0.5)
                a.quad(at(u, zc, 0.03), normal, pw - 0.02, wh, pick())
                a.box(at(u - pw / 2, zc, 0.05), (0.08, 0.1, wh + 0.05) if axis == 0 else (0.1, 0.08, wh + 0.05), "M_MetalDark")
            a.box(at((x0 + x1) / 2, zc - wh / 2 - 0.05, 0.06), (0.12, width - 0.5, 0.1) if axis == 0 else (width - 0.5, 0.12, 0.1), "M_ConcreteDark")
        else:
            for i, u in enumerate(cols):
                ci = i // 2 if kind == "pairs" and lay["kind"] == "pairs" else i
                if lay["kind"] != "mixed" and ci in piers:
                    continue
                if lay["kind"] != "mixed" and ci == stair_col:
                    # narrow stairwell slot, offset half a floor
                    zc = z + fh * 0.5 + 0.6
                    if zc + 0.7 < z1:
                        sm = "E_WinCoolDim" if R.random() < 0.6 else "M_GlassDark"
                        a.quad(at(u, zc, 0.02), normal, 0.4, 1.3, sm)
                        if detail >= 1:
                            a.box(at(u, zc - 0.7, 0.06), (0.12, 0.55, 0.06) if axis == 0 else (0.55, 0.12, 0.06), "M_ConcreteDark")
                    continue
                if R.random() < 0.03:  # boarded up
                    a.box(at(u, z + 0.9 + wh / 2, 0.03), (0.04, ww, wh) if axis == 0 else (ww, 0.04, wh), "M_MetalDark")
                    continue
                m = pick()
                zc = z + 0.9 + wh / 2 - (0.25 if kind == "tiny" else 0.0)
                a.quad(at(u, zc, 0.02), normal, ww, wh, m)
                window_dressing(a, R, at, normal, axis, u, zc, ww, wh, m, detail, low=(-2 < z < 10))
                if detail >= 1 and R.random() < 0.1 and z > -20:
                    acp = at(u + R.uniform(-0.2, 0.2), zc - wh / 2 - 0.45, 0.3)
                    a.box(acp, (0.6, 0.9, 0.55) if axis == 0 else (0.9, 0.6, 0.55), "M_Painted", bevel=0.03)
                    a.quad(at(u, zc - wh / 2 - 0.45, 0.61), normal, 0.5, 0.42, "M_Grate")
        if detail >= 1 and R.random() < 0.3:
            a.box(at((x0 + x1) / 2, z - 0.1, 0.05), (0.12, width + 0.1, 0.18) if axis == 0 else (width + 0.1, 0.12, 0.18), "M_ConcreteDark")
        z += fh


def roof_stuff(a, R, w, d, z, ox=0, oy=0):
    # parapet
    for (cx, cy, sx, sy) in ((0, d / 2, w, 0.25), (0, -d / 2, w, 0.25), (w / 2, 0, 0.25, d), (-w / 2, 0, 0.25, d)):
        a.box((ox + cx, oy + cy, z + 0.5), (sx, sy, 1.0), "M_ConcreteDark")
    # water tank
    if R.random() < 0.8:
        tx, ty = ox + R.uniform(-w / 4, w / 4), oy + R.uniform(-d / 4, d / 4)
        for lx, ly in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            a.beam((tx + lx * 1.0, ty + ly * 1.0, z), (tx + lx * 1.0, ty + ly * 1.0, z + 1.6), 0.12, "M_MetalDark")
        a.cyl((tx, ty, z + 1.6), (tx, ty, z + 4.0), 1.5, "M_Painted", seg=16)
        a.cyl((tx, ty, z + 4.0), (tx, ty, z + 4.7), 1.5, "M_MetalDark", seg=16, r2=0.2)
    # machinery boxes
    for _ in range(R.randint(1, 3)):
        bx, by = ox + R.uniform(-w / 3, w / 3), oy + R.uniform(-d / 3, d / 3)
        a.box((bx, by, z + 0.6), (R.uniform(1.2, 3), R.uniform(1, 2.5), 1.2), "M_MetalDark", bevel=0.05)
    # antenna mast with red tip
    if R.random() < 0.7:
        mx, my = ox + R.uniform(-w / 3, w / 3), oy + R.uniform(-d / 3, d / 3)
        hh = R.uniform(5, 12)
        a.cyl((mx, my, z), (mx, my, z + hh), 0.08, "M_MetalDark", seg=6)
        for k in range(1, 4):
            a.beam((mx - 0.6, my, z + hh * k / 4), (mx + 0.6, my, z + hh * k / 4), 0.04, "M_MetalDark")
        a.box((mx, my, z + hh + 0.1), (0.2, 0.2, 0.2), "E_Tail")


def building(name, w, d, top, bottom, seed, detail=1, style="punched", shop=None, blocks=None):
    a = Asset(name)
    R = random.Random(seed)
    fac = R.choice(["M_Facade", "M_FacadeWarm", "M_FacadeDark"])
    if blocks is None:
        blocks = [(-bottom, top, w, d, 0, 0)]
        if top > 20 and R.random() < 0.85:
            split = R.uniform(top * 0.45, top * 0.7)
            sw, sd = w * R.uniform(0.6, 0.85), d * R.uniform(0.6, 0.85)
            blocks = [(-bottom, split, w, d, 0, 0), (split, top, sw, sd, R.uniform(-(w - sw) / 2, (w - sw) / 2) * 0.5, R.uniform(-(d - sd) / 2, (d - sd) / 2) * 0.5)]
    for bi, (z0, z1, bw, bd, ox, oy) in enumerate(blocks):
        a.box((ox, oy, (z0 + z1) / 2), (bw, bd, z1 - z0), fac, bevel=0.12)
        lay = pick_layout(R, "band" if style == "band" and R.random() < 0.7 else None)
        start = 4.6 if (shop and bi == 0) else z0
        for face in ((1, -1), (1, 1), (0, -1), (0, 1)):
            half = bd / 2 if face[0] == 1 else bw / 2
            span = bw if face[0] == 1 else bd
            if face == (1, -1) and shop and bi == 0:
                facade_windows(a, R, face, -span / 2 + 0.6, span / 2 - 0.6, z0, -0.3, half, detail, lay, (ox, oy))
                facade_windows(a, R, face, -span / 2 + 0.6, span / 2 - 0.6, start, z1, half, detail, lay, (ox, oy))
            else:
                facade_windows(a, R, face, -span / 2 + 0.6, span / 2 - 0.6, z0, z1, half, detail, lay, (ox, oy))
        # cornice + optional light strip at block top
        a.box((ox, oy, z1 - 0.2), (bw + 0.3, bd + 0.3, 0.4), "M_ConcreteDark", bevel=0.05)
        if R.random() < 0.45:
            for (cx, cy, sx, sy) in ((0, -bd / 2 - 0.16, bw, 0.04), (0, bd / 2 + 0.16, bw, 0.04), (-bw / 2 - 0.16, 0, 0.04, bd), (bw / 2 + 0.16, 0, 0.04, bd)):
                a.box((ox + cx, oy + cy, z1 - 0.55), (sx, sy, 0.08), R.choice(["E_StripCool", "E_StripCool", "E_NeonRed"]))
        # vertical drain pipes
        for _ in range(R.randint(1, 2 + detail)):
            face = R.choice(((1, -1), (0, -1), (0, 1), (1, 1)))
            if face[0] == 1:
                px, py = ox + R.uniform(-bw / 2 + 0.5, bw / 2 - 0.5), oy + face[1] * (bd / 2 + 0.25)
            else:
                px, py = ox + face[1] * (bw / 2 + 0.25), oy + R.uniform(-bd / 2 + 0.5, bd / 2 - 0.5)
            r = R.uniform(0.09, 0.2)
            a.cyl((px, py, z0), (px, py, z1 - 0.5), r, R.choice(["M_MetalDark", "M_Painted", "M_PaintedTeal"]), seg=10)
            zz = z0 + 1.5
            while zz < z1 - 1:
                a.box((px, py, zz), (r * 2.6, r * 2.6, 0.1), "M_MetalDark")
                zz += 3.0
    z0, z1, bw, bd, ox, oy = blocks[-1]
    roof_stuff(a, R, bw, bd, z1, ox, oy)
    if shop:
        shopfront(a, R, w, d, shop)
    export(a)


def shopfront(a, R, w, d, label):
    y = -d / 2
    # concrete plinth and a heavy lintel band at platform level
    a.box((0, y - 0.05, 0.15), (w + 0.1, 0.12, 0.3), "M_ConcreteDark")
    a.box((0, y - 0.15, 4.35), (w + 0.2, 0.35, 0.5), "M_ConcreteDark", bevel=0.05)
    # roll shutter
    sx = -w * 0.18
    for k in range(30):
        z = 0.3 + k * 0.1
        a.box((sx, y - 0.04 - (k % 2) * 0.015, z + 0.05), (3.4, 0.03, 0.09), "M_Shutter")
    a.box((sx, y - 0.12, 3.45), (3.7, 0.25, 0.35), "M_MetalDark", bevel=0.03)
    for s in (-1, 1):
        a.box((sx + s * 1.78, y - 0.06, 1.8), (0.1, 0.12, 3.2), "M_MetalDark")
    # door
    dx = w * 0.12
    a.box((dx, y - 0.04, 1.2), (1.2, 0.08, 2.4), "M_MetalDark", bevel=0.02)
    a.quad((dx, y - 0.09, 1.75), (0, -1, 0), 0.6, 0.5, "E_WinDim")
    a.box((dx, y - 0.12, 2.5), (1.4, 0.2, 0.12), "M_MetalDark")
    # display window, warm glow
    wx = w * 0.33
    a.quad((wx, y - 0.03, 1.6), (0, -1, 0), 2.4, 1.8, "E_ShopGlow")
    for s in (-1, 1):
        a.box((wx + s * 1.25, y - 0.06, 1.6), (0.1, 0.1, 2.0), "M_MetalDark")
    a.box((wx, y - 0.06, 0.62), (2.6, 0.12, 0.08), "M_MetalDark")
    a.box((wx, y - 0.06, 2.58), (2.6, 0.12, 0.08), "M_MetalDark")
    # awning over the window
    a.box((wx, y - 0.55, 2.95), (2.9, 1.1, 0.06), "M_AwningRed", m=None)
    for s in (-1, 1):
        a.beam((wx + s * 1.4, y, 3.2), (wx + s * 1.4, y - 1.05, 2.95), 0.05, "M_MetalDark")
    # painted shop sign board with relief letters
    a.box((sx + 0.5, y - 0.2, 3.95), (5.2, 0.12, 0.7), "M_SignCream", bevel=0.02)
    a.text(label, FONT_KR, 0.5, "M_SignTextRed", T(sx + 0.5, y - 0.27, 3.95), extrude=0.015)
    # wall lamps
    for lx in (sx - 2.4, wx + 1.6):
        a.box((lx, y - 0.15, 3.0), (0.25, 0.3, 0.15), "M_MetalDark")
        a.quad((lx, y - 0.2, 2.92), (0, 0, -1), 0.18, 0.2, "E_LampWarm")
    # electrical boxes and conduits beside the door
    a.box((dx + 1.1, y - 0.12, 1.5), (0.5, 0.22, 0.7), "M_PaintedTeal", bevel=0.02)
    for k in range(3):
        a.cyl((dx + 0.95 + k * 0.15, y - 0.1, 1.85), (dx + 0.95 + k * 0.15, y - 0.1, 4.1), 0.025, "M_MetalDark", seg=6)


# ===================================================================== platform and floor parts
def platform():
    a = Asset("SM_Platform")
    W, L = 14.0, 22.0
    a.box((0, 0, -0.35), (W, L, 0.7), "M_Concrete", bevel=0.04)
    # curb along the open (-X) edge and steel lip beams on every edge
    a.box((-W / 2 + 0.2, 0, 0.08), (0.4, L, 0.16), "M_ConcreteDark", bevel=0.03)
    for sgn in (-1, 1):
        a.box((sgn * (W / 2 + 0.06), 0, -0.45), (0.14, L + 0.2, 0.5), "M_MetalDark")
        a.box((0, sgn * (L / 2 + 0.06), -0.45), (W + 0.2, 0.14, 0.5), "M_MetalDark")
    # underside I-beams
    for x in (-5.5, -2, 1.5, 5):
        a.box((x, 0, -0.95), (0.3, L, 0.5), "M_MetalDark")
        a.box((x, 0, -1.2), (0.6, L, 0.06), "M_MetalDark")
    for y in range(-10, 11, 4):
        a.box((0, y, -0.95), (W, 0.25, 0.4), "M_MetalDark")
    # support columns plunging into the fog, with cross bracing
    for x in (-5.5, 5):
        for y in (-9, 0, 9):
            a.box((x, y, -26), (0.7, 0.7, 50), "M_MetalDark", bevel=0.04)
    for y in (-9, 0, 9):
        z = -2
        while z > -48:
            a.beam((-5.5, y, z), (5, y, z - 5), 0.18, "M_MetalDark")
            a.beam((-5.5, y, z - 5), (5, y, z), 0.18, "M_MetalDark")
            z -= 6
    for x in (-5.5, 5):
        z = -2
        while z > -48:
            a.beam((x, -9, z), (x, 0, z - 5), 0.18, "M_MetalDark")
            a.beam((x, 0, z), (x, 9, z - 5), 0.18, "M_MetalDark")
            z -= 6
    # pipes hanging under the deck
    for k, x in enumerate((-4.2, -3.7, 3.2)):
        a.cyl((x, -L / 2 - 1, -1.6 - k * 0.2), (x, L / 2 + 1, -1.6 - k * 0.2), 0.18 + 0.06 * k, "M_PaintedTeal" if k == 1 else "M_MetalDark", seg=12)
    export(a)


def metal_plate(name, w, d, seed, mat="M_TreadPlate"):
    a = Asset(name)
    R = random.Random(seed)
    a.box((0, 0, 0.012), (w, d, 0.024), mat, bevel=0.008)
    step = 0.25
    for sx in (-1, 1):
        y = -d / 2 + 0.08
        while y < d / 2 - 0.05:
            a.cyl((sx * (w / 2 - 0.05), y, 0.024), (sx * (w / 2 - 0.05), y, 0.034), 0.018, "M_MetalDark", seg=6)
            y += step
    for sy in (-1, 1):
        x = -w / 2 + 0.08
        while x < w / 2 - 0.05:
            a.cyl((x, sy * (d / 2 - 0.05), 0.024), (x, sy * (d / 2 - 0.05), 0.034), 0.018, "M_MetalDark", seg=6)
            x += step
    # weld bead along one edge
    if R.random() < 0.7:
        a.box((0, -d / 2 - 0.01, 0.01), (w, 0.03, 0.02), "M_MetalDark")
    export(a)


def concrete_patch(name, rx, ry, seed):
    a = Asset(name)
    R = random.Random(seed)
    pts = []
    n = 14
    for i in range(n):
        ang = 2 * math.pi * i / n
        r = R.uniform(0.75, 1.0)
        pts.append((math.cos(ang) * rx * r, math.sin(ang) * ry * r))
    a.slab(pts, 0.0, 0.015, "M_ConcretePatch")
    export(a)


def manhole():
    a = Asset("SM_Manhole")
    a.cyl((0, 0, 0), (0, 0, 0.02), 0.52, "M_ConcreteDark", seg=24)
    a.cyl((0, 0, 0.0), (0, 0, 0.035), 0.44, "M_MetalDark", seg=24)
    for rr in (0.36, 0.25, 0.12):
        a.ring((0, 0, 0.037), rr, 0.012, "M_MetalDark", seg=24)
    for k in range(8):
        ang = k * math.pi / 4
        a.beam((math.cos(ang) * 0.12, math.sin(ang) * 0.12, 0.04), (math.cos(ang) * 0.4, math.sin(ang) * 0.4, 0.04), 0.022, "M_MetalDark")
    a.box((0.3, 0, 0.04), (0.08, 0.03, 0.012), "M_MetalDark")
    export(a)


def floor_vent():
    a = Asset("SM_FloorVent")
    W, D = 1.4, 0.9
    a.box((0, 0, -0.04), (W - 0.1, D - 0.1, 0.02), "M_Grate")
    for sx in (-1, 1):
        a.box((sx * W / 2, 0, 0.02), (0.08, D + 0.08, 0.06), "M_MetalDark", bevel=0.01)
    for sy in (-1, 1):
        a.box((0, sy * D / 2, 0.02), (W, 0.08, 0.06), "M_MetalDark", bevel=0.01)
    for k in range(9):
        x = -W / 2 + 0.12 + k * (W - 0.24) / 8
        a.box((x, 0, 0.0), (0.04, D - 0.1, 0.05), "M_MetalPlate", m=None)
    a.box((0, 0, 0.0), (W - 0.1, 0.05, 0.06), "M_MetalDark")
    export(a)


def drain_channel():
    a = Asset("SM_DrainChannel")
    L, W = 4.0, 0.36
    a.box((0, 0, -0.03), (W - 0.06, L, 0.02), "M_Grate")
    for sx in (-1, 1):
        a.box((sx * W / 2, 0, 0.0), (0.05, L, 0.05), "M_MetalDark")
    y = -L / 2 + 0.05
    while y < L / 2:
        a.box((0, y, -0.002), (W - 0.05, 0.025, 0.035), "M_MetalDark")
        y += 0.12
    export(a)


def railing():
    a = Asset("SM_Railing")
    L, H = 2.0, 1.15
    a.cyl((0, 0, H), (L, 0, H), 0.03, "M_Painted", seg=8)
    a.cyl((0, 0, 0.1), (L, 0, 0.1), 0.022, "M_Painted", seg=8)
    a.cyl((0, 0, 0.62), (L, 0, 0.62), 0.016, "M_MetalDark", seg=6)
    x0, x1, z0, z1 = 0.05, L - 0.05, 0.12, H - 0.03
    sp = 0.075
    for sgn in (1, -1):
        c = -(z1 - z0) - 2.0
        while c < L + (z1 - z0) + 2.0:
            # line: z - z0 = sgn * (x - c)
            pts = []
            for x in (x0, x1):
                z = z0 + sgn * (x - c)
                if z0 <= z <= z1:
                    pts.append((x, z))
            for z in (z0, z1):
                x = c + (z - z0) * sgn
                if x0 <= x <= x1:
                    pts.append((x, z))
            pts = sorted(set((round(p[0], 4), round(p[1], 4)) for p in pts))
            if len(pts) >= 2:
                p0, p1 = pts[0], pts[-1]
                if (p1[0] - p0[0]) ** 2 + (p1[1] - p0[1]) ** 2 > 0.002:
                    a.beam((p0[0], 0, p0[1]), (p1[0], 0, p1[1]), 0.008, "M_MetalDark")
            c += sp
    export(a)


def railing_post():
    a = Asset("SM_RailingPost")
    a.box((0, 0, 0.6), (0.07, 0.07, 1.2), "M_Painted", bevel=0.01)
    a.box((0, 0, 0.01), (0.2, 0.2, 0.02), "M_MetalDark")
    a.box((0, 0, 1.21), (0.09, 0.09, 0.03), "M_MetalDark")
    export(a)


def utility_pole():
    a = Asset("SM_UtilityPole")
    H = 11.0
    a.cyl((0, 0, 0), (0, 0, H), 0.2, "M_ConcreteDark", seg=14, r2=0.13)
    a.box((0, 0, 0.05), (0.7, 0.7, 0.1), "M_MetalDark")
    for (z, half) in ((10.2, 1.3), (9.0, 1.1)):
        a.box((0, 0, z), (half * 2, 0.14, 0.14), "M_MetalDark")
        a.beam((0, 0, z - 0.9), (half * 0.6, 0, z - 0.07), 0.05, "M_MetalDark")
        a.beam((0, 0, z - 0.9), (-half * 0.6, 0, z - 0.07), 0.05, "M_MetalDark")
        for x in (-half + 0.1, -half * 0.45, half * 0.45, half - 0.1):
            for k in range(3):
                a.cyl((x, 0, z + 0.07 + k * 0.07), (x, 0, z + 0.12 + k * 0.07), 0.055 - k * 0.008, "M_Insulator", seg=8)
    # transformer can on a bracket
    a.box((0, -0.3, 7.6), (0.12, 0.5, 0.12), "M_MetalDark")
    a.cyl((0, -0.65, 6.9), (0, -0.65, 7.9), 0.32, "M_Painted", seg=14)
    a.cyl((0, -0.65, 7.9), (0, -0.65, 8.0), 0.34, "M_MetalDark", seg=14)
    for k in range(2):
        a.cyl((-0.12 + k * 0.24, -0.65, 8.0), (-0.12 + k * 0.24, -0.65, 8.2), 0.04, "M_Insulator", seg=6)
    # junction boxes, conduit, climbing pegs, a small sodium lamp
    a.box((0, -0.25, 2.2), (0.4, 0.2, 0.6), "M_PaintedTeal", bevel=0.02)
    a.cyl((0.1, -0.22, 2.5), (0.1, -0.22, 6.8), 0.03, "M_MetalDark", seg=6)
    for k in range(10):
        z = 2.8 + k * 0.42
        s = 1 if k % 2 == 0 else -1
        a.cyl((0, 0, z), (s * 0.38, 0, z), 0.02, "M_MetalDark", seg=6)
    a.beam((0, 0, 6.2), (0, -0.9, 6.35), 0.05, "M_MetalDark")
    a.box((0, -1.0, 6.3), (0.25, 0.4, 0.12), "M_MetalDark", bevel=0.02)
    a.quad((0, -1.0, 6.235), (0, 0, -1), 0.18, 0.3, "E_LampWarm")
    # paper flyers wrapped around the pole
    for k in range(3):
        z = 1.3 + k * 0.45
        ang = k * 1.4
        a.quad((math.cos(ang) * 0.2, math.sin(ang) * 0.2, z), (math.cos(ang), math.sin(ang), 0), 0.22, 0.32, "M_SignCream")
    export(a)


def street_lamp():
    a = Asset("SM_StreetLamp")
    a.box((0, 0, 0.1), (0.45, 0.45, 0.2), "M_MetalDark", bevel=0.03)
    a.cyl((0, 0, 0.2), (0, 0, 5.4), 0.08, "M_Painted", seg=10, r2=0.06)
    pts = [(0, 0, 5.2)] + [(0, -1.4 * (1 - math.cos(t * math.pi / 2)) - 0.0, 5.2 + 0.6 * math.sin(t * math.pi / 2)) for t in (0.2, 0.4, 0.6, 0.8, 1.0)]
    pts = [(0, 0, 5.2), (0, -0.25, 5.55), (0, -0.6, 5.75), (0, -1.0, 5.82), (0, -1.5, 5.82)]
    a.tube(pts, 0.05, "M_Painted", seg=8)
    a.box((0, -1.65, 5.78), (0.35, 0.7, 0.16), "M_MetalDark", bevel=0.04)
    a.quad((0, -1.68, 5.695), (0, 0, -1), 0.26, 0.56, "E_LampWhite")
    a.box((0, -0.15, 3.0), (0.18, 0.12, 0.35), "M_MetalDark")
    export(a)


# ===================================================================== signs
def neon_red():
    a = Asset("SM_NeonSign_Red")
    W, H, D = 1.7, 5.4, 0.18
    a.box((0, 0, 0), (W, D, H), "M_SignDark", bevel=0.03)
    # frame tube + letters (filled neon faces)
    r = 0.025
    fx, fz = W / 2 - 0.1, H / 2 - 0.1
    a.tube([(-fx, -D / 2 - 0.05, -fz), (fx, -D / 2 - 0.05, -fz), (fx, -D / 2 - 0.05, fz), (-fx, -D / 2 - 0.05, fz)], r, "E_NeonRed", seg=6, closed=True)
    a.text("夜\n市\n酒\n場", FONT_KR, 1.05, "E_NeonRed", T(0, -D / 2 - 0.02, 0.1), extrude=0.03, spacing=1.15)
    # mounting arms to the wall behind (+Y)
    for z in (-1.8, 1.8):
        a.beam((0, D / 2, z), (0, D / 2 + 0.8, z), 0.08, "M_MetalDark")
        a.box((0, D / 2 + 0.82, z), (0.3, 0.05, 0.3), "M_MetalDark")
    # small transformer box and cables on the back
    a.box((0, D / 2 + 0.1, -2.3), (0.4, 0.2, 0.5), "M_MetalDark")
    export(a)


def neon_blue():
    a = Asset("SM_NeonSign_Blue")
    W, H = 5.0, 1.8
    # wire-grid backing like a mesh panel
    for k in range(13):
        x = -W / 2 + k * W / 12
        a.beam((x, 0, -H / 2), (x, 0, H / 2), 0.025, "M_MetalDark")
    for k in range(6):
        z = -H / 2 + k * H / 5
        a.beam((-W / 2, 0, z), (W / 2, 0, z), 0.025, "M_MetalDark")
    a.tube([(-W / 2 - 0.1, -0.06, -H / 2 - 0.1), (W / 2 + 0.1, -0.06, -H / 2 - 0.1), (W / 2 + 0.1, -0.06, H / 2 + 0.1), (-W / 2 - 0.1, -0.06, H / 2 + 0.1)], 0.03, "E_NeonBlue", seg=6, closed=True)
    a.text("NOODLE BAR", FONT_EN, 0.85, "E_NeonBlue", T(0, -0.06, 0.18), extrude=0.03)
    a.text("24 HRS", FONT_EN, 0.38, "E_NeonBlue", T(0, -0.06, -0.55), extrude=0.02)
    for x in (-W / 2 + 0.3, W / 2 - 0.3):
        a.beam((x, 0, 0), (x, 0.7, 0), 0.06, "M_MetalDark")
    export(a)


def neon_small():
    a = Asset("SM_NeonSign_Small")
    a.box((0, 0, 0), (1.5, 0.12, 0.55), "M_SignDark", bevel=0.02)
    a.text("영업중", FONT_KR, 0.34, "E_NeonRed", T(0, -0.08, 0.0), extrude=0.02)
    a.tube([(-0.68, -0.08, -0.22), (0.68, -0.08, -0.22), (0.68, -0.08, 0.22), (-0.68, -0.08, 0.22)], 0.015, "E_NeonRed", seg=5, closed=True)
    export(a)


def hanging_sign(name, label, board_w, board_h, board_mat, text_mat, text_size, arm=1.4, vertical=False, mast=0.0):
    """Bracket arm sticks out along -X from the mount at the origin; the board hangs under the arm.
    With mast > 0 the whole sign sits on a vertical pipe of that height that clamps onto a railing post."""
    a = Asset(name)
    # clamp on the post + arm + diagonal stay
    a.box((0, 0, 0), (0.12, 0.12, 0.3), "M_MetalDark")
    a.beam((0, 0, 0.1), (-arm, 0, 0.1), 0.06, "M_MetalDark")
    a.beam((0, 0, -0.5), (-arm * 0.6, 0, 0.08), 0.04, "M_MetalDark")
    a.box((0, 0, -0.5), (0.1, 0.1, 0.25), "M_MetalDark")
    cx = -arm / 2 - 0.05
    top = -0.25
    for sx in (-1, 1):
        x = cx + sx * (board_w / 2 - 0.1)
        # chain as small alternating links
        z = 0.07
        k = 0
        while z > top:
            a.box((x, 0, z - 0.04), (0.012, 0.05 if k % 2 else 0.012, 0.08), "M_MetalDark")
            z -= 0.07
            k += 1
    zc = top - board_h / 2
    a.box((cx, 0, zc), (board_w, 0.06, board_h), board_mat, bevel=0.015)
    a.box((cx, 0, top - 0.02), (board_w + 0.06, 0.09, 0.05), "M_MetalDark")
    a.box((cx, 0, top - board_h + 0.02), (board_w + 0.06, 0.09, 0.05), "M_MetalDark")
    body = "\n".join(label) if vertical else label
    a.text(body, FONT_KR, text_size, text_mat, T(cx, -0.035, zc), extrude=0.008, spacing=1.0)
    a.text(body, FONT_KR, text_size, text_mat, T(cx, 0.035, zc) @ RZ(math.pi), extrude=0.008, spacing=1.0)
    if mast > 0:
        bmesh.ops.translate(a.bm, vec=Vector((0, 0, mast)), verts=a.bm.verts)
        a.cyl((0, 0, 0), (0, 0, mast + 0.15), 0.045, "M_Painted", seg=8)
        a.box((0, 0, 0.12), (0.14, 0.14, 0.24), "M_MetalDark")
    export(a)


def billboard():
    a = Asset("SM_Billboard")
    W, H = 6.4, 3.4
    a.box((0, 0.1, 0), (W + 0.3, 0.2, H + 0.3), "M_MetalDark", bevel=0.04)
    a.quad((0, -0.005, 0), (0, -1, 0), W, H, "M_ScreenA")
    # back truss and wall brackets
    for x in (-W / 2 + 0.3, 0, W / 2 - 0.3):
        a.beam((x, 0.2, -H / 2), (x, 0.2, H / 2), 0.1, "M_MetalDark")
        for z in (-H / 2 + 0.3, H / 2 - 0.3):
            a.beam((x, 0.2, z), (x, 1.2, z), 0.1, "M_MetalDark")
    a.beam((-W / 2 + 0.3, 0.25, -H / 2), (W / 2 - 0.3, 0.25, H / 2), 0.06, "M_MetalDark")
    a.beam((-W / 2 + 0.3, 0.25, H / 2), (W / 2 - 0.3, 0.25, -H / 2), 0.06, "M_MetalDark")
    # little flood lamps on top
    for x in (-2.2, 0, 2.2):
        a.beam((x, 0.1, H / 2 + 0.15), (x, -0.5, H / 2 + 0.45), 0.04, "M_MetalDark")
        a.box((x, -0.55, H / 2 + 0.45), (0.3, 0.18, 0.14), "M_MetalDark")
        a.quad((x, -0.55, H / 2 + 0.375), (0, 0, -1), 0.24, 0.12, "E_LampWhite")
    export(a)


# ===================================================================== props
def ac_unit():
    a = Asset("SM_ACUnit")
    a.box((0, 0, 0.35), (0.95, 0.42, 0.7), "M_Painted", bevel=0.03)
    a.cyl((-0.12, -0.21, 0.35), (-0.12, -0.23, 0.35), 0.27, "M_Rubber", seg=20)
    a.ring((0, 0, 0), 0.27, 0.015, "M_MetalDark", seg=20, m=T(-0.12, -0.235, 0.35) @ RX(math.pi / 2))
    for k in range(4):
        ang = k * math.pi / 2 + 0.4
        a.beam((-0.12, -0.235, 0.35), (-0.12 + math.cos(ang) * 0.25, -0.235, 0.35 + math.sin(ang) * 0.25), 0.012, "M_MetalDark")
    for k in range(6):
        z = 0.12 + k * 0.09
        a.box((0.32, -0.215, z), (0.2, 0.01, 0.03), "M_MetalDark")
    for sx in (-1, 1):
        a.box((sx * 0.35, 0.05, -0.02), (0.06, 0.6, 0.06), "M_MetalDark")
    export(a)


def barrel():
    a = Asset("SM_Barrel")
    a.cyl((0, 0, 0), (0, 0, 0.9), 0.3, "M_BarrelPaint", seg=18)
    for z in (0.02, 0.3, 0.6, 0.88):
        a.cyl((0, 0, z - 0.015), (0, 0, z + 0.015), 0.312, "M_MetalDark", seg=18)
    a.cyl((0.12, 0.05, 0.9), (0.12, 0.05, 0.92), 0.04, "M_MetalDark", seg=8)
    export(a)


def crate():
    a = Asset("SM_Crate")
    s = 0.9
    a.box((0, 0, s / 2), (s - 0.04, s - 0.04, s - 0.04), "M_CratePaint")
    for (x, y) in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.box((x * (s / 2 - 0.04), y * (s / 2 - 0.04), s / 2), (0.08, 0.08, s), "M_MetalDark")
    for z in (0.04, s - 0.04):
        for (sx, sy, w, d) in ((0, -1, s, 0.08), (0, 1, s, 0.08), (-1, 0, 0.08, s), (1, 0, 0.08, s)):
            a.box((sx * (s / 2 - 0.04), sy * (s / 2 - 0.04), z), (w, d, 0.08), "M_MetalDark")
    a.box((0, -s / 2 + 0.005, s / 2), (0.5, 0.01, 0.2), "M_Hazard")
    export(a)


def barrier():
    a = Asset("SM_Barrier")
    prof = [(-0.3, 0.0), (0.3, 0.0), (0.3, 0.08), (0.12, 0.32), (0.09, 0.8), (-0.09, 0.8), (-0.12, 0.32), (-0.3, 0.08)]
    a.prism(prof, -1.0, 1.0, "M_Concrete")
    for sgn in (-1, 1):
        a.box((0, sgn * 0.104, 0.6), (1.9, 0.01, 0.26), "M_Hazard", m=None)
    export(a)


def vending():
    a = Asset("SM_VendingMachine")
    a.box((0, 0, 0.95), (1.0, 0.8, 1.9), "M_PaintedRed", bevel=0.03)
    a.quad((-0.1, -0.405, 1.15), (0, -1, 0), 0.65, 1.2, "E_VendGlow")
    a.box((0.37, -0.42, 1.1), (0.18, 0.04, 0.6), "M_Rubber")
    for k in range(5):
        a.box((0.37, -0.445, 0.9 + k * 0.1), (0.06, 0.01, 0.04), "E_LampWhite")
    a.box((-0.1, -0.42, 0.35), (0.6, 0.05, 0.2), "M_Rubber")
    a.box((0, -0.41, 1.85), (0.9, 0.04, 0.12), "E_NeonBlue")
    export(a)


def junction_box():
    a = Asset("SM_JunctionBox")
    a.box((0, -0.12, 0), (0.6, 0.24, 0.8), "M_Painted", bevel=0.02)
    a.box((0, -0.25, 0), (0.5, 0.02, 0.7), "M_PaintedTeal")
    a.box((0.0, -0.27, 0.1), (0.08, 0.02, 0.08), "M_Hazard")
    for k in range(4):
        x = -0.2 + k * 0.13
        a.cyl((x, -0.1, 0.4), (x, -0.1, 2.0), 0.025, "M_MetalDark", seg=6)
    export(a)


def steam_pipe_stack():
    a = Asset("SM_PipeCluster")
    # cluster of horizontal pipes along a wall, 4 m long, with brackets; runs along X
    L = 4.0
    rs = [0.22, 0.14, 0.1, 0.16]
    zs = [0.0, 0.42, 0.7, 0.98]
    ms = ["M_PaintedTeal", "M_MetalDark", "M_Painted", "M_MetalDark"]
    for r, z, m in zip(rs, zs, ms):
        a.cyl((-L / 2, -0.35, z), (L / 2, -0.35, z), r, m, seg=12)
        for x in (-L / 2 + 0.05, L / 2 - 0.05):
            a.cyl((x - 0.04, -0.35, z), (x + 0.04, -0.35, z), r + 0.04, "M_MetalDark", seg=12)
    for x in (-1.0, 1.0):
        a.box((x, -0.2, 0.5), (0.08, 0.4, 1.4), "M_MetalDark")
    export(a)


# ===================================================================== flying vehicles
def hover_bus():
    a = Asset("SM_HoverBus")
    prof = [(-6.0, 1.25), (-5.75, 0.85), (5.6, 0.85), (6.0, 1.15), (6.0, 3.25), (5.7, 3.6), (-5.1, 3.6), (-6.0, 2.6)]
    a.prism(prof, -1.5, 1.5, "M_BusPaint", bevel=0.06)
    # windshield on the slanted nose
    p0, p1 = Vector((0, -6.0, 2.62)), Vector((0, -5.12, 3.58))
    d = p1 - p0
    ang = math.atan2(d.z, -d.y)
    a.beam((-1.3, p0.y - 0.03, p0.z + 0.05), (-1.3, p1.y - 0.03, p1.z - 0.05), 0.04, "M_MetalDark")
    a.beam((1.3, p0.y - 0.03, p0.z + 0.05), (1.3, p1.y - 0.03, p1.z - 0.05), 0.04, "M_MetalDark")
    # glass plate lying on the slope
    a.box((0, 0, 0), (2.5, d.length - 0.12, 0.03), "E_WinDim", m=T(0, (p0.y + p1.y) / 2 - 0.02, (p0.z + p1.z) / 2 + 0.02) @ RX(-ang))
    # side windows
    for sx in (-1, 1):
        y = -4.7
        while y < 5.0:
            a.box((sx * 1.51, y + 0.55, 2.75), (0.03, 1.1, 0.95), "E_WinWarm")
            a.box((sx * 1.515, y + 1.17, 2.75), (0.03, 0.14, 1.0), "M_MetalDark")
            y += 1.25
        a.box((sx * 1.51, 0, 1.75), (0.03, 11.4, 0.22), "M_PaintedRed")
        a.box((sx * 1.51, 0, 0.98), (0.03, 11.0, 0.05), "E_Thruster")
    # head / tail lights, destination board
    for sx in (-1, 1):
        a.box((sx * 1.05, -6.02, 1.35), (0.55, 0.04, 0.2), "E_LampWhite")
    a.box((0, 6.02, 1.5), (2.6, 0.04, 0.16), "E_Tail")
    a.box((0, 6.02, 3.0), (1.2, 0.04, 0.3), "E_Tail")
    a.box((0, -5.4, 3.45), (1.6, 0.25, 0.22), "E_LampWarm")
    # thruster pods
    for sx in (-1, 1):
        for y in (-4.0, 3.8):
            a.cyl((sx * 1.05, y, 0.85), (sx * 1.05, y, 0.45), 0.5, "M_MetalDark", seg=16, r2=0.42)
            a.cyl((sx * 1.05, y, 0.45), (sx * 1.05, y, 0.42), 0.36, "E_Thruster", seg=16)
    # roof module + antennas
    a.box((0, 0.5, 3.8), (2.0, 4.0, 0.4), "M_MetalDark", bevel=0.05)
    a.cyl((0.6, 4.5, 3.6), (0.6, 4.5, 4.4), 0.03, "M_MetalDark", seg=6)
    export(a)


def hover_car(name, paint, boxy=False):
    a = Asset(name)
    if boxy:
        body = [(-2.5, 0.55), (-2.4, 0.35), (2.4, 0.35), (2.5, 0.55), (2.5, 2.0), (2.35, 2.15), (-1.3, 2.15), (-2.3, 1.2), (-2.5, 1.05)]
        cabin = [(-1.28, 2.13), (-2.28, 1.22), (-2.28, 1.2), (-1.3, 1.2)]
        half = 1.05
    else:
        body = [(-2.3, 0.6), (-2.15, 0.38), (2.2, 0.38), (2.35, 0.62), (2.3, 1.0), (-2.3, 0.9)]
        cabin = [(1.25, 1.0), (0.55, 1.42), (-0.6, 1.42), (-1.45, 0.96)]
        half = 0.95
    a.prism(body, -half, half, paint, bevel=0.04)
    if boxy:
        a.box((half + 0.005, 0.2, 1.6), (0.02, 1.4, 0.6), "M_Glass", m=None)
        a.box((-half - 0.005, 0.2, 1.6), (0.02, 1.4, 0.6), "M_Glass")
        p0, p1 = Vector((0, -2.3, 1.22)), Vector((0, -1.3, 2.13))
        dd = p1 - p0
        ang = math.atan2(dd.z, -dd.y)
        a.box((0, 0, 0), (half * 2 - 0.2, dd.length - 0.1, 0.03), "M_Glass", m=T(0, (p0.y + p1.y) / 2 - 0.02, (p0.z + p1.z) / 2 + 0.02) @ RX(-ang))
        a.box((0, 0.4, 2.3), (1.0, 0.4, 0.25), "E_LampWarm")
    else:
        a.prism(cabin, -half + 0.12, half - 0.12, "M_Glass", bevel=0.03)
        a.box((0, -0.0, 1.43), (half * 2 - 0.4, 1.0, 0.04), paint)
    a.box((0, -2.33 if not boxy else -2.52, 0.75), (half * 2 - 0.2, 0.04, 0.1), "E_LampWhite")
    a.box((0, 2.37 if not boxy else 2.52, 0.8), (half * 2 - 0.1, 0.04, 0.09), "E_Tail")
    for sx in (-1, 1):
        a.box((sx * (half + 0.01), 0, 0.5), (0.02, 4.2, 0.04), "E_NeonRed" if paint == "M_CarPaintB" else "E_Thruster")
        for y in (-1.5, 1.5):
            a.cyl((sx * (half + 0.15), y, 0.5), (sx * (half + 0.15), y, 0.2), 0.3, "M_MetalDark", seg=12, r2=0.26)
            a.cyl((sx * (half + 0.15), y, 0.2), (sx * (half + 0.15), y, 0.18), 0.22, "E_Thruster", seg=12)
    export(a)


# ===================================================================== build everything
platform()
for i, (w, d, s) in enumerate(((2.2, 1.6, 1), (1.4, 1.2, 2), (3.0, 1.0, 3), (1.8, 1.8, 4))):
    metal_plate(f"SM_MetalPlate_{'ABCD'[i]}", w, d, s, "M_TreadPlate" if i % 2 == 0 else "M_MetalPlate")
concrete_patch("SM_ConcretePatch_A", 1.5, 0.9, 5)
concrete_patch("SM_ConcretePatch_B", 0.9, 0.7, 6)
manhole()
floor_vent()
drain_channel()
railing()
railing_post()
utility_pole()
street_lamp()
neon_red()
neon_blue()
neon_small()
hanging_sign("SM_HangingSign_A", "주차", 1.3, 0.7, "M_SignCream", "M_SignTextRed", 0.42)
hanging_sign("SM_RailSign_A", "주차", 1.3, 0.7, "M_SignCream", "M_SignTextRed", 0.42, arm=1.6, mast=2.2)
hanging_sign("SM_RailSign_B", "식당", 1.1, 0.8, "M_SignTeal", "M_SignCream", 0.42, arm=1.4, mast=1.6)
hanging_sign("SM_HangingSign_B", "전당포", 0.7, 2.1, "M_SignTeal", "M_SignCream", 0.5, arm=1.0, vertical=True)
hanging_sign("SM_HangingSign_C", "修理", 1.1, 1.0, "M_SignYellow", "M_SignTextDark", 0.42, arm=1.3)
billboard()
ac_unit()
barrel()
crate()
barrier()
vending()
junction_box()
steam_pipe_stack()
hover_bus()
hover_car("SM_HoverCar_A", "M_CarPaintA")
hover_car("SM_HoverCar_B", "M_CarPaintB", boxy=True)

building("SM_Building_Front", 16, 12, 26, 60, 101, detail=2, shop="만물상회")
building("SM_Building_Side", 22, 12, 34, 60, 202, detail=2, shop="전자수리")
building("SM_Tower_A", 12, 12, 48, 70, 11, detail=1)
building("SM_Tower_B", 16, 10, 62, 70, 22, detail=1, style="band")
building("SM_Tower_C", 10, 10, 36, 70, 33, detail=1)
building("SM_Tower_D", 20, 14, 80, 70, 44, detail=0, style="band")
building("SM_Tower_E", 14, 9, 42, 70, 55, detail=1)

# ===================================================================== landmarks (low-poly, red / cyan)
def octa(a, z0, z1, r, mat, r2=None):
    """Flat-shaded octagonal prism (low-poly look)."""
    a.cyl((0, 0, z0), (0, 0, z1), r, mat, seg=8, r2=r2, smooth=False)


def face_frame(k, r):
    """Matrix for octagon face k: local +X points out of the face."""
    ang = (k + 0.5) * math.pi / 4
    return RZ(ang), r * math.cos(math.pi / 8)


def central_tower():
    a = Asset("SM_CentralTower")
    R = random.Random(909)
    levels = [(-70, 12, 22), (12, 62, 16), (62, 118, 12), (118, 168, 9), (168, 205, 6)]
    for (z0, z1, r) in levels:
        octa(a, z0, z1, r, "M_FacadeDark")
        octa(a, z1 - 1.2, z1, r + 1.6, "M_MetalDark")                     # ledge
        octa(a, z1 - 1.45, z1 - 1.2, r + 1.62, "E_NeonCyan")              # glowing ledge line
        span = 2 * r * math.tan(math.pi / 8)
        for k in range(8):
            m, d = face_frame(k, r)
            if k % 2 == 0:  # vertical cyan light strip
                a.box((d + 0.08, 0, (z0 + z1) / 2), (0.16, 0.5, z1 - z0 - 2), "E_NeonCyan", m=m)
            else:           # rows of red-lit windows
                z = z0 + 3
                while z < z1 - 3:
                    if R.random() < 0.7:
                        a.box((d + 0.03, 0, z), (0.06, span * R.uniform(0.4, 0.8), 0.9),
                              R.choice(["E_WinRed", "E_WinRed", "M_GlassDark"]), m=m)
                    z += R.uniform(2.6, 4.2)
    # crown, spire, beacon
    a.cyl((0, 0, 205), (0, 0, 210), 6.5, "M_MetalDark", seg=8, r2=9, smooth=False)
    octa(a, 210, 211, 9.1, "E_NeonRed")
    a.cyl((0, 0, 211), (0, 0, 252), 3.0, "M_MetalDark", seg=8, r2=0.25, smooth=False)
    a.box((0, 0, 253), (0.7, 0.7, 1.4), "E_Tail")
    for k in range(4):
        ang = k * math.pi / 2
        a.beam((math.cos(ang) * 4, math.sin(ang) * 4, 211), (math.cos(ang) * 1, math.sin(ang) * 1, 238), 0.25, "M_MetalDark")
    # floating halo rings with spokes
    for (z, rad) in ((95, 46), (150, 32)):
        a.ring((0, 0, z), rad, 1.3, "M_MetalDark", seg=64, tube_seg=4)
        a.ring((0, 0, z - 0.2), rad - 1.35, 0.28, "E_NeonCyan", seg=64, tube_seg=4)
        a.ring((0, 0, z + 0.2), rad + 1.35, 0.22, "E_NeonRed", seg=64, tube_seg=4)
        for k in range(6):
            ang = k * math.pi / 3 + 0.3
            rr = 16 if z < 120 else 10
            a.beam((math.cos(ang) * rr, math.sin(ang) * rr, z - 6), (math.cos(ang) * (rad - 1), math.sin(ang) * (rad - 1), z), 0.6, "M_MetalDark")
    export(a)


def frustum(a, c, w0, d0, w1, d1, h, mat):
    """Box whose top face is scaled: (w0, d0) at the bottom, (w1, d1) at the top."""
    tmp = bmesh.new()
    bmesh.ops.create_cube(tmp, size=1.0)
    for v in tmp.verts:
        top = v.co.z > 0
        v.co.x *= (w1 if top else w0)
        v.co.y *= (d1 if top else d0)
        v.co.z *= h
    a.merge(tmp, mat, T(*c))


def pagoda():
    a = Asset("SM_Pagoda")
    a.box((0, 0, -34), (22, 22, 72), "M_ConcreteDark", bevel=0.2)       # rock plinth out of the fog
    a.box((0, 0, 2.6), (19, 19, 1.2), "M_Concrete", bevel=0.1)
    for k in range(4):                                                   # front steps
        a.box((0, -9.5 - k * 0.5, 2.0 - k * 0.3), (6, 0.6, 0.3), "M_Concrete")
    z = 3.2
    s = 13.0
    for tier in range(5):
        h = 5.2 if tier == 0 else 4.2
        a.box((0, 0, z + h / 2), (s, s, h), "M_PagodaWood")
        for cx in (-1, 1):
            for cy in (-1, 1):
                a.cyl((cx * s / 2, cy * s / 2, z), (cx * s / 2, cy * s / 2, z + h), 0.35, "M_LacquerRed", seg=6, smooth=False)
        for (nx, ny) in ((0, -1), (0, 1), (-1, 0), (1, 0)):              # glowing paper windows
            n = Vector((nx, ny, 0))
            c = Vector((nx * (s / 2 + 0.02), ny * (s / 2 + 0.02), z + h * 0.55))
            a.quad(c, n, s * 0.7, h * 0.42, "E_WinRed")
            for k in range(-3, 4):
                off = Vector((-ny, nx, 0)) * (k * s * 0.1)
                a.box(c + off + n * 0.03, (0.12, 0.12, h * 0.44) if nx == 0 else (0.12, 0.12, h * 0.44), "M_PagodaWood")
        # balcony rail
        a.box((0, -s / 2 - 0.9, z + 0.5), (s + 2, 0.1, 0.1), "M_LacquerRed")
        z += h
        # roof: wide low-poly frustum + upturned corner beams + red lanterns at the corners
        ew = s + 6.5
        frustum(a, (0, 0, z + 0.9), ew, ew, s * 0.75, s * 0.75, 1.8, "M_RoofTile")
        a.box((0, 0, z - 0.05), (ew - 0.2, ew - 0.2, 0.3), "M_PagodaWood")
        for cx in (-1, 1):
            for cy in (-1, 1):
                p0 = Vector((cx * ew / 2, cy * ew / 2, z))
                a.beam(p0 - Vector((cx, cy, 0)) * 1.0, p0 + Vector((cx, cy, 0)) * 1.4 + Vector((0, 0, 1.5)), 0.55, "M_RoofTile")
                a.cyl(p0 + Vector((0, 0, -0.3)), p0 + Vector((0, 0, -1.1)), 0.32, "E_LanternRed", seg=8, smooth=False)
        z += 1.8
        s *= 0.8
    # sorin finial
    a.cyl((0, 0, z), (0, 0, z + 9), 0.35, "M_MetalDark", seg=6)
    for k in range(7):
        a.cyl((0, 0, z + 1 + k * 1.0), (0, 0, z + 1.25 + k * 1.0), 0.9 - k * 0.08, "M_MetalDark", seg=8, smooth=False)
    a.box((0, 0, z + 9.3), (0.4, 0.4, 0.6), "E_Tail")
    export(a)


def torii():
    a = Asset("SM_Torii")
    for sx in (-1, 1):
        x = sx * 2.6
        a.cyl((x, 0, 0), (x, 0, 0.7), 0.48, "M_Rubber", seg=8, smooth=False)
        a.cyl((x, 0, 0.7), (x, 0, 6.3), 0.36, "M_LacquerRed", seg=8, r2=0.32, smooth=False)
    a.box((0, 0, 5.0), (7.4, 0.32, 0.4), "M_LacquerRed")
    a.box((0, 0, 6.15), (8.2, 0.45, 0.42), "M_LacquerRed")
    a.box((0, 0, 6.6), (8.8, 0.62, 0.42), "M_Rubber")
    for sx in (-1, 1):  # upturned kasagi ends
        a.beam((sx * 4.2, 0, 6.6), (sx * 5.3, 0, 7.05), 0.5, "M_Rubber", t2=0.62)
    a.box((0, 0, 5.6), (0.3, 0.3, 1.0), "M_LacquerRed")
    a.box((0, -0.12, 5.6), (0.85, 0.12, 1.05), "M_SignDark")
    a.text("電\n神", FONT_KR, 0.36, "E_NeonRed", T(0, -0.19, 5.6), extrude=0.02, spacing=1.0)
    export(a)


def lantern():
    a = Asset("SM_Lantern")  # origin = hang point
    a.beam((0, 0, 0), (0, 0, -0.25), 0.02, "M_MetalDark")
    a.cyl((0, 0, -0.25), (0, 0, -0.33), 0.17, "M_Rubber", seg=8, smooth=False)
    a.cyl((0, 0, -0.33), (0, 0, -0.95), 0.28, "E_LanternRed", seg=10, smooth=False)
    a.cyl((0, 0, -0.95), (0, 0, -1.03), 0.17, "M_Rubber", seg=8, smooth=False)
    for k in range(3):
        a.cyl((0, 0, -0.47 - k * 0.17), (0, 0, -0.49 - k * 0.17), 0.29, "M_Rubber", seg=10, smooth=False)
    export(a)


def sakura():
    a = Asset("SM_SakuraTree")
    R = random.Random(77)
    a.box((0, 0, 0.3), (1.8, 1.8, 0.6), "M_ConcreteDark", bevel=0.05)
    a.box((0, 0, 0.58), (1.6, 1.6, 0.06), "M_Rubber")
    trunk = [(0, 0, 0.6), (0.1, 0.05, 1.6), (-0.15, 0.1, 2.5), (0.05, 0, 3.2)]
    a.tube(trunk, 0.16, "M_Bark", seg=6)
    tips = []
    for k in range(5):
        ang = k * 2 * math.pi / 5 + R.uniform(-0.3, 0.3)
        p0 = Vector(trunk[R.randint(1, 3)])
        tip = p0 + Vector((math.cos(ang) * R.uniform(1.0, 1.9), math.sin(ang) * R.uniform(1.0, 1.9), R.uniform(0.6, 1.6)))
        a.tube([p0, (p0 + tip) / 2 + Vector((0, 0, 0.2)), tip], 0.07, "M_Bark", seg=5)
        tips.append(tip)
    tips.append(Vector(trunk[-1]) + Vector((0, 0, 0.6)))
    for tip in tips:
        for _ in range(3):
            c = tip + Vector((R.uniform(-0.6, 0.6), R.uniform(-0.6, 0.6), R.uniform(-0.3, 0.5)))
            tmp = bmesh.new()
            bmesh.ops.create_icosphere(tmp, subdivisions=1, radius=R.uniform(0.6, 1.0))
            bmesh.ops.scale(tmp, vec=Vector((1, 1, 0.75)), verts=tmp.verts)
            a.merge(tmp, R.choice(["M_SakuraLeaf", "M_SakuraLeaf", "M_SakuraLeafDark"]), T(*c) @ RZ(R.uniform(0, 3)))
    export(a)


def hologram(name, w, h, label, font_path, size, panel_mat, text_mat, vertical):
    """Projector bars top and bottom with a hologram panel and floating text between them (faces -Y)."""
    a = Asset(name)
    for z in (0.0, h + 0.4):
        a.box((0, 0.1, z), (w + 0.4, 0.5, 0.3), "M_MetalDark", bevel=0.03)
        a.box((0, -0.16, z + (0.18 if z == 0 else -0.18)), (w + 0.2, 0.06, 0.06), "E_NeonCyan" if "Red" not in name else "E_NeonRed")
    a.quad((0, 0, h / 2 + 0.2), (0, -1, 0), w, h, panel_mat)
    body = "\n".join(label) if vertical else label
    a.text(body, font_path, size, text_mat, T(0, -0.25, h / 2 + 0.2), extrude=0.06, spacing=1.05)
    export(a)


central_tower()
pagoda()
torii()
lantern()
sakura()
hologram("SM_Hologram_Cyan", 3.2, 7.0, "電脳都市", FONT_JP, 1.25, "M_HoloPanel", "M_HoloText", True)
hologram("SM_Hologram_Red", 9.0, 3.8, "未来 MIRAI", FONT_JP, 1.5, "M_HoloPanelRed", "M_HoloTextRed", False)

# ===================================================================== breakable / pushable props (origin = bottom centre)
def lowcyl(a, z0, z1, r, mat, seg=10, r2=None, cx=0.0, cy=0.0):
    a.cyl((cx, cy, z0), (cx, cy, z1), r, mat, seg=seg, r2=r2, smooth=False)


def break_barrel():
    a = Asset("SM_Break_Barrel")
    lowcyl(a, 0.0, 0.9, 0.3, "M_PaintedRed")
    for z in (0.0, 0.3, 0.6, 0.87):
        lowcyl(a, z, z + 0.03, 0.315, "M_MetalDark")
    lowcyl(a, 0.9, 0.92, 0.27, "M_MetalDark")
    lowcyl(a, 0.92, 0.95, 0.04, "M_MetalDark", seg=6, cx=0.13, cy=0.06)
    a.quad((0, -0.305, 0.45), (0, -1, 0), 0.22, 0.18, "M_SignCream")  # stencil label
    export(a)


def break_crate():
    a = Asset("SM_Break_Crate")
    s = 0.7
    a.box((0, 0, s / 2), (s - 0.06, s - 0.06, s - 0.06), "M_CratePaint")
    e = 0.07
    for x in (-1, 1):
        for y in (-1, 1):
            a.box((x * (s / 2 - e / 2), y * (s / 2 - e / 2), s / 2), (e, e, s), "M_MetalDark")
    for z in (e / 2, s - e / 2):
        for (cx, cy, w, d) in ((0, -1, s, e), (0, 1, s, e), (-1, 0, e, s), (1, 0, e, s)):
            a.box((cx * (s / 2 - e / 2), cy * (s / 2 - e / 2), z), (w, d, e), "M_MetalDark")
    for sgn in (-1, 1):  # diagonal braces on two faces
        a.beam((-s / 2 + e, sgn * (s / 2 - 0.02), e), (s / 2 - e, sgn * (s / 2 - 0.02), s - e), 0.05, "M_MetalDark")
    a.quad((0, -s / 2 - 0.035, s * 0.55), (0, -1, 0), 0.26, 0.12, "M_Hazard")
    export(a)


def break_cargo():
    a = Asset("SM_Break_CargoCrate")
    w, d, h = 1.2, 1.0, 1.0
    a.box((0, 0, h / 2), (w, d, h), "M_Painted")
    for k in range(5):  # corrugation ribs on the long faces
        x = -w / 2 + 0.15 + k * (w - 0.3) / 4
        for sgn in (-1, 1):
            a.box((x, sgn * (d / 2 + 0.015), h / 2), (0.06, 0.03, h - 0.14), "M_MetalDark")
    for x in (-1, 1):
        for y in (-1, 1):
            for z in (0.05, h - 0.05):
                a.box((x * (w / 2 - 0.05), y * (d / 2 - 0.05), z), (0.12, 0.12, 0.12), "M_MetalDark")
    a.box((0.25, -d / 2 - 0.035, h * 0.62), (0.4, 0.02, 0.22), "M_PaintedRed")
    a.box((0, 0, h + 0.01), (w - 0.1, d - 0.1, 0.02), "M_MetalDark")
    export(a)


def break_cardboard():
    a = Asset("SM_Break_Cardboard")
    w, d, h = 0.55, 0.45, 0.4
    a.box((0, 0, h / 2), (w, d, h), "M_SignCream")
    a.box((0, 0, h + 0.002), (0.08, d + 0.004, 0.004), "M_PaintedRed")      # tape over the lid seam
    a.box((0, -d / 2 - 0.002, h - 0.06), (0.08, 0.004, 0.12), "M_PaintedRed")
    a.box((0, d / 2 + 0.002, h - 0.06), (0.08, 0.004, 0.12), "M_PaintedRed")
    export(a)


def break_trashbin():
    a = Asset("SM_Break_TrashBin")
    lowcyl(a, 0.0, 0.82, 0.28, "M_PaintedTeal", seg=8, r2=0.32)
    lowcyl(a, 0.5, 0.58, 0.315, "M_PaintedRed", seg=8)
    lowcyl(a, 0.82, 0.88, 0.34, "M_MetalDark", seg=8)
    lowcyl(a, 0.88, 0.98, 0.3, "M_MetalDark", seg=8, r2=0.12)
    a.box((0, 0, 1.0), (0.22, 0.05, 0.04), "M_MetalDark")
    export(a)


def break_barricade():
    a = Asset("SM_Break_Barricade")
    W = 1.2
    for sx in (-1, 1):  # A-frame legs
        x = sx * (W / 2 - 0.08)
        a.beam((x, -0.28, 0.0), (x, 0.0, 0.95), 0.05, "M_MetalDark")
        a.beam((x, 0.28, 0.0), (x, 0.0, 0.95), 0.05, "M_MetalDark")
        a.box((x, 0, 0.02), (0.1, 0.7, 0.04), "M_Rubber")
    for z in (0.78, 0.5):
        a.box((0, -0.14 if z < 0.6 else -0.06, z), (W, 0.03, 0.18), "M_PaintedRed", m=None)
        for k in range(3):
            a.box((-W / 2 + 0.25 + k * 0.35, -0.16 if z < 0.6 else -0.08, z), (0.12, 0.01, 0.18), "M_SignCream")
    a.cyl((W / 2 - 0.1, 0, 0.97), (W / 2 - 0.1, 0, 1.05), 0.06, "M_MetalDark", seg=6, smooth=False)
    a.cyl((W / 2 - 0.1, 0, 1.05), (W / 2 - 0.1, 0, 1.13), 0.055, "E_NeonRed", seg=6, smooth=False)
    export(a)


def break_energycell():
    a = Asset("SM_Break_EnergyCell")
    lowcyl(a, 0.0, 0.12, 0.24, "M_MetalDark", seg=8)
    lowcyl(a, 0.12, 0.68, 0.18, "E_NeonCyan", seg=8)                  # glowing core seen through the cage
    for k in range(8):                                                 # cage bars
        ang = (k + 0.5) * math.pi / 4
        a.beam((math.cos(ang) * 0.2, math.sin(ang) * 0.2, 0.12), (math.cos(ang) * 0.2, math.sin(ang) * 0.2, 0.68), 0.04, "M_MetalDark")
    lowcyl(a, 0.38, 0.44, 0.215, "M_PaintedRed", seg=8)
    lowcyl(a, 0.68, 0.8, 0.24, "M_MetalDark", seg=8)
    lowcyl(a, 0.8, 0.86, 0.12, "M_MetalDark", seg=6)
    for sx in (-1, 1):
        a.beam((sx * 0.1, 0, 0.86), (sx * 0.1, 0, 0.95), 0.03, "M_MetalDark")
    a.box((0, 0, 0.96), (0.24, 0.04, 0.03), "M_MetalDark")
    export(a)


break_barrel()
break_crate()
break_cargo()
break_cardboard()
break_trashbin()
break_barricade()
break_energycell()

# ===================================================================== level kit (walkable pieces; top surface at z = 0)
def supports(a, w, d, depth=45.0):
    """Steel columns with cross bracing that drop into the fog under a deck."""
    xs = [-w / 2 + 0.8, w / 2 - 0.8] if w < 12 else [-w / 2 + 0.8, 0.0, w / 2 - 0.8]
    ys = [-d / 2 + 0.8, d / 2 - 0.8] if d < 12 else [-d / 2 + 0.8, 0.0, d / 2 - 0.8]
    for x in xs:
        for y in ys:
            a.box((x, y, -depth / 2 - 0.6), (0.6, 0.6, depth), "M_MetalDark")
    for y in ys:
        z = -2.0
        while z > -depth + 4:
            a.beam((xs[0], y, z), (xs[-1], y, z - 4.5), 0.16, "M_MetalDark")
            z -= 5.5


def deck(name, w, d):
    a = Asset(name)
    a.box((0, 0, -0.3), (w, d, 0.6), "M_Concrete", bevel=0.04)
    for sgn in (-1, 1):  # steel lips and a cyan edge line so platform edges read during combat
        a.box((sgn * (w / 2 + 0.05), 0, -0.35), (0.12, d + 0.2, 0.5), "M_MetalDark")
        a.box((0, sgn * (d / 2 + 0.05), -0.35), (w + 0.2, 0.12, 0.5), "M_MetalDark")
        a.box((sgn * (w / 2 + 0.115), 0, -0.12), (0.02, d + 0.1, 0.06), "E_StripCool")
        a.box((0, sgn * (d / 2 + 0.115), -0.12), (w + 0.1, 0.02, 0.06), "E_StripCool")
    for x in [-w / 2 + 1.5 + k * 3.0 for k in range(int((w - 1.5) // 3.0) + 1)]:
        a.box((x, 0, -0.85), (0.25, d - 0.4, 0.5), "M_MetalDark")
    supports(a, w, d)
    export(a)


def bridge():
    a = Asset("SM_Bridge")  # 4 m wide, 6 m long along Y, centred
    W, L = 4.0, 6.0
    a.box((0, 0, -0.06), (W, L, 0.12), "M_TreadPlate", bevel=0.01)
    for sx in (-1, 1):
        x = sx * (W / 2 - 0.05)
        a.box((x, 0, -0.35), (0.2, L, 0.5), "M_MetalDark")                    # side girder
        a.box((sx * (W / 2 + 0.06), 0, -0.2), (0.02, L, 0.05), "E_StripCool")
        for k in range(4):
            y = -L / 2 + k * L / 3
            a.box((x, y, 0.55), (0.07, 0.07, 1.1), "M_Painted")
        a.cyl((x, -L / 2, 1.1), (x, L / 2, 1.1), 0.035, "M_Painted", seg=8)
        a.cyl((x, -L / 2, 0.55), (x, L / 2, 0.55), 0.02, "M_MetalDark", seg=6)
    for y in (-L / 2 + 0.3, 0.0, L / 2 - 0.3):
        a.box((0, y, -0.4), (W, 0.25, 0.35), "M_MetalDark")
    a.beam((-W / 2 + 0.2, -L / 2, -0.55), (W / 2 - 0.2, L / 2, -0.55), 0.1, "M_MetalDark")
    a.beam((W / 2 - 0.2, -L / 2, -0.55), (-W / 2 + 0.2, L / 2, -0.55), 0.1, "M_MetalDark")
    export(a)


def stairs(name, w, rise, run, rails=True):
    """Ascends toward -Y (Unity +Z). Origin at the bottom of the first step, centred."""
    a = Asset(name)
    n = max(2, int(round(rise / 0.2)))
    sr, sd = rise / n, run / n
    for k in range(n):
        a.box((0, -(k + 0.5) * sd, (k + 0.5) * sr), (w, sd + 0.01, sr), "M_TreadPlate")
        a.box((0, -k * sd - 0.02, (k + 1) * sr - 0.02), (w, 0.04, 0.04), "E_StripCool" if k % 3 == 0 else "M_MetalDark")
    for sx in (-1, 1):
        x = sx * (w / 2 + 0.06)
        a.beam((x, 0.0, 0.0), (x, -run, rise), 0.12, "M_MetalDark", t2=0.35)
        if rails:
            a.beam((x, 0.0, 1.0), (x, -run, rise + 1.0), 0.05, "M_Painted")
            for t in (0.0, 0.5, 1.0):
                a.box((x, -run * t, rise * t + 0.5), (0.06, 0.06, 1.0), "M_Painted")
    export(a)


def gantry():
    a = Asset("SM_Gantry")  # 10 x 4 deck at 2.4 m
    W, D, H = 10.0, 4.0, 2.4
    a.box((0, 0, H - 0.1), (W, D, 0.2), "M_TreadPlate")
    for sgn in (-1, 1):
        a.box((0, sgn * (D / 2 + 0.05), H - 0.2), (W + 0.1, 0.1, 0.4), "M_MetalDark")
        a.box((0, sgn * (D / 2 + 0.11), H - 0.05), (W, 0.02, 0.05), "E_StripCool")
    for x in (-W / 2 + 0.2, -W / 6, W / 6, W / 2 - 0.2):
        for y in (-D / 2 + 0.2, D / 2 - 0.2):
            a.box((x, y, (H - 0.2) / 2), (0.22, 0.22, H - 0.2), "M_MetalDark")
        a.beam((x, -D / 2 + 0.2, 0.2), (x, D / 2 - 0.2, H - 0.3), 0.08, "M_MetalDark")
    a.box((1.6, D / 2 - 0.5, H + 0.45), (1.6, 0.6, 0.9), "M_Painted", bevel=0.03)  # sniper crate cover, clear of the stair tops
    a.box((-1.6, D / 2 - 0.5, H + 0.45), (1.6, 0.6, 0.9), "M_Painted", bevel=0.03)
    export(a)


def arena():
    a = Asset("SM_ArenaDisc")  # 16-gon, radius 16, a flat side faces -Y
    R, n = 16.0, 16
    pts = [(math.cos(2 * math.pi * (k + 0.5) / n - math.pi / 2) * R, math.sin(2 * math.pi * (k + 0.5) / n - math.pi / 2) * R) for k in range(n)]
    a.slab(pts, -0.7, 0.0, "M_Concrete")
    inner = [(x * 0.62, y * 0.62) for x, y in pts]
    a.slab(inner, 0.0, 0.03, "M_ConcreteDark")
    core = [(x * 0.2, y * 0.2) for x, y in pts]
    a.slab(core, 0.03, 0.06, "M_PaintedRed")
    for k in range(n):  # rim lip with cyan edge light
        p0, p1 = Vector((*pts[k], 0)), Vector((*pts[(k + 1) % n], 0))
        mid = (p0 + p1) / 2
        out = mid.normalized()
        a.beam(p0 + out * 0.08 + Vector((0, 0, -0.3)), p1 + out * 0.08 + Vector((0, 0, -0.3)), 0.5, "M_MetalDark", t2=0.14)
        a.beam(p0 + out * 0.17 + Vector((0, 0, -0.1)), p1 + out * 0.17 + Vector((0, 0, -0.1)), 0.05, "E_StripCool", t2=0.02)
    for k in range(8):
        ang = k * math.pi / 4 + math.pi / 8
        x, y = math.cos(ang) * 11, math.sin(ang) * 11
        a.box((x, y, -23), (0.9, 0.9, 45), "M_MetalDark")
    for k in range(4):
        ang = k * math.pi / 2
        a.beam((math.cos(ang) * 11, math.sin(ang) * 11, -3), (math.cos(ang + math.pi / 2) * 11, math.sin(ang + math.pi / 2) * 11, -8), 0.3, "M_MetalDark")
    export(a)


def arena_pillar():
    a = Asset("SM_ArenaPillar")
    a.cyl((0, 0, 0), (0, 0, 0.5), 1.0, "M_ConcreteDark", seg=8, smooth=False)
    a.cyl((0, 0, 0.5), (0, 0, 4.6), 0.7, "M_LacquerRed", seg=8, r2=0.6, smooth=False)
    a.cyl((0, 0, 4.6), (0, 0, 5.0), 1.0, "M_RoofTile", seg=8, smooth=False)
    a.box((0, 0, 3.2), (0.1, 1.42, 1.6), "E_NeonCyan")
    a.beam((0, 0, 4.8), (1.2, 0, 5.1), 0.08, "M_MetalDark")
    a.cyl((1.2, 0, 5.0), (1.2, 0, 4.4), 0.3, "E_LanternRed", seg=8, smooth=False)
    export(a)


deck("SM_Deck_Start", 10.0, 7.5)
deck("SM_Deck_Junction", 6.0, 6.0)
deck("SM_Deck_Market", 14.0, 16.0)
deck("SM_Deck_Court", 22.0, 9.0)
bridge()
stairs("SM_Stairs", 3.0, 2.4, 4.0)
stairs("SM_Steps", 6.0, 1.2, 2.4)
gantry()
arena()
arena_pillar()

# ===================================================================== station + hangar kit (front faces -Y, origin at floor level)
def maglev_car():
    a = Asset("SM_MaglevCar")  # 18 m long along Y, 3 m wide, floor at z 0.2
    L, W = 18.0, 3.0
    side = [(-L / 2, 0.2), (L / 2, 0.2), (L / 2 + 0.6, 1.2), (L / 2 - 0.2, 3.1), (L / 2 - 1.6, 3.4), (-L / 2 + 1.6, 3.4), (-L / 2 + 0.2, 3.1), (-L / 2 - 0.6, 1.2)]
    a.prism(side, -W / 2, W / 2, "M_CarPaintA", bevel=0.06)
    for sx in (-1, 1):
        a.box((sx * (W / 2 + 0.01), 0, 2.2), (0.03, L - 2.6, 0.9), "E_WinCool")          # window band
        for y in (-5.0, 0.0, 5.0):                                                       # doors
            a.box((sx * (W / 2 + 0.02), y, 1.35), (0.03, 1.4, 2.1), "M_MetalDark")
        a.box((sx * (W / 2 + 0.015), 0, 1.0), (0.03, L - 1.0, 0.18), "M_PaintedRed")
        a.box((sx * (W / 2 + 0.02), 0, 0.3), (0.03, L, 0.06), "E_StripCool")
    for sy in (-1, 1):
        a.box((0, sy * (L / 2 + 0.45), 1.6), (W - 0.8, 0.05, 0.25), "E_LampWhite" if sy < 0 else "E_Tail")
    a.box((0, 0, 3.5), (1.6, L - 4, 0.25), "M_MetalDark", bevel=0.04)
    a.box((0, 0, 0.05), (W - 0.6, L - 1.0, 0.3), "M_MetalDark")                          # skid over the rail
    export(a)


def maglev_rail():
    a = Asset("SM_MaglevRail")  # 20 m beam along Y, top at z 0
    L = 20.0
    a.box((0, 0, -0.6), (1.6, L, 1.2), "M_ConcreteDark", bevel=0.05)
    for sx in (-1, 1):
        a.box((sx * 0.82, 0, -0.15), (0.04, L, 0.08), "E_StripCool")
    a.box((0, 0, -26), (1.0, 1.4, 50), "M_MetalDark")                                    # pylon into the fog
    a.beam((0, -L / 2 + 1, -1.2), (0, 0, -6), 0.4, "M_MetalDark")
    a.beam((0, L / 2 - 1, -1.2), (0, 0, -6), 0.4, "M_MetalDark")
    export(a)


def station_canopy():
    a = Asset("SM_StationCanopy")  # 8 x 18 roof at 4.2 m on two rows of posts
    W, L, H = 8.0, 18.0, 4.2
    for x in (-W / 2 + 0.6, W / 2 - 0.6):
        for y in (-L / 2 + 1.5, 0.0, L / 2 - 1.5):
            a.box((x, y, H / 2), (0.25, 0.25, H), "M_MetalDark")
    a.box((0, 0, H + 0.15), (W + 1.0, L + 0.6, 0.3), "M_RoofTile", bevel=0.04)
    for sx in (-1, 1):
        a.box((sx * (W / 2 + 0.52), 0, H + 0.05), (0.04, L + 0.6, 0.08), "E_StripCool")
    for y in (-6.0, -2.0, 2.0, 6.0):                                                    # hanging light bars
        a.box((0, y, H - 0.35), (W - 2.0, 0.18, 0.08), "E_WinCool")  # dimmer than street lamps: the camera sits right under it
        for x in (-2.5, 2.5):
            a.beam((x, y, H - 0.3), (x, y, H), 0.02, "M_MetalDark")
    export(a)


def station_sign():
    a = Asset("SM_StationSign")
    a.box((0, 0, 0), (4.2, 0.18, 1.1), "M_SignDark", bevel=0.03)
    a.text("月光駅", FONT_JP, 0.55, "E_NeonCyan", T(-0.9, -0.12, 0.12), extrude=0.02)
    a.text("GEKKOU STA.", FONT_EN, 0.26, "E_NeonCyan", T(1.0, -0.12, -0.3), extrude=0.015)
    a.box((1.2, -0.11, 0.18), (1.0, 0.02, 0.36), "M_PaintedRed")
    for x in (-1.6, 1.6):
        a.beam((x, 0, 0.55), (x, 0, 1.4), 0.03, "M_MetalDark")
    export(a)


def ticket_gate():
    a = Asset("SM_TicketGate")  # one gate cabinet, 1.4 m deep along Y
    a.box((0, 0, 0.5), (0.3, 1.4, 1.0), "M_Painted", bevel=0.03)
    a.box((0, -0.55, 1.01), (0.3, 0.2, 0.02), "E_NeonCyan")
    a.box((0, 0.55, 1.01), (0.3, 0.2, 0.02), "E_Tail")
    for sx in (-1, 1):
        a.box((sx * 0.35, 0, 0.75), (0.4, 0.04, 0.3), "M_GlassDark")                   # flaps
    export(a)


def bench():
    a = Asset("SM_Bench")
    a.box((0, 0, 0.45), (1.8, 0.45, 0.06), "M_Painted")
    a.box((0, 0.2, 0.75), (1.8, 0.05, 0.45), "M_Painted")
    for x in (-0.75, 0.75):
        a.box((x, 0, 0.22), (0.06, 0.4, 0.44), "M_MetalDark")
    export(a)


def container(name, paint):
    a = Asset(name)  # 2.4 x 6 x 2.4 (stairs rise matches), length along Y
    W, L, H = 2.4, 6.0, 2.4
    a.box((0, 0, H / 2), (W, L, H), paint)
    for k in range(13):                                                                 # corrugation
        y = -L / 2 + 0.3 + k * (L - 0.6) / 12
        for sx in (-1, 1):
            a.box((sx * (W / 2 + 0.02), y, H / 2), (0.04, 0.12, H - 0.2), paint)
    for x in (-1, 1):
        for y in (-1, 1):
            a.box((x * (W / 2 - 0.08), y * (L / 2 - 0.08), H / 2), (0.18, 0.18, H), "M_MetalDark")
    for sx in (-0.5, 0.5):                                                              # door bars on the -Y end
        a.beam((sx * W * 0.6, -L / 2 - 0.03, 0.2), (sx * W * 0.6, -L / 2 - 0.03, H - 0.2), 0.05, "M_MetalDark")
    a.box((0, 0, H + 0.01), (W - 0.2, L - 0.2, 0.02), "M_MetalDark")
    export(a)


def cargo_crane():
    a = Asset("SM_CargoCrane")  # 12 m span along X, beam at 9 m
    S, H = 12.0, 9.0
    for sx in (-1, 1):
        x = sx * S / 2
        a.box((x, 0, H / 2), (0.5, 0.5, H), "M_PaintedRed")
        a.beam((x, -1.6, 0), (x, 0, H - 1), 0.25, "M_PaintedRed")
        a.beam((x, 1.6, 0), (x, 0, H - 1), 0.25, "M_PaintedRed")
        a.box((x, 0, 0.15), (0.8, 3.4, 0.3), "M_MetalDark")
    a.box((0, 0, H), (S + 0.6, 0.7, 0.8), "M_PaintedRed")
    a.box((0, 0, H + 0.43), (S, 0.04, 0.06), "E_StripCool")
    a.box((1.5, 0, H - 0.6), (1.2, 1.0, 0.6), "M_MetalDark", bevel=0.04)                 # trolley
    a.cyl((1.5, 0, H - 0.9), (1.5, 0, 3.2), 0.03, "M_MetalDark", seg=6)
    a.box((1.5, 0, 3.0), (0.4, 0.3, 0.4), "M_Hazard")
    export(a)


maglev_car()
maglev_rail()
station_canopy()
station_sign()
ticket_gate()
bench()
container("SM_Container_Red", "M_PaintedRed")
container("SM_Container_Grey", "M_Painted")
cargo_crane()
deck("SM_Deck_Station", 9.8, 18.0)
deck("SM_Deck_Hangar", 14.0, 11.0)

# lay the assets out in a grid so the .blend is browsable
x = 0.0
for ob in EXPORTED:
    ob.location.x = x
    x += max(ob.dimensions.x, 2.0) + 3.0
bpy.ops.wm.save_as_mainfile(filepath=BLEND)
print("ALL DONE", len(EXPORTED))
