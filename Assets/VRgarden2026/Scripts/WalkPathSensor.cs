using UnityEngine;

/// <summary>
/// The "Bump sensor" of a Walk Path: a trigger collider on a child of the character that tells the
/// Walk Path when it touches something. Kept on its own object so its physics body doesn't fight
/// with the character's animation.
/// </summary>
[RequireComponent(typeof(Collider))]
public class WalkPathSensor : MonoBehaviour
{
    public WalkPath owner;

    void Awake()
    {
        GetComponent<Collider>().isTrigger = true;
        var rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();   // needed for touch events
        rb.isKinematic = true;
        rb.useGravity = false;
        if (owner == null) owner = GetComponentInParent<WalkPath>();
    }

    void OnTriggerEnter(Collider other) { if (owner != null) owner.Bump(other); }
}
