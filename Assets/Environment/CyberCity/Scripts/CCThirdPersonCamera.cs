using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Orbit camera behind the player: mouse / right stick to look, pulls in when a wall is in the way.
// Heavy: the pivot trails the player (followTime) and the view eases toward the look input (turnTime).
// Middle mouse / right stick click locks the view on the enemy nearest the screen centre, each further click moves to the
// next enemy and a click past the last one releases; while
// locked the camera keeps the enemy ahead, so the player's back / side walk circles it.
// Lives on the Main Camera; does nothing in edit mode, so scene screenshots keep their framing.
public class CCThirdPersonCamera : MonoBehaviour
{
    public Transform target;
    public InputActionAsset actions;
    public Vector3 targetOffset = new Vector3(0f, 1.6f, 0f);
    public float distance = 3.5f;
    public float mouseSensitivity = 0.12f;
    public float stickSensitivity = 160f;
    public float minPitch = -35f;
    public float maxPitch = 70f;
    [Tooltip("Seconds the camera lags behind the player's movement (bigger = heavier).")]
    public float followTime = 0.18f;
    [Tooltip("Seconds the view takes to catch up with the look input / the lock-on aim.")]
    public float turnTime = 0.12f;
    public float lockRange = 25f;
    [Tooltip("How far above the enemy's feet the lock aims (m).")]
    public float lockAimHeight = 1.1f;
    [Tooltip("Extra downward pitch while locked, so the player stays in frame.")]
    public float lockPitch = 10f;
    [Tooltip("Glow material of the hollow ring drawn on the locked enemy.")]
    public Material lockMarkerMaterial;
    [Tooltip("Ring size relative to its distance from the camera (constant size on screen).")]
    public float lockMarkerSize = 0.022f;
    public float collisionRadius = 0.3f;
    public LayerMask collisionMask = ~(1 << 2); // everything except Ignore Raycast (the player)
    public bool lockCursor = true;
    [Header("Impact")]
    [Tooltip("Shake oscillation (Hz) of a hit's camera kick.")]
    public float shakeFrequency = 18f;
    [Tooltip("How fast the kick dies out (1/s, real time, so it plays through hitstop).")]
    public float shakeDecay = 14f;

    public Transform LockTarget { get; private set; }
    // the mouse draws cuts instead (CCExecution blade mode): the view holds still
    public bool FreezeLook { get; set; }
    // blade mode: the view moves in over the player's right shoulder, looking at ShoulderFocus (the enemy's chest)
    public bool Shoulder { get; set; }
    public Vector3 ShoulderFocus { get; set; }
    [Tooltip("Over-the-shoulder view (blade mode): right of, above and ahead (-: behind) of the player's feet (m).")]
    public Vector3 shoulderOffset = new Vector3(1.0f, 1.75f, -2.2f);
    [Tooltip("Real seconds of the move to the shoulder: the view first pulls back and widens (shoulderPull), then rushes in.")]
    public float shoulderEnterTime = 0.55f;
    [Tooltip("Real seconds the view takes to go back from the shoulder.")]
    public float shoulderExitTime = 0.45f;
    [Tooltip("Field of view over the shoulder: narrower, so the enemy fills more of the view.")]
    public float shoulderFov = 32f;
    [Tooltip("The entry's pull-back: metres back along the view, degrees of extra field of view, at its widest.")]
    public Vector2 shoulderPull = new Vector2(1.6f, 14f);
    [Header("Sprint")]
    [Tooltip("While sprinting: metres the view pulls back, degrees of extra field of view, at full sprint speed.")]
    public Vector2 sprintPull = new Vector2(1.0f, 10f);
    [Tooltip("Seconds the sprint pull-back takes to ease in / out.")]
    public float sprintPullTime = 0.35f;
    float sprintBlend, sprintVel;
    CCPlayerController player;
    float shoulderBlend, baseFov = -1f;
    bool shoulderEntering;
    Camera viewCam;

    float shakeAmp, shakeAge, kickDecay = 14f;
    Vector3 shakeDir;

    // a hit's kick: the view jolts along the swing (world direction) by `degrees`, then settles.
    // decay < 0 uses shakeDecay; a smaller decay rumbles longer (blasts).
    public void Impact(Vector3 worldDir, float degrees, float decay = -1f)
    {
        if (degrees < shakeAmp * Mathf.Exp(-kickDecay * shakeAge)) return; // a stronger kick is still playing
        shakeDir = worldDir.sqrMagnitude > 1e-6f ? worldDir.normalized : Vector3.down;
        shakeAmp = degrees;
        shakeAge = 0f;
        kickDecay = decay > 0f ? decay : shakeDecay;
    }

    // a blast at `at`: kicks the view away from it, fading with distance (none beyond `reach` m)
    public void Blast(Vector3 at, float degrees, float reach)
    {
        float d = Vector3.Distance(transform.position, at);
        float k = 1f - d / reach;
        if (k <= 0f) return;
        Vector3 away = (transform.position - at).normalized + Vector3.up * 0.6f;
        Impact(away, degrees * k * k, shakeDecay * 0.5f);
    }

    InputAction look;
    float yaw, pitch = 15f, aimYaw, aimPitch = 15f, yawVel, pitchVel, currentDistance;
    Vector3 pivot, pivotVel;
    Transform marker;

    void Awake()
    {
        look = actions.FindActionMap("Player", true).FindAction("Look", true);
        if (target != null) yaw = aimYaw = target.eulerAngles.y;
        currentDistance = distance;
        if (target != null) pivot = target.position + targetOffset;
        if (lockMarkerMaterial != null) marker = MakeMarker();
    }

    // thin flat ring, radius 1, hole radius 0.86, in the XY plane
    Transform MakeMarker()
    {
        const int seg = 48;
        var v = new Vector3[seg * 2];
        var tris = new int[seg * 6];
        for (int i = 0; i < seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            v[i * 2] = d;
            v[i * 2 + 1] = d * 0.86f;
            int o = i * 2, n = (i + 1) % seg * 2, t = i * 6;
            tris[t] = o; tris[t + 1] = n; tris[t + 2] = o + 1;
            tris[t + 3] = o + 1; tris[t + 4] = n; tris[t + 5] = n + 1;
        }
        var mesh = new Mesh { name = "LockRing", vertices = v, triangles = tris };
        mesh.RecalculateBounds();
        var go = new GameObject("LockMarker");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = lockMarkerMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.SetActive(false);
        return go.transform;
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

    // each press: no lock -> the enemy nearest the view centre -> the next one ... -> past the last, release.
    // The order is fixed at the first press (once the view turns to a target it would always rank first again).
    readonly List<Transform> lockCycle = new List<Transform>();
    int lockIndex;

    public void CycleLock()
    {
        if (LockTarget == null)
        {
            lockCycle.Clear();
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            var scored = new List<(float score, Transform t)>();
            foreach (var e in FindObjectsByType<CCEnemySpawn>(FindObjectsSortMode.None))
            {
                if (!e.isActiveAndEnabled) continue;
                Vector3 to = e.transform.position - target.position;
                float d = to.magnitude;
                if (d > lockRange) continue;
                float angle = Vector3.Angle(fwd, Vector3.ProjectOnPlane(to, Vector3.up));
                scored.Add((angle + d * 2f + (angle > 90f ? 1000f : 0f), e.transform)); // in front first
            }
            scored.Sort((a, b) => a.score.CompareTo(b.score));
            foreach (var s in scored) lockCycle.Add(s.t);
            lockIndex = -1;
        }
        LockTarget = null;
        while (++lockIndex < lockCycle.Count) // skip ones cut or gone out of range since the first press
        {
            var t = lockCycle[lockIndex];
            if (t != null && t.gameObject.activeInHierarchy && (t.position - target.position).magnitude <= lockRange) { LockTarget = t; break; }
        }
    }

    void LateUpdate()
    {
        if (target == null) return;
        bool lockPressed = (Mouse.current != null && Mouse.current.middleButton.wasPressedThisFrame)
                        || (Gamepad.current != null && Gamepad.current.rightStickButton.wasPressedThisFrame);
        if (lockPressed) CycleLock();
        // cut (destroyed), disabled or out of range: let go
        if (LockTarget != null && (!LockTarget.gameObject.activeInHierarchy || (LockTarget.position - target.position).magnitude > lockRange * 1.2f))
            LockTarget = null;

        float dt = Time.deltaTime;
        if ((target.position + targetOffset - pivot).sqrMagnitude > 100f) { pivot = target.position + targetOffset; pivotVel = Vector3.zero; } // respawn: snap
        pivot = Vector3.SmoothDamp(pivot, target.position + targetOffset, ref pivotVel, followTime, Mathf.Infinity, dt);
        if (LockTarget != null)
        {
            Vector3 to = LockTarget.position + Vector3.up * lockAimHeight - pivot;
            float want = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            aimYaw += Mathf.DeltaAngle(aimYaw, want);
            float flat = new Vector2(to.x, to.z).magnitude;
            aimPitch = Mathf.Clamp(-Mathf.Atan2(to.y, flat) * Mathf.Rad2Deg + lockPitch, minPitch, maxPitch);
        }
        else if (!FreezeLook)
        {
            Vector2 delta = look.ReadValue<Vector2>();
            bool mouse = look.activeControl != null && look.activeControl.device is Mouse;
            float scale = mouse ? mouseSensitivity : stickSensitivity * dt;
            aimYaw += delta.x * scale;
            aimPitch = Mathf.Clamp(aimPitch - delta.y * scale, minPitch, maxPitch);
        }
        yaw = Mathf.SmoothDampAngle(yaw, aimYaw, ref yawVel, turnTime, Mathf.Infinity, dt);
        pitch = Mathf.SmoothDamp(pitch, aimPitch, ref pitchVel, turnTime, Mathf.Infinity, dt);

        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 back = rot * Vector3.back;
        if (player == null) player = target.GetComponent<CCPlayerController>();
        float sprintWant = player != null && !Shoulder ? player.SprintAmount : 0f;
        sprintBlend = Mathf.SmoothDamp(sprintBlend, sprintWant, ref sprintVel, sprintPullTime, Mathf.Infinity, dt);
        float wantDist = distance + sprintPull.x * sprintBlend;
        if (Physics.SphereCast(pivot, collisionRadius, back, out RaycastHit hit, wantDist, collisionMask, QueryTriggerInteraction.Ignore))
            wantDist = Mathf.Max(0.6f, hit.distance);
        currentDistance = wantDist < currentDistance ? wantDist : Mathf.Lerp(currentDistance, wantDist, 6f * dt);
        Vector3 pos = pivot + back * currentDistance;
        Quaternion view = rot;
        if (Shoulder && shoulderBlend <= 0f) shoulderEntering = true;
        if (!Shoulder) shoulderEntering = false;
        shoulderBlend = Mathf.MoveTowards(shoulderBlend, Shoulder ? 1f : 0f, Time.unscaledDeltaTime / (Shoulder ? shoulderEnterTime : shoulderExitTime));
        // entering: the first 40% pulls back (k stays 0), the rest rushes in to the shoulder while the pull lets go
        const float PullPart = 0.4f;
        float k = shoulderEntering ? Mathf.SmoothStep(0f, 1f, (shoulderBlend - PullPart) / (1f - PullPart)) : Mathf.SmoothStep(0f, 1f, shoulderBlend);
        float pull = !shoulderEntering ? 0f : shoulderBlend < PullPart ? Mathf.SmoothStep(0f, 1f, shoulderBlend / PullPart) : 1f - k;
        if (shoulderBlend > 0f)
        {
            Vector3 to = Vector3.ProjectOnPlane(ShoulderFocus - target.position, Vector3.up);
            Vector3 fwd = to.sqrMagnitude > 1e-4f ? to.normalized : target.forward;
            Vector3 at = target.position + Vector3.Cross(Vector3.up, fwd) * shoulderOffset.x + Vector3.up * shoulderOffset.y + fwd * shoulderOffset.z;
            Vector3 head = target.position + Vector3.up * shoulderOffset.y, off = at - head; // pulled in off walls, like the orbit
            if (Physics.SphereCast(head, collisionRadius, off.normalized, out RaycastHit wall, off.magnitude, collisionMask, QueryTriggerInteraction.Ignore))
                at = head + off.normalized * Mathf.Max(0.2f, wall.distance);
            pos = Vector3.Lerp(pos, at, k);
            view = Quaternion.Slerp(rot, Quaternion.LookRotation(ShoulderFocus - at), k);
            if (pull > 0f) // back along the view, stopping short of a wall
            {
                Vector3 away = view * Vector3.back;
                float d = shoulderPull.x * pull;
                if (Physics.SphereCast(pos, collisionRadius, away, out RaycastHit behind, d, collisionMask, QueryTriggerInteraction.Ignore))
                    d = behind.distance;
                pos += away * d;
            }
        }
        if (viewCam == null) { viewCam = GetComponent<Camera>(); if (viewCam != null) baseFov = viewCam.fieldOfView; }
        if (viewCam != null) viewCam.fieldOfView = Mathf.Lerp(baseFov, shoulderFov, k) + shoulderPull.y * pull + sprintPull.y * sprintBlend * (1f - k);
        transform.SetPositionAndRotation(pos, view * ShakeRotation(view));

        if (marker != null)
        {
            marker.gameObject.SetActive(LockTarget != null);
            if (LockTarget != null)
            {
                // on the chest, pulled 0.7 m toward the camera so the body doesn't hide it, facing the camera
                Vector3 at = LockTarget.position + Vector3.up * lockAimHeight;
                Vector3 toCam = transform.position - at;
                at += toCam.normalized * Mathf.Min(0.7f, toCam.magnitude * 0.5f);
                marker.SetPositionAndRotation(at, Quaternion.LookRotation(-toCam));
                marker.localScale = Vector3.one * (Vector3.Distance(transform.position, at) * lockMarkerSize);
            }
        }
    }

    // rotation only (no position offset, so the wall probe above stays valid)
    Quaternion ShakeRotation(Quaternion view)
    {
        if (shakeAmp <= 0f) return Quaternion.identity;
        shakeAge += Time.unscaledDeltaTime;
        float env = Mathf.Exp(-kickDecay * shakeAge);
        if (env < 0.01f) { shakeAmp = 0f; return Quaternion.identity; }
        // starts at full deflection along the swing, then swings back and forth around it
        float a = shakeAmp * env * Mathf.Cos(shakeAge * shakeFrequency * Mathf.PI * 2f);
        Vector3 local = Quaternion.Inverse(view) * shakeDir; // swing direction as seen by the camera
        return Quaternion.Euler(-local.y * a, local.x * a, -local.x * a * 0.5f);
    }

    void OnDestroy()
    {
        if (marker != null) Destroy(marker.gameObject);
    }
}
