using System.Collections.Generic;
using UnityEngine;

// A glowing gash carved into an enemy that survived an execution (CCExecution): where a cut's plane crosses the body,
// on the faces turned toward the eye that drew it, a thin red neon ribbon lies on the surface. It is split per bone
// (each piece parented to the bone nearest it) so it moves with the body. It flares as it opens, then glows steady.
// CCSliceable skips it, so a later cut doesn't turn it into pieces.
public class CCWound : MonoBehaviour
{
    const float Width = 0.035f, Lift = 0.004f, Flare = 0.6f;
    static readonly Color Neon = new Color(1f, 0.06f, 0.12f);

    Material mat;
    float age;

    // carve every plane (point, normal) seen from its eye into the enemy's meshes, with the glow shader `shader`
    // across a tube texture `tube` (v across)
    public static void Carve(GameObject enemy, List<(Vector3 point, Vector3 normal, Vector3 eye)> cuts, Shader shader, Texture tube)
    {
        if (shader == null || cuts.Count == 0) return;
        var mat = new Material(shader) { mainTexture = tube };
        mat.SetFloat("_SoftFade", 0f);
        // per anchor (bone or rigid part): its quads, in its own space
        var groups = new Dictionary<Transform, (List<Vector3> v, List<Vector2> uv, List<int> t)>();
        foreach (var r in enemy.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || r.GetComponent<CCWound>() != null) continue;
            if (r.sharedMaterial != null && r.sharedMaterial.renderQueue >= 2500) continue; // see-through effects (smoke, rings): not body
            Mesh mesh;
            Matrix4x4 place;
            Transform[] anchors;
            bool baked = false;
            if (r is SkinnedMeshRenderer smr)
            {
                mesh = new Mesh();
                smr.BakeMesh(mesh); // placed without scale, as CCSliceable does
                baked = true;
                place = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                anchors = smr.bones != null && smr.bones.Length > 0 ? smr.bones : new[] { smr.transform };
            }
            else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null && mf.sharedMesh.isReadable)
            {
                mesh = mf.sharedMesh;
                place = r.transform.localToWorldMatrix;
                anchors = new[] { r.transform };
            }
            else continue;
            var src = mesh.vertices;
            var w = new Vector3[src.Length];
            for (int i = 0; i < src.Length; i++) w[i] = place.MultiplyPoint3x4(src[i]);
            var tris = mesh.triangles;
            // the outward side from the mesh's own normals: triangle winding can't be trusted (these imported rigs
            // come out mirrored, so a winding cross product points inward)
            var vn = mesh.normals;
            if (baked) Destroy(mesh);
            foreach (var (point, normal, eye) in cuts)
            {
                var plane = new Plane(normal, point);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = w[tris[i]], b = w[tris[i + 1]], c = w[tris[i + 2]];
                    if (!Cross(plane, a, b, c, out var p, out var q)) continue;
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    if (n.sqrMagnitude < 1e-12f) continue;
                    n.Normalize();
                    if (vn.Length == src.Length && Vector3.Dot(n, place.MultiplyVector(vn[tris[i]] + vn[tris[i + 1]] + vn[tris[i + 2]])) < 0f) n = -n;
                    if (Vector3.Dot(n, eye - p) <= 0f) continue; // the far side: not seen from where it was drawn
                    Quad(groups, Nearest(anchors, (p + q) * 0.5f), p, q, n);
                }
            }
        }
        if (groups.Count == 0) { Destroy(mat); return; }
        foreach (var kv in groups)
        {
            var go = new GameObject("Wound");
            go.transform.SetParent(kv.Key, false);
            var m = new Mesh { name = "Wound" };
            m.SetVertices(kv.Value.v);
            m.SetUVs(0, kv.Value.uv);
            m.SetTriangles(kv.Value.t, 0);
            m.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.AddComponent<CCWound>().mat = mat;
        }
    }

    // where the plane crosses the triangle: the two points on its edges (false if it doesn't)
    static bool Cross(Plane plane, Vector3 a, Vector3 b, Vector3 c, out Vector3 p, out Vector3 q)
    {
        float da = plane.GetDistanceToPoint(a), db = plane.GetDistanceToPoint(b), dc = plane.GetDistanceToPoint(c);
        var hits = new List<Vector3>(2);
        void Edge(Vector3 u, Vector3 v, float du, float dv) { if ((du > 0f) != (dv > 0f)) hits.Add(Vector3.Lerp(u, v, du / (du - dv))); }
        Edge(a, b, da, db);
        Edge(b, c, db, dc);
        Edge(c, a, dc, da);
        p = hits.Count > 0 ? hits[0] : default;
        q = hits.Count > 1 ? hits[1] : default;
        return hits.Count == 2;
    }

    static Transform Nearest(Transform[] anchors, Vector3 at)
    {
        Transform best = anchors[0];
        float bd = float.MaxValue;
        foreach (var t in anchors)
        {
            if (t == null) continue;
            float d = (t.position - at).sqrMagnitude;
            if (d < bd) { bd = d; best = t; }
        }
        return best;
    }

    // a strip along p -> q lying on the face (normal n), lifted a hair off it, in the anchor's space
    static void Quad(Dictionary<Transform, (List<Vector3> v, List<Vector2> uv, List<int> t)> groups, Transform anchor, Vector3 p, Vector3 q, Vector3 n)
    {
        if (!groups.TryGetValue(anchor, out var g)) groups[anchor] = g = (new List<Vector3>(), new List<Vector2>(), new List<int>());
        Vector3 along = q - p;
        if (along.sqrMagnitude < 1e-10f) return;
        Vector3 side = Vector3.Cross(along.normalized, n) * (Width * 0.5f), lift = n * Lift;
        // a little past each end, so the strips of neighbouring faces overlap into one line
        Vector3 ext = along.normalized * (Width * 0.6f);
        int i = g.v.Count;
        foreach (var v in new[] { p - ext - side, p - ext + side, q + ext + side, q + ext - side })
            g.v.Add(anchor.InverseTransformPoint(v + lift));
        g.uv.Add(new Vector2(0f, 0f)); g.uv.Add(new Vector2(0f, 1f)); g.uv.Add(new Vector2(1f, 1f)); g.uv.Add(new Vector2(1f, 0f));
        g.t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
    }

    void Update()
    {
        if (mat == null) return;
        age += Time.unscaledDeltaTime;
        float k = Mathf.Lerp(10f, 3f, Mathf.Clamp01(age / Flare)); // flares white-hot as it opens, then steady neon
        mat.SetColor("_Color", Neon * k);
    }

    void OnDestroy()
    {
        var mf = GetComponent<MeshFilter>();
        if (mf != null) Destroy(mf.sharedMesh);
    }
}
