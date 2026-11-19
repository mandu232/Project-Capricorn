using UnityEngine;

// Secondary motion for loose parts (hair, smoke ribbon, sleeves, waist cloth). Each bone tip is a damped spring
// pulled toward the pose the Animator wrote this frame: it lags when the body moves, swings past and settles with a
// few decaying oscillations when the body stops or turns, sags slightly with gravity and is kept out of body spheres.
// Integrated in fixed substeps so the motion is the same at any frame rate. Runs after the Animator (LateUpdate).
[DefaultExecutionOrder(1000)]
public class CCSpringBones : MonoBehaviour
{
    [System.Serializable]
    public class Chain
    {
        public string name;
        public Transform root;                                   // first swinging bone; follows its first child to the tip
        [Range(0.2f, 8f)] public float frequency = 1.5f;         // Hz: how quickly it springs back to the animated pose
        [Range(0f, 1.5f)] public float damping = 0.25f;          // damping ratio: < 1 swings past and settles, 1 = no overshoot
        [Range(0f, 5f)] public float airDrag = 0.4f;             // 1/s: trails behind while moving through the air
        public Vector3 gravity = new Vector3(0f, -0.3f, 0f);     // m/s^2
        [Min(0f)] public float liftSpeed = 0f;                   // m/s of body speed at which the airflow cancels gravity (0 = never)
        public float radius = 0.03f;                             // tip thickness against the body spheres
        [Range(1f, 90f)] public float maxAngle = 30f;            // per-bone bend away from the animated pose
    }

    [System.Serializable]
    public class Sphere
    {
        public Transform bone;
        public Transform toward; // optional: centre sits between bone and this
        [Range(0f, 1f)] public float t = 0.5f;
        public float radius = 0.1f;
        public Vector3 Center => toward != null ? Vector3.Lerp(bone.position, toward.position, t) : bone.position;
    }

    public Chain[] chains = new Chain[0];
    public Sphere[] spheres = new Sphere[0];
    [Tooltip("A jump larger than this (m) in one frame resets the chains instead of whipping them (teleports).")]
    public float resetDistance = 2f;

    const float SubstepRate = 120f;

    class Node { public Transform bone, child; public Vector3 pos, vel; }
    Node[][] nodes;
    Vector3[] prevAnchor; // chain root's parent (head, forearm, hips): the body point the chain hangs from

    void OnEnable() => nodes = null;

    void Build()
    {
        nodes = new Node[chains.Length][];
        prevAnchor = new Vector3[chains.Length];
        for (int c = 0; c < chains.Length; c++)
        {
            var list = new System.Collections.Generic.List<Node>();
            for (var b = chains[c].root; b != null && b.childCount > 0; b = b.GetChild(0))
                list.Add(new Node { bone = b, child = b.GetChild(0), pos = b.GetChild(0).position });
            nodes[c] = list.ToArray();
            prevAnchor[c] = Anchor(c);
        }
    }

    Vector3 Anchor(int c) => chains[c].root.parent != null ? chains[c].root.parent.position : chains[c].root.position;

    void LateUpdate() => Step(Time.deltaTime);

    public void Step(float dt)
    {
        if (nodes == null) Build();
        if (dt <= 0f) return;
        dt = Mathf.Min(dt, 0.05f); // a hitch shouldn't fling the hair
        int sub = Mathf.Max(1, Mathf.CeilToInt(dt * SubstepRate));
        float h = dt / sub;
        for (int c = 0; c < chains.Length; c++)
        {
            var ch = chains[c];
            float w = 2f * Mathf.PI * ch.frequency;
            float k = w * w, d = 2f * ch.damping * w;
            // body velocity at the anchor: damping works on motion relative to it. (Damping relative to each tip's
            // animated target made pose changes and parent swings read as huge target speeds and pumped energy in.)
            Vector3 anchor = Anchor(c);
            Vector3 animVel = (anchor - prevAnchor[c]) / dt;
            prevAnchor[c] = anchor;
            bool teleported = animVel.sqrMagnitude * dt * dt > resetDistance * resetDistance;
            // running: the airflow holds the hair up and the drag streams it back; standing, it hangs
            Vector3 gravity = ch.liftSpeed > 0f
                ? ch.gravity * (1f - Mathf.Clamp01(new Vector2(animVel.x, animVel.z).magnitude / ch.liftSpeed))
                : ch.gravity;
            foreach (var n in nodes[c])
            {
                Vector3 origin = n.bone.position;
                Vector3 animTip = n.child.position;
                Vector3 animDir = animTip - origin;
                float len = animDir.magnitude;
                if (len < 1e-5f) continue;
                if (teleported || (n.pos - animTip).sqrMagnitude > resetDistance * resetDistance)
                {
                    n.pos = animTip;
                    n.vel = teleported ? Vector3.zero : animVel;
                    continue;
                }

                // damped spring toward the animated tip; damping acts on motion relative to the body,
                // air drag on motion through the world
                Vector3 p = n.pos, v = n.vel;
                for (int s = 0; s < sub; s++)
                {
                    Vector3 a = k * (animTip - p) - d * (v - animVel) - ch.airDrag * v + gravity;
                    v += a * h;
                    p += v * h;
                }

                Vector3 free = p;
                foreach (var sp in spheres)
                {
                    if (sp.bone == null) continue;
                    Vector3 cpos = sp.Center, off = p - cpos;
                    float r = sp.radius + ch.radius;
                    if ((animTip - cpos).sqrMagnitude < r * r) continue; // authored inside (hair roots on the head)
                    if (off.sqrMagnitude < r * r && off.sqrMagnitude > 1e-8f) p = cpos + off.normalized * r;
                }
                Vector3 dir = (p - origin).normalized;
                float ang = Vector3.Angle(animDir, dir);
                if (ang > ch.maxAngle) dir = Vector3.Slerp(animDir / len, dir, ch.maxAngle / ang);
                p = origin + dir * len;
                // constraints move the tip; take that out of the velocity too, so it slides along them instead of
                // bouncing back (the old hard clamp made the hair snap when the body stopped)
                Vector3 corr = p - free;
                Vector3 cn = corr.sqrMagnitude > 1e-10f ? corr.normalized : Vector3.zero;
                float into = Vector3.Dot(v - animVel, -cn);
                if (into > 0f) v += cn * into;

                n.pos = p;
                n.vel = v;
                n.bone.rotation = Quaternion.FromToRotation(animDir, p - origin) * n.bone.rotation;
            }
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 1f, 0.6f, 0.5f);
        foreach (var s in spheres) if (s.bone != null) Gizmos.DrawWireSphere(s.Center, s.radius);
    }
}
