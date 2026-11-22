using UnityEngine;

// Enemy placement: who stands here and how they should behave once AI exists.
// For now the enemy only blocks movement (capsule); the AI system will read role, aggro radius and wave.
public class CCEnemySpawn : MonoBehaviour
{
    public enum Role { Grunt, Ranged, Elite, MiniBoss, Boss, Brute } // appended: scenes store the index

    public Role role = Role.Grunt;
    [Tooltip("Distance at which this enemy notices the player.")]
    public float aggroRadius = 10f;
    [Tooltip("0 = present when the encounter starts; 1+ = reinforcement wave index.")]
    public int wave;
    [Tooltip("Optional patrol route for the AI.")]
    public Transform[] patrolPoints;

    public static Color RoleColor(Role r) => r switch
    {
        Role.Grunt => new Color(1f, 0.35f, 0.3f),
        Role.Ranged => new Color(1f, 0.75f, 0.2f),
        Role.Elite => new Color(1f, 0.1f, 0.6f),
        Role.MiniBoss => new Color(0.75f, 0.2f, 1f),
        Role.Brute => new Color(1f, 0.5f, 0.35f),
        _ => new Color(1f, 0f, 0f),
    };

    void OnDrawGizmos()
    {
        Gizmos.color = RoleColor(role);
        Gizmos.DrawWireSphere(transform.position + Vector3.up, 0.6f);
        Gizmos.DrawRay(transform.position + Vector3.up, transform.forward * 1.5f);
    }

    void OnDrawGizmosSelected()
    {
        var c = RoleColor(role);
        c.a = 0.4f;
        Gizmos.color = c;
        Gizmos.DrawWireSphere(transform.position, aggroRadius);
    }
}
