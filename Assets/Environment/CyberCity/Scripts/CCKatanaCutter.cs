using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// On the player: while an attack swing moves the blade fast, sweeps the katana (handle -> tip) every frame and cuts
// each CCSliceable it passes through along the plane the blade sweeps (blade x swing direction). Each object is cut
// once per swing. Runs after the Animator and CCSpringBones so it sees this frame's pose.
// Weight: the first cut of a swing freezes time for a moment (hitstop), kicks the camera along the swing and rumbles
// the gamepad; enemies and the finishers (Yamato3, RunSlash) hit harder than props.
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
    [Tooltip("Speed (m/s) a cut prop's halves are thrown along the swing.")]
    public float cutPush = 2.8f;

    [Header("Impact")]
    [Tooltip("Time scale while the hit freezes (0 = full stop).")]
    public float hitStopScale = 0.02f;
    [Tooltip("Real seconds the hit freezes: prop / enemy.")]
    public float propHitStop = 0.05f, enemyHitStop = 0.1f;
    [Tooltip("Hitstop and shake multiplier for the combo's last hit and the running slash.")]
    public float finisherScale = 1.5f;
    [Tooltip("Camera kick (degrees): prop / enemy.")]
    public float propShake = 0.7f, enemyShake = 1.6f;
    [Tooltip("Gamepad rumble (0-1, low / high motor).")]
    public Vector2 rumble = new Vector2(0.35f, 0.8f);

    static readonly int FinisherA = Animator.StringToHash("Yamato3");
    static readonly int FinisherB = Animator.StringToHash("RunSlash");

    readonly HashSet<CCSliceable> cutThisSwing = new HashSet<CCSliceable>();
    readonly Collider[] hits = new Collider[32];
    Vector3 prevBase, prevTip, prevRoot;
    int swing;
    bool primed, impactThisSwing, stopping, rumbling;
    float stopUntil, rumbleUntil, savedScale = 1f;
    CCThirdPersonCamera cam;
    // the strongest cut this frame: one impact per swing, at its heaviest
    float frameWeight;
    Vector3 frameDir;

    void Start()
    {
        if (Camera.main != null) cam = Camera.main.GetComponent<CCThirdPersonCamera>();
    }

    // runs at any time scale, so it ends the freeze it started
    void Update()
    {
        if (stopping && Time.unscaledTime >= stopUntil) EndStop();
        if (rumbling && Time.unscaledTime >= rumbleUntil) EndRumble();
    }

    void OnDisable()
    {
        if (stopping) EndStop();
        if (rumbling) EndRumble();
    }

    void EndStop() { Time.timeScale = savedScale; stopping = false; }
    void EndRumble() { Gamepad.current?.SetMotorSpeeds(0f, 0f); rumbling = false; }

    void LateUpdate()
    {
        if (animator == null || bladeBase == null || bladeTip == null) return;
        Vector3 b = bladeBase.position, t = bladeTip.position, root = transform.position;
        var state = animator.GetCurrentAnimatorStateInfo(0);
        bool attacking = state.IsTag("Attack") || (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).IsTag("Attack"));
        if (!attacking || state.fullPathHash != swing) { cutThisSwing.Clear(); impactThisSwing = false; }
        swing = state.fullPathHash;
        frameWeight = 0f;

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

        if (frameWeight > 0f && !impactThisSwing)
        {
            impactThisSwing = true;
            bool finisher = state.shortNameHash == FinisherA || state.shortNameHash == FinisherB;
            Impact(frameWeight, frameDir, finisher ? finisherScale : 1f);
        }
    }

    void Sweep(Vector3 p0, Vector3 p1, Vector3 onPlane, Vector3 normal, Vector3 tipVel)
    {
        int n = Physics.OverlapCapsuleNonAlloc(p0, p1, bladeRadius, hits, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var s = hits[i].GetComponentInParent<CCSliceable>();
            if (s == null || !s.CanCut || !cutThisSwing.Add(s)) continue;
            bool enemy = s.kind == CCSliceable.Kind.Enemy;
            if (!s.Slice(onPlane, normal, tipVel.normalized * cutPush)) continue;
            float w = enemy ? 2f : 1f;
            if (w > frameWeight) { frameWeight = w; frameDir = tipVel.normalized; }
        }
    }

    // weight 1 = prop, 2 = enemy
    void Impact(float weight, Vector3 swingDir, float scale)
    {
        bool enemy = weight > 1.5f;
        float stop = (enemy ? enemyHitStop : propHitStop) * scale;
        if (stop > 0f)
        {
            if (!stopping) savedScale = Time.timeScale;
            stopping = true;
            stopUntil = Mathf.Max(stopUntil, Time.unscaledTime + stop);
            Time.timeScale = hitStopScale;
        }
        if (cam != null) cam.Impact(swingDir, (enemy ? enemyShake : propShake) * scale);
        var pad = Gamepad.current;
        if (pad != null)
        {
            float k = (enemy ? 1f : 0.5f) * Mathf.Min(scale, 1.5f);
            pad.SetMotorSpeeds(Mathf.Clamp01(rumble.x * k), Mathf.Clamp01(rumble.y * k));
            rumbling = true;
            rumbleUntil = Time.unscaledTime + stop + 0.08f;
        }
    }
}
