using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// Player death (CCPlayerHealth calls Begin): the world slows down to a standstill (rain beads up and hangs, see
// CCRainFollow) while the view drains to blade mode's red-only grade and digital noise crackles round the screen's
// edges; then a red ERROR types in with a red restart button. Restart rewinds: the player, frozen in the pose they
// fell in, slides backwards along the way they actually came (a sparse trail of positions kept since the last
// checkpoint / respawn) back to the spawn point, sped up to fit a second or so, the heavy camera trailing behind,
// with mint rewind noise; then health and control come back.
// Sound: static (CCSfx Death) at the killing blow and again over the rewind, fading out with it; the music (CCMusic)
// pauses from the killing blow until the player is back.
[RequireComponent(typeof(CCPlayerHealth))]
public class CCDeathScreen : MonoBehaviour
{
    public Font font;
    [Tooltip("Real seconds from the killing blow to the ERROR screen: time slows to a stop, grade and noise fade in.")]
    public float errorDelay = 1.2f;
    [Tooltip("Rewind speed along the trail (m per real second); the trip is clamped to rewindTime (min, max) seconds.")]
    public float rewindSpeed = 25f;
    public Vector2 rewindTime = new Vector2(0.8f, 1.6f);
    [Tooltip("Real seconds between trail samples, and the least distance (m) the player must have moved for one.")]
    public float trailEvery = 0.2f, trailStep = 0.3f;
    [Tooltip("Most trail samples kept (the oldest drop off); the rewind then cuts straight from the oldest to the spawn.")]
    public int trailMax = 400;

    static readonly Color ErrorRed = new Color(1f, 0.12f, 0.16f);

    CCPlayerHealth health;
    CCPlayerController controller;
    CCExecution execution;
    CCThirdPersonCamera orbit;
    CCStaggerPose pose;
    GameObject ui;
    Button restart;
    MenuNeonText errorLabel, restartLabel, rewindLabel;
    float amount;           // grade and edge noise, 0..1
    bool rewinding, restartPressed;
    float unlockAt, nextNoise, nextTrail;
    readonly List<(Vector3 pos, Quaternion rot)> trail = new List<(Vector3, Quaternion)>();
    CCPlayerRespawn respawn;
    CCCheckpoint trailCheckpoint;
    Animator animator;
    readonly Rect[] noise = new Rect[48]; // screen pixels, y down
    readonly Color[] noiseCol = new Color[48];
    static Material mat;

    public bool Active { get; private set; }

    void Awake()
    {
        health = GetComponent<CCPlayerHealth>();
        controller = GetComponent<CCPlayerController>();
        execution = GetComponent<CCExecution>();
        pose = GetComponentInChildren<CCStaggerPose>();
        orbit = FindAnyObjectByType<CCThirdPersonCamera>();
        respawn = GetComponent<CCPlayerRespawn>();
        animator = controller.animator;
    }

    public void Begin()
    {
        if (!Active) StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        Active = true;
        restartPressed = false;
        CCMusic.Paused = true;
        CCSfx.Play(CCSfx.Id.Death, 1f, 1f, 0f);
        float t0 = Time.unscaledTime;
        while (Time.unscaledTime - t0 < errorDelay)
        {
            float t = (Time.unscaledTime - t0) / errorDelay;
            SetAmount(t);
            SetTimeScale((1f - t) * (1f - t)); // eases down, then holds still
            yield return null;
        }
        SetAmount(1f);
        SetTimeScale(0f);

        ShowError();
        while (!restartPressed) yield return null;

        // rewind: the error goes, the player is hauled back to the spawn point
        errorLabel.gameObject.SetActive(false);
        restartLabel.gameObject.SetActive(false);
        rewindLabel.gameObject.SetActive(true);
        if (orbit != null && orbit.lockCursor) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        rewinding = true;
        SetTimeScale(1f);
        var (to, toRot) = health.SpawnPose();
        // the way back: where the player is now, the trail newest to oldest, then the spawn point
        var path = new List<(Vector3 pos, Quaternion rot)> { (transform.position, transform.rotation) };
        for (int i = trail.Count - 1; i >= 0; i--) path.Add(trail[i]);
        path.Add((to, toRot));
        var along = new float[path.Count]; // distance from the start of the path to each point
        for (int i = 1; i < path.Count; i++) along[i] = along[i - 1] + Vector3.Distance(path[i - 1].pos, path[i].pos);
        float length = along[path.Count - 1];
        float duration = Mathf.Clamp(length / rewindSpeed, rewindTime.x, rewindTime.y);
        if (animator != null) animator.speed = 0f; // frozen in the fall: a tape running backwards
        var hiss = CCSfx.Play(CCSfx.Id.Death, 1f, 1f, 0f);
        var hissClip = hiss != null ? hiss.clip : null;
        float hissVolume = hiss != null ? hiss.volume : 0f;
        t0 = Time.unscaledTime;
        int seg = 1;
        for (float t = 0f; t < 1f; t = (Time.unscaledTime - t0) / duration)
        {
            float d = Mathf.SmoothStep(0f, 1f, t) * length;
            while (seg < path.Count - 1 && along[seg] < d) seg++;
            float k = along[seg] > along[seg - 1] ? Mathf.InverseLerp(along[seg - 1], along[seg], d) : 1f;
            // keeps facing the way it originally walked, so it slides backwards
            controller.Teleport(Vector3.Lerp(path[seg - 1].pos, path[seg].pos, k), Quaternion.Slerp(path[seg - 1].rot, path[seg].rot, k));
            float fade = t < 0.7f ? 1f : (1f - t) / 0.3f;
            SetAmount(fade); // colour comes back over the last stretch
            if (hiss != null && hiss.clip == hissClip) hiss.volume = hissVolume * fade; // the static fades with it
            yield return null;
        }
        if (hiss != null && hiss.clip == hissClip) hiss.Stop();
        if (animator != null) animator.speed = 1f;
        trail.Clear();
        controller.Teleport(to, toRot);
        health.Revive();
        controller.Stagger(Vector3.zero, 0f); // ends the death stun
        if (pose != null) pose.Stop();
        SetAmount(0f);
        rewinding = false;
        ui.SetActive(false);
        if (orbit != null) orbit.FreezeLook = false;
        CCMusic.Paused = false;
        Active = false;
    }

    // set every frame, and as the pace hitstops return to (CCKatanaCutter.EndStop), so the killing blow's hitstop
    // ending doesn't snap time back to full speed
    static void SetTimeScale(float scale)
    {
        CCExecution.BaseTimeScale = scale;
        Time.timeScale = scale;
    }

    void SetAmount(float a)
    {
        amount = Mathf.Clamp01(a);
        if (execution != null) execution.Desaturate(amount);
    }

    void ShowError()
    {
        if (ui == null) BuildUI();
        ui.SetActive(true);
        rewindLabel.gameObject.SetActive(false);
        errorLabel.gameObject.SetActive(true);
        restartLabel.gameObject.SetActive(true);
        restartLabel.Restart(errorLabel.EndTime + 0.2f); // after ERROR has typed in
        restart.interactable = false;                    // no hover / click while it types in
        unlockAt = Time.unscaledTime + restartLabel.EndTime;
        if (orbit != null) orbit.FreezeLook = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void BuildUI()
    {
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        ui = new GameObject("DeathScreen", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = ui.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = ui.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        if (EventSystem.current == null) new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

        errorLabel = MenuNeonText.Create(ui.transform, "Error", "ERROR", 200, new Vector2(140f, 90f), font, ErrorRed, false);
        errorLabel.charInterval = 0.08f;
        restartLabel = MenuNeonText.Create(ui.transform, "Restart", "재시작", 60, new Vector2(150f, -80f), font, ErrorRed, true);
        restart = restartLabel.gameObject.AddComponent<Button>();
        restart.transition = Selectable.Transition.None; // MenuNeonText draws the hover state
        restart.targetGraphic = restartLabel.text;
        restart.onClick.AddListener(() => restartPressed = true);
        rewindLabel = MenuNeonText.Create(ui.transform, "Rewind", "◀◀ REWIND", 70, new Vector2(140f, 90f), font, MenuNeonText.Mint, false);
        rewindLabel.charInterval = 0.03f;
    }

    // a sparse trail of where the player has been since the last checkpoint / respawn (the rewind's way back)
    void RecordTrail()
    {
        var cp = respawn != null ? respawn.current : null;
        if (cp != trailCheckpoint) { trailCheckpoint = cp; trail.Clear(); } // new checkpoint: the way back starts there
        if (Time.unscaledTime < nextTrail) return;
        nextTrail = Time.unscaledTime + trailEvery;
        Vector3 p = transform.position;
        if (trail.Count > 0)
        {
            float d = Vector3.Distance(trail[trail.Count - 1].pos, p);
            if (d < trailStep) return;          // standing still: no pauses in the rewind
            if (d > 8f) trail.Clear();           // teleported (fell into the abyss and came back): the old way is gone
        }
        trail.Add((p, transform.rotation));
        if (trail.Count > trailMax) trail.RemoveAt(0);
    }

    void Update()
    {
        if (!Active) RecordTrail();
        if (unlockAt > 0f && Time.unscaledTime >= unlockAt)
        {
            unlockAt = 0f;
            restart.interactable = true;
            EventSystem.current?.SetSelectedGameObject(restart.gameObject); // Enter / gamepad submit works too
        }
        if (amount > 0f && Time.unscaledTime >= nextNoise) RollNoise();
    }

    // blocks and bars hugging the screen's edges (red and white; mint and white while rewinding), re-rolled every
    // few frames; while rewinding a few faint tear lines also cross the whole screen
    void RollNoise()
    {
        nextNoise = Time.unscaledTime + Random.Range(0.04f, 0.08f);
        float W = Screen.width, H = Screen.height, u = H / 1080f, edge = H * 0.12f;
        Color hot = rewinding ? MenuNeonText.Mint : ErrorRed;
        for (int i = 0; i < noise.Length; i++)
        {
            if (Random.value > 0.3f + 0.5f * amount) { noise[i] = Rect.zero; continue; }
            if (rewinding && i < 6) // tear lines
            {
                noise[i] = new Rect(0f, Random.value * H, W, Random.Range(1f, 4f) * u);
                noiseCol[i] = new Color(1f, 1f, 1f, Random.Range(0.12f, 0.3f));
                continue;
            }
            bool bar = Random.value < 0.35f;
            float w = (bar ? Random.Range(60f, 320f) : Random.Range(8f, 60f)) * u, h = (bar ? Random.Range(2f, 5f) : Random.Range(3f, 18f)) * u;
            float depth = Random.value * Random.value * edge; // crowded at the very edge, thinning inward
            float x, y;
            switch (Random.Range(0, 4))
            {
                case 0: x = depth - w * 0.5f; y = Random.value * H; break;         // left
                case 1: x = W - depth - w * 0.5f; y = Random.value * H; break;     // right
                case 2: x = Random.value * W - w * 0.5f; y = depth; break;         // top
                default: x = Random.value * W - w * 0.5f; y = H - depth - h; break; // bottom
            }
            noise[i] = new Rect(x, y, w, h);
            noiseCol[i] = Random.value < 0.6f ? new Color(hot.r, hot.g, hot.b, MenuNeonText.NoiseAlpha) : new Color(1f, 1f, 1f, MenuNeonText.NoiseAlpha);
        }
    }

    void OnGUI()
    {
        if (amount <= 0f || Event.current.type != EventType.Repaint) return;
        if (mat == null)
        {
            mat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            mat.SetFloat("_ZTest", 8f); // always on top
        }
        mat.SetPass(0);
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, Screen.width, Screen.height, 0f); // y down, like GUI
        GL.Begin(GL.QUADS);

        // a faint, narrow glow along every edge (the noise does the talking)
        float W = Screen.width, H = Screen.height, e = H * 0.1f;
        Color hot = rewinding ? MenuNeonText.Mint : ErrorRed;
        Color c = new Color(hot.r, hot.g, hot.b, 0.12f * amount), clear = new Color(hot.r, hot.g, hot.b, 0f);
        Quad(0f, 0f, e, H, c, clear, clear, c);         // left
        Quad(W - e, 0f, e, H, clear, c, c, clear);      // right
        Quad(0f, 0f, W, e, c, c, clear, clear);         // top
        Quad(0f, H - e, W, e, clear, clear, c, c);      // bottom

        for (int i = 0; i < noise.Length; i++)
        {
            var r = noise[i];
            if (r.width <= 0f) continue;
            var col = noiseCol[i];
            col.a *= amount;
            Quad(r.x, r.y, r.width, r.height, col, col, col, col);
        }
        GL.End();
        GL.PopMatrix();
    }

    // corners: top-left, top-right, bottom-right, bottom-left
    static void Quad(float x, float y, float w, float h, Color tl, Color tr, Color br, Color bl)
    {
        GL.Color(tl); GL.Vertex3(x, y, 0f);
        GL.Color(tr); GL.Vertex3(x + w, y, 0f);
        GL.Color(br); GL.Vertex3(x + w, y + h, 0f);
        GL.Color(bl); GL.Vertex3(x, y + h, 0f);
    }

    void OnDestroy()
    {
        if (ui != null) Destroy(ui);
        if (Active) CCMusic.Paused = false; // gone mid-death (scene change): don't leave the music held
    }
}
