using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEngine;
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
    [Tooltip("Button to step out of the boat: A or X on Quest, trackpad click on Vive (either hand).")]
    [SerializeField] InputActionProperty m_ExitInput = new InputActionProperty(new InputAction("Exit Boat", InputActionType.Button));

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

    void Reset() => AddDefaultExitBindings();

    void AddDefaultExitBindings()
    {
        var a = m_ExitInput.action;
        if (m_ExitInput.reference != null || a == null || a.bindings.Count > 0) return;
        a.AddBinding("<XRController>{RightHand}/{PrimaryButton}");      // A
        a.AddBinding("<XRController>{LeftHand}/{PrimaryButton}");       // X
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
    }

    protected virtual void OnDisable()
    {
        if (m_Boat != null) Leave(false);
        RestoreLocomotion(true);
        if (m_LeftGripInput.reference == null) m_LeftGripInput.action?.Disable();
        if (m_RightGripInput.reference == null) m_RightGripInput.action?.Disable();
        if (m_ExitInput.reference == null) m_ExitInput.action?.Disable();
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
                // Taking both oars (both grips) pushes the boat off the shore.
                if (IsGripping(m_LeftGripInput, true) && IsGripping(m_RightGripInput, false))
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
        // Hands in boat space: the rig moves with the boat, so only the rowing movement counts.
        Transform bt = m_Boat.transform;
        Vector3 left = bt.InverseTransformPoint(m_LeftHand.position);
        Vector3 right = bt.InverseTransformPoint(m_RightHand.position);
        if (!m_HasPrev)
        {
            m_LeftStroke.Reset();
            m_RightStroke.Reset();
            m_HasPrev = true;
        }
        float reversal = m_Boat.minStrokeLength;
        m_LeftStroke.Update(left.z, IsGripping(m_LeftGripInput, true), dt, reversal);
        m_RightStroke.Update(right.z, IsGripping(m_RightGripInput, false), dt, reversal);

        // Each recognised power stroke is applied smoothly over a short time, not in one jump.
        float strokeL = m_LeftStroke.Drain(dt, k_StrokeSmoothing);
        float strokeR = m_RightStroke.Drain(dt, k_StrokeSmoothing);
        m_Boat.Row(strokeL, strokeR, dt, out Vector3 deltaPos, out float deltaYaw);

        // Carry the player with the boat (no parenting, like the lift).
        Transform o = m_Origin.transform;
        if (deltaYaw != 0f) o.RotateAround(bt.position - deltaPos, Vector3.up, deltaYaw);
        o.position += deltaPos;

        m_Boat.PointOars(m_LeftHand, m_RightHand);
    }

    const float k_StrokeSmoothing = 0.2f;   // seconds
    readonly HandStroke m_LeftStroke = new HandStroke();
    readonly HandStroke m_RightStroke = new HandStroke();

    /// <summary>
    /// Recognises one hand's full rowing cycle before moving the boat.
    /// The hand's movement along the boat is cut into phases: towards the stern (pulling) and towards the bow (pushing).
    /// Two phases in a row make a cycle: one is the power stroke, the other the recovery.
    /// The power stroke is the half done with the grip held; if both (or neither) are, it is the faster half
    /// (pulling wins unless pushing is clearly faster). Only the power stroke moves the boat, so a cycle never
    /// moves it both ways. The very first stroke waits until its recovery has shown which half was the power.
    /// </summary>
    class HandStroke
    {
        const float k_MaxPhaseTime = 4f;      // slower phases are not part of a rowing cycle
        const float k_PushMustBeFaster = 1.25f;

        float m_Time, m_Grip;
        int m_Dir;                             // -1 towards the stern, +1 towards the bow, 0 not started
        float m_Start, m_Extreme;
        float m_StartTime, m_ExtremeTime, m_GripAtStart, m_GripAtExtreme;
        bool m_Init;

        // previous finished phase
        bool m_HasPrev, m_PrevApplied, m_PrevWasRecovery, m_PrevGrip;
        int m_PrevDir;
        float m_PrevDist, m_PrevSpeed, m_PrevDuration;

        float m_Pending;                       // metres of power stroke still to give to the boat (+ = forwards)

        public void Reset()
        {
            m_Init = false;
            m_HasPrev = false;
            m_Pending = 0f;
        }

        public void Update(float z, bool gripping, float dt, float reversal)
        {
            m_Time += dt;
            if (gripping) m_Grip += dt;
            if (!m_Init)
            {
                m_Init = true;
                m_Dir = 0;
                MarkStart(z);
                return;
            }

            if (m_Dir == 0)
            {
                // Waiting for a real movement; a resting hand doesn't start a phase.
                if (Mathf.Abs(z - m_Start) >= reversal) m_Dir = z > m_Start ? 1 : -1;
                else if (m_Time - m_StartTime > k_MaxPhaseTime) MarkStart(z);
                if (m_Dir == 0) return;
                m_Extreme = z;
                m_ExtremeTime = m_Time;
                m_GripAtExtreme = m_Grip;
                return;
            }

            if ((z - m_Extreme) * m_Dir >= 0f)
            {
                // Still going the same way.
                m_Extreme = z;
                m_ExtremeTime = m_Time;
                m_GripAtExtreme = m_Grip;
            }
            else if ((m_Extreme - z) * m_Dir >= reversal)
            {
                // The hand has clearly turned back: the phase ended at the extreme.
                EndPhase();
                m_Dir = -m_Dir;
                m_Start = m_Extreme;
                m_StartTime = m_ExtremeTime;
                m_GripAtStart = m_GripAtExtreme;
                m_Extreme = z;
                m_ExtremeTime = m_Time;
                m_GripAtExtreme = m_Grip;
            }
        }

        void MarkStart(float z)
        {
            m_Start = m_Extreme = z;
            m_StartTime = m_ExtremeTime = m_Time;
            m_GripAtStart = m_GripAtExtreme = m_Grip;
        }

        void EndPhase()
        {
            float dist = Mathf.Abs(m_Extreme - m_Start);
            float duration = Mathf.Max(0.05f, m_ExtremeTime - m_StartTime);
            float speed = dist / duration;
            bool grip = (m_GripAtExtreme - m_GripAtStart) > 0.5f * duration;
            bool applied = false, recovery = false;

            bool paired = m_HasPrev && m_PrevDir == -m_Dir && duration <= k_MaxPhaseTime && m_PrevDuration <= k_MaxPhaseTime;
            if (paired)
            {
                if (m_PrevApplied)
                {
                    // The previous phase was the power stroke: this one is its recovery.
                    recovery = true;
                }
                else
                {
                    int power = PowerDirection(m_Dir, grip, speed, m_PrevGrip, m_PrevSpeed);
                    if (power == m_Dir)
                    {
                        if (grip) { Apply(m_Dir, dist); applied = true; }
                    }
                    else if (!m_PrevWasRecovery && m_PrevGrip)
                    {
                        // First cycle: the previous phase was the power stroke, apply it now.
                        Apply(m_PrevDir, m_PrevDist);
                        recovery = true;
                    }
                }
            }

            m_HasPrev = true;
            m_PrevDir = m_Dir;
            m_PrevDist = dist;
            m_PrevSpeed = speed;
            m_PrevDuration = duration;
            m_PrevGrip = grip;
            m_PrevApplied = applied;
            m_PrevWasRecovery = recovery;
        }

        static int PowerDirection(int dirA, bool gripA, float speedA, bool gripB, float speedB)
        {
            bool pullGrip = dirA < 0 ? gripA : gripB, pushGrip = dirA < 0 ? gripB : gripA;
            float pullSpeed = dirA < 0 ? speedA : speedB, pushSpeed = dirA < 0 ? speedB : speedA;
            if (pullGrip != pushGrip) return pullGrip ? -1 : 1;
            return pushSpeed > k_PushMustBeFaster * pullSpeed ? 1 : -1;
        }

        // Pulling (towards the stern) moves the boat forwards, pushing moves it backwards.
        void Apply(int dir, float dist) { m_Pending += -dir * dist; }

        public float Drain(float dt, float smoothing)
        {
            float take = m_Pending * (1f - Mathf.Exp(-dt / Mathf.Max(0.01f, smoothing)));
            if (Mathf.Abs(m_Pending - take) < 0.0005f) take = m_Pending;
            m_Pending -= take;
            return take;
        }
    }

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
        foreach (var hit in Physics.RaycastAll(target + Vector3.up * 2f, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
        {
            if (hit.collider.transform.IsChildOf(boat.transform) || hit.collider.GetComponentInParent<XROrigin>() != null) continue;
            target.y = hit.point.y;
            break;
        }
        point = target;
        return true;
    }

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
        return device.isValid && device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool b) && b;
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
