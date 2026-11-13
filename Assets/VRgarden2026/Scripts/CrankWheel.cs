using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// A simple VR crank. Grab the handle (grip) and move your hand in a circle:
/// the crank follows the angle of your hand around its axis.
/// The crank can turn several times; the total angle is clamped between Min and Max
/// and exposed as a 0..1 value (and an event) to drive other objects.
/// Put this on the rotating part of the crank (arm + handle); its parent is the pivot.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class CrankWheel : XRBaseInteractable
{
    [Header("Crank")]
    [Tooltip("Rotation axis, in the parent's (pivot's) local space.")]
    [SerializeField] Vector3 m_LocalAxis = Vector3.forward;
    [Tooltip("Total angle range in degrees. 1080 = three full turns.")]
    [SerializeField] float m_MinAngle = 0f;
    [SerializeField] float m_MaxAngle = 1080f;
    [SerializeField] float m_Angle = 0f;
    [Tooltip("Ignore the hand when it is this close to the axis (angle becomes unstable).")]
    [SerializeField] float m_MinRadius = 0.03f;

    [Header("Feedback")]
    [Tooltip("Small haptic tick every N degrees while turning (0 = off).")]
    [SerializeField] float m_HapticStepDegrees = 30f;
    [SerializeField, Range(0f, 1f)] float m_HapticAmplitude = 0.2f;

    [Header("Output")]
    public UnityEvent<float> onValueChanged = new UnityEvent<float>();

    /// <summary>0 at Min Angle, 1 at Max Angle.</summary>
    public float value => Mathf.InverseLerp(m_MinAngle, m_MaxAngle, m_Angle);
    public float angle => m_Angle;

    IXRSelectInteractor m_Interactor;
    Vector3 m_PrevDirection;
    bool m_HasPrev;
    Quaternion m_StartLocalRotation;
    float m_LastHapticAngle;

    protected override void Awake()
    {
        base.Awake();
        var rb = GetComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        m_StartLocalRotation = transform.localRotation;
        ApplyRotation();
    }

    Vector3 AxisWorld => transform.parent != null
        ? transform.parent.TransformDirection(m_LocalAxis).normalized
        : m_LocalAxis.normalized;

    Vector3 PivotWorld => transform.parent != null ? transform.parent.position : transform.position;

    protected override void OnSelectEntered(SelectEnterEventArgs args)
    {
        base.OnSelectEntered(args);
        m_Interactor = args.interactorObject;
        m_HasPrev = TryGetHandDirection(out m_PrevDirection);
        m_LastHapticAngle = m_Angle;
    }

    protected override void OnSelectExited(SelectExitEventArgs args)
    {
        base.OnSelectExited(args);
        if (args.interactorObject == m_Interactor) m_Interactor = null;
        m_HasPrev = false;
    }

    public override void ProcessInteractable(XRInteractionUpdateOrder.UpdatePhase updatePhase)
    {
        base.ProcessInteractable(updatePhase);
        if (updatePhase != XRInteractionUpdateOrder.UpdatePhase.Dynamic || m_Interactor == null)
            return;

        if (!TryGetHandDirection(out var direction))
            return;

        if (m_HasPrev)
        {
            float delta = Vector3.SignedAngle(m_PrevDirection, direction, AxisWorld);
            SetAngle(m_Angle + delta);
        }
        m_PrevDirection = direction;
        m_HasPrev = true;
    }

    bool TryGetHandDirection(out Vector3 direction)
    {
        direction = Vector3.zero;
        if (m_Interactor == null) return false;
        Vector3 hand = m_Interactor.GetAttachTransform(this).position;
        direction = Vector3.ProjectOnPlane(hand - PivotWorld, AxisWorld);
        return direction.magnitude >= m_MinRadius;
    }

    /// <summary>Set the crank angle in degrees (clamped). Also usable from other scripts.</summary>
    public void SetAngle(float newAngle)
    {
        newAngle = Mathf.Clamp(newAngle, m_MinAngle, m_MaxAngle);
        if (Mathf.Approximately(newAngle, m_Angle)) return;
        m_Angle = newAngle;
        ApplyRotation();
        onValueChanged.Invoke(value);

        if (m_HapticStepDegrees > 0f && Mathf.Abs(m_Angle - m_LastHapticAngle) >= m_HapticStepDegrees)
        {
            m_LastHapticAngle = m_Angle;
            if (m_Interactor is XRBaseInputInteractor input)
                input.SendHapticImpulse(m_HapticAmplitude, 0.03f);
        }
    }

    void ApplyRotation()
    {
        transform.localRotation = Quaternion.AngleAxis(m_Angle, m_LocalAxis.normalized) * m_StartLocalRotation;
    }
}
