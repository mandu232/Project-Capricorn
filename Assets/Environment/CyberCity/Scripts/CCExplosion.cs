using UnityEngine;

// One-shot energy blast (CCSliceable spawns it when an explosive prop is cut): a cyan flash of light, a white-hot
// core, a spray of sparks, and an impulse that throws nearby physics props. Removes itself when done.
public class CCExplosion : MonoBehaviour
{
    public static readonly Color Energy = new Color(0.3f, 0.95f, 1f);

    public static void Spawn(Vector3 at, Material glow, float radius, float force)
    {
        var go = new GameObject("EnergyBlast");
        go.transform.position = at;
        go.AddComponent<CCExplosion>().Init(glow, radius, force);
    }

    Light flash;
    float age, life = 0.4f, peak;

    void Init(Material glow, float radius, float force)
    {
        flash = gameObject.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = Energy;
        flash.range = radius * 3f;
        flash.intensity = peak = 40f;

        Burst("Core", glow, 3, 0.12f, 0.22f, 0f, 0.5f, 2.2f, 3.2f, Color.white, false);
        Burst("Sparks", glow, 70, 0.3f, 0.75f, 6f, 15f, 0.04f, 0.1f, Energy, true);
        Burst("Embers", glow, 30, 0.6f, 1.2f, 1.5f, 4f, 0.08f, 0.18f, Energy, false);

        foreach (var c in Physics.OverlapSphere(transform.position, radius, ~0, QueryTriggerInteraction.Ignore))
        {
            var rb = c.attachedRigidbody;
            if (rb != null && !rb.isKinematic) rb.AddExplosionForce(force, transform.position, radius, 0.6f, ForceMode.VelocityChange);
        }
        // the shock reaches the camera: strong up close, fading out at shakeReach
        var cam = Camera.main != null ? Camera.main.GetComponent<CCThirdPersonCamera>() : null;
        if (cam != null) cam.Blast(transform.position, shakeDegrees, radius * shakeReachScale);
        Destroy(gameObject, 1.8f);
    }

    const float shakeDegrees = 4f;     // camera kick at the blast centre
    const float shakeReachScale = 6f;  // shaken up to blast radius x this (3.5 m radius -> 21 m)

    void Burst(string name, Material mat, int count, float lifeMin, float lifeMax, float speedMin, float speedMax,
               float sizeMin, float sizeMax, Color color, bool streaks)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.1f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startColor = color;
        main.gravityModifier = streaks ? 1f : 0.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Sphere;
        sh.radius = 0.15f;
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
            r.velocityScale = 0.035f;
            r.lengthScale = 1f;
        }
        ps.Play();
    }

    void Update()
    {
        age += Time.deltaTime;
        if (flash != null) flash.intensity = peak * Mathf.Clamp01(1f - age / life);
    }
}
