using UnityEngine;

// Keeps the rain emitter above the camera (position only, so it always emits straight down).
// The particles simulate in world space, so moving the emitter doesn't drag falling drops along.
// When time slows (blade mode, the death screen) the streaks shrink into round drops hanging in the air, and stretch
// back into streaks as time speeds up again. Both the look and the rain's own speed follow CCExecution.BaseTimeScale,
// the pace without hitstops, so the short freeze of a hit or a parry leaves the rain untouched (no flicker).
// Also plays the rain's sound (Resources/Ambience/Rain, looped, 2D): slowed time muffles it, quiets it and drops its pitch.
[ExecuteAlways]
public class CCRainFollow : MonoBehaviour
{
    public Transform target;
    public Vector3 offset = new Vector3(0f, 16f, 4f);
    [Tooltip("Streak length multiplier when time is stopped (drops are ~0.45-0.9 m streaks at full speed).")]
    public float dropLength = 0.12f;
    [Tooltip("Width multiplier when time is stopped, so the drops read as beads.")]
    public float dropWidth = 4f;
    [Tooltip("Brightness multiplier when time is stopped: hanging drops catch the neon light.")]
    public float dropBrightness = 3f;
    [Tooltip("Time scale at or below which the rain is fully drops; at or above `streakScale` it is fully streaks.")]
    public float dropScale = 0.15f, streakScale = 0.8f;
    [Tooltip("Rain sound volume at full speed.")]
    public float rainVolume = 0.35f;
    [Tooltip("When time is stopped: rain volume multiplier, low-pass cutoff (Hz) and pitch.")]
    public float slowVolume = 0.6f, slowCutoff = 1200f, slowPitch = 0.7f;

    ParticleSystem ps;
    ParticleSystemRenderer psr;
    MaterialPropertyBlock block;
    Color baseColor;
    float slow; // 0 streaks .. 1 drops, eased in real time
    AudioSource rainSound;
    AudioLowPassFilter muffle;
    float soundSlow = -1f;

    void LateUpdate()
    {
        if (target != null) transform.position = target.position + offset;
        if (!Application.isPlaying) return;
        if (ps == null)
        {
            if (!TryGetComponent(out ps) || !TryGetComponent(out psr)) return;
            block = new MaterialPropertyBlock();
            baseColor = psr.sharedMaterial.GetColor("_Color");
            var m = ps.main;
            m.useUnscaledTime = true; // paced by BaseTimeScale below instead of Time.timeScale
            StartSound();
        }
        if (rainSound != null && slow != soundSlow) // only while the pace changes: audio calls take the mixer's lock
        {
            soundSlow = slow;
            rainSound.volume = rainVolume * Mathf.Lerp(1f, slowVolume, slow);
            rainSound.pitch = Mathf.Lerp(1f, slowPitch, slow);
            muffle.cutoffFrequency = Mathf.Lerp(22000f, slowCutoff, slow);
        }

        float pace = CCExecution.BaseTimeScale;
        var main = ps.main;
        main.simulationSpeed = pace;
        float want = 1f - Mathf.InverseLerp(dropScale, streakScale, pace);
        if (want == slow && slow == 0f) return;
        slow = Mathf.MoveTowards(slow, want, 8f * Time.unscaledDeltaTime); // ~0.12 s
        var size = ps.sizeOverLifetime; // multiplies every live particle's size, so drops already falling change too
        size.enabled = slow > 0f;
        size.separateAxes = true;
        size.x = Mathf.Lerp(1f, dropWidth, slow);
        size.y = Mathf.Lerp(1f, dropLength, slow);
        size.z = 1f;
        block.SetColor("_Color", baseColor * Mathf.Lerp(1f, dropBrightness, slow));
        psr.SetPropertyBlock(block);
    }

    void StartSound()
    {
        var clip = Resources.Load<AudioClip>("Ambience/Rain");
        if (clip == null) { Debug.LogWarning("CCRainFollow: missing Resources/Ambience/Rain"); return; }
        rainSound = gameObject.AddComponent<AudioSource>();
        rainSound.clip = clip;
        rainSound.loop = true;
        rainSound.spatialBlend = 0f; // all around the player, wherever the emitter is
        rainSound.priority = 8;      // under the music, above the sound effects
        rainSound.volume = rainVolume;
        rainSound.Play();
        muffle = gameObject.AddComponent<AudioLowPassFilter>();
        muffle.cutoffFrequency = 22000f;
    }
}
