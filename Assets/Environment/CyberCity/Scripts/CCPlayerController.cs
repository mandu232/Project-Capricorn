using UnityEngine;
using UnityEngine.InputSystem;

// Third-person movement for the player: camera-relative run/sprint turning toward the movement, gravity (no jump).
// Back / side input without forward (S, A, D) and without sprint keeps facing the camera direction and walks
// backward / sideways instead of turning around.
// Space (the asset's "Jump" action, bound to Space / gamepad south) rolls toward the input direction.
// Reads the "Player" map of the project's InputSystem_Actions asset (Move, Sprint, Attack, Jump).
// Drives the model's Animator: "MoveX" / "MoveZ" (local velocity m/s, 2D locomotion blend),
// "Attack" trigger + "AttackIndex" (0-2 = 3-hit combo, 3 = running slash).
// Combo: a press during a hit queues the next one; after a hit ends the next press continues the combo only within
// comboWindow seconds, otherwise it starts again from hit 1.
// Each hit, as it starts, turns toward the lock target (or the stick) and steps forward (attackLunge).
// Stagger (blade clash, enemy hit): knocked back, no control for a moment, leaning back (CCStaggerPose).
// Right mouse / gamepad left shoulder held: guard ("Guard" bool), facing the lock target / camera and stepping slowly
// (guardMoveSpeed) in any direction. A hit blocked right after the guard went up is a perfect guard (CCExecution): blade
// mode, time slows while cuts are drawn with the mouse, then the player performs them (BeginExecution holds control).
[RequireComponent(typeof(CharacterController))]
public class CCPlayerController : MonoBehaviour
{
    public InputActionAsset actions;
    public Transform cameraTransform;
    public Animator animator;
    // Run clip covers 4.54 m/s at 1x: 5 m/s jogs at 1.1x, 7 m/s sprints at 1.54x without the feet sliding
    public float walkSpeed = 5f;
    public float sprintSpeed = 7f;
    public float strafeSpeed = 1.8f; // walking backward / sideways (walk clip at 1.58x)
    [Tooltip("Stepping speed (m/s) while guarding, any direction; the guard-walk clips play at this / 1.14 m/s.")]
    public float guardMoveSpeed = 1.1f;
    public float acceleration = 40f;
    public float attackDeceleration = 10f; // a running slash carries the run's momentum into the cut
    public float comboWindow = 0.6f; // s after a hit ends in which the next press continues the combo
    [Tooltip("Forward step (m/s) each hit starts with, so the body commits its weight into the cut.")]
    public float attackLunge = 3.2f;
    [Tooltip("Most a hit turns toward the lock target / stick direction as it starts (degrees).")]
    public float attackAimAngle = 120f;
    [Tooltip("How fast a knockback slide stops (m/s^2).")]
    public float staggerFriction = 12f;
    public float rollSpeed = 6.5f;
    public float rollDuration = 0.55f; // the Roll clip is 0.63 s; control returns as it blends out
    public float turnSpeed = 900f;
    public float gravity = -24f;

    [Header("Stamina")]
    public float maxStamina = 100f;
    [Tooltip("Stamina per second while sprinting.")]
    public float sprintStaminaCost = 18f;
    public float rollStaminaCost = 22f;
    [Tooltip("Stamina a blocked hit takes (holding the guard is free).")]
    public float blockStaminaCost = 18f;
    [Tooltip("Stamina a perfect guard (parry) gives back.")]
    public float parryStaminaGain = 30f;
    [Tooltip("Stamina per second coming back, once staminaRegenDelay seconds have passed since the last spend.")]
    public float staminaRegen = 32f;
    public float staminaRegenDelay = 0.8f;

    static readonly int MoveXId = Animator.StringToHash("MoveX");
    static readonly int MoveZId = Animator.StringToHash("MoveZ");
    static readonly int AttackId = Animator.StringToHash("Attack");
    static readonly int AttackIndexId = Animator.StringToHash("AttackIndex");
    static readonly int Combo2 = Animator.StringToHash("Yamato2"), Combo3 = Animator.StringToHash("Yamato3"), RunSlashState = Animator.StringToHash("RunSlash");
    static readonly int RollId = Animator.StringToHash("Roll");
    static readonly int GuardId = Animator.StringToHash("Guard");
    const int ComboHits = 3, RunSlashIndex = 3; // must match PlayerAttackClips in CyberCityBuilder
    const float AimTurnSpeed = 1500f; // deg/s: a hit turns to its target over a few frames instead of snapping

    CharacterController controller;
    InputAction move, sprint, attack, roll;
    Vector3 planarVelocity, rollDir;
    // 0 at jog speed or below, 1 at full sprint speed while sprinting (read by the camera's sprint pull-back)
    public float SprintAmount => Sprinting ? Mathf.InverseLerp(walkSpeed, sprintSpeed, planarVelocity.magnitude) : 0f;

    public float Stamina { get; private set; }
    float staminaRegenAt;
    bool winded; // ran dry while sprinting: no sprint until Sprint is let go
    bool Sprinting => sprint != null && sprint.IsPressed() && !winded && Stamina > 0f;

    public void UseStamina(float amount)
    {
        Stamina = Mathf.Max(0f, Stamina - amount);
        staminaRegenAt = Time.time + staminaRegenDelay;
    }

    public void GainStamina(float amount) => Stamina = Mathf.Min(maxStamina, Stamina + amount);
    Quaternion aimRot;
    float verticalVelocity, rollTimer, comboExpire, staggerTimer, aimTurn, executeTimer, stepDistance;
    int comboNext, queuedFrom, attackState;
    bool wasAttacking, queued;
    Vector3 executeStand;
    Transform executeTarget;
    CCThirdPersonCamera orbit;
    CCStaggerPose staggerPose;

    public bool Staggered => staggerTimer > 0f;
    public bool IsAttacking => Attacking();
    // right mouse / left shoulder held while standing free: the guard pose; hits from the front are deflected (CCKatanaCutter)
    public bool Guarding { get; private set; }
    // unscaled time the current guard went up (a hit landing just after it is a perfect guard: CCExecution)
    public float GuardSince { get; private set; }
    public bool Rolling => rollTimer > 0f;
    // playing the execution: no control, can't be hit or knocked about
    public bool Executing => executeTimer > 0f;
    public CharacterController Body => controller;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        Stamina = maxStamina;
        var map = actions.FindActionMap("Player", true);
        move = map.FindAction("Move", true);
        sprint = map.FindAction("Sprint", true);
        attack = map.FindAction("Attack", false);
        roll = map.FindAction("Jump", false);
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (cameraTransform != null) orbit = cameraTransform.GetComponent<CCThirdPersonCamera>();
        staggerPose = GetComponentInChildren<CCStaggerPose>();
    }

    // the execution (CCExecution, which plays its animator states): no control for `seconds` (game time), facing the
    // target and closing in on `stand`; 0 seconds gives control back
    public void BeginExecution(Transform target, Vector3 stand, float seconds)
    {
        executeTarget = target;
        executeStand = stand;
        executeTimer = seconds;
        staggerTimer = rollTimer = aimTurn = 0f;
        queued = false;
        comboNext = 0;
        Guarding = false;
        Vector3 to = Vector3.ProjectOnPlane(target.position - transform.position, Vector3.up);
        if (to.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(to);
        if (animator != null)
        {
            animator.SetBool(GuardId, false);
            animator.ResetTrigger(AttackId);
            animator.ResetTrigger(RollId);
        }
    }

    // knocked back by a blade clash or an enemy hit: slides with `push` (m/s), can't act for `seconds`
    public void Stagger(Vector3 push, float seconds)
    {
        if (Executing) return; // mid-execution nothing knocks the player about
        push.y = 0f;
        staggerTimer = seconds;
        rollTimer = aimTurn = 0f;
        planarVelocity = push;
        queued = false;
        comboNext = 0;
        if (animator != null)
        {
            animator.ResetTrigger(AttackId);
            animator.ResetTrigger(RollId);
            animator.CrossFadeInFixedTime("Locomotion", 0.1f);
        }
        if (staggerPose != null) staggerPose.Play(push, seconds);
    }

    void OnEnable() => actions.FindActionMap("Player", true).Enable();
    void OnDisable() => actions.FindActionMap("Player", true).Disable();

    // true while an attack plays or is being blended into; free again as soon as it starts blending out
    bool Attacking()
    {
        if (animator == null || animator.runtimeAnimatorController == null) return false;
        return animator.IsInTransition(0)
            ? animator.GetNextAnimatorStateInfo(0).IsTag("Attack")
            : animator.GetCurrentAnimatorStateInfo(0).IsTag("Attack");
    }

    // the attack state playing or being blended into (0 = none)
    int CurrentAttackState()
    {
        if (animator == null || animator.runtimeAnimatorController == null) return 0;
        var st = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
        return st.IsTag("Attack") ? st.fullPathHash : 0;
    }

    // a hit just began (also a queued combo hit): turn toward the lock target or the stick, then step into it
    void BeginHit(Vector3 forward, Vector3 right)
    {
        Vector3 aim = transform.forward;
        var lockOn = orbit != null ? orbit.LockTarget : null;
        if (lockOn != null)
        {
            Vector3 to = Vector3.ProjectOnPlane(lockOn.position - transform.position, Vector3.up);
            if (to.sqrMagnitude > 0.01f) aim = to.normalized;
        }
        else
        {
            Vector2 r = move.ReadValue<Vector2>();
            if (r.sqrMagnitude > 0.01f) aim = (forward * r.y + right * r.x).normalized;
        }
        // swing sound: one per combo hit (Yamato1-3); the running slash shares hit 3's
        if (!Executing && animator != null)
        {
            var st = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
            if (st.shortNameHash == RunSlashState || st.shortNameHash == Combo3) CCSfx.Play(CCSfx.Id.Swing3);
            else if (st.shortNameHash == Combo2) CCSfx.Play(CCSfx.Id.Swing2);
            else CCSfx.Play(CCSfx.Id.Swing1);
        }
        aimRot = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(aim), attackAimAngle);
        aimTurn = 0.15f; // turned in Update
        Vector3 fwd = aimRot * Vector3.forward;
        // a running slash keeps its run speed; otherwise the hit steps in
        planarVelocity = fwd * Mathf.Max(Vector3.Dot(planarVelocity, fwd), attackLunge);
    }

    void Update()
    {
        bool attacking = Attacking();
        if (Time.time >= staminaRegenAt) GainStamina(staminaRegen * Time.deltaTime);
        if (!sprint.IsPressed()) winded = false;
        Vector3 forward = cameraTransform != null ? Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        int hit = CurrentAttackState();
        if (hit != 0 && hit != attackState && rollTimer <= 0f && staggerTimer <= 0f) BeginHit(forward, right);
        attackState = hit;
        if (aimTurn > 0f)
        {
            aimTurn -= Time.deltaTime;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, aimRot, AimTurnSpeed * Time.deltaTime);
        }

        bool guardHeld = (Mouse.current != null && Mouse.current.rightButton.isPressed)
                      || (Gamepad.current != null && Gamepad.current.leftShoulder.isPressed);
        bool wasGuarding = Guarding;
        Guarding = guardHeld && staggerTimer <= 0f && rollTimer <= 0f && !attacking && !Executing; // not isGrounded: it flickers standing still
        if (Guarding && !wasGuarding) GuardSince = Time.unscaledTime;
        if (animator != null) animator.SetBool(GuardId, Guarding);

        if (!Executing && staggerTimer <= 0f && rollTimer <= 0f && !attacking && controller.isGrounded && roll != null && roll.WasPressedThisFrame() && animator != null && Stamina > 0f)
        {
            UseStamina(rollStaminaCost);
            Vector2 r = move.ReadValue<Vector2>();
            rollDir = r.sqrMagnitude > 0.01f ? (forward * r.y + right * r.x).normalized : transform.forward;
            transform.rotation = Quaternion.LookRotation(rollDir);
            animator.ResetTrigger(AttackId); // a press queued before the roll must not fire after it
            animator.SetTrigger(RollId);
            CCSfx.Play(CCSfx.Id.Roll);
            rollTimer = rollDuration;
        }
        if (executeTimer > 0f) // executing: close in on the stand point while winding up, then hold still, facing the target
        {
            executeTimer -= Time.deltaTime;
            Vector3 gap = Vector3.ProjectOnPlane(executeStand - transform.position, Vector3.up);
            planarVelocity = gap.sqrMagnitude > 1e-4f ? Vector3.ClampMagnitude(gap / Mathf.Max(Time.deltaTime, 1e-4f), 14f) : Vector3.zero;
            if (executeTarget != null)
            {
                Vector3 to = Vector3.ProjectOnPlane(executeTarget.position - transform.position, Vector3.up);
                if (to.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 720f * Time.deltaTime);
            }
        }
        else if (staggerTimer > 0f) // knocked back: slide to a stop, no control
        {
            staggerTimer -= Time.deltaTime;
            planarVelocity = Vector3.MoveTowards(planarVelocity, Vector3.zero, staggerFriction * Time.deltaTime);
        }
        else if (rollTimer > 0f)
        {
            rollTimer -= Time.deltaTime;
            planarVelocity = rollDir * rollSpeed;
        }
        else
        {
            Locomotion(attacking, forward, right);
        }

        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        verticalVelocity += gravity * Time.deltaTime;

        controller.Move((planarVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);
        if (animator != null)
        {
            Vector3 local = transform.InverseTransformDirection(planarVelocity);
            animator.SetFloat(MoveXId, local.x, 0.08f, Time.deltaTime);
            animator.SetFloat(MoveZId, local.z, 0.08f, Time.deltaTime);
        }
        Footsteps(attacking);
    }

    // one footstep per stride while walking or running on the ground (not rolling, attacking, staggered or executing).
    // Strides match the clips: ~0.65 m walking (strafe / guard), ~1.6 m running and sprinting
    void Footsteps(bool attacking)
    {
        float speed = planarVelocity.magnitude;
        float stride = Mathf.Lerp(0.65f, 1.6f, Mathf.InverseLerp(strafeSpeed, walkSpeed, speed));
        if (!controller.isGrounded || attacking || rollTimer > 0f || staggerTimer > 0f || Executing || speed < 0.5f)
        {
            stepDistance = stride * 0.6f; // the first step after starting off comes quickly
            return;
        }
        stepDistance += speed * Time.deltaTime;
        if (stepDistance < stride) return;
        stepDistance -= stride;
        CCSfx.Play(CCSfx.Id.Step, Mathf.Lerp(0.6f, 1f, Mathf.InverseLerp(guardMoveSpeed, sprintSpeed, speed)), 1f, 0.08f);
    }

    void Locomotion(bool attacking, Vector3 forward, Vector3 right)
    {
        if (wasAttacking && !attacking) comboExpire = Time.time + comboWindow; // a hit just ended: the window opens
        wasAttacking = attacking;
        int state = animator != null ? animator.GetCurrentAnimatorStateInfo(0).fullPathHash : 0;
        if (queued && state != queuedFrom) queued = false; // the queued hit has started

        if (Guarding) // stepping slowly in any direction, facing the lock target (or where the camera looks)
        {
            Vector2 g = move.ReadValue<Vector2>();
            Vector3 step = forward * g.y + right * g.x;
            if (step.sqrMagnitude > 1f) step.Normalize();
            planarVelocity = Vector3.MoveTowards(planarVelocity, step * guardMoveSpeed, acceleration * Time.deltaTime);
            var lockOn = orbit != null ? orbit.LockTarget : null;
            Vector3 face = lockOn != null ? Vector3.ProjectOnPlane(lockOn.position - transform.position, Vector3.up) : forward;
            if (face.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(face), turnSpeed * Time.deltaTime);
            return;
        }

        if (controller.isGrounded && attack != null && attack.WasPressedThisFrame() && animator != null)
        {
            if (!attacking && planarVelocity.magnitude > walkSpeed * 0.6f)
            {
                animator.SetInteger(AttackIndexId, RunSlashIndex);
                animator.SetTrigger(AttackId);
                comboNext = 0;
                attacking = true;
            }
            // idle: start or continue the combo; mid-hit: queue the next hit once (not after the last one)
            else if (!attacking || (!queued && comboNext != 0))
            {
                if (!attacking && Time.time > comboExpire) comboNext = 0;
                animator.SetInteger(AttackIndexId, comboNext);
                animator.SetTrigger(AttackId);
                queued = attacking;
                queuedFrom = state;
                comboNext = (comboNext + 1) % ComboHits;
                attacking = true;
            }
        }

        Vector2 input = attacking ? Vector2.zero : move.ReadValue<Vector2>();
        Vector3 wish = forward * input.y + right * input.x;
        if (wish.sqrMagnitude > 1f) wish.Normalize();

        bool sprinting = Sprinting;
        bool strafing = input.y <= 0.1f && input.sqrMagnitude > 0.01f && !sprinting;
        float speed = strafing ? strafeSpeed : sprinting ? sprintSpeed : walkSpeed;
        if (sprinting && wish.sqrMagnitude > 0.01f)
        {
            UseStamina(sprintStaminaCost * Time.deltaTime);
            if (Stamina <= 0f) winded = true;
        }
        planarVelocity = Vector3.MoveTowards(planarVelocity, wish * speed, (attacking ? attackDeceleration : acceleration) * Time.deltaTime);
        if (wish.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(strafing ? forward : wish), turnSpeed * Time.deltaTime);
    }

    // Moves the player without the CharacterController fighting it (used by respawn).
    public void Teleport(Vector3 position, Quaternion rotation)
    {
        controller.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        planarVelocity = Vector3.zero;
        verticalVelocity = 0f;
        controller.enabled = true;
    }
}
