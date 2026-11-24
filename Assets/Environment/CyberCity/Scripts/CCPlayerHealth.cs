using System.Collections;
using UnityEngine;

// The player's health (maxHealth, 100 by default) and its bar in the top-left corner. Damage also knocks the player
// back and stuns them (CCPlayerController.Stagger). At 0 the player drops for a moment, then comes back at the last
// checkpoint (or where the level started) with full health.
[RequireComponent(typeof(CCPlayerController))]
public class CCPlayerHealth : MonoBehaviour
{
    public float maxHealth = 100f;
    [Tooltip("Seconds between going down and coming back at the checkpoint.")]
    public float respawnDelay = 1.5f;

    public float Current { get; private set; }
    public bool Dead => Current <= 0f;

    CCPlayerController controller;
    CCPlayerRespawn respawn;
    Vector3 startPos;
    Quaternion startRot;
    float trail, flash; // the bar's lagging "lost" part and the hit flash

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
        flash = 1f;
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
    }

    void Update()
    {
        trail = Mathf.MoveTowards(trail, Current, (trail - Current > 0f ? 40f : 1000f) * Time.unscaledDeltaTime);
        flash = Mathf.MoveTowards(flash, 0f, 4f * Time.unscaledDeltaTime);
    }

    void OnGUI()
    {
        const float x = 28f, y = 28f, w = 280f, h = 12f;
        var tex = Texture2D.whiteTexture;
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(new Rect(x - 3f, y - 3f, w + 6f, h + 6f), tex);
        GUI.color = new Color(1f, 0.85f, 0.85f, 0.85f);                               // just lost
        GUI.DrawTexture(new Rect(x, y, w * trail / maxHealth, h), tex);
        GUI.color = Color.Lerp(new Color(0.15f, 0.9f, 1f), Color.white, flash);       // remaining (cyan)
        GUI.DrawTexture(new Rect(x, y, w * Current / maxHealth, h), tex);
        GUI.color = Color.white;
        GUI.Label(new Rect(x, y + h + 4f, w, 20f), $"HP {Mathf.CeilToInt(Current)} / {Mathf.RoundToInt(maxHealth)}");
        GUI.color = old;
    }
}
