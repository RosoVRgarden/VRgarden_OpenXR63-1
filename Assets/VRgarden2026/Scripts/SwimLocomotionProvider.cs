using Unity.XR.CoreUtils;
using System.Collections;
using System.Linq;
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
    [Tooltip("Keep the body in the water so only the head floats above it.")]
    [SerializeField] bool m_StayBelowSurface = true;
    [Tooltip("Height of the eyes above the water surface while floating (m). Lower = deeper in the water; 0 = eyes at the surface. Can be changed during Play.")]
    [SerializeField, Range(-0.3f, 0.4f)] float m_HeadAboveWater = 0.15f;
    [Tooltip("How fast you sink down to that height if you are higher (m/s).")]
    [SerializeField] float m_SinkSpeed = 0.5f;

    [Header("Getting out")]
    [Tooltip("Objects you can climb out onto (the floor, a jetty, the shore). Same tag as for the boat.")]
    [SerializeField] string m_SurfaceTag = "surface";
    [Tooltip("Button to get out of the water: B or Y on Quest, trackpad click on Vive (either hand).")]
    [SerializeField] InputActionProperty m_ExitInput = new InputActionProperty(new InputAction("Exit Water", InputActionType.Button));
    [Tooltip("Speed of the automatic swim to the shore (m/s).")]
    [SerializeField] float m_ExitSpeed = 1f;
    [Tooltip("Time to reach full speed (s): a smooth start is more comfortable in VR.")]
    [SerializeField] float m_ExitEaseInTime = 0.5f;
    [Tooltip("Distance over which you slow down before reaching the shore (m).")]
    [SerializeField] float m_ExitEaseOutDistance = 0.4f;
    [Tooltip("How far onto the shore you are placed when you get out.")]
    [SerializeField] float m_StepInDistance = 0.6f;
    [Tooltip("How far the nearest shore is searched for.")]
    [SerializeField] float m_MaxShoreSearch = 50f;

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

    [Header("Diving")]
    [Tooltip("Hold the grips without moving the hands to go down; hold a trigger to go up (never above the floating height).")]
    [SerializeField] bool m_AllowDiving = true;
    [Tooltip("Speed of going down (m/s).")]
    [SerializeField] float m_DiveSpeed = 0.6f;
    [Tooltip("Speed of going up (m/s).")]
    [SerializeField] float m_RiseSpeed = 0.8f;
    [Tooltip("How long the grips must be held with the hands still before you start going down (s), so short pauses in a stroke don't sink you.")]
    [SerializeField] float m_DiveDelay = 0.3f;
    [Tooltip("Buoyancy only works this close to the floating height (m): deeper, you stay at your depth until you rise with the trigger.")]
    [SerializeField] float m_FloatZone = 0.5f;
    [Tooltip("Button to go up: either trigger, Quest and Vive.")]
    [SerializeField] InputActionProperty m_UpInput = new InputActionProperty(new InputAction("Swim Up", InputActionType.Button));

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
    public bool isGettingOut => m_Exiting;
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
    float m_StillGripTime;
    bool m_Exiting, m_JumpRestorePending, m_PrevExitDevice, m_CCWasEnabled;
    float m_ExitTime, m_EnterTime;
    Vector3 m_ExitEdge, m_ExitLanding;

    void Reset()
    {
        AddDefaultExitBindings();
        AddDefaultUpBindings();
    }

    void AddDefaultUpBindings()
    {
        var u = m_UpInput.action;
        if (m_UpInput.reference != null || u == null || u.bindings.Count > 0) return;
        u.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
        u.AddBinding("<XRController>{RightHand}/{TriggerButton}");
    }

    void AddDefaultExitBindings()
    {
        var a = m_ExitInput.action;
        if (m_ExitInput.reference != null || a == null || a.bindings.Count > 0) return;
        a.AddBinding("<XRController>{RightHand}/{SecondaryButton}");      // B
        a.AddBinding("<XRController>{LeftHand}/{SecondaryButton}");       // Y
        a.AddBinding("<ViveController>{RightHand}/trackpadClicked");
        a.AddBinding("<ViveController>{LeftHand}/trackpadClicked");
    }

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

        AddDefaultExitBindings();
        AddDefaultUpBindings();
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
        if (m_ExitInput.reference == null) m_ExitInput.action?.Enable();
        if (m_UpInput.reference == null) m_UpInput.action?.Enable();
    }

    protected virtual void OnDisable()
    {
        if (m_LeftStrokeInput.reference == null) m_LeftStrokeInput.action?.Disable();
        if (m_RightStrokeInput.reference == null) m_RightStrokeInput.action?.Disable();
        if (m_ExitInput.reference == null) m_ExitInput.action?.Disable();
        if (m_UpInput.reference == null) m_UpInput.action?.Disable();
        if (m_Exiting) StopExit();
        if (isInWater) SetInWater(false);
        if (m_JumpRestorePending) RestoreJumps();
    }

    static readonly RaycastHit[] s_Hits = new RaycastHit[16];

    void Update()
    {
        if (m_XROrigin == null || m_LeftHand == null || m_RightHand == null)
            return;

        // Jumping comes back only once the exit button is released, so the same press doesn't make you jump.
        if (m_JumpRestorePending && !ExitHeld()) RestoreJumps();

        if (m_Exiting)
        {
            ExitUpdate(Time.deltaTime);
            return;
        }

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

        if (ExitPressed() && Time.time - m_EnterTime > 0.5f && TryGetOut()) return;

        // Hand positions in rig space, so our own movement doesn't feed back into the stroke.
        Transform originT = m_XROrigin.transform;
        Vector3 left = originT.InverseTransformPoint(m_LeftHand.position);
        Vector3 right = originT.InverseTransformPoint(m_RightHand.position);

        bool gripL = IsStroking(m_LeftStrokeInput, true), gripR = IsStroking(m_RightStrokeInput, false);
        bool handsMoving = false;
        if (m_HasPrev)
        {
            handsMoving = (left - m_PrevLeft).magnitude / dt >= m_MinHandSpeed || (right - m_PrevRight).magnitude / dt >= m_MinHandSpeed;
            Vector3 accelLocal = HandThrust(left, m_PrevLeft, gripL, dt)
                               + HandThrust(right, m_PrevRight, gripR, dt);
            Vector3 accel = originT.TransformDirection(accelLocal);
            if (!m_AllowVerticalSwimming) accel.y = 0f;
            m_Velocity += accel * dt;
        }
        m_PrevLeft = left;
        m_PrevRight = right;
        m_HasPrev = true;

        m_Velocity *= Mathf.Exp(-m_WaterDrag * dt);           // water resistance -> glide
        m_Velocity = Vector3.ClampMagnitude(m_Velocity, m_MaxSwimSpeed);

        // Diving: grips held with the hands still -> down; trigger -> up. Otherwise buoyancy, only near the floating height.
        bool gripsStill = m_RequireGrip && (gripL || gripR) && !handsMoving;
        m_StillGripTime = gripsStill ? m_StillGripTime + dt : 0f;
        bool goUp = m_AllowDiving && UpHeld();
        bool goDown = m_AllowDiving && !goUp && m_StillGripTime >= m_DiveDelay;
        float floatY = m_CurrentWater != null ? m_CurrentWater.bounds.max.y + m_HeadAboveWater : HeadY();
        if (goUp) m_Velocity.y = Mathf.MoveTowards(m_Velocity.y, m_RiseSpeed, 3f * dt);
        else if (goDown) m_Velocity.y = Mathf.MoveTowards(m_Velocity.y, -m_DiveSpeed, 3f * dt);
        else if (!m_AllowDiving || HeadY() > floatY - m_FloatZone) m_Velocity.y += m_Buoyancy * dt;

        Vector3 motion = m_Velocity * dt;

        if (m_StayBelowSurface && m_CurrentWater != null)
        {
            // The eyes float at Head Above Water: never higher; if higher (e.g. the setting was lowered), sink gently.
            float maxY = m_CurrentWater.bounds.max.y + m_HeadAboveWater - HeadY();
            if (motion.y > maxY)
            {
                motion.y = maxY >= 0f ? maxY : Mathf.Max(maxY, -m_SinkSpeed * dt);
                if (m_Velocity.y > 0f) m_Velocity.y = 0f;
            }
        }

        if (m_CurrentWater != null && motion.y < 0f)
        {
            // Never swim out through the bottom of the water volume (it may have no solid floor).
            float bottom = m_CharacterController != null ? BodyPoint().y - m_CharacterController.height * 0.5f : HeadY() - 1.6f;
            float minY = m_CurrentWater.bounds.min.y + 0.05f - bottom;
            if (motion.y < minY) { motion.y = Mathf.Min(0f, minY); if (m_Velocity.y < 0f) m_Velocity.y = 0f; }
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

    float HeadY() => m_XROrigin.Camera != null ? m_XROrigin.Camera.transform.position.y : BodyPoint().y + 0.6f;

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
                if (!m_JumpRestorePending) m_JumpWasEnabled[i] = j.enabled;   // still waiting from the last exit: keep the saved state
                j.enabled = false;
            }
            else if (!ExitHeld()) j.enabled = m_JumpWasEnabled[i];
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

        if (value) m_JumpRestorePending = false;
        else if (ExitHeld()) m_JumpRestorePending = true;
        if (value) m_EnterTime = Time.time;

        m_HasPrev = false;
        if (value) onEnterWater?.Invoke();
        else onExitWater?.Invoke();
    }

    // ---------------------------------------------------------------- getting out

    /// <summary>Swims to the nearest shore tagged as surface and steps out onto it. Returns false if there is none.</summary>
    public bool TryGetOut()
    {
        if (!isInWater || m_Exiting) return false;
        Vector3 body = BodyPoint();
        float waterTop = m_CurrentWater != null ? m_CurrentWater.bounds.max.y : body.y;
        if (!NearestSurface(body, waterTop, out m_ExitEdge))
        {
            Debug.Log($"[Swim] No object tagged '{m_SurfaceTag}' within {m_MaxShoreSearch} m: swim to a ramp or ladder to get out.", this);
            return false;
        }

        // A step onto the shore, away from the water.
        Vector3 dir = m_ExitEdge - body;
        dir.y = 0f;
        dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.ProjectOnPlane(m_XROrigin.Camera.transform.forward, Vector3.up).normalized;
        m_ExitLanding = m_ExitEdge + dir * m_StepInDistance;
        // The nearest ground under the landing (not the player); reused buffer, no allocation.
        int n = Physics.RaycastNonAlloc(m_ExitLanding + Vector3.up * 2f, Vector3.down, s_Hits, 4f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var hit = s_Hits[i];
            if (hit.distance >= best || hit.collider.GetComponentInParent<XROrigin>() != null) continue;
            best = hit.distance;
            m_ExitLanding.y = hit.point.y;
        }

        m_Exiting = true;
        m_ExitTime = 0f;
        m_Velocity = Vector3.zero;
        if (m_CharacterController != null)
        {
            m_CCWasEnabled = m_CharacterController.enabled;
            m_CharacterController.enabled = false;   // glide up to the edge without bumping into it
        }
        if (locomotionState != LocomotionState.Moving) TryStartLocomotionImmediately();
        return true;
    }

    void ExitUpdate(float dt)
    {
        if (dt <= Mathf.Epsilon) return;
        m_ExitTime += dt;
        Vector3 body = BodyPoint();
        Vector3 to = m_ExitEdge - body;
        to.y = 0f;
        float remaining = to.magnitude;
        if (remaining > 0.001f)
        {
            float easeIn = Mathf.SmoothStep(0f, 1f, m_ExitTime / Mathf.Max(0.01f, m_ExitEaseInTime));
            float easeOut = Mathf.Max(0.2f, Mathf.SmoothStep(0f, 1f, remaining / Mathf.Max(0.01f, m_ExitEaseOutDistance)));
            float step = Mathf.Min(remaining, m_ExitSpeed * easeIn * easeOut * dt);
            m_XROrigin.transform.position += to / remaining * step;
            if (remaining - step > 0.001f) return;
        }

        // At the edge: step out, standing on the shore.
        Transform cam = m_XROrigin.Camera.transform;
        Transform o = m_XROrigin.transform;
        o.position += new Vector3(m_ExitLanding.x - cam.position.x, 0f, m_ExitLanding.z - cam.position.z);
        o.position = new Vector3(o.position.x, m_ExitLanding.y, o.position.z);
        StopExit();
        if (isInWater) SetInWater(false);
    }

    void StopExit()
    {
        m_Exiting = false;
        m_Velocity = Vector3.zero;
        if (m_CharacterController != null) m_CharacterController.enabled = m_CCWasEnabled;
        if (locomotionState == LocomotionState.Moving) TryEndLocomotion();
    }

    void RestoreJumps()
    {
        m_JumpRestorePending = false;
        for (int i = 0; i < m_Jumps.Length; i++)
            if (m_Jumps[i] != null) m_Jumps[i].enabled = m_JumpWasEnabled[i];
    }

    /// <summary>Closest point (horizontally) on a collider tagged as surface that is not under the water.</summary>
    bool NearestSurface(Vector3 from, float waterTop, out Vector3 point)
    {
        point = Vector3.zero;
        float best = float.MaxValue;
        GameObject[] tagged;
        try { tagged = GameObject.FindGameObjectsWithTag(m_SurfaceTag); }
        catch (UnityException) { tagged = new GameObject[0]; }
        foreach (var go in tagged)
            foreach (var col in go.GetComponentsInChildren<Collider>())
            {
                if (!col.enabled || col.isTrigger) continue;
                if (col.bounds.max.y < waterTop - 0.3f) continue;   // a floor under the water is not a way out
                Vector3 cp = CanUseClosestPoint(col) ? col.ClosestPoint(from) : col.ClosestPointOnBounds(from);
                float d = Vector2.Distance(new Vector2(cp.x, cp.z), new Vector2(from.x, from.z));
                if (d < best)
                {
                    best = d;
                    point = cp;
                }
            }
        return best <= m_MaxShoreSearch;
    }

    static bool CanUseClosestPoint(Collider c) =>
        c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex);

    bool ExitPressed()
    {
        var a = m_ExitInput.action;
        if (a != null && a.enabled && a.bindings.Count > 0) return a.WasPressedThisFrame();
        bool now = ExitHeldDevice();
        bool pressed = now && !m_PrevExitDevice;
        m_PrevExitDevice = now;
        return pressed;
    }

    bool UpHeld()
    {
        var a = m_UpInput.action;
        if (a != null && a.enabled && a.bindings.Count > 0) return a.IsPressed();
        return TriggerHeld(UnityEngine.XR.XRNode.LeftHand) || TriggerHeld(UnityEngine.XR.XRNode.RightHand);
    }

    static bool TriggerHeld(UnityEngine.XR.XRNode node)
    {
        var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
        return device.isValid && device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool b) && b;
    }

    bool ExitHeld()
    {
        var a = m_ExitInput.action;
        if (a != null && a.enabled && a.bindings.Count > 0) return a.IsPressed();
        return ExitHeldDevice();
    }

    static bool ExitHeldDevice() =>
        PrimaryHeld(UnityEngine.XR.XRNode.RightHand) || PrimaryHeld(UnityEngine.XR.XRNode.LeftHand);

    static bool PrimaryHeld(UnityEngine.XR.XRNode node)
    {
        var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
        return device.isValid && device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool b) && b;
    }
}
