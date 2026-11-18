using UnityEngine;

// Sends the player back to the last checkpoint after falling into the abyss.
[RequireComponent(typeof(CCPlayerController))]
public class CCPlayerRespawn : MonoBehaviour
{
    public float killHeight = -12f;
    public CCCheckpoint current;

    CCPlayerController player;

    void Awake() => player = GetComponent<CCPlayerController>();

    public void SetCheckpoint(CCCheckpoint checkpoint)
    {
        if (current == checkpoint) return;
        current = checkpoint;
        Debug.Log($"Checkpoint: {checkpoint.checkpointName}");
    }

    void Update()
    {
        if (transform.position.y > killHeight || current == null) return;
        player.Teleport(current.transform.position, current.transform.rotation);
    }
}
