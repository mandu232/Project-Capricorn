using UnityEngine;

// Procedural recoil on top of the Animator: when a character is knocked back (blade clash, hit) the spine snaps back
// along the push, holds, then eases upright again. Root-level bones that are animated to sit in the hands (the katana,
// the pipe, the stick) are carried around the same pivot so the weapon stays in the grip.
// Runs after the Animator and before the spring bones (they swing from this pose) and the blade checks.
[DefaultExecutionOrder(990)]
public class CCStaggerPose : MonoBehaviour
{
    public Transform spine;
    public Transform[] followers = new Transform[0];
    [Tooltip("Peak backward bend (degrees).")]
    public float maxAngle = 26f;
    [Tooltip("Seconds to snap into the bend.")]
    public float snapTime = 0.06f;

    float age, duration;
    Vector3 pushDir;

    public void Play(Vector3 push, float seconds)
    {
        push.y = 0f;
        if (push.sqrMagnitude < 1e-6f || seconds <= 0f) return;
        pushDir = push.normalized;
        duration = seconds;
        age = 0f;
    }

    public void Stop() => age = duration; // drop a held pose at once (respawn)

    void LateUpdate()
    {
        if (spine == null || age >= duration) return;
        age += Time.deltaTime;
        float k = age < snapTime ? age / snapTime : 1f - Mathf.SmoothStep(0f, 1f, (age - snapTime) / Mathf.Max(0.01f, duration - snapTime));
        float angle = maxAngle * Mathf.Clamp01(k);
        // rotating "up" about up x push tips the chest toward the push
        var q = Quaternion.AngleAxis(angle, Vector3.Cross(Vector3.up, pushDir));
        Vector3 pivot = spine.position;
        spine.rotation = q * spine.rotation;
        foreach (var f in followers)
        {
            if (f == null) continue;
            f.SetPositionAndRotation(pivot + q * (f.position - pivot), q * f.rotation);
        }
    }
}
