using UnityEngine;

// Melee enemy brain. Idle until the player comes within the spawn's aggro radius, then closes in. Only
// CCCombat.MaxAttackers enemies may swing at once; the rest wait at holdDistance facing the player. An attack is a
// chain of 1..maxChain hits of the enemy's combo (played a little slow, so the wind-up reads); each hit turns toward the
// player during its wind-up and steps in. Then a cooldown, then the next approach.
// Its weapon (weaponBase -> weaponTip, plus tipExtend) is tracked every frame after the pose is final; CCKatanaCutter
// reads it to resolve blade clashes and hits on the player. A clash or hit calls Stagger: knocked back, stunned,
// leaning back (CCStaggerPose), unable to act.
// Ranged enemies hold their perch. With canCast they strike the ground with their stick (combo hit 0, whose blow
// reaches the floor at castImpactTime) and a CCRuneBlast sigil opens under the player, erupting runeDelay seconds
// later; a player who comes close is swung at as usual.
[DefaultExecutionOrder(1050)]
[RequireComponent(typeof(CharacterController))]
public class CCEnemyAI : MonoBehaviour
{
    public enum State { Idle, Chase, Attack, Recover, Stagger, Cast }

    public Animator animator;
    public CCStaggerPose staggerPose;
    [Header("Weapon")]
    public Transform weaponBase;
    public Transform weaponTip;
    [Tooltip("The edge continues this far (m) past weaponTip along base -> tip.")]
    public float tipExtend = 0.3f;
    [Tooltip("Tip speed (m/s, relative to the body) that makes a swing dangerous.")]
    public float minBladeSpeed = 5f;
    [Header("Movement")]
    public float moveSpeed = 2.6f;
    public float turnSpeed = 400f;
    public float acceleration = 12f;
    public float gravity = -24f;
    public bool holdPosition;
    [Header("Attack")]
    public float attackRange = 2.2f;
    [Tooltip("Where an enemy without an attack slot waits (m from the player).")]
    public float holdDistance = 3.6f;
    public Vector2 cooldown = new Vector2(1.1f, 2.4f);
    [Tooltip("Attack states Attack0..N-1 in the controller (chained in order).")]
    public int comboHits = 4;
    [Range(1, 4)] public int maxChain = 3;
    public float attackLunge = 2.4f;
    [Header("Stagger")]
    [Tooltip("Multiplies stun time (bosses shake it off sooner).")]
    public float staggerScale = 1f;
    [Tooltip("Multiplies knockback speed (heavier enemies slide less).")]
    public float knockbackScale = 1f;
    public float staggerFriction = 9f;
    [Header("Ground rune (ranged)")]
    public bool canCast;
    public float castRange = 22f;
    [Tooltip("Normalized time of the cast clip (the controller's Cast state, else combo hit 0) at which the weapon strikes the floor.")]
    public float castImpactTime = 0.71f;
    public Vector2 castCooldown = new Vector2(3.5f, 5.5f);
    public float runeRadius = 2.2f;
    public float runeDelay = 1.5f;
    public float runeDamage = 25f;
    public float runeStun = 1f;
    public Material runeMaterial, pillarMaterial, sparkMaterial;
    public LayerMask groundMask = ~(1 << 2);

    public State Current { get; private set; }
    // weapon this frame (world): base, tip, the tip last frame
    public Vector3 BladeBase { get; private set; }
    public Vector3 BladeTip { get; private set; }
    public Vector3 PrevTip { get; private set; }
    public Vector3 SwingDir { get; private set; }
    // in an attack and its weapon hasn't clashed or hit yet this swing: it can be parried
    public bool Armed => attacking && !swingSpent && Current == State.Attack;
    // ...and moving fast enough to hurt
    public bool Swinging => Armed && tipSpeed > minBladeSpeed;
    public bool HasWeapon => weaponBase != null && weaponTip != null;

    static readonly int SpeedId = Animator.StringToHash("Speed");
    static readonly int AttackId = Animator.StringToHash("Attack");
    static readonly int AttackIndexId = Animator.StringToHash("AttackIndex");
    static readonly int CastId = Animator.StringToHash("Cast");
    bool hasCastState;

    static CCPlayerController player;
    CharacterController controller;
    CCEnemySpawn spawn;
    Vector3 velocity;
    float verticalVelocity, timer, tipSpeed, attackClock;
    int chainLeft, nextIndex, attackState, swing, queuedFrom;
    bool attacking, swingSpent, queued, primed, castFired;
    Vector3 prevRoot;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        spawn = GetComponent<CCEnemySpawn>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (staggerPose == null) staggerPose = GetComponentInChildren<CCStaggerPose>();
        if (animator != null)
            foreach (var p in animator.parameters)
                if (p.nameHash == CastId && p.type == AnimatorControllerParameterType.Trigger) hasCastState = true;
    }

    void OnEnable() => CCCombat.Enemies.Add(this);

    void OnDisable()
    {
        CCCombat.Enemies.Remove(this);
        CCCombat.ReleaseSlot(this);
    }

    float Aggro => spawn != null ? spawn.aggroRadius : 10f;

    bool AttackAnim(out AnimatorStateInfo st)
    {
        st = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
        return st.IsTag("Attack");
    }

    void Update()
    {
        if (player == null) player = FindAnyObjectByType<CCPlayerController>();
        if (player == null || animator == null) return;
        float dt = Time.deltaTime;
        Vector3 to = CCCombat.Flat(player.transform.position - transform.position);
        float dist = to.magnitude;
        Vector3 dir = dist > 0.01f ? to / dist : transform.forward;
        Vector3 wish = Vector3.zero;
        attacking = AttackAnim(out var st);

        switch (Current)
        {
            case State.Idle:
                if (dist < Aggro) Current = State.Chase;
                break;

            case State.Chase:
                Face(dir, 1f);
                if (canCast && timer <= 0f && dist > attackRange + 1f && dist < castRange) { StartCast(); break; }
                bool slot = dist < attackRange + 1.5f && timer <= 0f && CCCombat.TakeSlot(this);
                if (slot && dist <= attackRange) { StartAttack(); break; }
                float stop = slot ? attackRange * 0.8f : holdDistance;
                if (!holdPosition && dist > stop) wish = dir * moveSpeed;
                else if (!holdPosition && dist < stop - 1f) wish = -dir * moveSpeed * 0.5f; // too close without a slot: back off
                if (dist > Aggro * 1.6f) { Current = State.Idle; CCCombat.ReleaseSlot(this); }
                break;

            case State.Attack:
                attackClock += dt;
                int hit = attacking ? st.fullPathHash : 0;
                if (hit != 0 && hit != attackState)
                {
                    velocity = transform.forward * attackLunge; // each hit steps in
                    chainLeft--;
                }
                attackState = hit;
                if (queued && animator.GetCurrentAnimatorStateInfo(0).fullPathHash != queuedFrom) queued = false;
                if (attacking && st.normalizedTime < 0.3f) Face(dir, 0.6f); // track the player during the wind-up only
                // queue the next hit of the chain once this one is under way
                if (attacking && !queued && chainLeft > 0 && nextIndex < comboHits && st.normalizedTime > 0.4f)
                {
                    animator.SetInteger(AttackIndexId, nextIndex++);
                    animator.SetTrigger(AttackId);
                    queued = true;
                    queuedFrom = animator.GetCurrentAnimatorStateInfo(0).fullPathHash;
                }
                if (!attacking && attackClock > 0.25f) EndAttack(Random.Range(cooldown.x, cooldown.y));
                break;

            case State.Cast:
                attackClock += dt;
                if (!attacking || st.normalizedTime < castImpactTime * 0.6f) Face(dir, 0.8f); // aim, then commit
                if (attacking && !castFired && st.normalizedTime >= castImpactTime)
                {
                    castFired = true;
                    Vector3 p = player.transform.position;
                    Vector3 ground = Physics.Raycast(p + Vector3.up, Vector3.down, out var down, 6f, groundMask, QueryTriggerInteraction.Ignore)
                        ? down.point : p;
                    CCRuneBlast.Spawn(ground, runeRadius, runeDelay, runeDamage, runeStun, runeMaterial, pillarMaterial, sparkMaterial);
                }
                if (!attacking && attackClock > 0.25f) { Current = State.Recover; timer = Random.Range(castCooldown.x, castCooldown.y); }
                break;

            case State.Recover:
                Face(dir, 0.7f);
                timer -= dt;
                if (timer <= 0f) Current = State.Chase;
                break;

            case State.Stagger:
                timer -= dt;
                velocity = Vector3.MoveTowards(velocity, Vector3.zero, staggerFriction * dt);
                if (timer <= 0f) { Current = State.Recover; timer = 0.35f; }
                break;
        }
        if (Current == State.Chase && timer > 0f) timer -= dt;
        if (Current == State.Chase || Current == State.Recover || Current == State.Idle)
            velocity = Vector3.MoveTowards(velocity, wish, acceleration * dt);
        else if (Current == State.Attack || Current == State.Cast)
            velocity = Vector3.MoveTowards(velocity, Vector3.zero, 10f * dt);

        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        verticalVelocity += gravity * dt;
        controller.Move((velocity + Vector3.up * verticalVelocity) * dt);
        animator.SetFloat(SpeedId, Vector3.Dot(velocity, transform.forward), 0.1f, dt);
    }

    void Face(Vector3 dir, float rate)
    {
        if (dir.sqrMagnitude > 1e-4f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), turnSpeed * rate * Time.deltaTime);
    }

    void StartAttack()
    {
        Current = State.Attack;
        int start = Random.Range(0, Mathf.Max(1, comboHits - 1));
        chainLeft = Random.Range(1, maxChain + 1);
        nextIndex = start + 1;
        animator.SetInteger(AttackIndexId, start);
        animator.SetTrigger(AttackId);
        queued = false;
        attackState = 0;
        attackClock = 0f;
    }

    // the staff slam (the controller's Cast state, or combo hit 0 without one); the rune is placed when the blow
    // reaches the floor (castImpactTime)
    void StartCast()
    {
        Current = State.Cast;
        castFired = false;
        if (hasCastState) animator.SetTrigger(CastId);
        else
        {
            animator.SetInteger(AttackIndexId, 0);
            animator.SetTrigger(AttackId);
        }
        attackClock = 0f;
    }

    void EndAttack(float rest)
    {
        CCCombat.ReleaseSlot(this);
        animator.ResetTrigger(AttackId);
        Current = State.Recover;
        timer = rest;
    }

    // knocked back by a clash or a hit: pushed (m/s, horizontal, then knockbackScale), stunned for seconds
    public void Stagger(Vector3 push, float seconds)
    {
        push.y = 0f;
        CCCombat.ReleaseSlot(this);
        swingSpent = true;
        queued = false;
        Current = State.Stagger;
        timer = seconds;
        velocity = push * knockbackScale;
        animator.ResetTrigger(AttackId);
        animator.CrossFadeInFixedTime("Locomotion", 0.1f);
        if (staggerPose != null) staggerPose.Play(push, timer);
    }

    // this swing has landed or been parried: it can't do anything else
    public void SpendSwing() => swingSpent = true;

    // does the weapon (now, or the arc its tip swept since last frame) touch this capsule?
    public bool Touches(Vector3 c0, Vector3 c1, float radius, out Vector3 point)
    {
        float d1 = CCCombat.SegmentDistance(BladeBase, BladeTip, c0, c1, out var a, out _);
        float d2 = CCCombat.SegmentDistance(PrevTip, BladeTip, c0, c1, out var b, out _);
        point = d1 < d2 ? a : b;
        return Mathf.Min(d1, d2) < radius;
    }

    void LateUpdate()
    {
        if (!HasWeapon || animator == null) return;
        Vector3 b = weaponBase.position, t = weaponTip.position;
        Vector3 along = t - b;
        if (along.sqrMagnitude > 1e-6f) t += along.normalized * tipExtend;
        var cur = animator.GetCurrentAnimatorStateInfo(0);
        if (cur.fullPathHash != swing && Current != State.Stagger) swingSpent = false; // a new hit is a new swing
        swing = cur.fullPathHash;
        if (primed && Time.deltaTime > 0f)
        {
            Vector3 v = ((t - BladeTip) - (transform.position - prevRoot)) / Time.deltaTime;
            tipSpeed = v.magnitude;
            if (tipSpeed > 0.01f) SwingDir = v / tipSpeed;
        }
        PrevTip = primed ? BladeTip : t;
        BladeBase = b;
        BladeTip = t;
        prevRoot = transform.position;
        primed = true;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Swinging ? Color.red : Armed ? new Color(1f, 0.6f, 0f) : Color.gray;
        if (primed) Gizmos.DrawLine(BladeBase, BladeTip);
        Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, attackRange);
    }
}
