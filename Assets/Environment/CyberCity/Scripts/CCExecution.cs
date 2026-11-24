using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// On the player: the perfect guard and the blade-mode execution.
// A blow blocked within perfectWindow (real seconds) of raising the guard (CCKatanaCutter) leaves the attacker wide open:
// it is stunned, the player drops into the blade-mode stance ("BladeReady") and time slows to slowScale for drawTime
// real seconds. Meanwhile the camera moves in over the player's right shoulder onto the enemy and the mouse draws
// cuts: each left-button drag is one stroke, left on screen as a red neon trail (a glowing LineRenderer just in front of
// the camera, so the bloom catches it), as many as fit in the time. When the slow motion ends the player dashes in and performs the strokes
// in order, fast ("BladeSlash0-7", the clip nearest each stroke's direction): each cuts the enemy along the plane the
// stroke draws through the view, and the pieces hang in place until the last cut drops them. No stroke drawn: one
// horizontal cut. Missing the window just leaves the enemy stunned.
[RequireComponent(typeof(CCPlayerController))]
[DefaultExecutionOrder(1200)] // LateUpdate after the camera's, so the trails sit on the frame's view
public class CCExecution : MonoBehaviour
{
    // the pace hitstops return to (1, or slowScale while drawing): CCKatanaCutter.EndStop
    public static float BaseTimeScale = 1f;

    [Tooltip("Real seconds after raising the guard in which a block counts as perfect.")]
    public float perfectWindow = 0.2f;
    [Tooltip("Time scale while the cuts are drawn.")]
    public float slowScale = 0.25f;
    [Tooltip("Real seconds of slow motion to draw the cuts in.")]
    public float drawTime = 2f;
    [Tooltip("Game seconds the attacker stays stunned around the execution.")]
    public float openStun = 2f;
    [Tooltip("Gap (m) between the player's and the target's capsules when the cuts start.")]
    public float strikeGap = 0.6f;
    [Tooltip("Game seconds the dash to the target takes before the first cut.")]
    public float dashTime = 0.12f;
    [Tooltip("Shortest drag (pixels) that counts as a stroke.")]
    public float minStroke = 40f;
    public float cutPush = 4f;
    public float cutHitStop = 0.05f, lastHitStop = 0.22f;
    public float cutShake = 1.6f, lastShake = 3.2f;

    // BladeSlash clips: 8 keys (7 frames long) at 30 fps played at 1.6x (CyberCityBuilder), blade straight ahead on key 4
    const float SlashSeconds = 7f / 30f / 1.6f, SlashImpact = 3f / 30f / 1.6f;

    // a, b: screen pixels as drawn; wa, wb, eye: placed in the world at the target's depth from the view it was drawn in
    struct Stroke { public Vector2 a, b; public Vector3 wa, wb, eye; }

    // a drawn trail on screen: its points (pixels) and its two neon lines (wide red glow, thin hot core)
    class Trail { public readonly List<Vector2> pts = new List<Vector2>(); public LineRenderer glow, core; public bool done; }
    static readonly Color NeonRed = new Color(1f, 0.06f, 0.12f), NeonCore = new Color(1f, 0.75f, 0.8f);
    const float TrailDepth = 0.4f, GlowPixels = 26f, CorePixels = 5f;

    CCPlayerController player;
    CCKatanaCutter cutter;
    CCThirdPersonCamera orbit;
    Camera cam;
    CCEnemyAI target;
    readonly List<Stroke> strokes = new List<Stroke>();
    readonly List<CCSliceable> pieces = new List<CCSliceable>();
    Vector2 cursor, dragStart;
    bool dragging, drawing, striking;
    float drawUntil, strikeStart;
    int nextSlash, nextCut;
    Vector3 standPoint, centre;
    CCSliceable whole; // the target's own body, until a cut lands
    readonly List<Trail> trails = new List<Trail>();
    Material neon;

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
        if (drawing) EndSlow();
        if (orbit != null) orbit.Shoulder = false;
        ReleasePieces(Vector3.zero);
    }

    // CCKatanaCutter: a blow was blocked as the guard went up
    public void OnPerfectGuard(CCEnemyAI attacker)
    {
        if (drawing || striking) return;
        target = attacker;
        attacker.Stagger(Vector3.zero, openStun);
        strokes.Clear();
        dragging = false;
        cursor = new Vector2(Screen.width, Screen.height) * 0.5f;
        drawUntil = Time.unscaledTime + drawTime;
        drawing = true;
        BaseTimeScale = slowScale;
        if (cutter == null || !cutter.Freezing) Time.timeScale = slowScale;
        if (orbit != null)
        {
            orbit.FreezeLook = orbit.Shoulder = true;
            orbit.ShoulderFocus = attacker.transform.position + Vector3.up * 1.2f;
            orbit.Impact(-transform.forward, 1.2f);
        }
        player.BeginExecution(attacker.transform, transform.position, 1e6f); // held in the stance until the cuts start
        if (player.animator != null) player.animator.CrossFadeInFixedTime("BladeReady", 0.05f);
    }

    void Update()
    {
        if (drawing)
        {
            if (cutter == null || !cutter.Freezing) Time.timeScale = slowScale;
            if (target == null || !target.isActiveAndEnabled) // killed meanwhile: back to normal
            {
                EndSlow();
                if (orbit != null) orbit.Shoulder = false;
                player.BeginExecution(transform, transform.position, 0f);
                if (player.animator != null) player.animator.CrossFadeInFixedTime("Locomotion", 0.15f);
                return;
            }
            if (orbit != null) orbit.ShoulderFocus = target.transform.position + Vector3.up * 1.2f;
            ReadStroke();
            if (Time.unscaledTime >= drawUntil) BeginStrike();
        }
        else if (striking) Strike();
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
        if (down && !dragging)
        {
            dragging = true;
            dragStart = cursor;
            trails.Add(NewTrail());
            trails[trails.Count - 1].pts.Add(cursor);
        }
        if (!dragging) return;
        var live = trails[trails.Count - 1];
        if ((cursor - live.pts[live.pts.Count - 1]).sqrMagnitude > 9f) live.pts.Add(cursor);
        if (!down) EndDrag();
    }

    void EndDrag()
    {
        dragging = false;
        var live = trails[trails.Count - 1];
        if ((cursor - dragStart).magnitude >= minStroke)
        {
            strokes.Add(new Stroke { a = dragStart, b = cursor });
            live.done = true;
        }
        else { DestroyTrail(live); trails.RemoveAt(trails.Count - 1); } // a click, not a cut
    }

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
        lr.numCornerVertices = 2;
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

    // the trails follow the view: re-placed every frame just in front of the camera, fading toward their start; the one
    // being drawn burns brighter, finished ones pulse
    void LateUpdate()
    {
        if (trails.Count == 0 || cam == null) return;
        float px = 2f * TrailDepth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
        float pulse = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 18f);
        foreach (var t in trails)
        {
            if (t.glow == null) continue;
            float k = t.done ? pulse : 1.25f;
            Place(t.glow, t.pts, NeonRed, GlowPixels * px * k, k);
            Place(t.core, t.pts, NeonCore, CorePixels * px * k, k);
        }
    }

    void Place(LineRenderer lr, List<Vector2> pts, Color col, float width, float k)
    {
        lr.positionCount = pts.Count;
        for (int i = 0; i < pts.Count; i++) lr.SetPosition(i, cam.ScreenToWorldPoint(new Vector3(pts[i].x, pts[i].y, TrailDepth)));
        lr.widthMultiplier = width;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(col, 0f), new GradientColorKey(col, 1f) },
                  new[] { new GradientAlphaKey(0.35f * k, 0f), new GradientAlphaKey(Mathf.Min(1f, k), 1f) });
        lr.colorGradient = g;
    }

    void BeginStrike()
    {
        if (dragging) EndDrag();
        EndSlow();
        if (strokes.Count == 0) // nothing drawn: one flat cut, right to left across the chest
        {
            Vector2 c = new Vector2(Screen.width, Screen.height) * 0.5f;
            Vector2 at = cam != null ? (Vector2)cam.WorldToScreenPoint(target.transform.position + Vector3.up * 1.1f) : c;
            strokes.Add(new Stroke { a = at + Vector2.right * 100f, b = at - Vector2.right * 100f });
        }
        var body = target.GetComponent<CharacterController>();
        float reach = body != null ? body.radius * target.transform.lossyScale.x : 0.4f;
        Vector3 to = CCCombat.Flat(target.transform.position - transform.position);
        Vector3 dir = to.sqrMagnitude > 1e-4f ? to.normalized : transform.forward;
        standPoint = target.transform.position - dir * (reach + player.Body.radius + strikeGap);
        standPoint.y = transform.position.y;
        float total = dashTime + SlashSeconds * strokes.Count;
        target.Stagger(Vector3.zero, total + openStun); // held in place until the last cut
        target.enabled = false; // out of the fight now; its body stays to be cut
        player.BeginExecution(target.transform, standPoint, total);
        centre = target.transform.position + Vector3.up * 1.1f;
        whole = target.GetComponent<CCSliceable>();
        if (cam != null) // fixed now: the camera moves with the dash
        {
            float dist = Mathf.Max(0.5f, Vector3.Dot(centre - cam.transform.position, cam.transform.forward));
            for (int i = 0; i < strokes.Count; i++)
            {
                var st = strokes[i];
                st.wa = cam.ScreenToWorldPoint(new Vector3(st.a.x, st.a.y, dist));
                st.wb = cam.ScreenToWorldPoint(new Vector3(st.b.x, st.b.y, dist));
                st.eye = cam.transform.position;
                strokes[i] = st;
            }
        }
        pieces.Clear();
        if (whole != null) pieces.Add(whole);
        nextSlash = nextCut = 0;
        strikeStart = Time.time + dashTime;
        striking = true;
        target = null;
    }

    // the clip nearest the stroke's direction as the player sees it: 0 right, 2 up, 4 left, 6 down
    void PlaySlash(int i)
    {
        if (player.animator == null || cam == null) return;
        Vector3 d = strokes[i].wb - strokes[i].wa;
        float ang = Mathf.Atan2(Vector3.Dot(d, Vector3.up), Vector3.Dot(d, transform.right)) * Mathf.Rad2Deg;
        int k = ((Mathf.RoundToInt(ang / 45f) % 8) + 8) % 8;
        player.animator.CrossFadeInFixedTime("BladeSlash" + k, i == 0 ? 0.06f : 0.03f);
    }

    // game time: each swing starts as the one before has passed, and cuts as its blade passes straight ahead
    void Strike()
    {
        float t = Time.time - strikeStart;
        if (nextSlash < strokes.Count && t >= SlashSeconds * nextSlash) PlaySlash(nextSlash++);
        if (nextCut >= strokes.Count || t < SlashSeconds * nextCut + SlashImpact) return;
        bool last = nextCut == strokes.Count - 1;
        Cut(strokes[nextCut++], last);
        if (last) striking = false;
    }

    // the stroke, seen from the camera, is a plane through the view: every piece of the target on it is cut
    void Cut(Stroke s, bool last)
    {
        if (cam == null) return;
        Vector3 sweep = (s.wb - s.wa).normalized;
        Vector3 point = (s.wa + s.wb) * 0.5f;
        Vector3 normal = Vector3.Cross(sweep, point - s.eye).normalized;
        foreach (var p in pieces.ToArray())
            if (p != null && p.Slice(point, normal, Vector3.zero, pieces)) pieces.Remove(p);
        // every stroke missed: the last one still goes through the body's middle
        if (last && whole != null && pieces.Contains(whole) && whole.Slice(centre, normal, Vector3.zero, pieces)) pieces.Remove(whole);

        if (last) { ReleasePieces(sweep * cutPush); if (orbit != null) orbit.Shoulder = false; }
        if (cutter != null) cutter.Freeze(last ? lastHitStop : cutHitStop);
        if (orbit != null) orbit.Impact(sweep, last ? lastShake : cutShake);
    }

    void ReleasePieces(Vector3 push)
    {
        foreach (var p in pieces) if (p != null && p != whole) p.Release(push);
        pieces.Clear();
    }

    void EndSlow()
    {
        drawing = false;
        BaseTimeScale = 1f;
        if (cutter == null || !cutter.Freezing) Time.timeScale = 1f;
        if (orbit != null) orbit.FreezeLook = false;
        ClearTrails();
    }

    // the drawing cursor, and the time left: a big neon gauge draining to its centre
    void OnGUI()
    {
        if (!drawing || Event.current.type != EventType.Repaint) return;
        var white = new Color(1f, 0.9f, 0.92f, 0.95f);
        Line(cursor - Vector2.right * 10f, cursor + Vector2.right * 10f, 2f, white);
        Line(cursor - Vector2.up * 10f, cursor + Vector2.up * 10f, 2f, white);

        float left = Mathf.Max(0f, drawUntil - Time.unscaledTime);
        float f = Mathf.Clamp01(left / drawTime);
        float w = Screen.width * 0.5f, h = Mathf.Max(14f, Screen.height * 0.02f);
        var bar = new Rect((Screen.width - w) * 0.5f, Screen.height * 0.92f - h, w, h);
        var red = new Color(1f, 0.08f, 0.15f);
        Box(new Rect(bar.x - 3f, bar.y - 3f, bar.width + 6f, bar.height + 6f), new Color(0f, 0f, 0f, 0.6f));
        var fill = new Rect(bar.center.x - w * f * 0.5f, bar.y, w * f, h);
        Box(new Rect(fill.x - 6f, fill.y - 6f, fill.width + 12f, fill.height + 12f), new Color(red.r, red.g, red.b, 0.25f)); // halo
        Box(fill, red);
        Box(new Rect(fill.x, fill.center.y - h * 0.15f, fill.width, h * 0.3f), new Color(1f, 0.7f, 0.75f)); // hot core
    }

    static void Box(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    // a: b: screen pixels, y up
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
