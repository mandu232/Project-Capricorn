using System.Collections.Generic;
using UnityEngine;

// Combat sound effects, loaded from Resources on first use (nothing to wire up in the scene).
// Each sound has one or more variants in Resources/SFX (one is picked at random, never the same twice in a row).
// Plays through a small pool of 2D AudioSources; audio ignores Time.timeScale, so hitstop and slow motion don't bend it.
// A light street reverb on the pool gives the sounds some space (the music, CCMusic, stays dry).
public static class CCSfx
{
    public enum Id
    {
        Swing1, Swing2, Swing3, ExecSwing,
        LightHit, HeavyHit, Kill,
        Clash, Parried, Block, GuardBreak, PerfectGuard, PlayerHit,
        Roll, Step, Sheath, RuneBlast,
        Zap, Death, EnemySwing,
    }

    struct Def
    {
        public string[] variants; // Resources/SFX
        public float volume;
        public float pitch;
        public Def(float volume, float pitch, params string[] variants) { this.volume = volume; this.pitch = pitch; this.variants = variants; }
    }

    // indexed by Id; volumes and pitches balanced by ear, tweak here
    static readonly Def[] Defs =
    {
        new Def(0.6f, 1f, "Attack_1"),               // combo hit 1 (Yamato1)
        new Def(0.6f, 1f, "Attack_2"),               // combo hit 2 (Yamato2)
        new Def(0.7f, 1f, "Attack_3"),               // combo hit 3 (Yamato3)
        new Def(0.6f, 1f, "Attack_4"),               // execution strokes
        new Def(0.8f, 1f, "Hit"),
        new Def(0.9f, 1f, "Hit"),                    // a heavier hit (pitched down at the calls)
        new Def(0.9f, 1f, "Slash_Kill"),             // an enemy cut apart
        new Def(0.8f, 1f, "Parry"),                  // blade meets blade mid-swing
        new Def(0.85f, 1f, "Parry"),                 // the player's swing gets parried
        new Def(0.85f, 1f, "Parry"),                 // the player blocks a blow
        new Def(0.9f, 1f, "Hit"),                    // guard break (pitched down at the call)
        new Def(1f, 1f, "Parry"),                    // perfect guard
        new Def(0.9f, 1f, "Hit"),
        new Def(0.7f, 1f, "Rolling"),
        new Def(0.45f, 1f, "Walk"),                  // footstep (CCPlayerController)
        new Def(0.9f, 1f, "Sheath"),                 // blade mode finale: the sword back in its sheath
        new Def(0.85f, 1f, "Laser"),                 // a ranged caster's ground rune erupting (CCRuneBlast)
        new Def(0.6f, 1.3f, "Laser_Pistol"),         // energy-blade buzz, pitched up, layered under every blade-on-blade sound (ZapLayered)
        new Def(0.8f, 1f, "Death_Static"),           // the player goes down, and again for the rewind (CCDeathScreen)
        new Def(0.7f, 1f, "Enemy_Attack"),           // an enemy's blade coming down (CCEnemyAI), quieter with distance
    };

    // blade meeting blade: the katana is an energy blade, so these also play Zap on top
    static bool ZapLayered(Id id) => id == Id.Clash || id == Id.Parried || id == Id.Block || id == Id.GuardBreak || id == Id.PerfectGuard;

    public static float masterVolume = 1f;

    const int PoolSize = 16;
    static AudioClip[][] clips;
    static int[] last;
    static readonly List<AudioSource> pool = new List<AudioSource>();
    static int next;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { clips = null; last = null; pool.Clear(); next = 0; }

    // pitchJitter: +- random pitch so repeated hits don't sound identical. Returns the source playing it (null if the
    // clip is missing), for a caller that fades or stops a long sound; it goes back to the pool once it stops
    public static AudioSource Play(Id id, float volume = 1f, float pitch = 1f, float pitchJitter = 0.04f)
    {
        if (clips == null) Load();
        var set = clips[(int)id];
        if (set.Length == 0) return null;
        int i = 0;
        if (set.Length > 1 && last[(int)id] < 0) i = Random.Range(0, set.Length);
        else if (set.Length > 1)
        {
            i = Random.Range(0, set.Length - 1);
            if (i >= last[(int)id]) i++; // skip the one played last
        }
        last[(int)id] = i;
        var src = Source();
        src.clip = set[i];
        src.pitch = Defs[(int)id].pitch * pitch * (1f + Random.Range(-pitchJitter, pitchJitter));
        src.volume = Mathf.Clamp01(Defs[(int)id].volume * volume * masterVolume);
        src.Play();
        if (ZapLayered(id)) Play(Id.Zap, volume, pitch, pitchJitter);
        return src;
    }


    static void Load()
    {
        clips = new AudioClip[Defs.Length][];
        last = new int[Defs.Length];
        for (int k = 0; k < Defs.Length; k++)
        {
            var list = new List<AudioClip>();
            foreach (var v in Defs[k].variants)
            {
                var c = Resources.Load<AudioClip>("SFX/" + v);
                if (c != null) list.Add(c);
                else Debug.LogWarning("CCSfx: missing Resources/SFX/" + v);
            }
            clips[k] = list.ToArray();
            last[k] = -1;
        }
    }

    // a short, open street echo (close to the Alley preset, wet level turned down): every source on the host goes through it
    static void AddReverb(GameObject host)
    {
        var r = host.AddComponent<AudioReverbFilter>();
        r.reverbPreset = AudioReverbPreset.User;
        r.dryLevel = 0f;            // mB: the sound itself, untouched
        r.room = -1500f;            // mB: overall wet level; closer to 0 = more echo, -10000 = none
        r.roomHF = -300f;           // mB: duller tail
        r.decayTime = 1.3f;         // s
        r.decayHFRatio = 0.8f;
        r.reflectionsLevel = -1200f;
        r.reflectionsDelay = 0.01f;
        r.reverbLevel = -300f;
        r.reverbDelay = 0.02f;
        r.diffusion = 60f;
        r.density = 100f;
    }

    static AudioSource Source()
    {
        pool.RemoveAll(s => s == null);
        for (int i = 0; i < pool.Count; i++)
        {
            var s = pool[(next + i) % pool.Count];
            if (!s.isPlaying) { next = (next + i + 1) % pool.Count; return s; }
        }
        if (pool.Count < PoolSize)
        {
            GameObject host = pool.Count > 0 ? pool[0].gameObject : null;
            bool fresh = host == null;
            if (fresh)
            {
                host = new GameObject("CCSfx");
                Object.DontDestroyOnLoad(host);
            }
            var s = host.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            pool.Add(s);
            if (fresh) AddReverb(host); // a filter needs an AudioSource on its object first, or AddComponent returns null
            return s;
        }
        next %= pool.Count;
        var r = pool[next];
        next = (next + 1) % pool.Count;
        return r;
    }
}
