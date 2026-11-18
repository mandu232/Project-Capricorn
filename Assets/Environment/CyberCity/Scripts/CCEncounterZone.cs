using UnityEngine;

// One fight of the level. Entering the trigger starts the encounter; the combat/AI system will hook in here
// (wake the enemies, lock the exits, spawn later waves, open the exits when everyone is down).
[RequireComponent(typeof(BoxCollider))]
public class CCEncounterZone : MonoBehaviour
{
    public string encounterName = "Encounter";
    [TextArea] public string designNotes;
    public CCEnemySpawn[] enemies;
    [Tooltip("Spawn points for reinforcement waves (wave index on each CCEnemySpawn).")]
    public Transform[] reinforcementPoints;
    public bool lockExitsDuringFight;

    public bool Started { get; private set; }

    void Reset() => GetComponent<BoxCollider>().isTrigger = true;

    void OnTriggerEnter(Collider other)
    {
        if (Started || other.GetComponent<CCPlayerController>() == null) return;
        Started = true;
        Debug.Log($"Encounter started: {encounterName} ({enemies?.Length ?? 0} enemies)");
    }

    void OnDrawGizmos()
    {
        Gizmos.color = Started ? new Color(1f, 0.1f, 0.1f, 0.15f) : new Color(1f, 0.5f, 0.1f, 0.12f);
        Gizmos.matrix = transform.localToWorldMatrix;
        var box = GetComponent<BoxCollider>();
        Gizmos.DrawCube(box.center, box.size);
        Gizmos.color = new Color(1f, 0.5f, 0.1f, 0.8f);
        Gizmos.DrawWireCube(box.center, box.size);
    }
}
