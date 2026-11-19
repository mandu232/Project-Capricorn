using UnityEngine;
using UnityEngine.InputSystem;

// Third-person movement for the player: camera-relative run/sprint turning toward the movement, gravity (no jump).
// Back / side input without forward (S, A, D) and without sprint keeps facing the camera direction and walks
// backward / sideways instead of turning around.
// Space (the asset's "Jump" action, bound to Space / gamepad south) rolls toward the input direction.
// Reads the "Player" map of the project's InputSystem_Actions asset (Move, Sprint, Attack, Jump).
// Drives the model's Animator: "MoveX" / "MoveZ" (local velocity m/s, 2D locomotion blend),
// "Attack" trigger + "AttackIndex" (0-3 = 4-hit combo, 4 = running slash).
// Combo: a press during a hit queues the next one; after a hit ends the next press continues the combo only within
// comboWindow seconds, otherwise it starts again from hit 1.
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
    public float acceleration = 40f;
    public float attackDeceleration = 10f; // a running slash carries the run's momentum into the cut
    public float comboWindow = 0.6f; // s after a hit ends in which the next press continues the combo
    public float rollSpeed = 6.5f;
    public float rollDuration = 0.55f; // the Roll clip is 0.63 s; control returns as it blends out
    public float turnSpeed = 900f;
    public float gravity = -24f;

    static readonly int MoveXId = Animator.StringToHash("MoveX");
    static readonly int MoveZId = Animator.StringToHash("MoveZ");
    static readonly int AttackId = Animator.StringToHash("Attack");
    static readonly int AttackIndexId = Animator.StringToHash("AttackIndex");
    static readonly int RollId = Animator.StringToHash("Roll");
    const int ComboHits = 4, RunSlashIndex = 4;

    CharacterController controller;
    InputAction move, sprint, attack, roll;
    Vector3 planarVelocity, rollDir;
    float verticalVelocity, rollTimer, comboExpire;
    int comboNext, queuedFrom;
    bool wasAttacking, queued;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        var map = actions.FindActionMap("Player", true);
        move = map.FindAction("Move", true);
        sprint = map.FindAction("Sprint", true);
        attack = map.FindAction("Attack", false);
        roll = map.FindAction("Jump", false);
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
        if (animator == null) animator = GetComponentInChildren<Animator>();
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

    void Update()
    {
        bool attacking = Attacking();
        Vector3 forward = cameraTransform != null ? Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        if (rollTimer <= 0f && !attacking && controller.isGrounded && roll != null && roll.WasPressedThisFrame() && animator != null)
        {
            Vector2 r = move.ReadValue<Vector2>();
            rollDir = r.sqrMagnitude > 0.01f ? (forward * r.y + right * r.x).normalized : transform.forward;
            transform.rotation = Quaternion.LookRotation(rollDir);
            animator.ResetTrigger(AttackId); // a press queued before the roll must not fire after it
            animator.SetTrigger(RollId);
            rollTimer = rollDuration;
        }
        if (rollTimer > 0f)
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
    }

    void Locomotion(bool attacking, Vector3 forward, Vector3 right)
    {
        if (wasAttacking && !attacking) comboExpire = Time.time + comboWindow; // a hit just ended: the window opens
        wasAttacking = attacking;
        int state = animator != null ? animator.GetCurrentAnimatorStateInfo(0).fullPathHash : 0;
        if (queued && state != queuedFrom) queued = false; // the queued hit has started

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

        bool strafing = input.y <= 0.1f && input.sqrMagnitude > 0.01f && !sprint.IsPressed();
        float speed = strafing ? strafeSpeed : sprint.IsPressed() ? sprintSpeed : walkSpeed;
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
