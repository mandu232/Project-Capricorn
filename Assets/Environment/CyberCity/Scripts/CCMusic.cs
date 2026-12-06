using UnityEngine;

// Background music: loops Resources/Music/Urban_Decay from the first scene on and keeps playing across scene loads
// (main menu -> game), so it never restarts. Nothing to wire up in the scene. Ignores Time.timeScale (hitstop,
// slow motion). Set CCMusic.Volume to change the level at runtime, CCMusic.Paused to hold it (blade mode).
public class CCMusic : MonoBehaviour
{
    const string ClipPath = "Music/Urban_Decay";
    const float DefaultVolume = 0.35f;
    const float FadeInSeconds = 2f;

    static CCMusic instance;
    AudioSource source;
    float target = DefaultVolume;

    public static float Volume
    {
        get => instance != null ? instance.target : DefaultVolume;
        set { if (instance != null) instance.target = Mathf.Clamp01(value); }
    }

    // paused keeps the playback position; unpausing picks up where it left off, fading back in
    public static bool Paused
    {
        get => instance != null && instance.paused;
        set
        {
            if (instance == null || instance.paused == value) return;
            instance.paused = value;
            if (value) instance.source.Pause();
            else { instance.source.volume = 0f; instance.source.UnPause(); }
        }
    }
    bool paused;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var clip = Resources.Load<AudioClip>(ClipPath);
        if (clip == null) { Debug.LogWarning("CCMusic: missing Resources/" + ClipPath); return; }
        var go = new GameObject("CCMusic");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<CCMusic>();
        var s = instance.source = go.AddComponent<AudioSource>();
        s.clip = clip;
        s.loop = true;
        s.playOnAwake = false;
        s.spatialBlend = 0f;
        s.priority = 0; // never stolen by the sound effects
        s.volume = 0f;
        clip.LoadAudioData(); // streamed in the background; Update starts it once it's ready
    }

    void Update()
    {
        if (paused) return;
        // a Play() issued before the clip finished loading is dropped, so start (and restart, if the audio device
        // reset stopped it) here
        if (!source.isPlaying && source.clip.loadState == AudioDataLoadState.Loaded) source.Play();
        if (source.volume != target) // only while fading: audio calls take the mixer's lock
            source.volume = Mathf.MoveTowards(source.volume, target, Time.unscaledDeltaTime * DefaultVolume / FadeInSeconds);
    }

    void OnDestroy() { if (instance == this) instance = null; }
}
