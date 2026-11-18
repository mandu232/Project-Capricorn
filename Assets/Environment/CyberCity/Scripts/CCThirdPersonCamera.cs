using UnityEngine;
using UnityEngine.InputSystem;

// Orbit camera behind the player: mouse / right stick to look, pulls in when a wall is in the way.
// Lives on the Main Camera; does nothing in edit mode, so scene screenshots keep their framing.
public class CCThirdPersonCamera : MonoBehaviour
{
    public Transform target;
    public InputActionAsset actions;
    public Vector3 targetOffset = new Vector3(0f, 1.8f, 0f);
    public float distance = 5.5f;
    public float mouseSensitivity = 0.12f;
    public float stickSensitivity = 160f;
    public float minPitch = -35f;
    public float maxPitch = 70f;
    public float collisionRadius = 0.3f;
    public LayerMask collisionMask = ~(1 << 2); // everything except Ignore Raycast (the player)
    public bool lockCursor = true;

    InputAction look;
    float yaw, pitch = 15f, currentDistance;

    void Awake()
    {
        look = actions.FindActionMap("Player", true).FindAction("Look", true);
        if (target != null) yaw = target.eulerAngles.y;
        currentDistance = distance;
    }

    void OnEnable()
    {
        if (lockCursor) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
    }

    void OnDisable()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void LateUpdate()
    {
        if (target == null) return;
        Vector2 delta = look.ReadValue<Vector2>();
        bool mouse = look.activeControl != null && look.activeControl.device is Mouse;
        float scale = mouse ? mouseSensitivity : stickSensitivity * Time.deltaTime;
        yaw += delta.x * scale;
        pitch = Mathf.Clamp(pitch - delta.y * scale, minPitch, maxPitch);

        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 pivot = target.position + targetOffset;
        Vector3 back = rot * Vector3.back;
        float want = distance;
        if (Physics.SphereCast(pivot, collisionRadius, back, out RaycastHit hit, distance, collisionMask, QueryTriggerInteraction.Ignore))
            want = Mathf.Max(0.6f, hit.distance);
        currentDistance = want < currentDistance ? want : Mathf.Lerp(currentDistance, want, 6f * Time.deltaTime);
        transform.SetPositionAndRotation(pivot + back * currentDistance, rot);
    }
}
