using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plays the "jump" animation while the player stands on this pad.
///
/// Works with the XR Origin's CharacterController (tag "Player"):
/// - The pad is flat, but the CharacterController's capsule floats a few cm above the floor
///   (its skin width), so the trigger volume is extended upwards at start (Trigger Height).
/// - The CharacterController follows the headset, so this also works when you physically walk.
/// - If the player leaves without an exit event (e.g. teleporting away), it is still detected.
/// </summary>
[RequireComponent(typeof(Collider))]
public class PlayAnimation : MonoBehaviour
{
    public Animator myAnimationController;
    [Tooltip("Tag of the object(s) that trigger the animation.")]
    public string playerTag = "Player";
    [Tooltip("How far (metres) the trigger reaches up above the pad, so a standing player overlaps it.")]
    public float triggerHeight = 2f;
    [Tooltip("Animator bool parameter set while the player is on the pad.")]
    public string parameterName = "jump";

    readonly HashSet<Collider> m_Inside = new HashSet<Collider>();
    Collider m_Trigger;

    void Awake()
    {
        m_Trigger = GetComponent<Collider>();
        m_Trigger.isTrigger = true;

        // Extend a flat box trigger upwards so the CharacterController's capsule reaches it.
        var box = m_Trigger as BoxCollider;
        if (box != null && triggerHeight > 0f)
        {
            float localHeight = triggerHeight / Mathf.Max(0.0001f, Mathf.Abs(transform.lossyScale.y));
            box.size = new Vector3(box.size.x, box.size.y + localHeight, box.size.z);
            box.center = new Vector3(box.center.x, box.center.y + localHeight / 2f, box.center.z);
        }

        // A kinematic rigidbody gives reliable trigger events with the CharacterController
        // without being pushed around by physics.
        var rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
    }

    void OnTriggerEnter(Collider other)
    {
        if (!IsPlayer(other)) return;
        m_Inside.Add(other);
        SetJump(true);
    }

    // Catches a player who arrives without an Enter event (e.g. after a teleport).
    void OnTriggerStay(Collider other)
    {
        if (m_Inside.Contains(other) || !IsPlayer(other)) return;
        m_Inside.Add(other);
        SetJump(true);
    }

    void OnTriggerExit(Collider other)
    {
        if (m_Inside.Remove(other) && m_Inside.Count == 0) SetJump(false);
    }

    void Update()
    {
        // No OnTriggerExit is sent when a collider is disabled or teleported away, so check.
        if (m_Inside.Count == 0) return;
        m_Inside.RemoveWhere(c => c == null || !c.enabled || !c.gameObject.activeInHierarchy
                                  || !c.bounds.Intersects(m_Trigger.bounds));
        if (m_Inside.Count == 0) SetJump(false);
    }

    bool IsPlayer(Collider other)
    {
        // The XR Origin's CharacterController is a Collider, so tag checks work on it directly.
        return other.CompareTag(playerTag);
    }

    void SetJump(bool value)
    {
        if (myAnimationController != null)
            myAnimationController.SetBool(parameterName, value);
    }
}
