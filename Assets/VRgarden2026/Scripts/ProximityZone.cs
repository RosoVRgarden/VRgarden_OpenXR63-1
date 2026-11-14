using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Invisible trigger zone that knows when the player (tagged "Player") is inside.
/// Put it on an object with a trigger collider (e.g. a Sphere Collider). It can follow another object
/// without being its child, so it never becomes part of a grabbable object's colliders.
/// </summary>
[RequireComponent(typeof(Collider))]
public class ProximityZone : MonoBehaviour
{
    [Tooltip("Tag of the object that counts as the player (the XR Origin).")]
    [SerializeField] string m_PlayerTag = "Player";
    [Tooltip("Optional: the zone stays centred on this object, e.g. an object that can be grabbed and moved.")]
    [SerializeField] Transform m_Follow;

    readonly HashSet<Collider> m_Inside = new HashSet<Collider>();
    Collider m_Zone;

    public bool playerInside => m_Inside.Count > 0;

    void Reset() => GetComponent<Collider>().isTrigger = true;

    void Awake()
    {
        m_Zone = GetComponent<Collider>();
        m_Zone.isTrigger = true;
        var rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();   // trigger events with any collider
        rb.isKinematic = true;
        rb.useGravity = false;
        var r = GetComponent<Renderer>();
        if (r != null) r.enabled = false;                              // invisible
    }

    void Update()
    {
        if (m_Follow != null) transform.position = m_Follow.position;
        // No OnTriggerExit comes when the player teleports away or a collider is disabled: check it still overlaps.
        m_Inside.RemoveWhere(c => c == null || !c.enabled || !c.gameObject.activeInHierarchy || !c.bounds.Intersects(m_Zone.bounds));
    }

    void OnTriggerEnter(Collider other) { if (IsPlayer(other)) m_Inside.Add(other); }
    void OnTriggerStay(Collider other) { if (IsPlayer(other)) m_Inside.Add(other); }
    void OnTriggerExit(Collider other) { m_Inside.Remove(other); }

    bool IsPlayer(Collider other)
    {
        if (other.CompareTag(m_PlayerTag)) return true;
        var rb = other.attachedRigidbody;
        return rb != null && rb.CompareTag(m_PlayerTag);
    }

    void OnDrawGizmos()
    {
        var s = GetComponent<SphereCollider>();
        if (s == null) return;
        Gizmos.color = playerInside ? new Color(0.2f, 1f, 0.3f, 0.8f) : new Color(1f, 0.8f, 0.2f, 0.8f);
        Gizmos.DrawWireSphere(transform.TransformPoint(s.center), s.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z));
    }
}
