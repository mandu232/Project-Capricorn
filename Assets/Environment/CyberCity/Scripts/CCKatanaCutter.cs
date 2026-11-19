using System.Collections.Generic;
using UnityEngine;

// On the player: while an attack swing moves the blade fast, sweeps the katana (handle -> tip) every frame and cuts
// each CCSliceable it passes through along the plane the blade sweeps (blade x swing direction). Each object is cut
// once per swing. Runs after the Animator and CCSpringBones so it sees this frame's pose.
[DefaultExecutionOrder(1100)]
public class CCKatanaCutter : MonoBehaviour
{
    public Animator animator;
    public Transform bladeBase;
    public Transform bladeTip;
    [Tooltip("Tip speed relative to the player (m/s) that counts as a cutting swing.")]
    public float minBladeSpeed = 8f;
    public float bladeRadius = 0.08f;
    public LayerMask mask = ~(1 << 2); // not the player (Ignore Raycast)

    readonly HashSet<CCSliceable> cutThisSwing = new HashSet<CCSliceable>();
    readonly Collider[] hits = new Collider[32];
    Vector3 prevBase, prevTip, prevRoot;
    int swing;
    bool primed;

    void LateUpdate()
    {
        if (animator == null || bladeBase == null || bladeTip == null) return;
        Vector3 b = bladeBase.position, t = bladeTip.position, root = transform.position;
        var state = animator.GetCurrentAnimatorStateInfo(0);
        bool attacking = state.IsTag("Attack") || (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).IsTag("Attack"));
        if (!attacking || state.fullPathHash != swing) cutThisSwing.Clear();
        swing = state.fullPathHash;

        if (primed && attacking && Time.deltaTime > 0f)
        {
            Vector3 tipVel = ((t - prevTip) - (root - prevRoot)) / Time.deltaTime;
            Vector3 normal = Vector3.Cross(t - b, tipVel);
            if (tipVel.magnitude > minBladeSpeed && normal.sqrMagnitude > 1e-6f)
            {
                normal.Normalize();
                Sweep(b, t, b, normal, tipVel);                                // the blade now
                Sweep(prevTip, t, b, normal, tipVel);                          // the arc the tip swept
                Sweep((prevBase + prevTip) * 0.5f, (b + t) * 0.5f, b, normal, tipVel);
            }
        }
        prevBase = b; prevTip = t; prevRoot = root;
        primed = true;
    }

    void Sweep(Vector3 p0, Vector3 p1, Vector3 onPlane, Vector3 normal, Vector3 tipVel)
    {
        int n = Physics.OverlapCapsuleNonAlloc(p0, p1, bladeRadius, hits, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var s = hits[i].GetComponentInParent<CCSliceable>();
            if (s == null || !s.CanCut || !cutThisSwing.Add(s)) continue;
            s.Slice(onPlane, normal, tipVel.normalized * 1.5f);
        }
    }
}
