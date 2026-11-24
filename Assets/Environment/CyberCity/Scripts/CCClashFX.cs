using UnityEngine;

// The burst where two blades meet: a white-hot flash, a hard orange light and a spray of streaking sparks thrown out
// across the swing (or another colour: CCExecution's red neon). Removes itself when done.
public class CCClashFX : MonoBehaviour
{
    static readonly Color Hot = new Color(1f, 0.62f, 0.25f);

    public static void Spawn(Vector3 at, Material glow, Vector3 swingDir, Color? color = null)
    {
        var go = new GameObject("BladeClash");
        go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(swingDir.sqrMagnitude > 1e-6f ? swingDir : Vector3.forward));
        go.AddComponent<CCClashFX>().Init(glow, color ?? Hot);
    }

    Light flash;
    float age;
    const float LightLife = 0.18f, Peak = 60f;

    void Init(Material glow, Color color)
    {
        flash = gameObject.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = color;
        flash.range = 7f;
        flash.intensity = Peak;
        if (glow != null)
        {
            Burst("Core", glow, 2, 0.06f, 0.1f, 0f, 0.2f, 1.1f, 1.6f, Color.white, false, 0f);
            Burst("Sparks", glow, 90, 0.15f, 0.45f, 9f, 22f, 0.025f, 0.06f, color, true, 35f);
            Burst("Embers", glow, 25, 0.4f, 0.9f, 2f, 5f, 0.04f, 0.09f, color, false, 60f);
        }
        Destroy(gameObject, 1.2f);
    }

    // cone along +z (the swing) when coneAngle > 0, sphere otherwise
    void Burst(string name, Material mat, int count, float lifeMin, float lifeMax, float speedMin, float speedMax,
               float sizeMin, float sizeMax, Color color, bool streaks, float coneAngle)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.05f;
        main.loop = false;
        main.useUnscaledTime = true; // bursts out through the hitstop freeze
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startColor = color;
        main.gravityModifier = streaks ? 1.2f : 0.3f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var sh = ps.shape;
        if (coneAngle > 0f) { sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = coneAngle; sh.radius = 0.02f; }
        else { sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.05f; }
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (streaks)
        {
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.03f;
            r.lengthScale = 1f;
        }
        ps.Play();
        if (streaks) // the sparks fly both ways off the contact, not only forward
        {
            var back = Instantiate(go, transform);
            back.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            back.GetComponent<ParticleSystem>().Play();
        }
    }

    void Update()
    {
        age += Time.unscaledDeltaTime;
        if (flash != null) flash.intensity = Peak * Mathf.Clamp01(1f - age / LightLife);
    }
}
