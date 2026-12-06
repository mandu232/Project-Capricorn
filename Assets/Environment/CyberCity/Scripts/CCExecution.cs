using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// On the player: the perfect guard and the blade-mode execution.
// A blow blocked within perfectWindow (real seconds) of raising the guard (CCKatanaCutter) leaves the attacker wide open
// and the player enters blade mode, in phases (real time; the player's animator runs on real time throughout, so the
// player moves while the world is stopped):
//   Enter  - the player drops into the iai stance ("BladeReady") leaving cyan afterimages, the camera pulls back and
//            then rushes in over the right shoulder (CCThirdPersonCamera.Shoulder), time winds down to a stop and the
//            screen drains of colour - all but red, so the red neon lines, sparks and cuts keep theirs (Desaturate).
//   Draw   - time stopped (freezeScale) for drawTime real seconds; each cut drawn also spends drawTime / maxCuts of it,
//            so at most maxCuts fit. Each left-button drag is a cut: a straight
//            line from where it started to the cursor, and on release it shoots out to the screen's edges as a red neon
//            slash (a glowing LineRenderer just in front of the camera, so the bloom catches it).
//   Slash  - after each released cut time runs again for one fast swing in its direction ("BladeSlash0-7", the clip
//            nearest it; the first also dashes the player in to strike range), then stops again (back to Draw).
//   Finale - when the time is up: the player sheathes the sword while the lines flash, then time snaps back, every
//            cut lands at once (each the plane its line drew through the view) and the enemy falls apart, the lines
//            burst with red neon sparks, the colour comes back and the camera returns. No cut drawn: one horizontal
//            swing first. The finale deals damagePerCut per line; an enemy with more health left than that doesn't
//            fall apart: the lines are carved into it as glowing wounds (CCWound), it takes the damage and is thrown
//            far back, stunned.
// Missing the window just leaves the enemy stunned.
[RequireComponent(typeof(CCPlayerController))]
[DefaultExecutionOrder(1200)] // LateUpdate after the camera's, so the trails sit on the frame's view
public class CCExecution : MonoBehaviour
{
    // the pace hitstops return to: CCKatanaCutter.EndStop
    public static float BaseTimeScale = 1f;
    // domain reload is off (Enter Play Mode options): reset it, or leaving play mid-slow-motion keeps it for the next run
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => BaseTimeScale = 1f;

    [Tooltip("Real seconds after raising the guard in which a block counts as perfect.")]
    public float perfectWindow = 0.2f;
    [Tooltip("Time scale while the cuts are drawn: (almost) stopped.")]
    public float freezeScale = 0.02f;
    [Tooltip("Real seconds of the entry, time winding down from enterScale to freezeScale.")]
    public float enterTime = 0.55f;
    public float enterScale = 0.4f;
    [Tooltip("Real seconds of stopped time to draw the cuts in (the swings in between don't count).")]
    public float drawTime = 2f;
    [Tooltip("Most cuts per execution: each one drawn spends drawTime / maxCuts of the time.")]
    public int maxCuts = 4;
    [Tooltip("How far the screen's colour (all but red) drains in blade mode, 0..1.")]
    [Range(0f, 1f)] public float desaturate = 0.9f;
    [Tooltip("Game seconds the attacker stays stunned around the execution.")]
    public float openStun = 3f;
    [Tooltip("Gap (m) between the player's and the target's capsules after the dash.")]
    public float strikeGap = 0.6f;
    [Tooltip("Shortest drag (pixels) that counts as a cut.")]
    public float minStroke = 40f;
    [Tooltip("Finale: real seconds the lines flash (the sword going back into its sheath), then of their burst.")]
    public float flashTime = 0.5f, burstTime = 0.3f;
    [Tooltip("Damage the finale deals per line drawn (so more, faster cuts hit harder). An enemy with more health left than that survives: wounded along the lines (CCWound), thrown back (m/s) and stunned (game s).")]
    public float damagePerCut = 50f;
    public float survivorKnockback = 12f, survivorStun = 2.5f;
    [Tooltip("Friction (m/s^2) the survivor's slide stops with: a sharp shove that grinds to a halt.")]
    public float survivorFriction = 25f;
    public float cutPush = 4f;
    public float lastHitStop = 0.22f, lastShake = 5f;
    [Tooltip("Finale: the kick each flash of the lines gives the view (degrees).")]
    public float flashShake = 0.7f;
    [Tooltip("Finale burst: sparks along each line (CCClashFX), this many per line, this far (m) apart, chained outward.")]
    public int sparksPerLine = 5;
    public float sparkSpacing = 0.45f;
    [Tooltip("Afterimages: colour (HDR) and real seconds each one takes to fade.")]
    [ColorUsage(false, true)] public Color ghostColor = new Color(0.15f, 0.7f, 1f) * 0.3f;
    public float ghostLife = 0.3f;

    // BladeSlash clips: 8 keys (7 frames long) at 30 fps played at 1.6x (CyberCityBuilder); BladeReady: 12 keys, its
    // last frame the held stance
    const float SlashSeconds = 7f / 30f / 1.6f, ReadyEnd = 11f / 30f;

    enum Phase { None, Enter, Draw, Slash, Finale }

    // a, b: screen pixels as drawn; wa, wb, eye: placed in the world at the target's depth from the view it was drawn in
    struct Stroke { public Vector2 a, b; public Vector3 wa, wb, eye; }

    // a drawn cut on screen: a straight line from where the drag started to the cursor (pixels; the hand's wobble is
    // dropped), and its two neon lines (wide red glow, thin hot core). Released, it shoots out along its direction to
    // the screen's edges over ShootTime, slicing the view across.
    class Trail { public Vector2 a, b; public LineRenderer glow, core; public bool done; public float doneAt; }
    static readonly Color NeonRed = new Color(1f, 0.06f, 0.12f), NeonCore = new Color(1f, 0.75f, 0.8f);
    const float TrailDepth = 0.12f, GlowPixels = 26f, CorePixels = 5f, ShootTime = 0.08f;
    // a released cut is thin at both ends, full in the middle: a blade's edge
    static readonly AnimationCurve Taper = new AnimationCurve(new Keyframe(0f, 0.05f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0.05f));

    CCPlayerController player;
    CCKatanaCutter cutter;
    CCThirdPersonCamera orbit;
    Camera cam;
    CCEnemyAI target;
    readonly List<Stroke> strokes = new List<Stroke>();
    readonly List<CCSliceable> pieces = new List<CCSliceable>();
    readonly List<Trail> trails = new List<Trail>();
    Phase phase;
    float phaseStart, drawLeft, slashEnd, burstAt = -1f;
    int nextSlash, lastBlink;
    bool dragging, dashed;
    Vector2 cursor, dragStart;
    Vector3 centre;
    CCSliceable whole; // the target's own body, until a cut lands
    Material neon;
    Volume grade;
    TextureCurve hueSat;
    float graded;

    void Awake()
    {
        player = GetComponent<CCPlayerController>();
        cutter = GetComponent<CCKatanaCutter>();
    }

    void Start()
    {
        cam = Camera.main;
        if (cam != null) orbit = cam.GetComponent<CCThirdPersonCamera>();
    }

    void OnDisable()
    {
        if (phase != Phase.None) End();
        ReleasePieces(Vector3.zero);
    }

    // CCKatanaCutter: a blow was blocked as the guard went up
    public void OnPerfectGuard(CCEnemyAI attacker)
    {
        if (phase != Phase.None) return;
        target = attacker;
        attacker.Stagger(Vector3.zero, openStun);
        centre = attacker.transform.position + Vector3.up * 1.1f;
        whole = attacker.GetComponent<CCSliceable>();
        strokes.Clear();
        ClearTrails();
        pieces.Clear();
        dragging = dashed = false;
        nextSlash = 0;
        burstAt = -1f;
        drawLeft = drawTime;
        cursor = new Vector2(Screen.width, Screen.height) * 0.5f;
        SetPhase(Phase.Enter);
        CCMusic.Paused = true; // resumed in End
        if (orbit != null)
        {
            orbit.FreezeLook = orbit.Shoulder = true;
            orbit.ShoulderFocus = attacker.transform.position + Vector3.up * 1.2f;
            orbit.Impact(-transform.forward, 1.2f);
        }
        player.BeginExecution(attacker.transform, transform.position, 1e6f); // no control until the finale
        if (player.animator != null)
        {
            player.animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            player.animator.CrossFadeInFixedTime("BladeReady", 0.05f);
        }
        StartCoroutine(Ghosts(4, 0.06f));
    }

    void SetPhase(Phase p) { phase = p; phaseStart = Time.unscaledTime; }

    void Update()
    {
        if (phase == Phase.None) return;
        float now = Time.unscaledTime;
        if (phase != Phase.Finale)
        {
            if (target == null || !target.isActiveAndEnabled) { Abort(); return; } // killed meanwhile: back to normal
            centre = target.transform.position + Vector3.up * 1.1f;
            if (orbit != null) orbit.ShoulderFocus = target.transform.position + Vector3.up * 1.2f;
            if (phase != Phase.Enter) ReadStroke();
        }

        float scale = freezeScale;
        switch (phase)
        {
            case Phase.Enter:
            {
                float t = (now - phaseStart) / enterTime;
                scale = Mathf.Lerp(enterScale, freezeScale, Mathf.Sqrt(Mathf.Clamp01(t)));
                if (t >= 1f) SetPhase(Phase.Draw);
                break;
            }
            case Phase.Draw:
                drawLeft -= Time.unscaledDeltaTime;
                if (drawLeft <= 0f && dragging) EndDrag(); // time's up mid-drag: it still counts
                if (nextSlash < strokes.Count) { StartSlash(); scale = 1f; }
                else if (drawLeft <= 0f)
                {
                    if (strokes.Count == 0) { AddDefaultStroke(); StartSlash(); scale = 1f; }
                    else StartFinale();
                }
                break;
            case Phase.Slash: // one swing at full speed, then time stops again
                scale = 1f;
                if (Time.time >= slashEnd)
                {
                    if (player.animator != null) player.animator.CrossFadeInFixedTime("BladeReady", 0.08f, 0, ReadyEnd);
                    SetPhase(Phase.Draw);
                    scale = freezeScale;
                }
                break;
            case Phase.Finale:
                if (burstAt < 0f) // each flash of the lines kicks the view a little (in step with LateUpdate's blink)
                {
                    int blink = (int)((now - phaseStart) / 0.06f);
                    if (blink != lastBlink && blink % 2 == 0 && orbit != null) orbit.Impact(Random.onUnitSphere, flashShake);
                    lastBlink = blink;
                }
                if (burstAt < 0f && now - phaseStart >= flashTime) Burst();
                if (burstAt < 0f) break;
                scale = 1f;
                if (now - burstAt >= burstTime) End();
                break;
        }
        if (phase == Phase.None) return;
        Desaturate(phase == Phase.Enter ? Mathf.Clamp01((now - phaseStart) / enterTime)
                 : burstAt >= 0f ? 1f - Mathf.Clamp01((now - burstAt) / 0.15f) : 1f);
        BaseTimeScale = scale;
        if (cutter == null || !cutter.Freezing) Time.timeScale = scale;
    }

    // the cursor is locked, so the drawing cursor is moved by the mouse's motion, from the screen centre
    void ReadStroke()
    {
        var mouse = Mouse.current;
        if (mouse == null) return;
        cursor += mouse.delta.ReadValue();
        cursor.x = Mathf.Clamp(cursor.x, 0f, Screen.width);
        cursor.y = Mathf.Clamp(cursor.y, 0f, Screen.height);
        bool down = mouse.leftButton.isPressed; // not wasPressed: a button already held as blade mode starts draws too
        if (down && !dragging && strokes.Count < maxCuts)
        {
            dragging = true;
            dragStart = cursor;
            trails.Add(NewTrail());
            trails[trails.Count - 1].a = cursor;
        }
        if (!dragging) return;
        trails[trails.Count - 1].b = cursor;
        if (!down) EndDrag();
    }

    void EndDrag()
    {
        dragging = false;
        var live = trails[trails.Count - 1];
        if ((cursor - dragStart).magnitude >= minStroke)
        {
            strokes.Add(Place(dragStart, cursor));
            drawLeft -= drawTime / Mathf.Max(1, maxCuts); // the last allowed cut ends the drawing
            live.done = true;
            live.doneAt = Time.unscaledTime;
        }
        else { DestroyTrail(live); trails.RemoveAt(trails.Count - 1); } // a click, not a cut
    }

    // fixed in the world now, from this view (the camera moves with the dash)
    Stroke Place(Vector2 a, Vector2 b)
    {
        var s = new Stroke { a = a, b = b };
        if (cam == null) return s;
        float dist = Mathf.Max(0.5f, Vector3.Dot(centre - cam.transform.position, cam.transform.forward));
        s.wa = cam.ScreenToWorldPoint(new Vector3(a.x, a.y, dist));
        s.wb = cam.ScreenToWorldPoint(new Vector3(b.x, b.y, dist));
        s.eye = cam.transform.position;
        return s;
    }

    // nothing drawn: one flat cut, right to left across the chest
    void AddDefaultStroke()
    {
        Vector2 at = cam != null ? (Vector2)cam.WorldToScreenPoint(centre) : new Vector2(Screen.width, Screen.height) * 0.5f;
        strokes.Add(Place(at + Vector2.right * 100f, at - Vector2.right * 100f));
        var t = NewTrail();
        t.a = at + Vector2.right * 100f;
        t.b = at - Vector2.right * 100f;
        t.done = true;
        t.doneAt = Time.unscaledTime;
        trails.Add(t);
    }

    void StartSlash()
    {
        if (!dashed) // the first swing carries the player in to strike range
        {
            dashed = true;
            var body = target.GetComponent<CharacterController>();
            float reach = body != null ? body.radius * target.transform.lossyScale.x : 0.4f;
            Vector3 to = CCCombat.Flat(target.transform.position - transform.position);
            Vector3 dir = to.sqrMagnitude > 1e-4f ? to.normalized : transform.forward;
            Vector3 stand = target.transform.position - dir * (reach + player.Body.radius + strikeGap);
            stand.y = transform.position.y;
            player.BeginExecution(target.transform, stand, 1e6f);
        }
        var s = strokes[nextSlash++];
        Vector3 d = s.wb - s.wa;
        // the clip nearest the cut's direction as the player sees it: 0 right, 2 up, 4 left, 6 down
        float ang = Mathf.Atan2(Vector3.Dot(d, Vector3.up), Vector3.Dot(d, transform.right)) * Mathf.Rad2Deg;
        int k = ((Mathf.RoundToInt(ang / 45f) % 8) + 8) % 8;
        if (player.animator != null) player.animator.CrossFadeInFixedTime("BladeSlash" + k, 0.04f);
        CCSfx.Play(CCSfx.Id.ExecSwing);
        slashEnd = Time.time + SlashSeconds;
        SetPhase(Phase.Slash);
        if (orbit != null) orbit.Impact(d, 0.8f);
        StartCoroutine(Ghosts(2, 0.05f));
    }

    void StartFinale()
    {
        if (dragging) EndDrag();
        SetPhase(Phase.Finale);
        lastBlink = -1;
        if (player.animator != null) player.animator.CrossFadeInFixedTime("Sheath", 0.1f);
        CCSfx.Play(CCSfx.Id.Sheath, 1f, 1f, 0f); // its click lands about when the cuts burst
    }

    // every cut lands at once: the pieces are held through the chain, then fall apart; the camera goes back
    void Burst()
    {
        burstAt = Time.unscaledTime;
        CCSfx.Play(CCSfx.Id.HeavyHit, 1f, 0.85f, 0f);
        CCSfx.Play(CCSfx.Id.Kill);
        Vector3 sweep = transform.right, normal = Vector3.up;
        var cuts = new List<(Vector3 point, Vector3 normal, Vector3 eye)>();
        foreach (var s in strokes)
        {
            sweep = (s.wb - s.wa).normalized;
            Vector3 point = (s.wa + s.wb) * 0.5f;
            normal = Vector3.Cross(sweep, point - s.eye).normalized;
            cuts.Add((point, normal, s.eye));
        }
        float damage = damagePerCut * strokes.Count;
        if (target != null && target.Health > damage) // its health now, not its maximum: a worn-down tough enemy dies
        {
            // too tough to die of it: the lines are carved into it as glowing wounds, it takes the damage and is
            // thrown far back, stunned
            CCWound.Carve(target.gameObject, cuts, neon != null ? neon.shader : null, neon != null ? neon.mainTexture : null);
            Vector3 away = CCCombat.Flat(target.transform.position - transform.position);
            away = away.sqrMagnitude > 1e-4f ? away.normalized : transform.forward;
            target.TakeHit(damage, Vector3.zero);
            target.Stagger(away * survivorKnockback, survivorStun, survivorFriction);
        }
        else
        {
            if (target != null) target.enabled = false; // out of the fight
            if (whole != null) pieces.Add(whole);
            foreach (var (point, n, _) in cuts)
                foreach (var p in pieces.ToArray())
                    if (p != null && p.Slice(point, n, Vector3.zero, pieces)) pieces.Remove(p);
            // every line missed: the last one still goes through the body's middle
            if (whole != null && pieces.Contains(whole) && whole.Slice(centre, normal, Vector3.zero, pieces)) pieces.Remove(whole);
            ReleasePieces(sweep * cutPush);
        }
        target = null;

        BaseTimeScale = 1f;
        if (cutter != null) cutter.Freeze(lastHitStop);
        else Time.timeScale = 1f;
        if (orbit != null)
        {
            orbit.Impact(sweep, lastShake, 6f); // a slow decay: the burst rumbles
            orbit.Shoulder = orbit.FreezeLook = false;
        }
        if (cutter != null && cutter.clashMaterial != null)
            foreach (var s in strokes) StartCoroutine(Sparks(s));
        player.BeginExecution(transform, transform.position, 0.35f); // control back once the burst has played
    }

    // the burst along one line: sparks, flash and light (CCClashFX) popping from the line's middle out to both ends,
    // in the world where the line crossed the enemy, thrown along the line
    IEnumerator Sparks(Stroke s)
    {
        Vector3 d = (s.wb - s.wa).normalized, mid = (s.wa + s.wb) * 0.5f;
        for (int i = 0; i < sparksPerLine; i++)
        {
            int step = (i + 1) / 2, side = i % 2 == 0 ? 1 : -1; // 0, +1, -1, +2, -2 ...
            CCClashFX.Spawn(mid + d * (side * step * sparkSpacing), cutter.clashMaterial, d * side + Random.insideUnitSphere * 0.4f, NeonRed);
            if (i % 2 == 0) yield return new WaitForSecondsRealtime(0.03f);
        }
    }

    void ReleasePieces(Vector3 push)
    {
        foreach (var p in pieces) if (p != null && p != whole) p.Release(push);
        pieces.Clear();
    }

    void Abort()
    {
        End();
        player.BeginExecution(transform, transform.position, 0f);
        if (player.animator != null) player.animator.CrossFadeInFixedTime("Locomotion", 0.15f);
    }

    void End()
    {
        phase = Phase.None;
        CCMusic.Paused = false;
        BaseTimeScale = 1f;
        if (cutter == null || !cutter.Freezing) Time.timeScale = 1f;
        if (orbit != null) orbit.Shoulder = orbit.FreezeLook = false;
        if (player.animator != null) player.animator.updateMode = AnimatorUpdateMode.Normal;
        ClearTrails();
        Desaturate(0f);
        dragging = false;
    }

    // blade mode's grade, by amount 0..1: every hue but red drained of colour (a Hue vs Saturation curve, 0.5 =
    // unchanged), so the red neon lines, the sparks and the glowing cuts keep theirs (plain saturation would grey them)
    public void Desaturate(float amount)
    {
        if (amount == graded) return;
        graded = amount;
        if (grade == null)
        {
            if (amount <= 0f) return;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var curves = profile.Add<ColorCurves>(false);
            // red is hue 0 / 1: kept from 0.95 round to 0.05, the rest (keys 2, 3) follows amount
            hueSat = new TextureCurve(new[] { new Keyframe(0f, 0.5f), new Keyframe(0.05f, 0.5f), new Keyframe(0.12f, 0.5f),
                                              new Keyframe(0.88f, 0.5f), new Keyframe(0.95f, 0.5f) }, 0.5f, true, new Vector2(0f, 1f));
            curves.hueVsSat.Override(hueSat);
            grade = new GameObject("BladeModeGrade").AddComponent<Volume>();
            grade.isGlobal = true;
            grade.priority = 100f;
            grade.sharedProfile = profile;
        }
        float v = 0.5f * (1f - desaturate * amount);
        hueSat.MoveKey(2, new Keyframe(0.12f, v));
        hueSat.MoveKey(3, new Keyframe(0.88f, v));
        hueSat.SetDirty();
        grade.enabled = amount > 0f;
    }

    void OnDestroy()
    {
        if (grade != null) { Destroy(grade.sharedProfile); Destroy(grade.gameObject); }
        hueSat?.Release();
    }

    // ---- afterimages: the player's body baked as it is now, glowing, fading out where it stood

    IEnumerator Ghosts(int count, float every)
    {
        for (int i = 0; i < count && phase != Phase.None; i++)
        {
            StartCoroutine(Ghost());
            yield return new WaitForSecondsRealtime(every);
        }
    }

    IEnumerator Ghost()
    {
        var sh = Shader.Find("CyberCity/Glow");
        if (sh == null) yield break;
        var mat = new Material(sh);
        mat.SetFloat("_SoftFade", 0f);
        var parts = new List<GameObject>();
        var baked = new List<Mesh>();
        foreach (var r in GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
            Mesh mesh;
            Matrix4x4 place;
            if (r is SkinnedMeshRenderer smr)
            {
                mesh = new Mesh();
                smr.BakeMesh(mesh);
                baked.Add(mesh);
                place = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
            }
            else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null)
            {
                mesh = mf.sharedMesh;
                place = r.transform.localToWorldMatrix;
            }
            else continue;
            var go = new GameObject("Afterimage");
            go.transform.SetPositionAndRotation(place.GetPosition(), place.rotation);
            go.transform.localScale = place.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var mats = new Material[mesh.subMeshCount];
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            parts.Add(go);
        }
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / ghostLife)
        {
            mat.SetColor("_Color", ghostColor * (1f - t) * (1f - t));
            yield return null;
        }
        foreach (var go in parts) Destroy(go);
        foreach (var m in baked) Destroy(m);
        Destroy(mat);
    }

    // ---- the neon lines

    Trail NewTrail()
    {
        var t = new Trail();
        if (neon == null)
        {
            var sh = Shader.Find("CyberCity/Glow");
            if (sh == null) return t;
            // across the line (v): a bright tube fading out to the edges
            var tex = new Texture2D(1, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 32; y++)
            {
                float d = (y + 0.5f) / 16f - 1f;
                tex.SetPixel(0, y, new Color(1f, 1f, 1f, Mathf.Exp(-d * d * 4f)));
            }
            tex.Apply();
            neon = new Material(sh) { mainTexture = tex };
            neon.SetColor("_Color", Color.white * 4f); // HDR: the bloom turns it into neon
            neon.SetFloat("_SoftFade", 0f);
        }
        t.glow = NewLine("NeonGlow", 0);
        t.core = NewLine("NeonCore", 1);
        return t;
    }

    LineRenderer NewLine(string name, int order)
    {
        var lr = new GameObject(name).AddComponent<LineRenderer>();
        lr.sharedMaterial = neon;
        lr.useWorldSpace = true;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.numCapVertices = 4;
        lr.sortingOrder = order;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.positionCount = 0;
        return lr;
    }

    static void DestroyTrail(Trail t)
    {
        if (t.glow != null) Destroy(t.glow.gameObject);
        if (t.core != null) Destroy(t.core.gameObject);
    }

    void ClearTrails()
    {
        foreach (var t in trails) DestroyTrail(t);
        trails.Clear();
    }

    // the lines follow the view: re-placed every frame just in front of the camera. The one being drawn burns brighter,
    // released ones shoot out to the screen's edges, then pulse; in the finale they flash, then burst (widen and fade)
    void LateUpdate()
    {
        if (trails.Count == 0 || cam == null) return;
        float now = Time.unscaledTime;
        float px = 2f * TrailDepth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
        float k = 0.85f + 0.15f * Mathf.Sin(now * 18f), grow = 1f;
        if (phase == Phase.Finale)
        {
            if (burstAt < 0f) k = (int)((now - phaseStart) / 0.06f) % 2 == 0 ? 1.8f : 0.25f;
            else
            {
                float p = Mathf.Clamp01((now - burstAt) / burstTime);
                k = 2f * (1f - p) * (1f - p);
                grow = 1f + 5f * p;
            }
        }
        foreach (var t in trails)
        {
            if (t.glow == null) continue;
            Vector2 a = t.a, b = t.b;
            float tk = 1.25f;
            if (t.done)
            {
                float shot = Mathf.Clamp01((now - t.doneAt) / ShootTime);
                ToScreenEdges(t.a, t.b, out var ea, out var eb);
                a = Vector2.Lerp(t.a, ea, shot);
                b = Vector2.Lerp(t.b, eb, shot);
                tk = shot < 1f ? 1.6f : k; // a flash as it cuts across
            }
            Place(t.glow, a, b, NeonRed, GlowPixels * px * Mathf.Max(tk, 0.6f) * grow, tk, t.done);
            Place(t.core, a, b, NeonCore, CorePixels * px * Mathf.Max(tk, 0.6f) * grow, tk, t.done);
        }
    }

    // the line through a and b, cut by the screen's rectangle (a little past it, so it leaves the view)
    static void ToScreenEdges(Vector2 a, Vector2 b, out Vector2 ea, out Vector2 eb)
    {
        Vector2 d = (b - a).normalized, lo = new Vector2(-40f, -40f), hi = new Vector2(Screen.width + 40f, Screen.height + 40f);
        float t0 = float.NegativeInfinity, t1 = float.PositiveInfinity;
        for (int i = 0; i < 2; i++)
        {
            if (Mathf.Abs(d[i]) < 1e-5f) continue;
            float u = (lo[i] - a[i]) / d[i], v = (hi[i] - a[i]) / d[i];
            t0 = Mathf.Max(t0, Mathf.Min(u, v));
            t1 = Mathf.Min(t1, Mathf.Max(u, v));
        }
        ea = a + d * t0;
        eb = a + d * t1;
    }

    void Place(LineRenderer lr, Vector2 a, Vector2 b, Color col, float width, float k, bool tapered)
    {
        const int n = 17; // straight, but enough vertices for the taper to shape it (it is sampled per vertex)
        lr.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            Vector2 q = Vector2.Lerp(a, b, i / (n - 1f));
            lr.SetPosition(i, cam.ScreenToWorldPoint(new Vector3(q.x, q.y, TrailDepth)));
        }
        lr.widthMultiplier = width;
        lr.widthCurve = tapered ? Taper : AnimationCurve.Constant(0f, 1f, 1f);
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(col, 0f), new GradientColorKey(col, 1f) },
                  new[] { new GradientAlphaKey(Mathf.Min(1f, tapered ? k : 0.35f * k), 0f), new GradientAlphaKey(Mathf.Min(1f, k), 1f) });
        lr.colorGradient = g;
    }

    // the drawing cursor
    void OnGUI()
    {
        if ((phase != Phase.Draw && phase != Phase.Slash) || Event.current.type != EventType.Repaint) return;
        var white = new Color(1f, 0.9f, 0.92f, 0.95f);
        Line(cursor - Vector2.right * 10f, cursor + Vector2.right * 10f, 2f, white);
        Line(cursor - Vector2.up * 10f, cursor + Vector2.up * 10f, 2f, white);
    }

    // a, b: screen pixels, y up
    static void Line(Vector2 a, Vector2 b, float width, Color c)
    {
        a.y = Screen.height - a.y;
        b.y = Screen.height - b.y;
        Vector2 d = b - a;
        var m = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
        GUI.color = c;
        GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, d.magnitude, width), Texture2D.whiteTexture);
        GUI.matrix = m;
        GUI.color = Color.white;
    }
}
