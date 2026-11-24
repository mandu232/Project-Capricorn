using System.Collections.Generic;
using UnityEngine;

// Something the katana can cut (CCKatanaCutter calls Slice with the plane the blade swept).
// Prop: splits into two rigid halves whose cut faces glow (cutMaterial, red neon) and that can be cut again.
// Enemy: every body part splits and the pieces drop limp, then crumble into red dust and vanish (CCDissolve).
public class CCSliceable : MonoBehaviour
{
    public enum Kind { Prop, Enemy }

    public Kind kind = Kind.Prop;
    public Material cutMaterial;
    [Tooltip("Particle material: the dust an enemy crumbles into / the sparks of an explosive prop's blast.")]
    public Material dustMaterial;
    public float blastRadius = 3.5f;
    [Tooltip("Speed change (m/s) the blast gives props at its centre (an explosive CCBreakable on this prop).")]
    public float blastForce = 9f;
    [Tooltip("Pieces whose largest side is shorter than this (m) can't be cut again.")]
    public float minPieceSize = 0.15f;
    [Tooltip("Speed (m/s) each half is pushed off the cut.")]
    public float separation = 1.2f;

    float bornAt;

    void Awake() => bornAt = Time.time;

    // fresh pieces sit out the rest of the swing that made them
    public bool CanCut => enabled && Time.time - bornAt > 0.25f;

    // hold (enemies only): the pieces stay put, kinematic and sliceable, and are added to the list, so a chain of cuts
    // (CCExecution) can keep cutting them; Release() then drops them
    public bool Slice(Vector3 point, Vector3 normal, Vector3 push, List<CCSliceable> hold = null)
    {
        var plane = new Plane(normal, point);
        // what to cut: baked skinned meshes (placed without scale: BakeMesh already applies it) and plain meshes
        var parts = new List<(Mesh mesh, Matrix4x4 place, Material[] mats, int layer)>();
        foreach (var r in GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || r.GetComponent<CCWound>() != null) continue; // a glowing gash isn't body
            if (r is SkinnedMeshRenderer smr)
            {
                var baked = new Mesh();
                smr.BakeMesh(baked);
                parts.Add((baked, Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one), smr.sharedMaterials, r.gameObject.layer));
            }
            else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null)
                parts.Add((mf.sharedMesh, mf.transform.localToWorldMatrix, r.sharedMaterials, r.gameObject.layer));
        }

        var halves = new List<(Mesh mesh, Matrix4x4 place, Material[] mats, int layer, float side)>();
        foreach (var (mesh, place, mats, layer) in parts)
        {
            var local = place.inverse.TransformPlane(plane);
            if (CCMeshSlicer.Slice(mesh, local, out var above, out var below))
            {
                halves.Add((above, place, WithCut(mats, above.subMeshCount), layer, 1f));
                halves.Add((below, place, WithCut(mats, below.subMeshCount), layer, -1f));
            }
            else // part the blade missed: goes with its side whole (a copy: Piece() re-pivots the mesh)
                halves.Add((Instantiate(mesh), place, mats, layer, Mathf.Sign(plane.GetDistanceToPoint(place.MultiplyPoint3x4(mesh.bounds.center)))));
        }
        if (halves.Count < 2) return false;

        var body = GetComponent<Rigidbody>();
        Vector3 inherit = body != null ? body.linearVelocity : Vector3.zero;
        bool explodes = kind == Kind.Prop && TryGetComponent<CCBreakable>(out var br) && br.explosive;
        Vector3 centre = body != null ? body.worldCenterOfMass : transform.position;
        if (kind == Kind.Prop) SpawnPropHalves(halves, body, inherit, normal, push, explodes);
        else SpawnEnemyPieces(halves, inherit, normal, push, hold);
        // the halves were thrown directly above (their colliders aren't in the physics scene yet); the blast pushes the rest
        if (explodes) CCExplosion.Spawn(centre, dustMaterial, blastRadius, blastForce);
        Destroy(gameObject);
        return true;
    }

    // a held piece (Slice with hold) falls apart: physics on, pushed off the last cut, then crumbles
    public void Release(Vector3 push)
    {
        var rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.isKinematic = false;
            rb.mass = 4f;
            rb.linearDamping = 0.5f;
            rb.angularDamping = 0.8f;
            rb.linearVelocity = push * 0.3f + Random.insideUnitSphere * separation * 0.6f;
            rb.angularVelocity = Random.insideUnitSphere * 2f;
        }
        var d = gameObject.AddComponent<CCDissolve>();
        d.dust = dustMaterial;
        d.delay = Random.Range(0.35f, 0.6f);
        Destroy(this);
    }

    Material[] WithCut(Material[] mats, int subMeshes)
    {
        var all = new Material[subMeshes];
        for (int i = 0; i < subMeshes; i++) all[i] = i < subMeshes - 1 && mats.Length > 0 ? mats[Mathf.Min(i, mats.Length - 1)] : cutMaterial;
        return all;
    }

    // a renderer + convex collider for one cut half, pivoted on its own centre so it tumbles (and shrinks) in place
    GameObject Piece(string name, Mesh mesh, Matrix4x4 place, Material[] mats, int layer, Transform parent)
    {
        Vector3 c = mesh.bounds.center;
        var v = mesh.vertices;
        for (int i = 0; i < v.Length; i++) v[i] -= c;
        mesh.vertices = v;
        mesh.RecalculateBounds();
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(place.MultiplyPoint3x4(c), place.rotation);
        go.transform.localScale = place.lossyScale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = mats;
        var col = go.AddComponent<MeshCollider>();
        col.sharedMesh = mesh;
        col.convex = true;
        return go;
    }

    void SpawnPropHalves(List<(Mesh mesh, Matrix4x4 place, Material[] mats, int layer, float side)> halves, Rigidbody body, Vector3 inherit, Vector3 normal, Vector3 push, bool blast)
    {
        foreach (float side in new[] { 1f, -1f })
        {
            var root = new GameObject(name + (side > 0 ? "_A" : "_B")) { layer = gameObject.layer };
            root.transform.SetPositionAndRotation(transform.position, transform.rotation);
            float size = 0f;
            foreach (var h in halves)
                if (h.side == side)
                {
                    var p = Piece(root.name, h.mesh, h.place, h.mats, h.layer, root.transform);
                    size = Mathf.Max(size, Vector3.Scale(h.mesh.bounds.size, p.transform.lossyScale).magnitude);
                }
            if (root.transform.childCount == 0) { Destroy(root); continue; }
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = (body != null ? body.mass : 10f) * 0.5f;
            rb.linearDamping = 0.2f;
            rb.angularDamping = 0.4f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.linearVelocity = inherit + push + normal * (side * separation);
            rb.angularVelocity = Random.insideUnitSphere * 2f;
            if (blast)
            {
                rb.linearVelocity += (normal * side + Vector3.up * 0.6f).normalized * blastForce;
                rb.angularVelocity = Random.insideUnitSphere * 12f;
            }
            if (size < minPieceSize) continue; // too small to cut again
            var s = root.AddComponent<CCSliceable>();
            s.kind = Kind.Prop;
            s.cutMaterial = cutMaterial;
            s.minPieceSize = minPieceSize;
            s.separation = separation;
        }
    }

    void SpawnEnemyPieces(List<(Mesh mesh, Matrix4x4 place, Material[] mats, int layer, float side)> halves, Vector3 inherit, Vector3 normal, Vector3 push, List<CCSliceable> hold)
    {
        foreach (var h in halves)
        {
            var p = Piece(name + "_piece", h.mesh, h.place, h.mats, h.layer, null);
            var rb = p.AddComponent<Rigidbody>();
            if (hold != null)
            {
                rb.isKinematic = true;
                p.transform.position += normal * (h.side * 0.03f); // a hairline gap shows the glowing cut
                var s = p.AddComponent<CCSliceable>();
                s.kind = Kind.Enemy;
                s.cutMaterial = cutMaterial;
                s.dustMaterial = dustMaterial;
                s.separation = separation;
                hold.Add(s);
                continue;
            }
            rb.mass = 4f;
            rb.linearDamping = 0.5f;
            rb.angularDamping = 0.8f;
            // limp: barely pushed, it mostly just falls apart
            rb.linearVelocity = inherit + push * 0.3f + normal * (h.side * separation * 0.4f) + Random.insideUnitSphere * 0.4f;
            rb.angularVelocity = Random.insideUnitSphere * 1.5f;
            var d = p.AddComponent<CCDissolve>();
            d.dust = dustMaterial;
            d.delay = Random.Range(0.35f, 0.6f);
        }
    }
}
