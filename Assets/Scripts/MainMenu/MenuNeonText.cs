using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Neon menu label: types in left to right (each letter flashes white, then cools to its neon colour, mint by default),
// each new letter crackles with an afterimage and noise boxes as it appears; afterwards it glitches at random:
// one letter flashes white, leaves a jittering afterimage to its lower right and sprays small mint/white noise boxes.
// Hovering (only while its Button is interactable) slides the label right, grows it and turns it white.
public class MenuNeonText : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public static readonly Color Mint = new Color(0.25f, 1f, 0.92f);
    public const float Alpha = 180f / 255f; // holographic: text lets the city show through a little
    public const float NoiseAlpha = 100f / 255f; // every glitch noise box / bar (menu, HUD, hit, death screen)

    public Color neon = Mint;
    public Text text;
    public Text ghost;               // afterimage of the glitching letter, drawn behind the label
    public bool hoverable = true;
    public float startDelay;
    public float charInterval = 0.06f;
    public float coolTime = 0.4f;    // white -> mint per letter
    public float hoverShift = 22f;
    public float hoverScale = 1.15f;
    public int noiseBoxes = 8;
    public float[] letterScales = { };  // optional per-letter size multipliers (title); missing entries are 1

    string label;
    float t0;
    bool pointerInside;
    Button button;
    float hover;                     // 0..1 eased hover amount
    Vector2 basePos;
    int glitchChar = -1;
    float glitchUntil, nextGlitch, nextJitter, charX, charW;
    Image[] boxes;
    readonly StringBuilder sb = new StringBuilder();

    public float EndTime => startDelay + label.Length * charInterval + coolTime;
    float Px => text.fontSize / 54f; // glitch sizes are tuned for the 54 px buttons
    float GlitchScale => Mathf.Max(Px, 1.8f); // floor keeps the small button glitch loud

    void Awake()
    {
        label = text.text;
        button = GetComponent<Button>();
        basePos = ((RectTransform)transform).anchoredPosition;
        boxes = new Image[noiseBoxes];
        for (int i = 0; i < boxes.Length; i++)
        {
            var go = new GameObject("Noise", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(transform, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 0.5f);
            boxes[i] = go.AddComponent<Image>();
            boxes[i].raycastTarget = false;
            go.SetActive(false);
        }
    }

    void OnEnable() => Restart(startDelay);

    // A left-anchored label: afterimage Text first (drawn behind), then the neon Text with a soft outline glow.
    // Returned inactive (Awake needs text/ghost set first): activate it, or its parent, when ready.
    public static MenuNeonText Create(Transform parent, string name, string s, int size, Vector2 pos, Font font, Color neon, bool hoverable)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.SetActive(false);
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(1000f, size * 1.4f);

        var ghost = MakeText(rt, "Ghost", "", size, Color.white, font);
        ghost.raycastTarget = false;
        var main = MakeText(rt, "Text", s, size, neon, font);
        var glow = main.gameObject.AddComponent<Outline>();
        glow.effectColor = new Color(neon.r, neon.g, neon.b, 0.35f);
        glow.effectDistance = new Vector2(2f, -2f);

        var label = go.AddComponent<MenuNeonText>();
        label.text = main;
        label.ghost = ghost;
        label.neon = neon;
        label.hoverable = hoverable;
        return label;
    }

    static Text MakeText(RectTransform parent, string name, string s, int size, Color color, Font font)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var t = go.AddComponent<Text>();
        t.font = font;
        t.fontSize = size;
        t.text = s;
        t.color = color;
        t.alignment = TextAnchor.MiddleLeft;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.supportRichText = true;
        return t;
    }

    public void Restart(float delay)
    {
        startDelay = delay;
        t0 = Time.unscaledTime;
        hover = 0f;
        EndGlitch(t0 + delay);
    }

    public void SetLabel(string s) { label = s; EndGlitch(Time.unscaledTime); Refresh(); }

    public void OnPointerEnter(PointerEventData e) => pointerInside = true;
    public void OnPointerExit(PointerEventData e) => pointerInside = false;

    void Update()
    {
        bool hovered = hoverable && pointerInside && (button == null || button.interactable);
        hover = Mathf.MoveTowards(hover, hovered ? 1f : 0f, Time.unscaledDeltaTime * 8f);
        float k = hover * hover * (3f - 2f * hover);
        var rt = (RectTransform)transform;
        rt.anchoredPosition = basePos + new Vector2(hoverShift * k, 0f);
        rt.localScale = Vector3.one * Mathf.Lerp(1f, hoverScale, k);
        Glitch();
        Refresh();
    }

    void Refresh()
    {
        float age = Time.unscaledTime - t0 - startDelay;
        sb.Clear();
        for (int i = 0; i < label.Length; i++)
        {
            float a = age - i * charInterval;
            Color c = a < 0f ? Color.clear : Color.Lerp(Color.white, neon, a / coolTime);
            c = Color.Lerp(c, Color.white, a < 0f ? 0f : hover);
            if (i == glitchChar) c = Color.white;
            Tag(c, i);
        }
        text.text = sb.ToString();
    }

    void Tag(Color c, int i)
    {
        c.a *= Alpha;
        sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGBA(c)).Append('>').Append(Sized(i)).Append("</color>");
    }

    string Sized(int i)
    {
        float k = i < letterScales.Length ? letterScales[i] : 1f;
        return k == 1f ? label[i].ToString() : $"<size={Mathf.RoundToInt(text.fontSize * k)}>{label[i]}</size>";
    }

    void Glitch()
    {
        float now = Time.unscaledTime;
        float age = now - t0 - startDelay;
        if (age < 0f || label.Length == 0) return;

        int typing = Mathf.FloorToInt(age / charInterval);
        if (typing < label.Length) // intro: crackle on the letter that just appeared
        {
            if (typing != glitchChar) { glitchChar = typing; Measure(); nextJitter = 0f; }
            Jitter(now);
            return;
        }
        if (now < t0 + EndTime)
        {
            if (glitchChar >= 0) EndGlitch(t0 + EndTime);
            return;
        }

        if (glitchChar < 0)
        {
            if (now < nextGlitch) return;
            glitchChar = Random.Range(0, label.Length);
            if (char.IsWhiteSpace(label[glitchChar])) { glitchChar = -1; return; }
            glitchUntil = now + Random.Range(0.12f, 0.32f);
            nextJitter = 0f;
            Measure();
        }
        if (now >= glitchUntil)
        {
            // sometimes a quick second burst right after, like a bad signal
            EndGlitch(now + (Random.value < 0.25f ? Random.Range(0.05f, 0.2f) : Random.Range(0.5f, 2.5f)));
            return;
        }
        Jitter(now);
    }

    void Measure()
    {
        var settings = text.GetGenerationSettings(Vector2.zero);
        settings.richText = true; // letters may carry <size> tags
        var gen = text.cachedTextGeneratorForLayout;
        charX = gen.GetPreferredWidth(Prefix(glitchChar), settings) / text.pixelsPerUnit;
        charW = Mathf.Max(gen.GetPreferredWidth(Sized(glitchChar), settings) / text.pixelsPerUnit, text.fontSize * 0.5f);
    }

    string Prefix(int n)
    {
        var p = new StringBuilder();
        for (int i = 0; i < n; i++) p.Append(Sized(i));
        return p.ToString();
    }

    // re-roll the afterimage and noise boxes every few frames: the "치지직" crackle
    void Jitter(float now)
    {
        if (now < nextJitter) return;
        nextJitter = now + Random.Range(0.025f, 0.06f);

        float s = GlitchScale;
        sb.Clear();
        for (int i = 0; i < label.Length; i++) Tag(i == glitchChar ? Color.white : Color.clear, i);
        ghost.text = Random.value < 0.8f ? sb.ToString() : "";
        ghost.color = new Color(1f, 1f, 1f, Random.Range(0.45f, 1f)); // on top of Alpha from Tag
        ghost.rectTransform.anchoredPosition = new Vector2(Random.Range(3f, 9f), -Random.Range(2f, 6f)) * s;

        float h = text.fontSize;
        foreach (var b in boxes)
        {
            bool on = Random.value < 0.6f;
            b.gameObject.SetActive(on);
            if (!on) continue;
            b.rectTransform.sizeDelta = new Vector2(Random.Range(3f, 16f), Random.Range(2f, 8f)) * s;
            b.rectTransform.anchoredPosition = new Vector2(charX + Random.Range(-0.5f, 1.6f) * charW, Random.Range(-0.6f, 0.5f) * h);
            b.color = Random.value < 0.5f ? new Color(neon.r, neon.g, neon.b, NoiseAlpha) : new Color(1f, 1f, 1f, NoiseAlpha);
        }
    }

    void EndGlitch(float next)
    {
        glitchChar = -1;
        nextGlitch = next;
        if (ghost != null) ghost.text = "";
        if (boxes != null) foreach (var b in boxes) b.gameObject.SetActive(false);
    }
}
