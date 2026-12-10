using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// A simple rowing boat that floats on the water. It is moved by the BoatRowingProvider on the XR Origin:
/// each frame the provider passes how fast each hand pulls (grip held), and the boat turns that into speed and turning.
/// The boat stays inside the water volume and stops at anything solid (floor, shore, walls).
/// Tag the boat "boat". Walking into the Boarding Zone puts the player in the seat.
/// </summary>
/// 
[DisallowMultipleComponent]
public class RowingBoat : MonoBehaviour
{
    [Header("Parts")]
    [Tooltip("Where the rower sits. Its forward (blue arrow) is the direction the boat moves forwards.")]
    public Transform seat;
    [Tooltip("Trigger collider: walking into it puts the player in the boat.")]
    public Collider boardingZone;
    [Tooltip("Oar pivots at the oarlocks. Their local +Z points at the handle; they follow the hands in the boat.")]
    public Transform leftOar, rightOar;

    [Header("Water")]
    [Tooltip("Objects with this tag are water: the boat can go anywhere on their trigger colliders.")]
    public string waterTag = "water";
    [Tooltip("Optional extra water volume that isn't tagged.")]
    public Collider water;
    [Tooltip("Half width (x) and half length (y) of the hull, used to keep the boat on the water.")]
    public Vector2 hullHalfSize = new Vector2(0.6f, 1.25f);

    [Header("Driving")]
    [Tooltip("Speed forwards with both triggers held (m/s).")]
    [Range(0.1f, 3f)] public float forwardSpeed = 1.2f;
    [Tooltip("Speed backwards with both grips held (m/s).")]
    [Range(0.1f, 3f)] public float backwardSpeed = 0.7f;
    [Tooltip("Turning speed with one hand (degrees/s).")]
    [Range(5f, 90f)] public float turnSpeed = 30f;
    [Tooltip("How quickly the boat reaches its speed (m/s²): lower = smoother start.")]
    public float acceleration = 0.8f;
    [Tooltip("How quickly the boat reaches its turning speed (degrees/s²).")]
    public float turnAcceleration = 60f;
    [Tooltip("Higher = the boat glides less after the buttons are released.")]
    public float drag = 0.6f;
    public float turnDrag = 2f;

    public float currentSpeed { get; private set; }
    public float currentTurn { get; private set; }

    Quaternion m_LeftRest, m_RightRest;
    readonly System.Collections.Generic.List<Collider> m_Waters = new System.Collections.Generic.List<Collider>();

    void Awake()
    {
        RefreshWater();
        if (leftOar != null) m_LeftRest = leftOar.localRotation;
        if (rightOar != null) m_RightRest = rightOar.localRotation;
    }

    /// <summary>
    /// Drives the boat. Each side is +1 (trigger: that oar rows forwards), -1 (grip: backwards) or 0.
    /// Both sides forwards = straight ahead; one side only = forwards/backwards while turning, like a single oar
    /// (left oar forwards turns the boat right). Returns how the boat moved.
    /// </summary>
    public void Drive(float left, float right, float dt, out Vector3 deltaPosition, out float deltaYaw)
    {
        deltaPosition = Vector3.zero;
        deltaYaw = 0f;

        bool input = left != 0f || right != 0f;
        float along = 0.5f * (left + right);
        float targetSpeed = along >= 0f ? along * forwardSpeed : along * backwardSpeed;
        float targetTurn = Mathf.Clamp(left - right, -1f, 1f) * turnSpeed;
        if (input)
        {
            currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, acceleration * dt);
            currentTurn = Mathf.MoveTowards(currentTurn, targetTurn, turnAcceleration * dt);
        }
        else
        {
            currentSpeed *= Mathf.Exp(-drag * dt);      // glide
            currentTurn *= Mathf.Exp(-turnDrag * dt);
        }
        if (Mathf.Abs(currentSpeed) < 0.001f && Mathf.Abs(currentTurn) < 0.01f) return;

        float yaw = currentTurn * dt;
        Quaternion newRot = Quaternion.Euler(0f, yaw, 0f) * transform.rotation;
        Vector3 newPos = transform.position + newRot * Vector3.forward * (currentSpeed * dt);

        if (!CanBeAt(newPos, newRot))
        {
            if (CanBeAt(transform.position, newRot))
            {
                newPos = transform.position;   // can still turn on the spot
                currentSpeed *= -0.2f;         // small bounce off the shore
            }
            else
            {
                currentSpeed *= -0.2f;
                currentTurn = 0f;
                return;
            }
        }

        deltaPosition = newPos - transform.position;
        deltaYaw = yaw;
        transform.SetPositionAndRotation(newPos, newRot);
    }

    static readonly RaycastHit[] s_Hits = new RaycastHit[16];
    Transform m_Player;
    Transform Player
    {
        get
        {
            if (m_Player == null) { var o = FindFirstObjectByType<Unity.XR.CoreUtils.XROrigin>(); if (o != null) m_Player = o.transform; }
            return m_Player;
        }
    }

    /// <summary>True if the hull fits on open water at this position: inside the water volume and nothing solid under its corners.</summary>
    public bool CanBeAt(Vector3 position, Quaternion rotation)
    {
        if (m_Waters.Count == 0) RefreshWater();
        if (m_Waters.Count == 0) return true;
        for (int i = 0; i < 4; i++)
        {
            var local = new Vector3((i & 1) == 0 ? -hullHalfSize.x : hullHalfSize.x, 0f, (i & 2) == 0 ? -hullHalfSize.y : hullHalfSize.y);
            Vector3 corner = position + rotation * local;
            if (!OnWater(corner)) return false;

            // Runs every frame while rowing: a reused buffer, no memory allocated.
            int n = Physics.RaycastNonAlloc(corner + Vector3.up * 1.5f, Vector3.down, s_Hits, 2f, ~0, QueryTriggerInteraction.Ignore);
            for (int h = 0; h < n; h++)
            {
                var t = s_Hits[h].collider.transform;
                if (t.IsChildOf(transform)) continue;                                                    // our own hull
                if (Player != null && t.IsChildOf(Player)) continue;                                     // the player
                return false;                                                                            // floor, shore, wall...
            }
        }
        return true;
    }

    /// <summary>All trigger colliders on objects tagged as water (plus the optional extra volume).</summary>
    public void RefreshWater()
    {
        m_Waters.Clear();
        if (water != null) m_Waters.Add(water);
        GameObject[] tagged;
        try { tagged = GameObject.FindGameObjectsWithTag(waterTag); }
        catch (UnityException) { tagged = new GameObject[0]; }
        foreach (var go in tagged)
            foreach (var c in go.GetComponentsInChildren<Collider>())
                if (c.isTrigger && !m_Waters.Contains(c)) m_Waters.Add(c);
    }

    /// <summary>True if a point is over any water (inside its area, near its surface height).</summary>
    bool OnWater(Vector3 p)
    {
        foreach (var c in m_Waters)
        {
            if (c == null) continue;
            Bounds b = c.bounds;
            if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z && p.y >= b.min.y - 0.5f && p.y <= b.max.y + 0.5f) return true;
        }
        return false;
    }

    /// <summary>Moves the boat without turning, if the new position is on open water. Used for pushing off and docking.</summary>
    public bool TryMove(Vector3 delta)
    {
        delta.y = 0f;
        Vector3 p = transform.position + delta;
        if (!CanBeAt(p, transform.rotation)) return false;
        transform.position = p;
        return true;
    }

    /// <summary>How far the hull reaches from its centre in a horizontal direction.</summary>
    public float ExtentAlong(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 1e-6f) return hullHalfSize.x;
        direction.Normalize();
        return Mathf.Abs(Vector3.Dot(direction, transform.right)) * hullHalfSize.x + Mathf.Abs(Vector3.Dot(direction, transform.forward)) * hullHalfSize.y;
    }

    /// <summary>Points the oar handles at the hands, so the oars follow the rowing movement.</summary>
    public void PointOars(Transform leftHand, Transform rightHand)
    {
        Point(leftOar, leftHand);
        Point(rightOar, rightHand);
    }

    void Point(Transform oar, Transform hand)
    {
        if (oar == null || hand == null) return;
        Vector3 d = hand.position - oar.position;
        if (d.sqrMagnitude > 1e-4f) oar.rotation = Quaternion.LookRotation(d, transform.up);
    }

    public void RestOars()
    {
        if (leftOar != null) leftOar.localRotation = m_LeftRest;
        if (rightOar != null) rightOar.localRotation = m_RightRest;
    }

    public void Stop()
    {
        currentSpeed = 0f;
        currentTurn = 0f;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(hullHalfSize.x * 2f, 0.02f, hullHalfSize.y * 2f));
        Gizmos.DrawLine(Vector3.zero, Vector3.forward * (hullHalfSize.y + 0.5f));
    }
}
