using UnityEngine;

// Marks a physics prop as breakable and holds its tuning. The prop is already pushable through its
// Rigidbody; the destruction system (damage, debris, effects) will read these fields later.
[RequireComponent(typeof(Rigidbody))]
public class CCBreakable : MonoBehaviour
{
    public enum BreakMaterial { Metal, Wood, Plastic, Cardboard, Energy }

    [Tooltip("Decides the debris, sound and effect the destruction system will use.")]
    public BreakMaterial breakMaterial = BreakMaterial.Wood;

    [Min(1f)] public float maxHealth = 50f;

    [Tooltip("Energy cells and similar props should explode when the destruction system breaks them.")]
    public bool explosive;
}
