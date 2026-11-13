using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Automatic door. Put this on an invisible trigger collider around the door.
/// When an object tagged "Player" (the XR Origin) enters the zone, the door opens;
/// when it leaves the zone, the door closes. Make the zone reach one door-width
/// beyond the threshold on each side, so the door only closes once the player
/// has walked through and is clear of the swinging leaf.
///
/// The door's Animator plays a single "Door" state (the opening clip) whose speed
/// is driven by the "Direction" float: +1 opens, -1 plays the same clip backwards
/// to close. Reversing mid-swing is smooth.
/// </summary>
[RequireComponent(typeof(Collider))]
public class AutoDoor : MonoBehaviour
{
    [SerializeField] Animator m_DoorAnimator;
    [SerializeField] string m_PlayerTag = "Player";
    [SerializeField] string m_StateName = "Door";
    [SerializeField] string m_DirectionParameter = "Direction";
    [Tooltip("Animation speed multiplier (1 = clip speed).")]
    [SerializeField] float m_Speed = 1f;
    [Tooltip("Optional delay before the door closes after the player has left the zone.")]
    [SerializeField] float m_CloseDelay = 0.25f;

    readonly HashSet<Collider> m_Inside = new HashSet<Collider>();
    Collider m_Zone;
    int m_StateHash, m_DirectionHash;
    float m_CloseTimer = -1f;
    bool m_IsOpen;

    public bool isOpen => m_IsOpen;

    void Reset()
    {
        GetComponent<Collider>().isTrigger = true;
    }

    void Awake()
    {
        var col = GetComponent<Collider>();
        col.isTrigger = true;
        m_Zone = col;

        // A kinematic rigidbody guarantees trigger events with any collider type.
        var rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;

        // Invisible: no renderer needed, but hide one if present.
        var r = GetComponent<Renderer>();
        if (r != null) r.enabled = false;

        m_StateHash = Animator.StringToHash(m_StateName);
        m_DirectionHash = Animator.StringToHash(m_DirectionParameter);
    }

    void Start()
    {
        if (m_DoorAnimator == null) return;
        m_DoorAnimator.SetFloat(m_DirectionHash, 0f);
        m_DoorAnimator.Play(m_StateHash, 0, 0f);   // start closed
    }

    // OnTriggerStay re-registers the player if an Enter was missed (e.g. after a teleport).
    void OnTriggerStay(Collider other)
    {
        if (m_Inside.Contains(other) || !IsPlayer(other)) return;
        m_Inside.Add(other);
        m_CloseTimer = -1f;
        SetOpen(true);
    }

    void OnTriggerEnter(Collider other)
    {
        if (!IsPlayer(other)) return;
        m_Inside.Add(other);
        m_CloseTimer = -1f;
        SetOpen(true);
    }

    void OnTriggerExit(Collider other)
    {
        if (!m_Inside.Remove(other)) return;
        if (m_Inside.Count == 0) m_CloseTimer = m_CloseDelay;
    }

    void Update()
    {
        // Unity sends no OnTriggerExit when a collider is disabled or teleported away,
        // so double-check that everything we think is inside still overlaps the zone.
        m_Inside.RemoveWhere(c => c == null || !c.enabled || !c.gameObject.activeInHierarchy
                                  || !c.bounds.Intersects(m_Zone.bounds));
        if (m_IsOpen && m_Inside.Count == 0 && m_CloseTimer < 0f) m_CloseTimer = m_CloseDelay;

        if (m_CloseTimer >= 0f)
        {
            m_CloseTimer -= Time.deltaTime;
            if (m_CloseTimer < 0f && m_Inside.Count == 0) SetOpen(false);
        }
    }

    bool IsPlayer(Collider other)
    {
        if (other.CompareTag(m_PlayerTag)) return true;
        var rb = other.attachedRigidbody;
        return rb != null && rb.CompareTag(m_PlayerTag);
    }

    public void SetOpen(bool open)
    {
        if (m_DoorAnimator == null || m_IsOpen == open) return;
        m_IsOpen = open;

        // Clamp where the clip currently is (a non-looping clip keeps counting past 1),
        // so reversing starts from the door's actual position.
        var info = m_DoorAnimator.GetCurrentAnimatorStateInfo(0);
        float t = info.shortNameHash == m_StateHash ? Mathf.Clamp01(info.normalizedTime) : (open ? 0f : 1f);
        m_DoorAnimator.Play(m_StateHash, 0, t);
        m_DoorAnimator.SetFloat(m_DirectionHash, open ? m_Speed : -m_Speed);
    }

    void OnDrawGizmos()
    {
        var box = GetComponent<BoxCollider>();
        if (box == null) return;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = m_IsOpen ? new Color(0.2f, 1f, 0.3f, 0.15f) : new Color(1f, 0.8f, 0.2f, 0.15f);
        Gizmos.DrawCube(box.center, box.size);
        Gizmos.color = new Color(Gizmos.color.r, Gizmos.color.g, Gizmos.color.b, 0.8f);
        Gizmos.DrawWireCube(box.center, box.size);
    }
}
