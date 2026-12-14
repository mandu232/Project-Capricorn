using System.Collections.Generic;
using UnityEngine;

// A ranged caster's ground sigil. A glowing circle (outer ring with ticks, a turning hexagram inside) opens on the
// ground, pulses faster and brighter, flickers for the last moment, then erupts after `delay` seconds into a pillar of
// light with a flash, sparks shooting up and a camera jolt. A player standing in the circle at that instant (and not
// rolling) takes `damage` and is stunned. Removes itself when done.
// Its sound (Laser) starts LaserLead seconds early, so the charge-up plays over the flicker and the peak hits the eruption.
public class CCRuneBlast : MonoBehaviour
{
    public static readonly Color RuneColor = new Color(1f, 0.1f, 0.28f);

    public static CCRuneBlast Spawn(Vector3 ground, float radius, float delay, float damage, float stun,
                                    Material rune, Material pillar, Material sparks)
    {
        var go = new GameObject("RuneBlast");
        go.transform.position = ground;
        var b = go.AddComponent<CCRuneBlast>();
        b.radius = radius; b.delay = delay; b.damage = damage; b.stun = stun;
        b.pillarMat = pillar; b.sparkMat = sparks;
        b.Build(rune);
        return b;
    }

    const float GrowTime = 0.25f, PillarHeight = 9f, PillarRise = 0.08f, PillarLife = 0.7f;
    const float LaserLead = 0.65f; // seconds from the start of Laser.wav to its loudest moment
    static Mesh outerMesh, innerMesh, tubeMesh;
    static CCPlayerHealth playerHealth;

    float radius, delay, damage, stun, age;
    bool fired, sounded;
    Material pillarMat, sparkMat;
    Transform outer, inner, pillarOuter, pillarCore;
    Light flash;
    MaterialPropertyBlock mpb;
    readonly List<Renderer> runeRenderers = new List<Renderer>();

    void Build(Material rune)
    {
        mpb = new MaterialPropertyBlock();
        if (outerMesh == null) { outerMesh = RuneMesh(false); innerMesh = RuneMesh(true); tubeMesh = Tube(); }
        outer = Part("Ring", outerMesh, rune, runeRenderers);
        inner = Part("Sigil", innerMesh, rune, runeRenderers);
        outer.localPosition = inner.localPosition = Vector3.up * 0.03f; // just above the floor
        outer.localScale = inner.localScale = Vector3.zero;
        SetGlow(runeRenderers, 0f);
    }

    Transform Part(string name, Mesh mesh, Material mat, List<Renderer> list)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        list?.Add(r);
        return go.transform;
    }

    void SetGlow(List<Renderer> rs, float intensity) { foreach (var r in rs) SetGlow(r, RuneColor * intensity); }

    void SetGlow(Renderer r, Color linear)
    {
        r.GetPropertyBlock(mpb);
        mpb.SetColor("_Color", linear.gamma); // SetColor takes sRGB, as the builder's SetLinear
        r.SetPropertyBlock(mpb);
    }

    void Update()
    {
        age += Time.deltaTime;
        if (!fired)
        {
            float t = Mathf.Clamp01(age / delay);
            float grow = 1f - Mathf.Pow(1f - Mathf.Clamp01(age / GrowTime), 3f);
            outer.localScale = new Vector3(radius, 1f, radius) * grow;
            inner.localScale = new Vector3(radius, 1f, radius) * grow * (0.95f + 0.05f * Mathf.Sin(age * 9f));
            inner.Rotate(0f, (40f + 260f * t * t) * Time.deltaTime, 0f);
            outer.Rotate(0f, -12f * Time.deltaTime, 0f);
            float pulse = 0.5f + 0.5f * Mathf.Sin(age * Mathf.Lerp(5f, 28f, t));
            float glow = Mathf.Lerp(1.2f, 3.2f, t) * Mathf.Lerp(0.75f, 1.15f, pulse);
            if (delay - age < 0.25f) glow *= Mathf.Repeat(age * 18f, 1f) < 0.5f ? 1.7f : 0.5f; // last-moment flicker
            SetGlow(runeRenderers, glow);
            if (!sounded && age >= delay - LaserLead) { sounded = true; CCSfx.Play(CCSfx.Id.RuneBlast); }
            if (age >= delay) Detonate();
            return;
        }

        float k = age - delay;
        SetGlow(runeRenderers, 5f * Mathf.Clamp01(1f - k / 0.35f));
        float rise = Mathf.Clamp01(k / PillarRise);
        float fade = Mathf.Clamp01(1f - (k - PillarRise) / (PillarLife - PillarRise));
        float width = Mathf.Lerp(1.15f, 0.45f, Mathf.Clamp01(k / PillarLife));
        pillarOuter.localScale = new Vector3(radius * 0.9f * width, PillarHeight * rise, radius * 0.9f * width);
        pillarCore.localScale = new Vector3(radius * 0.32f * width, PillarHeight * 1.1f * rise, radius * 0.32f * width);
        SetGlow(pillarOuter.GetComponent<Renderer>(), RuneColor * 4f * fade);
        SetGlow(pillarCore.GetComponent<Renderer>(), Color.Lerp(Color.white, RuneColor, 0.35f) * 6f * fade);
        if (flash != null) flash.intensity = 80f * Mathf.Clamp01(1f - k / 0.4f);
        if (k > 2f) Destroy(gameObject);
    }

    void Detonate()
    {
        fired = true;
        pillarOuter = Part("Pillar", tubeMesh, pillarMat, null);
        pillarCore = Part("PillarCore", tubeMesh, pillarMat, null);
        pillarOuter.localScale = pillarCore.localScale = Vector3.zero;
        flash = gameObject.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = RuneColor;
        flash.range = radius * 6f;
        flash.intensity = 80f;
        if (sparkMat != null)
        {
            Burst("Sparks", 80, 0.3f, 0.8f, 8f, 20f, 0.03f, 0.07f, true, 18f);
            Burst("Embers", 40, 0.6f, 1.4f, 2f, 6f, 0.05f, 0.12f, false, 45f);
        }
        var cam = Camera.main != null ? Camera.main.GetComponent<CCThirdPersonCamera>() : null;
        if (cam != null) cam.Blast(transform.position, 3f, 25f);
        HitPlayer();
    }

    void HitPlayer()
    {
        if (playerHealth == null) playerHealth = FindAnyObjectByType<CCPlayerHealth>();
        if (playerHealth == null) return;
        var pc = playerHealth.GetComponent<CCPlayerController>();
        Vector3 off = playerHealth.transform.position - transform.position;
        Vector3 flat = CCCombat.Flat(off);
        float reach = radius + (pc.Body != null ? pc.Body.radius * 0.5f : 0f);
        if (flat.magnitude > reach || off.y < -1f || off.y > PillarHeight || pc.Rolling) return;
        Vector3 push = flat.sqrMagnitude > 0.01f ? flat.normalized * 3f : -pc.transform.forward * 3f;
        float before = playerHealth.Current;
        playerHealth.Damage(damage, push, stun);
        var cutter = playerHealth.GetComponent<CCKatanaCutter>();
        if (cutter != null && playerHealth.Current < before) cutter.Freeze(cutter.playerHitStop); // only if it landed (not in blade mode)
    }

    void Burst(string name, int count, float lifeMin, float lifeMax, float speedMin, float speedMax,
               float sizeMin, float sizeMax, bool streaks, float coneAngle)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // cone up
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.1f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startColor = new Color(1f, 0.35f, 0.45f);
        main.gravityModifier = streaks ? 0.8f : -0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = coneAngle;
        sh.radius = radius * 0.6f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = sparkMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (streaks) { r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.03f; r.lengthScale = 1f; }
        ps.Play();
    }

    // ---- meshes, unit radius in the XZ plane (the shader draws both sides)
    static Mesh RuneMesh(bool sigil)
    {
        var v = new List<Vector3>();
        var tri = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            tri.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        Vector3 Dir(float deg) => new Vector3(Mathf.Cos(deg * Mathf.Deg2Rad), 0f, Mathf.Sin(deg * Mathf.Deg2Rad));
        void Ring(float r, float w, int seg)
        {
            for (int i = 0; i < seg; i++)
            {
                Vector3 d0 = Dir(360f * i / seg), d1 = Dir(360f * (i + 1) / seg);
                Quad(d0 * r, d1 * r, d1 * (r - w), d0 * (r - w));
            }
        }
        void Line(Vector3 a, Vector3 b, float w)
        {
            Vector3 s = Vector3.Cross(Vector3.up, (b - a).normalized) * (w * 0.5f);
            Quad(a + s, b + s, b - s, a - s);
        }
        if (!sigil)
        {
            Ring(1f, 0.05f, 72);
            Ring(0.9f, 0.018f, 72);
            for (int i = 0; i < 24; i++) Line(Dir(15f * i) * 0.9f, Dir(15f * i) * (i % 2 == 0 ? 0.79f : 0.84f), 0.02f);
        }
        else
        {
            Ring(0.64f, 0.03f, 56);
            for (int k = 0; k < 2; k++) // hexagram: two triangles
                for (int i = 0; i < 3; i++)
                    Line(Dir(90f + 60f * k + 120f * i) * 0.64f, Dir(90f + 60f * k + 120f * (i + 1)) * 0.64f, 0.028f);
            Ring(0.2f, 0.025f, 32);
        }
        var cols = new Color[v.Count];
        for (int i = 0; i < cols.Length; i++) cols[i] = Color.white;
        var m = new Mesh { name = sigil ? "RuneSigil" : "RuneRing" };
        m.SetVertices(v);
        m.SetTriangles(tri, 0);
        m.colors = cols;
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // open tube, radius 1, height 1, uv.y 1 at the base -> 0 at the top (the material fades toward the top)
    static Mesh Tube()
    {
        const int seg = 40;
        var v = new Vector3[(seg + 1) * 2];
        var uv = new Vector2[v.Length];
        var n = new Vector3[v.Length];
        var cols = new Color[v.Length];
        var tri = new int[seg * 6];
        for (int i = 0; i <= seg; i++)
        {
            float a = Mathf.PI * 2f * i / seg;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            v[i * 2] = d; v[i * 2 + 1] = d + Vector3.up;
            uv[i * 2] = new Vector2((float)i / seg, 1f); uv[i * 2 + 1] = new Vector2((float)i / seg, 0f);
            n[i * 2] = n[i * 2 + 1] = d;
            cols[i * 2] = cols[i * 2 + 1] = Color.white;
            if (i < seg)
            {
                int t = i * 6, o = i * 2;
                tri[t] = o; tri[t + 1] = o + 1; tri[t + 2] = o + 2;
                tri[t + 3] = o + 1; tri[t + 4] = o + 3; tri[t + 5] = o + 2;
            }
        }
        var m = new Mesh { name = "RunePillar", vertices = v, uv = uv, normals = n, colors = cols, triangles = tri };
        m.RecalculateBounds();
        return m;
    }
}
