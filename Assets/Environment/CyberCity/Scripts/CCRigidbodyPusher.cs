using UnityEngine;

// Add to a CharacterController-based player so walking into physics props shoves them.
// (A CharacterController does not push rigidbodies on its own.) Heavier props move slower.
[RequireComponent(typeof(CharacterController))]
public class CCRigidbodyPusher : MonoBehaviour
{
    [Tooltip("Push speed applied to a prop of referenceMass.")]
    public float pushSpeed = 2.5f;
    public float referenceMass = 20f;
    [Tooltip("Props heavier than this cannot be pushed.")]
    public float maxPushMass = 120f;

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        var body = hit.collider.attachedRigidbody;
        if (body == null || body.isKinematic || body.mass > maxPushMass) return;
        if (hit.moveDirection.y < -0.3f) return; // standing on top of it, not pushing

        var dir = new Vector3(hit.moveDirection.x, 0f, hit.moveDirection.z).normalized;
        float speed = pushSpeed * Mathf.Clamp01(referenceMass / body.mass);
        var current = Vector3.Dot(body.linearVelocity, dir);
        if (current < speed)
            body.AddForceAtPosition(dir * (speed - current), hit.point, ForceMode.VelocityChange);
    }
}
