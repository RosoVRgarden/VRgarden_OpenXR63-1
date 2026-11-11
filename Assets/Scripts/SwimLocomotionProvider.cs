using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;

/// <summary>
/// Breaststroke-style swimming for an XRI 3 XR Origin.
/// While the body is inside the "Water" volume, hold the grip buttons and
/// pull/sweep your controllers: the rig is pushed opposite to your hand motion
/// (like pushing water away). Release the grips to bring your hands forward
/// again without moving backwards (recovery phase).
/// Gravity of the Continuous/Dynamic Move Provider is switched off while in water.
/// </summary>
[AddComponentMenu("XR/Locomotion/Swim Locomotion Provider")]
public class SwimLocomotionProvider : LocomotionProvider
{
    [Header("Water")]
    [Tooltip("Objects with this tag are water: you swim inside any of their trigger colliders.")]
    [SerializeField] string m_WaterTag = "water";
    [Tooltip("Optional extra water volume that isn't tagged.")]
    [SerializeField] Collider m_WaterVolume;
    [Tooltip("Keep the chest just below the water surface so the head floats above it.")]
    [SerializeField] bool m_StayBelowSurface = true;
    [SerializeField] float m_SurfaceMargin = 0.05f;

    [Header("Controllers")]
    [SerializeField] Transform m_LeftHand;
    [SerializeField] Transform m_RightHand;
    [Tooltip("Grip value (float) of the left controller. Falls back to the XR device grip if not set.")]
    [SerializeField] InputActionProperty m_LeftStrokeInput;
    [Tooltip("Grip value (float) of the right controller. Falls back to the XR device grip if not set.")]
    [SerializeField] InputActionProperty m_RightStrokeInput;
    [Tooltip("If on, a hand only pushes while its grip is held (stroke) and not while released (recovery).")]
    [SerializeField] bool m_RequireGrip = true;
    [SerializeField, Range(0.05f, 1f)] float m_GripThreshold = 0.5f;

    [Header("Stroke physics")]
    [Tooltip("How much of the hand speed is converted into body acceleration.")]
    [SerializeField] float m_StrokePower = 1.5f;
    [Tooltip("Hand speeds below this (m/s) are ignored, so small jitters don't move you.")]
    [SerializeField] float m_MinHandSpeed = 0.4f;
    [SerializeField] float m_MaxSwimSpeed = 3f;
    [Tooltip("Higher = you glide less after each stroke.")]
    [SerializeField] float m_WaterDrag = 1.2f;
    [Tooltip("Upward (+) or downward (-) acceleration in water (m/s²). Positive = you float back up to the surface (head out of the water) when you stop swimming. 0 = you stay where you are.")]
    [SerializeField] float m_Buoyancy = 0f;
    [SerializeField] bool m_AllowVerticalSwimming = true;

    [Header("Other locomotion")]
    [Tooltip("Move provider whose gravity is suspended in water (auto-found if empty).")]
    [SerializeField] ContinuousMoveProvider m_MoveProvider;
    [Tooltip("Gravity Provider suspended while in water (auto-found if empty).")]
    [SerializeField] GravityProvider m_GravityProvider;
    [Tooltip("Jump Provider disabled while in water (auto-found if empty).")]
    [SerializeField] JumpProvider m_JumpProvider;
    [Tooltip("Also disable joystick movement while swimming.")]
    [SerializeField] bool m_DisableJoystickInWater = false;

    [Header("Events")]
    public UnityEvent onEnterWater;
    public UnityEvent onExitWater;

    public bool isInWater { get; private set; }
    public Vector3 swimVelocity => m_Velocity;

    XROrigin m_XROrigin;
    readonly System.Collections.Generic.List<Collider> m_Waters = new System.Collections.Generic.List<Collider>();
    Collider m_CurrentWater;
    float m_NextWaterRefresh;
    CharacterController m_CharacterController;
    readonly XROriginMovement m_Movement = new XROriginMovement();
    Vector3 m_Velocity;
    Vector3 m_PrevLeft, m_PrevRight;
    bool m_HasPrev;
    bool m_MoveProviderHadGravity;
    bool m_MoveProviderWasEnabled;
    GravityProvider[] m_Gravities = new GravityProvider[0];
    JumpProvider[] m_Jumps = new JumpProvider[0];
    bool[] m_GravityHad = new bool[0];
    bool[] m_JumpWasEnabled = new bool[0];

    protected override void Awake()
    {
        base.Awake();
        m_XROrigin = GetComponentInParent<XROrigin>();
        if (m_XROrigin == null && mediator != null)
            m_XROrigin = mediator.GetComponentInParent<XROrigin>();
        if (m_XROrigin != null)
            m_CharacterController = m_XROrigin.GetComponent<CharacterController>();

        if (m_MoveProvider == null && m_XROrigin != null)
            m_MoveProvider = m_XROrigin.GetComponentInChildren<ContinuousMoveProvider>();
        if (m_GravityProvider == null && m_XROrigin != null)
            m_GravityProvider = m_XROrigin.GetComponentInChildren<GravityProvider>();
        if (m_JumpProvider == null && m_XROrigin != null)
            m_JumpProvider = m_XROrigin.GetComponentInChildren<JumpProvider>();

        // All of them: if an XR Origin has two Gravity Providers, the second one would pull you under water.
        if (m_XROrigin != null)
        {
            m_Gravities = m_XROrigin.GetComponentsInChildren<GravityProvider>(true);
            m_Jumps = m_XROrigin.GetComponentsInChildren<JumpProvider>(true);
        }
        if (m_GravityProvider != null && System.Array.IndexOf(m_Gravities, m_GravityProvider) < 0) m_Gravities = AddTo(m_Gravities, m_GravityProvider);
        if (m_JumpProvider != null && System.Array.IndexOf(m_Jumps, m_JumpProvider) < 0) m_Jumps = AddTo(m_Jumps, m_JumpProvider);
        m_GravityHad = new bool[m_Gravities.Length];
        m_JumpWasEnabled = new bool[m_Jumps.Length];

        RefreshWater();
        if (m_Waters.Count == 0)
            Debug.LogWarning($"[Swim] No water found: tag the water's trigger collider '{m_WaterTag}'.", this);
    }

    protected virtual void OnEnable()
    {
        // Actions coming from an Input Action asset are enabled by the Input Action Manager;
        // only enable actions defined directly in the inspector.
        if (m_LeftStrokeInput.reference == null) m_LeftStrokeInput.action?.Enable();
        if (m_RightStrokeInput.reference == null) m_RightStrokeInput.action?.Enable();
    }

    protected virtual void OnDisable()
    {
        if (m_LeftStrokeInput.reference == null) m_LeftStrokeInput.action?.Disable();
        if (m_RightStrokeInput.reference == null) m_RightStrokeInput.action?.Disable();
        if (isInWater) SetInWater(false);
    }

    void Update()
    {
        if (m_XROrigin == null || m_LeftHand == null || m_RightHand == null)
            return;

        if (Time.time >= m_NextWaterRefresh) RefreshWater();   // picks up water added or removed at runtime
        Collider water = WaterAt(BodyPoint());
        if (water != null) m_CurrentWater = water;
        bool inWater = water != null;
        if (inWater != isInWater) SetInWater(inWater);

        if (!isInWater)
        {
            m_HasPrev = false;
            m_Velocity = Vector3.zero;
            if (locomotionState == LocomotionState.Moving) TryEndLocomotion();
            return;
        }

        float dt = Time.deltaTime;
        if (dt <= Mathf.Epsilon) return;

        // Hand positions in rig space, so our own movement doesn't feed back into the stroke.
        Transform originT = m_XROrigin.transform;
        Vector3 left = originT.InverseTransformPoint(m_LeftHand.position);
        Vector3 right = originT.InverseTransformPoint(m_RightHand.position);

        if (m_HasPrev)
        {
            Vector3 accelLocal = HandThrust(left, m_PrevLeft, IsStroking(m_LeftStrokeInput, true), dt)
                               + HandThrust(right, m_PrevRight, IsStroking(m_RightStrokeInput, false), dt);
            Vector3 accel = originT.TransformDirection(accelLocal);
            if (!m_AllowVerticalSwimming) accel.y = 0f;
            m_Velocity += accel * dt;
        }
        m_PrevLeft = left;
        m_PrevRight = right;
        m_HasPrev = true;

        m_Velocity.y += m_Buoyancy * dt;
        m_Velocity *= Mathf.Exp(-m_WaterDrag * dt);           // water resistance -> glide
        m_Velocity = Vector3.ClampMagnitude(m_Velocity, m_MaxSwimSpeed);

        Vector3 motion = m_Velocity * dt;

        if (m_StayBelowSurface && m_CurrentWater != null)
        {
            float maxY = m_CurrentWater.bounds.max.y - m_SurfaceMargin - BodyPoint().y;
            if (motion.y > maxY)
            {
                motion.y = Mathf.Max(0f, maxY);
                if (m_Velocity.y > 0f) m_Velocity.y = 0f;
            }
        }

        if (motion.sqrMagnitude < 1e-8f)
        {
            if (locomotionState == LocomotionState.Moving) TryEndLocomotion();
            return;
        }

        if (locomotionState != LocomotionState.Moving && !TryStartLocomotionImmediately())
            return;

        m_Movement.motion = motion;
        TryQueueTransformation(m_Movement);
    }

    Vector3 HandThrust(Vector3 current, Vector3 previous, bool stroking, float dt)
    {
        if (!stroking) return Vector3.zero;
        Vector3 handVelocity = (current - previous) / dt;
        if (handVelocity.magnitude < m_MinHandSpeed) return Vector3.zero;
        // Pushing water backwards moves you forwards.
        return -handVelocity * m_StrokePower;
    }

    bool IsStroking(InputActionProperty input, bool isLeft)
    {
        if (!m_RequireGrip) return true;

        float value = 0f;
        var action = input.action;
        if (action != null && action.enabled)
        {
            value = action.ReadValue<float>();
        }
        else
        {
            var node = isLeft ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand;
            var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
            if (device.isValid) device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.grip, out value);
        }
        return value >= m_GripThreshold;
    }

    Vector3 BodyPoint()
    {
        if (m_CharacterController != null)
            return m_CharacterController.transform.TransformPoint(m_CharacterController.center);
        return m_XROrigin.Camera != null ? m_XROrigin.Camera.transform.position : m_XROrigin.transform.position;
    }

    /// <summary>All trigger colliders on objects tagged as water (plus the optional extra volume).</summary>
    void RefreshWater()
    {
        m_NextWaterRefresh = Time.time + 1f;
        m_Waters.Clear();
        if (m_WaterVolume != null) m_Waters.Add(m_WaterVolume);
        GameObject[] tagged;
        try { tagged = GameObject.FindGameObjectsWithTag(m_WaterTag); }
        catch (UnityException) { tagged = new GameObject[0]; }   // tag not defined in the project
        foreach (var go in tagged)
            foreach (var c in go.GetComponentsInChildren<Collider>())
                if (c.isTrigger && !m_Waters.Contains(c)) m_Waters.Add(c);
    }

    Collider WaterAt(Vector3 point)
    {
        foreach (var c in m_Waters)
            if (c != null && IsInside(c, point)) return c;
        return null;
    }

    static T[] AddTo<T>(T[] array, T item)
    {
        var list = new System.Collections.Generic.List<T>(array) { item };
        return list.ToArray();
    }

    static bool IsInside(Collider col, Vector3 point)
    {
        if (!col.enabled || !col.gameObject.activeInHierarchy) return false;
        if (!col.bounds.Contains(point)) return false;
        return (col.ClosestPoint(point) - point).sqrMagnitude < 1e-6f;
    }

    void SetInWater(bool value)
    {
        isInWater = value;

        for (int i = 0; i < m_Gravities.Length; i++)
        {
            var g = m_Gravities[i];
            if (g == null) continue;
            if (value)
            {
                m_GravityHad[i] = g.useGravity;
                g.useGravity = false;
                g.ResetFallForce();   // don't keep falling speed into the water
            }
            else
            {
                g.ResetFallForce();
                g.useGravity = m_GravityHad[i];
            }
        }

        for (int i = 0; i < m_Jumps.Length; i++)
        {
            var j = m_Jumps[i];
            if (j == null) continue;
            if (value)
            {
                m_JumpWasEnabled[i] = j.enabled;
                j.enabled = false;
            }
            else j.enabled = m_JumpWasEnabled[i];
        }

        if (m_MoveProvider != null)
        {
#pragma warning disable 618 // legacy gravity on the move provider (used when there is no Gravity Provider)
            if (value)
            {
                m_MoveProviderHadGravity = m_MoveProvider.useGravity;
                m_MoveProvider.useGravity = false;
                m_MoveProviderWasEnabled = m_MoveProvider.enabled;
                if (m_DisableJoystickInWater) m_MoveProvider.enabled = false;
            }
            else
            {
                m_MoveProvider.useGravity = m_MoveProviderHadGravity;
                if (m_DisableJoystickInWater) m_MoveProvider.enabled = m_MoveProviderWasEnabled;
            }
#pragma warning restore 618
        }

        m_HasPrev = false;
        if (value) onEnterWater?.Invoke();
        else onExitWater?.Invoke();
    }
}
