using UnityEngine;

// Keeps the rain emitter above the camera (position only, so it always emits straight down).
// The particles simulate in world space, so moving the emitter doesn't drag falling drops along.
[ExecuteAlways]
public class CCRainFollow : MonoBehaviour
{
    public Transform target;
    public Vector3 offset = new Vector3(0f, 16f, 4f);

    void LateUpdate()
    {
        if (target != null) transform.position = target.position + offset;
    }
}
