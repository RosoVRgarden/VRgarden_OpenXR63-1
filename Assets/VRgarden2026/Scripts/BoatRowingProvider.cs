using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;

/// <summary>
/// Rowing locomotion for an XRI 3 XR Origin.
/// Walk into a boat (an object tagged "boat" with a RowingBoat): you sit down low, facing the bow,
/// and the other locomotion (move, turn, jump, gravity, swim, climb) is switched off.
/// Take both oars (hold both grips): the boat pushes off the shore so the oars are clear, then pull the controllers
/// towards you to row; pull harder with one hand to turn.
/// Press A (Quest) or the trackpad (Vive): the boat goes back to the nearest object tagged "surface" on its own,
/// then you step out onto it.
/// </summary>
[AddComponentMenu("XR/Locomotion/Boat Rowing Provider")]
public class BoatRowingProvider : LocomotionProvider
{
    [Header("Tags")]
    [SerializeField] string m_BoatTag = "boat";
    [Tooltip("Objects you can step out onto (e.g. the floor or a jetty).")]
    [SerializeField] string m_SurfaceTag = "surface";

    [Header("Controllers")]
    [SerializeField] Transform m_LeftHand;
    [SerializeField] Transform m_RightHand;
    [Tooltip("Grip value (float) of the left controller. Uses the XR device grip if empty.")]
    [SerializeField] InputActionProperty m_LeftGripInput;
    [Tooltip("Grip value (float) of the right controller. Uses the XR device grip if empty.")]
    [SerializeField] InputActionProperty m_RightGripInput;
    [SerializeField, Range(0.05f, 1f)] float m_GripThreshold = 0.5f;
    [Tooltip("Button to step out of the boat: B or Y on Quest, trackpad click on Vive (either hand).")]
    [SerializeField] InputActionProperty m_ExitInput = new InputActionProperty(new InputAction("Exit Boat", InputActionType.Button));
    [Tooltip("Left trigger: the left oar rows forwards. Uses the XR device trigger if empty.")]
    [SerializeField] InputActionProperty m_LeftTriggerInput = new InputActionProperty(new InputAction("Left Oar Forwards", InputActionType.Button, "<XRController>{LeftHand}/{TriggerButton}"));
    [Tooltip("Right trigger: the right oar rows forwards. Uses the XR device trigger if empty.")]
    [SerializeField] InputActionProperty m_RightTriggerInput = new InputActionProperty(new InputAction("Right Oar Forwards", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}"));

    [Header("Seated")]
    [Tooltip("Eye height above the seat while rowing (seated view).")]
    [SerializeField] float m_SeatedEyeHeight = 0.85f;
    [Tooltip("A surface must be this close to the boat to step out.")]
    [SerializeField] float m_MaxExitDistance = 3f;
    [Tooltip("How far onto the surface you are placed when stepping out.")]
    [SerializeField] float m_StepInDistance = 0.6f;

    [Header("Automatic moves")]
    [Tooltip("Open water kept between the hull and the shore after taking the oars, so the oars don't touch it.")]
    [SerializeField] float m_OarClearance = 1.5f;
    [Tooltip("Speed of pushing off and of going back to the shore (m/s).")]
    [SerializeField] float m_AutoSpeed = 0.8f;
    [Tooltip("Time to reach full speed (s): a smooth start is more comfortable in VR.")]
    [SerializeField] float m_EaseInTime = 0.5f;
    [Tooltip("Distance over which the boat slows down before stopping (m).")]
    [SerializeField] float m_EaseOutDistance = 0.4f;
    [Tooltip("How far the boat searches for a shore when the exit button is pressed.")]
    [SerializeField] float m_MaxShoreSearch = 50f;

    [Header("Events")]
    public UnityEvent onBoard;
    public UnityEvent onLeave;

    enum State { Docked, PushingOff, Rowing, ReturningToShore }
    State m_State;
    float m_AutoTime;   // time since the automatic move started (for the ease-in)

    public bool isRowing => m_Boat != null;
    public RowingBoat currentBoat => m_Boat;

    XROrigin m_Origin;
    CharacterController m_CharacterController;
    RowingBoat m_Boat, m_LastBoat;
    readonly List<LocomotionProvider> m_Disabled = new List<LocomotionProvider>();
    RowingBoat[] m_Boats = new RowingBoat[0];
    float m_NextBoatSearch;
    Vector3 m_PrevLeft, m_PrevRight;
    bool m_HasPrev, m_CCWasEnabled;
    float m_BoardTime;
    bool m_PrevExitDevice;

    void Reset()
    {
        AddDefaultExitBindings();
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
        m_Origin = GetComponentInParent<XROrigin>();
        if (m_Origin == null) m_Origin = FindFirstObjectByType<XROrigin>();
        if (m_Origin != null)
        {
            m_CharacterController = m_Origin.GetComponent<CharacterController>();
            if (m_LeftHand == null) m_LeftHand = m_Origin.transform.Find("Camera Offset/Left Hand");
            if (m_RightHand == null) m_RightHand = m_Origin.transform.Find("Camera Offset/Right Hand");
        }
        AddDefaultExitBindings();
    }

    protected virtual void OnEnable()
    {
        if (m_LeftGripInput.reference == null) m_LeftGripInput.action?.Enable();
        if (m_RightGripInput.reference == null) m_RightGripInput.action?.Enable();
        if (m_ExitInput.reference == null) m_ExitInput.action?.Enable();
        if (m_LeftTriggerInput.reference == null) m_LeftTriggerInput.action?.Enable();
        if (m_RightTriggerInput.reference == null) m_RightTriggerInput.action?.Enable();
    }

    protected virtual void OnDisable()
    {
        if (m_Boat != null) Leave(false);
        RestoreLocomotion(true);
        if (m_LeftGripInput.reference == null) m_LeftGripInput.action?.Disable();
        if (m_RightGripInput.reference == null) m_RightGripInput.action?.Disable();
        if (m_ExitInput.reference == null) m_ExitInput.action?.Disable();
        if (m_LeftTriggerInput.reference == null) m_LeftTriggerInput.action?.Disable();
        if (m_RightTriggerInput.reference == null) m_RightTriggerInput.action?.Disable();
    }

    void Update()
    {
        if (m_Origin == null || m_LeftHand == null || m_RightHand == null) return;

        if (m_Boat == null)
        {
            TryBoard();
            return;
        }

        float dt = Time.deltaTime;
        if (dt <= Mathf.Epsilon) return;

        switch (m_State)
        {
            case State.Docked:
                // The first trigger or grip pressed takes the oars and pushes the boat off the shore.
                if (Time.time - m_BoardTime > 0.3f && (IsTriggering(m_LeftTriggerInput, true) || IsTriggering(m_RightTriggerInput, false)
                    || IsGripping(m_LeftGripInput, true) || IsGripping(m_RightGripInput, false)))
                {
                    m_State = State.PushingOff;
                    m_AutoTime = 0f;
                }
                break;

            case State.PushingOff:
                if (!AutoMove(true, dt))
                {
                    m_State = State.Rowing;
                    m_HasPrev = false;
                }
                break;

            case State.Rowing:
                RowUpdate(dt);
                break;

            case State.ReturningToShore:
                if (!AutoMove(false, dt))
                {
                    Leave(true);
                    if (m_Boat != null) m_State = State.Rowing;   // couldn't reach a surface: keep rowing
                }
                return;
        }

        if (Time.time - m_BoardTime > 0.5f && ExitPressed())
        {
            if (NearestSurface(m_Boat.transform.position, m_MaxShoreSearch, out _, out _))
            {
                m_Boat.Stop();
                m_Boat.RestOars();
                m_State = State.ReturningToShore;
                m_AutoTime = 0f;
            }
            else Debug.Log($"[Boat] No object tagged '{m_SurfaceTag}' found: can't go back to the shore.", m_Boat);
        }
    }

    void RowUpdate(float dt)
    {
        // Each oar: trigger = forwards (+1), grip = backwards (-1), both or none = 0.
        float left = Side(IsTriggering(m_LeftTriggerInput, true), IsGripping(m_LeftGripInput, true));
        float right = Side(IsTriggering(m_RightTriggerInput, false), IsGripping(m_RightGripInput, false));

        Transform bt = m_Boat.transform;
        m_Boat.Drive(left, right, dt, out Vector3 deltaPos, out float deltaYaw);

        // Carry the player with the boat (no parenting, like the lift).
        Transform o = m_Origin.transform;
        if (deltaYaw != 0f) o.RotateAround(bt.position - deltaPos, Vector3.up, deltaYaw);
        o.position += deltaPos;

        m_Boat.PointOars(m_LeftHand, m_RightHand);
    }

    static float Side(bool trigger, bool grip) => trigger == grip ? 0f : trigger ? 1f : -1f;

    /// <summary>
    /// Moves the boat (and the player) straight away from the nearest surface until the oars are clear,
    /// or towards it until the hull touches. Returns false when the move is finished.
    /// </summary>
    bool AutoMove(bool away, float dt)
    {
        Transform bt = m_Boat.transform;
        if (!NearestSurface(bt.position, m_MaxShoreSearch, out Vector3 shore, out float distance)) return false;
        Vector3 dir = bt.position - shore;
        dir.y = 0f;
        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : bt.right;
        float gap = distance - m_Boat.ExtentAlong(dir);   // open water between hull and shore

        float remaining = away ? m_OarClearance - gap : gap - 0.03f;
        if (remaining <= 0.005f) return false;
        // Smooth start, steady speed, smooth stop (S-curves at both ends).
        m_AutoTime += dt;
        float easeIn = Mathf.SmoothStep(0f, 1f, m_AutoTime / Mathf.Max(0.01f, m_EaseInTime));
        float easeOut = Mathf.Max(0.2f, Mathf.SmoothStep(0f, 1f, remaining / Mathf.Max(0.01f, m_EaseOutDistance)));
        float step = Mathf.Min(remaining, m_AutoSpeed * easeIn * easeOut * dt);
        Vector3 delta = (away ? dir : -dir) * step;
        if (!m_Boat.TryMove(delta)) return false;            // open water ends or the hull touches the shore
        m_Origin.transform.position += delta;
        return true;
    }

    // ---------------------------------------------------------------- boarding

    void TryBoard()
    {
        if (Time.time >= m_NextBoatSearch)
        {
            m_NextBoatSearch = Time.time + 1f;
            m_Boats = FindTagged(m_BoatTag).Select(go => go.GetComponentInParent<RowingBoat>() ?? go.GetComponentInChildren<RowingBoat>())
                .Where(b => b != null).Distinct().ToArray();
        }

        Vector3 body = BodyPoint();
        foreach (var boat in m_Boats)
        {
            if (boat == null || boat.boardingZone == null) continue;
            bool inside = IsInside(boat.boardingZone, body);
            if (boat == m_LastBoat)
            {
                if (!inside) m_LastBoat = null;   // must leave the zone before boarding again
                continue;
            }
            if (inside)
            {
                Board(boat);
                return;
            }
        }
    }

    void Board(RowingBoat boat)
    {
        m_Boat = boat;
        m_BoardTime = Time.time;
        m_HasPrev = false;
        m_State = State.Docked;
        boat.Stop();
        boat.RestOars();

        // Switch off the other locomotion. Swim first: it restores gravity and jump when it is disabled.
        StopAllCoroutines();   // a pending restore from the last exit must not switch them back on
        RestoreLocomotion(true);
        var others = m_Origin.GetComponentsInChildren<LocomotionProvider>(true)
            .Where(p => p != this && p.enabled)
            .OrderBy(p => p is SwimLocomotionProvider ? 0 : 1).ToArray();
        foreach (var p in others)
        {
            p.enabled = false;
            m_Disabled.Add(p);
        }

        if (m_CharacterController != null)
        {
            m_CCWasEnabled = m_CharacterController.enabled;
            m_CharacterController.enabled = false;   // the boat carries the player; no collisions or falling
        }

        SeatPlayer();
        TryStartLocomotionImmediately();
        onBoard?.Invoke();
    }

    void SeatPlayer()
    {
        Transform cam = m_Origin.Camera.transform;
        Transform o = m_Origin.transform;
        Transform seat = m_Boat.seat != null ? m_Boat.seat : m_Boat.transform;

        // Face the bow.
        Vector3 camFwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
        Vector3 seatFwd = Vector3.ProjectOnPlane(seat.forward, Vector3.up);
        if (camFwd.sqrMagnitude > 1e-4f) o.RotateAround(cam.position, Vector3.up, Vector3.SignedAngle(camFwd, seatFwd, Vector3.up));

        // Head above the seat, at seated eye height (works whether the user stands or sits in real life).
        float headAboveOrigin = cam.position.y - o.position.y;
        Vector3 head = cam.position;
        o.position += new Vector3(seat.position.x - head.x, 0f, seat.position.z - head.z);
        o.position = new Vector3(o.position.x, seat.position.y + m_SeatedEyeHeight - headAboveOrigin, o.position.z);
    }

    // ---------------------------------------------------------------- leaving

    /// <summary>Leave the boat. With toSurface, the player is placed on the nearest "surface"; if there is none close enough, nothing happens.</summary>
    public void Leave(bool toSurface)
    {
        if (m_Boat == null) return;
        var boat = m_Boat;

        if (toSurface)
        {
            if (!FindExit(boat, out Vector3 exit))
            {
                Debug.Log($"[Boat] No object tagged '{m_SurfaceTag}' within {m_MaxExitDistance} m: row closer to step out.", boat);
                return;
            }
            PlaceStanding(exit);
        }

        m_Boat = null;
        m_LastBoat = boat;
        boat.Stop();
        boat.RestOars();

        if (m_CharacterController != null) m_CharacterController.enabled = m_CCWasEnabled;
        if (isActiveAndEnabled) StartCoroutine(RestoreAfterRelease());
        else RestoreLocomotion(true);

        TryEndLocomotion();
        onLeave?.Invoke();
    }

    bool FindExit(RowingBoat boat, out Vector3 point)
    {
        Vector3 from = boat.transform.position;
        if (!NearestSurface(from, m_MaxExitDistance, out point, out _)) return false;

        // A step onto the surface, away from the water.
        Vector3 dir = point - from;
        dir.y = 0f;
        dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : -boat.transform.right;
        Vector3 target = point + dir * m_StepInDistance;
        // The nearest ground under the step (not the boat, not the player); reused buffer, no allocation.
        int n = Physics.RaycastNonAlloc(target + Vector3.up * 2f, Vector3.down, s_Hits, 4f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var hit = s_Hits[i];
            if (hit.distance >= best || hit.collider.transform.IsChildOf(boat.transform) || hit.collider.GetComponentInParent<XROrigin>() != null) continue;
            best = hit.distance;
            target.y = hit.point.y;
        }
        point = target;
        return true;
    }

    static readonly RaycastHit[] s_Hits = new RaycastHit[16];

    void PlaceStanding(Vector3 p)
    {
        Transform cam = m_Origin.Camera.transform;
        Transform o = m_Origin.transform;
        o.position += new Vector3(p.x - cam.position.x, 0f, p.z - cam.position.z);
        o.position = new Vector3(o.position.x, p.y, o.position.z);   // origin on the surface = standing height
    }

    IEnumerator RestoreAfterRelease()
    {
        // Everything except jumping comes back at once; jumping waits until the exit button is released,
        // otherwise the same press would make the player jump.
        foreach (var p in m_Disabled.Where(p => p != null && !(p is JumpProvider))) p.enabled = true;
        while (ExitHeld()) yield return null;
        RestoreLocomotion(false);
    }

    void RestoreLocomotion(bool all)
    {
        foreach (var p in m_Disabled) if (p != null) p.enabled = true;
        m_Disabled.Clear();
    }

    /// <summary>Closest point (horizontally) on any collider tagged as surface, within maxDistance.</summary>
    bool NearestSurface(Vector3 from, float maxDistance, out Vector3 point, out float distance)
    {
        point = Vector3.zero;
        distance = float.MaxValue;
        foreach (var go in FindTagged(m_SurfaceTag))
            foreach (var col in go.GetComponentsInChildren<Collider>())
            {
                if (!col.enabled || col.isTrigger) continue;
                Vector3 cp = CanUseClosestPoint(col) ? col.ClosestPoint(from) : col.ClosestPointOnBounds(from);
                float d = Vector2.Distance(new Vector2(cp.x, cp.z), new Vector2(from.x, from.z));
                if (d < distance)
                {
                    distance = d;
                    point = cp;
                }
            }
        return distance <= maxDistance;
    }

    // ---------------------------------------------------------------- input

    bool IsGripping(InputActionProperty input, bool isLeft)
    {
        float value = 0f;
        var action = input.action;
        if (action != null && action.enabled && action.bindings.Count > 0)
            value = action.ReadValue<float>();
        else
        {
            var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(isLeft ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand);
            if (device.isValid) device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.grip, out value);
        }
        return value >= m_GripThreshold;
    }

    bool ExitPressed()
    {
        var a = m_ExitInput.action;
        if (a != null && a.enabled && a.bindings.Count > 0) return a.WasPressedThisFrame();
        bool now = ExitHeldDevice();
        bool pressed = now && !m_PrevExitDevice;
        m_PrevExitDevice = now;
        return pressed;
    }

    bool IsTriggering(InputActionProperty input, bool isLeft)
    {
        var action = input.action;
        if (action != null && action.enabled && action.bindings.Count > 0) return action.IsPressed();
        return TriggerHeld(isLeft ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand);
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

    // ---------------------------------------------------------------- helpers

    static GameObject[] FindTagged(string tag)
    {
        try { return GameObject.FindGameObjectsWithTag(tag); }
        catch (UnityException) { return new GameObject[0]; }   // tag not defined in the project
    }

    Vector3 BodyPoint()
    {
        if (m_CharacterController != null)
            return m_CharacterController.transform.TransformPoint(m_CharacterController.center);
        return m_Origin.Camera != null ? m_Origin.Camera.transform.position : m_Origin.transform.position;
    }

    static bool IsInside(Collider col, Vector3 point)
    {
        if (!col.enabled || !col.gameObject.activeInHierarchy || !col.bounds.Contains(point)) return false;
        if (!CanUseClosestPoint(col)) return true;
        return (col.ClosestPoint(point) - point).sqrMagnitude < 1e-6f;
    }

    static bool CanUseClosestPoint(Collider c) =>
        c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex);
}
