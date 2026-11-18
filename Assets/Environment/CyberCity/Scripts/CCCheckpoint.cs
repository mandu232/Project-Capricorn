using UnityEngine;

// Trigger volume that records itself as the player's respawn point. Its transform is where the player reappears.
[RequireComponent(typeof(BoxCollider))]
public class CCCheckpoint : MonoBehaviour
{
    public string checkpointName = "Checkpoint";

    void Reset() => GetComponent<BoxCollider>().isTrigger = true;

    void OnTriggerEnter(Collider other)
    {
        var respawn = other.GetComponent<CCPlayerRespawn>();
        if (respawn != null) respawn.SetCheckpoint(this);
    }

    void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.1f, 0.9f, 1f, 0.35f);
        Gizmos.matrix = transform.localToWorldMatrix;
        var box = GetComponent<BoxCollider>();
        Gizmos.DrawCube(box.center, box.size);
    }
}
