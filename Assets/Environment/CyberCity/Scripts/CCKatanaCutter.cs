using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// On the player: while an attack swing moves the blade fast, sweeps the katana (handle -> tip) every frame and cuts
// each CCSliceable it passes through along the plane the blade sweeps (blade x swing direction). Each object is cut
// once per swing. Runs after the Animator, CCSpringBones and the enemies' weapon tracking so it sees this frame's pose.
// Weight: the first cut of a swing freezes time for a moment (hitstop), kicks the camera along the swing and rumbles
// the gamepad; enemies and the finishers (Yamato3, RunSlash) hit harder than props.
// Melee resolution, in this order each frame:
//   1. clash: the swinging katana meets an attacking enemy's weapon, or cuts into an enemy whose blow is mid-swing
//      (the two strikes meet) -> sparks burst, long hitstop, both are knocked back and stunned (the enemy longer);
//      the rest of the swing cuts nothing. An enemy caught in its wind-up or recovery is cut as usual.
//      A duelist holding its parry stance turns a frontal blow aside instead: the player is staggered (parriedStun).
//   2. cuts: an enemy blow takes cutDamage from its health and makes it flinch; the blow that empties it cuts it apart
//   3. enemy hits: a fast-moving enemy weapon touching the player's capsule costs that enemy's hitDamage and knocks the
//      player back (not while rolling or executing). Guarding and facing the attacker deflects it instead: no damage, a
//      short stun for the player and a long one for the enemy, with the clash's sparks. Within perfectWindow of raising
//      the guard it is a perfect guard: the player doesn't budge and CCExecution opens its slow-motion execution window.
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

    [Header("Clash (blade meets enemy weapon)")]
    [Tooltip("How close (m) the two blades must pass to clash.")]
    public float clashRadius = 0.45f;
    public Material clashMaterial;
    public float clashHitStop = 0.16f;
    public float clashShake = 2.4f;
    [Tooltip("Knockback speed (m/s) and stun (s): player.")]
    public float playerKnockback = 5f, playerStun = 0.4f;
    [Tooltip("Knockback speed (m/s) and stun (s): enemy. The enemy is always stunned longer than the player.")]
    public float enemyKnockback = 6.5f, enemyStun = 1.1f;

    [Header("Wounds")]
    [Tooltip("Health a katana blow takes from an enemy (x finisherScale for the finishers); the last blow cuts it apart.")]
    public float cutDamage = 25f;
    [Tooltip("Knockback (m/s) and stun (s) for the player when a duelist parries the blow.")]
    public float parriedKnockback = 3f, parriedStun = 0.9f;

    [Header("Block (deflecting a hit from the front)")]
    public float deflectKnockback = 2f;
    [Tooltip("Guard break (a block without the stamina for it): knockback (m/s) and stun (s) for the player.")]
    public float guardBreakKnockback = 4.5f, guardBreakStun = 1.1f;
    public float deflectPlayerStun = 0.2f;
    public float deflectEnemyStun = 1.5f;

    [Header("Getting hit")]
    public float hitKnockback = 4f;
    public float hitStun = 0.45f;
    [Tooltip("Camera kick (degrees) when the player is hit; it rumbles out slowly.")]
    public float hitShake = 6.5f;
    [Tooltip("Real seconds the game freezes when the player is hit.")]
    public float playerHitStop = 0.4f;

    static readonly int FinisherA = Animator.StringToHash("Yamato3");
    static readonly int FinisherB = Animator.StringToHash("RunSlash");

    readonly HashSet<CCSliceable> cutThisSwing = new HashSet<CCSliceable>();
    readonly Collider[] hits = new Collider[32];
    Vector3 prevBase, prevTip, prevRoot;
    int swing;
    bool primed, impactThisSwing, clashedThisSwing, stopping, rumbling;
    float stopUntil, rumbleUntil;
    CCThirdPersonCamera cam;
    CCPlayerController player;
    CCPlayerHealth health;
    CCExecution execution;
    // the strongest cut this frame: one impact per swing, at its heaviest
    float frameWeight;
    Vector3 frameDir;
    CCEnemyAI meeting; // an enemy mid-blow that the sweep ran into this frame
    CCEnemyAI parried; // an enemy holding its parry stance that the sweep ran into this frame
    float damage;      // this swing's blow

    void Start()
    {
        if (Camera.main != null) cam = Camera.main.GetComponent<CCThirdPersonCamera>();
        player = GetComponent<CCPlayerController>();
        health = GetComponent<CCPlayerHealth>();
        execution = GetComponent<CCExecution>();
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

    // back to the base pace: normal, or the perfect guard's slow motion (CCExecution)
    void EndStop() { Time.timeScale = CCExecution.BaseTimeScale; stopping = false; }
    public bool Freezing => stopping;
    void EndRumble() { Gamepad.current?.SetMotorSpeeds(0f, 0f); rumbling = false; }

    void LateUpdate()
    {
        if (animator == null || bladeBase == null || bladeTip == null) return;
        Vector3 b = bladeBase.position, t = bladeTip.position, root = transform.position;
        var state = animator.GetCurrentAnimatorStateInfo(0);
        bool attacking = state.IsTag("Attack") || (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).IsTag("Attack"));
        if (!attacking || state.fullPathHash != swing) { cutThisSwing.Clear(); impactThisSwing = false; clashedThisSwing = false; }
        swing = state.fullPathHash;
        frameWeight = 0f;

        if (primed && attacking && !clashedThisSwing && Time.deltaTime > 0f && (player == null || !player.Staggered))
        {
            Vector3 tipVel = ((t - prevTip) - (root - prevRoot)) / Time.deltaTime;
            Vector3 normal = Vector3.Cross(t - b, tipVel);
            if (tipVel.magnitude > minBladeSpeed && normal.sqrMagnitude > 1e-6f)
            {
                if (TryClash(b, t, tipVel.normalized)) clashedThisSwing = true;
                else
                {
                    normal.Normalize();
                    meeting = parried = null;
                    damage = cutDamage * (state.shortNameHash == FinisherA || state.shortNameHash == FinisherB ? finisherScale : 1f);
                    Sweep(b, t, b, normal, tipVel);                                // the blade now
                    Sweep(prevTip, t, b, normal, tipVel);                          // the arc the tip swept
                    Sweep((prevBase + prevTip) * 0.5f, (b + t) * 0.5f, b, normal, tipVel);
                    if (meeting != null)
                    {
                        CCCombat.SegmentDistance(b, t, meeting.BladeBase, meeting.BladeTip, out var pa, out var pb);
                        CCSfx.Play(CCSfx.Id.Clash);
                        Clash(meeting, (pa + pb) * 0.5f, tipVel.normalized);
                        clashedThisSwing = true;
                    }
                    else if (parried != null)
                    {
                        CCCombat.SegmentDistance(b, t, parried.BladeBase, parried.BladeTip, out var pa, out var pb);
                        Parried(parried, (pa + pb) * 0.5f, tipVel.normalized);
                        clashedThisSwing = true;
                    }
                }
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
        EnemyHits();
    }

    void Sweep(Vector3 p0, Vector3 p1, Vector3 onPlane, Vector3 normal, Vector3 tipVel)
    {
        int n = Physics.OverlapCapsuleNonAlloc(p0, p1, bladeRadius, hits, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var s = hits[i].GetComponentInParent<CCSliceable>();
            if (s == null || !s.CanCut || cutThisSwing.Contains(s)) continue;
            bool enemy = s.kind == CCSliceable.Kind.Enemy;
            var ai = enemy ? s.GetComponent<CCEnemyAI>() : null;
            // cutting into an enemy whose own blow is coming in: the two strikes meet instead (resolved after the sweep)
            if (ai != null && ai.HasWeapon && ai.Swinging) { if (meeting == null) meeting = ai; continue; }
            // into a held parry stance from the front: turned aside (resolved after the sweep)
            if (ai != null && ai.Parrying && Vector3.Dot(ai.transform.forward, CCCombat.Flat(transform.position - ai.transform.position).normalized) > 0.2f)
            {
                if (parried == null) parried = ai;
                continue;
            }
            cutThisSwing.Add(s);
            if (ai != null && ai.TakeHit(damage, CCCombat.Flat(tipVel).normalized * 1.5f))
            {
                frameWeight = 2f; frameDir = tipVel.normalized; // a wound, not yet the cut
                continue;
            }
            if (!s.Slice(onPlane, normal, tipVel.normalized * cutPush)) continue;
            if (ai != null) { ai.enabled = false; CCSfx.Play(CCSfx.Id.Kill); } // cut down: out of the fight this very frame
            float w = enemy ? 2f : 1f;
            if (w > frameWeight) { frameWeight = w; frameDir = tipVel.normalized; }
        }
    }

    // the katana now and the arc its tip swept, against each armed enemy weapon (now and its tip's arc)
    bool TryClash(Vector3 b, Vector3 t, Vector3 swingDir)
    {
        CCEnemyAI best = null;
        float bestD = clashRadius;
        Vector3 point = Vector3.zero;
        foreach (var e in CCCombat.Enemies)
        {
            if (!e.isActiveAndEnabled || !e.HasWeapon || !e.Armed) continue;
            if ((e.BladeTip - t).sqrMagnitude > 16f && (e.BladeBase - b).sqrMagnitude > 16f) continue;
            Check(b, t, e.BladeBase, e.BladeTip);
            Check(b, t, e.PrevTip, e.BladeTip);
            Check(prevTip, t, e.BladeBase, e.BladeTip);
            Check(prevTip, t, e.PrevTip, e.BladeTip);

            void Check(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1)
            {
                float d = CCCombat.SegmentDistance(p0, p1, q0, q1, out var a, out var c);
                if (d < bestD) { bestD = d; best = e; point = (a + c) * 0.5f; }
            }
        }
        if (best == null) return false;
        CCSfx.Play(CCSfx.Id.Clash);
        Clash(best, point, swingDir);
        return true;
    }

    void Clash(CCEnemyAI e, Vector3 point, Vector3 swingDir) =>
        Clash(e, point, swingDir, playerKnockback, playerStun, enemyStun);

    void Clash(CCEnemyAI e, Vector3 point, Vector3 swingDir, float pKnock, float pStun, float eStun)
    {
        Vector3 away = CCCombat.Flat(e.transform.position - transform.position);
        away = away.sqrMagnitude > 1e-4f ? away.normalized : transform.forward;
        e.SpendSwing();
        // the enemy is always out longer than the player, however tough it is
        e.Stagger(away * enemyKnockback, Mathf.Max(eStun * e.staggerScale, pStun + 0.3f));
        if (player != null && pStun > 0f) player.Stagger(-away * pKnock, pStun);
        CCClashFX.Spawn(point, clashMaterial, swingDir);
        Freeze(clashHitStop);
        if (cam != null) cam.Impact(swingDir, clashShake);
        Rumble(1f, 1f, clashHitStop + 0.15f);
    }

    // the blow met a duelist's parry stance: sparks, the player is thrown off balance (long), the duelist answers
    void Parried(CCEnemyAI e, Vector3 point, Vector3 swingDir)
    {
        Vector3 away = CCCombat.Flat(e.transform.position - transform.position);
        away = away.sqrMagnitude > 1e-4f ? away.normalized : transform.forward;
        if (player != null) player.Stagger(-away * parriedKnockback, parriedStun);
        e.OnParried();
        CCSfx.Play(CCSfx.Id.Parried, 1f, 0.85f);
        CCClashFX.Spawn(point, clashMaterial, swingDir);
        Freeze(clashHitStop);
        if (cam != null) cam.Impact(swingDir, clashShake);
        Rumble(1f, 0.6f, clashHitStop + 0.1f);
    }

    // enemy weapons that are swinging fast and touch the player's body
    void EnemyHits()
    {
        if (player == null || player.Rolling || player.Staggered || player.Executing || (health != null && health.Dead)) return;
        var cc = player.Body;
        Vector3 c = player.transform.TransformPoint(cc.center);
        float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
        Vector3 c0 = c - Vector3.up * half, c1 = c + Vector3.up * half;
        foreach (var e in CCCombat.Enemies)
        {
            if (!e.isActiveAndEnabled || !e.HasWeapon || !e.Swinging) continue;
            if (!e.Touches(c0, c1, cc.radius + bladeRadius, out var at)) continue;
            Vector3 push = CCCombat.Flat(player.transform.position - e.transform.position);
            push = push.sqrMagnitude > 1e-4f ? push.normalized : -player.transform.forward;
            if (player.Guarding && Vector3.Dot(player.transform.forward, -push) > 0.3f)
            {
                // blocked just as the guard went up: a perfect guard. The player stands firm, the enemy is wide open,
                // time slows and the attack button executes it (CCExecution)
                if (execution != null && Time.unscaledTime - player.GuardSince <= execution.perfectWindow)
                {
                    CCSfx.Play(CCSfx.Id.PerfectGuard, 1f, 1f, 0f);
                    Clash(e, at, e.SwingDir, 0f, 0f, deflectEnemyStun);
                    player.GainStamina(player.parryStaminaGain);
                    execution.OnPerfectGuard(e);
                    return;
                }
                // not enough stamina to take the blow: the guard breaks, the player reels wide open (no damage)
                if (player.Stamina < player.blockStaminaCost)
                {
                    e.SpendSwing();
                    player.UseStamina(player.Stamina);
                    CCSfx.Play(CCSfx.Id.GuardBreak, 1f, 0.75f);
                    player.Stagger(push * guardBreakKnockback, guardBreakStun);
                    Freeze(playerHitStop);
                    if (cam != null) cam.Impact(e.SwingDir, hitShake, 8f);
                    Rumble(1f, 0.7f, playerHitStop + 0.2f);
                    return;
                }
                // blocked from the front: the blow is knocked aside, the player barely rocks, the enemy reels
                CCSfx.Play(CCSfx.Id.Block, 1f, 1.15f);
                Clash(e, at, e.SwingDir, deflectKnockback, deflectPlayerStun, deflectEnemyStun);
                player.UseStamina(player.blockStaminaCost);
                return;
            }
            e.SpendSwing();
            CCSfx.Play(CCSfx.Id.PlayerHit, 1f, 0.9f);
            if (health != null) health.Damage(e.hitDamage, push * hitKnockback, hitStun);
            else player.Stagger(push * hitKnockback, hitStun);
            Freeze(playerHitStop);
            if (cam != null) cam.Impact(e.SwingDir, hitShake, 8f); // slower decay than a dealt hit: the blow lingers
            Rumble(0.8f, 0.5f, playerHitStop + 0.15f);
            return; // one hit a frame
        }
    }

    // weight 1 = prop, 2 = enemy
    void Impact(float weight, Vector3 swingDir, float scale)
    {
        bool enemy = weight > 1.5f;
        if (!enemy) CCSfx.Play(CCSfx.Id.LightHit, 0.5f, 1.2f);            // a prop
        else if (scale > 1f) CCSfx.Play(CCSfx.Id.HeavyHit, 1f, 0.85f);    // a finisher landing
        else CCSfx.Play(CCSfx.Id.LightHit);
        float stop = (enemy ? enemyHitStop : propHitStop) * scale;
        Freeze(stop);
        if (cam != null) cam.Impact(swingDir, (enemy ? enemyShake : propShake) * scale);
        float k = (enemy ? 1f : 0.5f) * Mathf.Min(scale, 1.5f);
        Rumble(rumble.x * k, rumble.y * k, stop + 0.08f);
    }

    public void Freeze(float seconds)
    {
        if (seconds <= 0f) return;
        stopping = true;
        stopUntil = Mathf.Max(stopUntil, Time.unscaledTime + seconds);
        Time.timeScale = hitStopScale;
    }

    void Rumble(float low, float high, float seconds)
    {
        var pad = Gamepad.current;
        if (pad == null) return;
        pad.SetMotorSpeeds(Mathf.Clamp01(low), Mathf.Clamp01(high));
        rumbling = true;
        rumbleUntil = Mathf.Max(rumbleUntil, Time.unscaledTime + seconds);
    }
}
