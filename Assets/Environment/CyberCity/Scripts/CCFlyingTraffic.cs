using UnityEngine;

// Moves a flying vehicle along its forward axis and wraps it back after `travel` metres,
// with a gentle hover bob. Purely cosmetic background traffic.
public class CCFlyingTraffic : MonoBehaviour
{
    public float speed = 14f;
    public float travel = 160f;
    public float bobAmplitude = 0.15f;
    public float bobFrequency = 0.6f;

    Vector3 origin;
    float distance;
    float phase;

    void Start()
    {
        origin = transform.position;
        phase = Random.value * Mathf.PI * 2f;
        distance = Random.value * travel * 0.5f;
    }

    void Update()
    {
        distance = (distance + speed * Time.deltaTime) % travel;
        float bob = Mathf.Sin(Time.time * bobFrequency * Mathf.PI * 2f + phase) * bobAmplitude;
        transform.position = origin + transform.forward * (distance - travel * 0.25f) + Vector3.up * bob;
    }
}
