using System.Collections;
using UnityEngine;

// The player's health (maxHealth, 100 by default) and its bar in the top-left corner. Damage also knocks the player
// back and stuns them (CCPlayerController.Stagger). At 0 the player drops for a moment, then comes back at the last
// checkpoint (or where the level started) with full health.
// The bar glitches now and then like the main menu text (a pale afterimage to the lower right plus a few noise boxes),
// briefly and faintly; a hit always sets one off and also crackles red noise blocks over the screen while the red flash fades.
[RequireComponent(typeof(CCPlayerController))]
public class CCPlayerHealth : MonoBehaviour
{
    public float maxHealth = 100f;
    [Tooltip("Seconds between going down and coming back at the checkpoint.")]
    public float respawnDelay = 1.5f;
    [Tooltip("Size of the health bar (1 = 320 px wide at 1080p).")]
    public float hudScale = 1.6f;

    public float Current { get; private set; }
    public bool Dead => Current <= 0f;

    CCPlayerController controller;
    CCPlayerRespawn respawn;
    Vector3 startPos;
    Quaternion startRot;
    float trail, flash, hurt; // the bar's lagging "lost" part, the bar's hit flash, the red screen flash
    float glitchUntil, nextGlitch = 2f, nextJitter;
    bool ghostOn;
    Vector2 ghostOff;
    readonly Rect[] noise = new Rect[5];
    readonly Color[] noiseCol = new Color[5];
    readonly Rect[] redNoise = new Rect[16]; // x, y in screen fractions; size in layout units
    readonly bool[] redPale = new bool[16];
    float nextRed;

    void Awake()
    {
        controller = GetComponent<CCPlayerController>();
        respawn = GetComponent<CCPlayerRespawn>();
        Current = trail = maxHealth;
        startPos = transform.position;
        startRot = transform.rotation;
    }

    // amount of health lost; push (m/s, horizontal) and stun (s) as CCPlayerController.Stagger
    public void Damage(float amount, Vector3 push, float stun)
    {
        if (Dead || controller.Executing) return; // blade mode / execution: untouchable (rune blasts included)
        Current = Mathf.Max(0f, Current - amount);
        flash = hurt = 1f;
        glitchUntil = Time.unscaledTime + 0.3f;
        nextJitter = 0f;
        controller.Stagger(push, Dead ? respawnDelay : stun);
        if (Dead) StartCoroutine(Respawn());
    }

    IEnumerator Respawn()
    {
        yield return new WaitForSeconds(respawnDelay);
        var cp = respawn != null ? respawn.current : null;
        if (cp != null) controller.Teleport(cp.transform.position, cp.transform.rotation);
        else controller.Teleport(startPos, startRot);
        Current = trail = maxHealth;
        controller.GainStamina(controller.maxStamina);
    }

    void Update()
    {
        trail = Mathf.MoveTowards(trail, Current, (trail - Current > 0f ? 40f : 1000f) * Time.unscaledDeltaTime);
        flash = Mathf.MoveTowards(flash, 0f, 4f * Time.unscaledDeltaTime);
        hurt = Mathf.MoveTowards(hurt, 0f, 2.2f * Time.unscaledDeltaTime); // ~0.45 s, real time so it plays through the hitstop
        UpdateGlitch();
    }

    void RollRedNoise(float now)
    {
        nextRed = now + Random.Range(0.03f, 0.06f);
        for (int i = 0; i < redNoise.Length; i++)
        {
            if (Random.value > 0.35f + 0.5f * hurt) { redNoise[i] = Rect.zero; continue; } // thins out as the hit fades
            bool bar = Random.value < 0.3f; // some long thin scan bars among the blocks
            redNoise[i] = new Rect(Random.value, Random.value,
                bar ? Random.Range(80f, 380f) : Random.Range(6f, 36f), bar ? Random.Range(1.5f, 4f) : Random.Range(3f, 14f));
            redPale[i] = Random.value < 0.25f;
        }
    }

    void UpdateGlitch()
    {
        float now = Time.unscaledTime;
        if (now >= glitchUntil && now >= nextGlitch)
        {
            glitchUntil = now + Random.Range(0.1f, 0.22f);
            nextGlitch = glitchUntil + Random.Range(2.5f, 6f);
            nextJitter = 0f;
        }
        if (hurt > 0f && now >= nextRed) RollRedNoise(now);
        if (now >= glitchUntil || now < nextJitter) return;
        nextJitter = now + Random.Range(0.03f, 0.06f); // re-roll every few frames: the crackle
        ghostOn = Random.value < 0.8f;
        ghostOff = new Vector2(Random.Range(2f, 6f), Random.Range(1.5f, 4f));
        var cyan = new Color(0.25f, 0.85f, 1f, 0.5f);
        var white = new Color(1f, 1f, 1f, 0.45f);
        for (int i = 0; i < noise.Length; i++)
        {
            noise[i] = Random.value < 0.55f
                ? new Rect(HudX + Random.Range(-8f, HudW + 16f), HudY + Random.Range(-6f, HudH + 6f), Random.Range(3f, 12f), Random.Range(1.5f, 4f))
                : Rect.zero;
            noiseCol[i] = Random.value < 0.5f ? cyan : white;
        }
    }

    void OnGUI()
    {
        if (Event.current.type == EventType.Repaint) DrawHud();
    }

    void DrawHud()
    {
        if (hudMat == null)
        {
            hudMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            hudMat.SetFloat("_Cull", 0f);  // both windings
            hudMat.SetFloat("_ZTest", 8f); // always on top
        }
        hudMat.SetPass(0);
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, Screen.width, Screen.height, 0f); // y down, like GUI
        s = Screen.height / 1080f * hudScale;                     // laid out for 1080p, scales with the screen

        // hit: the screen's edges flash red and fade toward the centre
        if (hurt > 0f)
        {
            float W = Screen.width / s, H = Screen.height / s, e = H * 0.28f;
            var red = new Color(1f, 0.05f, 0.08f, 0.6f * hurt);
            var clear = new Color(1f, 0.05f, 0.08f, 0f);
            var tint = new Color(1f, 0.05f, 0.08f, 0.12f * hurt);
            Quad(0f, 0f, W, H, 0f, tint, tint);                           // whole view, faint
            Quad(0f, 0f, e, H, 0f, red, clear);                           // left
            Quad(W - e, 0f, e, H, 0f, clear, red);                        // right
            Band(0f, W, 0f, e, red, clear);                               // top
            Band(0f, W, H - e, H, clear, red);                            // bottom
            for (int i = 0; i < redNoise.Length; i++)
            {
                var r = redNoise[i];
                if (r.width <= 0f) continue;
                var c = redPale[i] ? new Color(1f, 0.75f, 0.78f, 0.45f * hurt) : new Color(1f, 0.08f, 0.12f, 0.7f * hurt);
                Quad(r.x * W - r.width * 0.5f, r.y * H, r.width, r.height, 0f, c, c);
            }
        }

        // frame: slanted dark band with a thin cyan rim
        const float bx = HudX, by = HudY, bw = HudW, bh = HudH;
        var frame = new Color(0.02f, 0.03f, 0.06f, 0.7f);
        Quad(bx, by, bw, bh, Slant, frame, frame);
        Outline(bx, by, bw, bh, 1.5f, new Color(0.25f, 0.85f, 1f, 0.7f));

        // health (cyan, blue at the left), with the just-lost part trailing behind in pale pink
        const float hy = by + 4f, hw = bw - 22f, hh = 9f;
        float hx = RowX(bx, by + bh, bw, hw, hy + hh);
        Quad(hx, hy, hw, hh, Slant, new Color(0.08f, 0.1f, 0.16f, 0.8f), new Color(0.08f, 0.1f, 0.16f, 0.8f));
        Quad(hx, hy, hw * trail / maxHealth, hh, Slant, new Color(1f, 0.85f, 0.9f, 0.85f), new Color(1f, 0.85f, 0.9f, 0.85f));
        float hp = Current / maxHealth;
        var left = Color.Lerp(new Color(0.1f, 0.45f, 1f), Color.white, flash);
        var right = Color.Lerp(new Color(0.2f, 0.95f, 1f), Color.white, flash);
        Quad(hx, hy, hw * hp, hh, Slant, left, Color.Lerp(left, right, hp));

        // stamina strip (purple) under it, on a dark track
        const float py = hy + hh + 3f, ph = 5f;
        float sx = RowX(bx, by + bh, bw, hw, py + ph), st = controller.Stamina / controller.maxStamina;
        Quad(sx, py, hw, ph, Slant, new Color(0.08f, 0.1f, 0.16f, 0.8f), new Color(0.08f, 0.1f, 0.16f, 0.8f));
        var purpleL = new Color(0.55f, 0.35f, 0.95f, 0.9f);
        Quad(sx, py, hw * st, ph, Slant, purpleL, Color.Lerp(purpleL, new Color(0.78f, 0.55f, 1f, 0.9f), st));

        if (Time.unscaledTime < glitchUntil)
        {
            if (ghostOn)
            {
                var ghost = new Color(1f, 1f, 1f, 0.28f);
                Quad(hx + ghostOff.x, hy + ghostOff.y, hw * hp, hh, Slant, ghost, ghost);
                Quad(sx + ghostOff.x, py + ghostOff.y, hw * st, ph, Slant, ghost, ghost);
            }
            for (int i = 0; i < noise.Length; i++)
                if (noise[i].width > 0f) Quad(noise[i].x, noise[i].y, noise[i].width, noise[i].height, 0f, noiseCol[i], noiseCol[i]);
        }

        GL.PopMatrix();
    }

    const float HudX = 28f, HudY = 30f, HudW = 320f, HudH = 26f; // bar frame, 1080p layout units
    const float Slant = 0.6f; // horizontal shift of a bar's top edge per pixel of height: the "/" cut at both ends

    // left x of a w-wide bar whose bottom is at rowBottom, centred inside a slanted frame (left x fx, bottom fBottom, width fw)
    static float RowX(float fx, float fBottom, float fw, float w, float rowBottom) => fx + (fBottom - rowBottom) * Slant + (fw - w) * 0.5f;
    static Material hudMat;
    float s;

    // slanted box: top edge shifted right by h * Slant (slant 0 = rectangle); colours run left to right
    void Quad(float x, float y, float w, float h, float slant, Color l, Color r)
    {
        if (w <= 0f) return;
        float k = h * slant;
        Fill(new Vector2(x, y + h), new Vector2(x + k, y), new Vector2(x + w + k, y), new Vector2(x + w, y + h), l, l, r, r);
    }

    // convex quad (layout units, in order around it) with a ~1 px soft rim, so its slanted edges are smooth, not stair-stepped
    void Fill(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
    {
        var p = new[] { a * s, b * s, c * s, d * s };
        var col = new[] { ca, cb, cc, cd };
        Vector2 mid = (p[0] + p[1] + p[2] + p[3]) * 0.25f;
        const float Feather = 1.2f; // screen pixels
        var outer = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            Vector2 n0 = Normal(p[(i + 3) % 4], p[i], mid), n1 = Normal(p[i], p[(i + 1) % 4], mid);
            Vector2 m = (n0 + n1).normalized;
            outer[i] = p[i] + m * (Feather / Mathf.Max(0.3f, Vector2.Dot(m, n1))); // mitred, so the rim keeps its width
        }
        GL.Begin(GL.QUADS);
        for (int i = 0; i < 4; i++) { GL.Color(col[i]); GL.Vertex3(p[i].x, p[i].y, 0f); }
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            Color ci = col[i], cj = col[j];
            GL.Color(ci); GL.Vertex3(p[i].x, p[i].y, 0f);
            GL.Color(cj); GL.Vertex3(p[j].x, p[j].y, 0f);
            cj.a = 0f; GL.Color(cj); GL.Vertex3(outer[j].x, outer[j].y, 0f);
            ci.a = 0f; GL.Color(ci); GL.Vertex3(outer[i].x, outer[i].y, 0f);
        }
        GL.End();
    }

    // unit normal of edge a-b pointing away from `inside`
    static Vector2 Normal(Vector2 a, Vector2 b, Vector2 inside)
    {
        Vector2 d = (b - a).normalized, n = new Vector2(d.y, -d.x);
        return Vector2.Dot(n, a - inside) < 0f ? -n : n;
    }

    // horizontal band from y0 (colour a) to y1 (colour b)
    void Band(float x0, float x1, float y0, float y1, Color a, Color b)
    {
        GL.Begin(GL.QUADS);
        GL.Color(a); GL.Vertex3(x0 * s, y0 * s, 0f); GL.Vertex3(x1 * s, y0 * s, 0f);
        GL.Color(b); GL.Vertex3(x1 * s, y1 * s, 0f); GL.Vertex3(x0 * s, y1 * s, 0f);
        GL.End();
    }

    // rim of a slanted box: each side a thin smooth strip of width t
    void Outline(float x, float y, float w, float h, float t, Color c)
    {
        float k = h * Slant;
        var p = new[] { new Vector2(x, y + h), new Vector2(x + k, y), new Vector2(x + w + k, y), new Vector2(x + w, y + h) };
        for (int i = 0; i < 4; i++)
        {
            Vector2 a = p[i], b = p[(i + 1) % 4], n = new Vector2(b.y - a.y, a.x - b.x).normalized * (t * 0.5f);
            Fill(a - n, b - n, b + n, a + n, c, c, c, c);
        }
    }
}
