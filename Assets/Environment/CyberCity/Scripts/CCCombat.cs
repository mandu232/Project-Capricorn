using System.Collections.Generic;
using UnityEngine;

// Shared melee bookkeeping: the live enemies, the attack slots (only a few enemies swing at the player at once, so each
// exchange of blows stays readable) and the segment geometry the blade checks use.
public static class CCCombat
{
    public static readonly List<CCEnemyAI> Enemies = new List<CCEnemyAI>();
    public static int MaxAttackers = 2;
    static readonly HashSet<CCEnemyAI> attackers = new HashSet<CCEnemyAI>();

    public static bool TakeSlot(CCEnemyAI e) => attackers.Contains(e) || (attackers.Count < MaxAttackers && attackers.Add(e));
    public static void ReleaseSlot(CCEnemyAI e) => attackers.Remove(e);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Enemies.Clear(); attackers.Clear(); }

    // closest points between segments p0-p1 and q0-q1 (Ericson, Real-Time Collision Detection 5.1.9); returns the distance
    public static float SegmentDistance(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1, out Vector3 onP, out Vector3 onQ)
    {
        Vector3 d1 = p1 - p0, d2 = q1 - q0, r = p0 - q0;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        float s, t;
        if (a <= 1e-8f && e <= 1e-8f) { s = t = 0f; }
        else if (a <= 1e-8f) { s = 0f; t = Mathf.Clamp01(f / e); }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-8f) { t = 0f; s = Mathf.Clamp01(-c / a); }
            else
            {
                float b = Vector3.Dot(d1, d2), denom = a * e - b * b;
                s = denom > 1e-8f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
            }
        }
        onP = p0 + d1 * s;
        onQ = q0 + d2 * t;
        return Vector3.Distance(onP, onQ);
    }

    public static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
