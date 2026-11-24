using UnityEngine;

// On the player: the perfect guard and the execution.
// A blow blocked within perfectWindow (real seconds) of raising the guard (CCKatanaCutter) leaves the attacker wide open:
// it is stunned, time slows to slowScale for readyTime real seconds, and the attack button (CCPlayerController) then
// executes it: the player dashes to strike range and plays "Execute" (gekkou_extra_anims.py: a whole-body horizontal
// cut), and as the blade passes straight ahead (impactFrame) the enemy is cut in two across the chest, with a hitstop
// and a camera kick. Missing the window just leaves the enemy stunned.
[RequireComponent(typeof(CCPlayerController))]
public class CCExecution : MonoBehaviour
{
    // the pace hitstops return to (1, or slowScale while the window is open): CCKatanaCutter.EndStop
    public static float BaseTimeScale = 1f;

    [Tooltip("Real seconds after raising the guard in which a block counts as perfect.")]
    public float perfectWindow = 0.2f;
    [Tooltip("Time scale while the execution can be started.")]
    public float slowScale = 0.25f;
    [Tooltip("Real seconds the execution can be started after the perfect guard.")]
    public float readyTime = 1.5f;
    [Tooltip("Game seconds the attacker stays stunned if it is not executed.")]
    public float openStun = 2f;
    [Tooltip("Gap (m) between the player's and the target's capsules when the cut starts.")]
    public float strikeGap = 0.75f;
    [Tooltip("Execute clip: frames at 30 fps; the blade passes straight ahead on impactFrame.")]
    public int clipFrames = 40, impactFrame = 11;
    [Tooltip("Height of the cut on the target's body (0 feet, 1 top).")]
    [Range(0f, 1f)] public float cutHeight = 0.58f;
    public float cutPush = 4f;
    public float impactHitStop = 0.22f;
    public float impactShake = 3.2f;

    CCPlayerController player;
    CCKatanaCutter cutter;
    CCThirdPersonCamera cam;
    CCEnemyAI target;
    float readyUntil, impactAt;
    bool slow, striking;

    public bool Ready => target != null && target.isActiveAndEnabled && slow && !player.Executing;

    void Awake()
    {
        player = GetComponent<CCPlayerController>();
        cutter = GetComponent<CCKatanaCutter>();
    }

    void Start()
    {
        if (Camera.main != null) cam = Camera.main.GetComponent<CCThirdPersonCamera>();
    }

    void OnDisable()
    {
        if (slow) EndSlow();
    }

    // CCKatanaCutter: a blow was blocked as the guard went up
    public void OnPerfectGuard(CCEnemyAI attacker)
    {
        target = attacker;
        Vector3 away = CCCombat.Flat(attacker.transform.position - transform.position);
        attacker.Stagger(away.sqrMagnitude > 1e-4f ? away.normalized * 1.5f : Vector3.zero, openStun);
        readyUntil = Time.unscaledTime + readyTime;
        slow = true;
        BaseTimeScale = slowScale;
        if (cutter == null || !cutter.Freezing) Time.timeScale = slowScale;
        if (cam != null) cam.Impact(-transform.forward, 1.2f);
    }

    public void Execute()
    {
        if (!Ready) return;
        EndSlow();
        var body = target.GetComponent<CharacterController>();
        float reach = body != null ? body.radius * target.transform.lossyScale.x : 0.4f;
        Vector3 to = CCCombat.Flat(target.transform.position - transform.position);
        Vector3 dir = to.sqrMagnitude > 1e-4f ? to.normalized : transform.forward;
        Vector3 stand = target.transform.position - dir * (reach + player.Body.radius + strikeGap);
        stand.y = transform.position.y;
        target.Stagger(Vector3.zero, clipFrames / 30f + openStun); // held in place until the blade arrives
        player.BeginExecution(target.transform, stand, clipFrames / 30f - 0.15f);
        impactAt = Time.time + impactFrame / 30f;
        striking = true;
    }

    void Update()
    {
        if (slow && Time.unscaledTime >= readyUntil) { EndSlow(); target = null; }
        if (slow && (cutter == null || !cutter.Freezing)) Time.timeScale = slowScale;
        if (striking && Time.time >= impactAt) Strike();
    }

    void EndSlow()
    {
        slow = false;
        BaseTimeScale = 1f;
        if (cutter == null || !cutter.Freezing) Time.timeScale = 1f;
    }

    // the blade passes through: the target is cut in two across the chest, along the sweep (right to left)
    void Strike()
    {
        striking = false;
        var victim = target;
        target = null;
        if (victim == null || !victim.isActiveAndEnabled) return;
        var s = victim.GetComponent<CCSliceable>();
        var body = victim.GetComponent<CharacterController>();
        float height = body != null ? body.height * victim.transform.lossyScale.y : 1.8f;
        Vector3 sweep = -transform.right;
        Vector3 point = victim.transform.position + Vector3.up * height * cutHeight;
        Vector3 normal = (Vector3.up + transform.forward * 0.08f).normalized; // flat, the far side a touch lower
        victim.enabled = false; // out of the fight this very frame
        if (s != null) s.Slice(point, normal, (sweep + transform.forward * 0.4f) * cutPush);
        if (cutter != null) cutter.Freeze(impactHitStop);
        if (cam != null) cam.Impact(sweep, impactShake);
    }
}
