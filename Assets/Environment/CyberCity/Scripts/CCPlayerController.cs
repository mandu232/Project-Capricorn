using UnityEngine;
using UnityEngine.InputSystem;

// Third-person movement for the player: camera-relative walk/sprint, turn toward movement, jump and gravity.
// Reads the "Player" map of the project's InputSystem_Actions asset (Move, Jump, Sprint).
[RequireComponent(typeof(CharacterController))]
public class CCPlayerController : MonoBehaviour
{
    public InputActionAsset actions;
    public Transform cameraTransform;
    public float walkSpeed = 5.5f;
    public float sprintSpeed = 9f;
    public float acceleration = 40f;
    public float turnSpeed = 900f;
    public float jumpHeight = 1.5f;
    public float gravity = -24f;

    CharacterController controller;
    InputAction move, jump, sprint;
    Vector3 planarVelocity;
    float verticalVelocity;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        var map = actions.FindActionMap("Player", true);
        move = map.FindAction("Move", true);
        jump = map.FindAction("Jump", true);
        sprint = map.FindAction("Sprint", true);
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
    }

    void OnEnable() => actions.FindActionMap("Player", true).Enable();
    void OnDisable() => actions.FindActionMap("Player", true).Disable();

    void Update()
    {
        Vector2 input = move.ReadValue<Vector2>();
        Vector3 forward = cameraTransform != null ? Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 wish = forward * input.y + right * input.x;
        if (wish.sqrMagnitude > 1f) wish.Normalize();

        float speed = sprint.IsPressed() ? sprintSpeed : walkSpeed;
        planarVelocity = Vector3.MoveTowards(planarVelocity, wish * speed, acceleration * Time.deltaTime);
        if (wish.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(wish), turnSpeed * Time.deltaTime);

        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        if (controller.isGrounded && jump.WasPressedThisFrame()) verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
        verticalVelocity += gravity * Time.deltaTime;

        controller.Move((planarVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);
    }

    // Moves the player without the CharacterController fighting the jump (used by respawn).
    public void Teleport(Vector3 position, Quaternion rotation)
    {
        controller.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        planarVelocity = Vector3.zero;
        verticalVelocity = 0f;
        controller.enabled = true;
    }
}
