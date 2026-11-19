using System.Collections;
using UnityEngine;

// A cut enemy piece: after `delay` it crumbles into glowing red dust (emitted from its surface) while shrinking to
// nothing, then it's removed. The dust drifts up and fades on its own after the piece is gone.
public class CCDissolve : MonoBehaviour
{
    public Material dust;
    public float delay = 0.4f;
    public float duration = 1.1f;
    public Color dustColor = new Color(1f, 0.08f, 0.06f, 1f);

    IEnumerator Start()
    {
        yield return new WaitForSeconds(delay);
        var ps = MakeDust();
        Vector3 s0 = transform.localScale;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            transform.localScale = s0 * (1f - t / duration);
            yield return null;
        }
        if (ps != null)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            ps.transform.SetParent(null, true);
            Destroy(ps.gameObject, 2f);
        }
        var mf = GetComponent<MeshFilter>();
        if (mf != null) Destroy(mf.sharedMesh);
        Destroy(gameObject);
    }

    ParticleSystem MakeDust()
    {
        var r = GetComponent<MeshRenderer>();
        if (r == null) return null;
        var go = new GameObject("RedDust");
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = duration;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.09f);
        main.startColor = dustColor;
        main.gravityModifier = -0.08f; // drifts up like embers
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 800;
        var em = ps.emission;
        em.rateOverTime = 260f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.MeshRenderer;
        sh.meshRenderer = r;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
        var pr = go.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = dust;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ps.Play();
        return ps;
    }
}
