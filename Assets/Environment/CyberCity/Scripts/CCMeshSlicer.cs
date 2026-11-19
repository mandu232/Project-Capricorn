using System.Collections.Generic;
using UnityEngine;

// Splits a mesh with a plane into the part above (on the normal's side) and below. Triangles crossing the plane are
// cut, every submesh is kept, and each half's cut is closed by a cap in one extra, last submesh (the neon interior).
// shortcut: the cap is a fan around the centroid of the cut points sorted by angle, exact for convex sections
// (barrels, crates, boxes); a section with separate islands (two legs) gets bridged. Fine for enemy pieces that
// crumble within a second; upgrade to edge-loop capping if non-convex pieces must stay around.
public static class CCMeshSlicer
{
    class Half
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<Vector3> n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<List<int>> tris = new List<List<int>>();
        public readonly Dictionary<int, int> map = new Dictionary<int, int>();
    }

    public static bool Slice(Mesh src, Plane plane, out Mesh above, out Mesh below)
    {
        above = below = null;
        var verts = src.vertices;
        var norms = src.normals;
        var uvs = src.uv;
        bool hasN = norms.Length == verts.Length, hasUV = uvs.Length == verts.Length;
        var dist = new float[verts.Length];
        bool anyAbove = false, anyBelow = false;
        for (int i = 0; i < verts.Length; i++)
        {
            dist[i] = plane.GetDistanceToPoint(verts[i]);
            if (dist[i] >= 0f) anyAbove = true; else anyBelow = true;
        }
        if (!anyAbove || !anyBelow) return false;

        var A = new Half();
        var B = new Half();
        var cut = new List<Vector3>();
        int subs = src.subMeshCount;
        for (int s = 0; s <= subs; s++) { A.tris.Add(new List<int>()); B.tris.Add(new List<int>()); }

        int Keep(Half h, int i)
        {
            if (h.map.TryGetValue(i, out int r)) return r;
            r = h.v.Count;
            h.v.Add(verts[i]);
            if (hasN) h.n.Add(norms[i]);
            if (hasUV) h.uv.Add(uvs[i]);
            h.map[i] = r;
            return r;
        }
        int Add(Half h, Vector3 p, Vector3 nrm, Vector2 uv)
        {
            h.v.Add(p);
            if (hasN) h.n.Add(nrm);
            if (hasUV) h.uv.Add(uv);
            return h.v.Count - 1;
        }

        for (int s = 0; s < subs; s++)
        {
            var t = src.GetTriangles(s);
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = t[i], b = t[i + 1], c = t[i + 2];
                bool sa = dist[a] >= 0f, sb = dist[b] >= 0f, sc = dist[c] >= 0f;
                if (sa == sb && sb == sc)
                {
                    var h = sa ? A : B;
                    h.tris[s].Add(Keep(h, a)); h.tris[s].Add(Keep(h, b)); h.tris[s].Add(Keep(h, c));
                    continue;
                }
                // rotate (keeping the winding) so `lone` is the vertex alone on its side
                int lone, p, q;
                if (sa == sb) { lone = c; p = a; q = b; }
                else if (sa == sc) { lone = b; p = c; q = a; }
                else { lone = a; p = b; q = c; }
                var L = dist[lone] >= 0f ? A : B;
                var O = L == A ? B : A;
                float tp = dist[lone] / (dist[lone] - dist[p]), tq = dist[lone] / (dist[lone] - dist[q]);
                Vector3 ip = Vector3.Lerp(verts[lone], verts[p], tp), iq = Vector3.Lerp(verts[lone], verts[q], tq);
                Vector3 np = hasN ? Vector3.Lerp(norms[lone], norms[p], tp) : Vector3.zero, nq = hasN ? Vector3.Lerp(norms[lone], norms[q], tq) : Vector3.zero;
                Vector2 up = hasUV ? Vector2.Lerp(uvs[lone], uvs[p], tp) : Vector2.zero, uq = hasUV ? Vector2.Lerp(uvs[lone], uvs[q], tq) : Vector2.zero;
                int lp = Add(L, ip, np, up), lq = Add(L, iq, nq, uq), op = Add(O, ip, np, up), oq = Add(O, iq, nq, uq);
                L.tris[s].Add(Keep(L, lone)); L.tris[s].Add(lp); L.tris[s].Add(lq);
                int kp = Keep(O, p), kq = Keep(O, q);
                O.tris[s].Add(op); O.tris[s].Add(kp); O.tris[s].Add(kq);
                O.tris[s].Add(op); O.tris[s].Add(kq); O.tris[s].Add(oq);
                cut.Add(ip); cut.Add(iq);
            }
        }

        Cap(A, cut, -plane.normal, subs, hasN, hasUV);
        Cap(B, cut, plane.normal, subs, hasN, hasUV);
        above = Build(A, src.name + "_A", hasN);
        below = Build(B, src.name + "_B", hasN);
        return true;
    }

    // fan cap facing `normal` (front faces wind clockwise seen from the front in Unity)
    static void Cap(Half h, List<Vector3> pts, Vector3 normal, int sub, bool hasN, bool hasUV)
    {
        if (pts.Count < 3) return;
        Vector3 c = Vector3.zero;
        foreach (var p in pts) c += p;
        c /= pts.Count;
        Vector3 u = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 w = Vector3.Cross(normal, u);
        var ring = new List<Vector3>(pts);
        ring.Sort((x, y) => Mathf.Atan2(Vector3.Dot(x - c, w), Vector3.Dot(x - c, u)).CompareTo(Mathf.Atan2(Vector3.Dot(y - c, w), Vector3.Dot(y - c, u))));
        int Vtx(Vector3 p)
        {
            h.v.Add(p);
            if (hasN) h.n.Add(normal);
            if (hasUV) h.uv.Add(new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, w)));
            return h.v.Count - 1;
        }
        int centre = Vtx(c);
        int first = Vtx(ring[0]), prev = first;
        var fan = new List<int>();
        Vector3 facing = Vector3.zero;
        for (int i = 1; i <= ring.Count; i++)
        {
            int cur = i < ring.Count ? Vtx(ring[i]) : first;
            fan.Add(centre); fan.Add(cur); fan.Add(prev);
            facing += Vector3.Cross(h.v[cur] - c, h.v[prev] - c); // Unity's front-face normal: cross(v1-v0, v2-v0)
            prev = cur;
        }
        if (Vector3.Dot(facing, normal) < 0f)
            for (int i = 0; i < fan.Count; i += 3) (fan[i + 1], fan[i + 2]) = (fan[i + 2], fan[i + 1]);
        h.tris[sub].AddRange(fan);
    }

    static Mesh Build(Half h, string name, bool hasN)
    {
        var m = new Mesh { name = name };
        if (h.v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(h.v);
        if (hasN) m.SetNormals(h.n);
        if (h.uv.Count == h.v.Count) m.SetUVs(0, h.uv);
        m.subMeshCount = h.tris.Count;
        for (int s = 0; s < h.tris.Count; s++) m.SetTriangles(h.tris[s], s);
        if (!hasN) m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }
}
