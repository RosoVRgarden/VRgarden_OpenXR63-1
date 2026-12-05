using System.Linq;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Splines;

/// <summary>
/// Moves a character along a spline path, facing the way it walks.
/// With a Timeline: it walks only while the Timeline plays (e.g. started by a Timeline Trigger Zone).
/// Without one: it walks from the start.
/// Walk speed matches the walking animation (no sliding feet); 0 = the walk is spread over the Timeline's playback.
/// The walk never stops the Timeline: at the end of the path the character waits while the
/// Timeline carries on with its next clips.
/// Optional: stops when it bumps into something (a trigger collider on the character), back in its first pose.
/// Set it up with Tools › Animation › Walk Path.
/// </summary>
[DisallowMultipleComponent]
public class WalkPath : MonoBehaviour
{
    [Tooltip("The spline to walk along (GameObject › Spline).")]
    public SplineContainer path;
    [Tooltip("The object moved along the path. Empty: this object.")]
    public Transform character;
    [Tooltip("Optional: walk only while this Timeline plays. Empty: walk from the start.")]
    public PlayableDirector timeline;
    [Tooltip("Metres per second. Match the walking animation so the feet don't slide.\n0 = the walk is spread over the Timeline's playback (needs a Timeline).")]
    [Min(0)] public float walkSpeed = 1f;
    [Tooltip("Stops walking when the character's collider touches something solid (a wall, an object, the player), and goes back to the first pose of its animation. Trigger zones and the floor are ignored.")]
    public bool stopOnBump;
    [Tooltip("Writes in the Console what the Bump sensor touches: 'Character bumps into Wall'. Click the message to select that object.")]
    public bool logBumps;

    TimelineTrigger m_Trigger;
    float m_Length, m_LocalLength, m_Distance;
    bool m_WasMoving, m_Done;


    Transform Character => character != null ? character : transform;
    bool Ready => path != null && m_Length > 0.01f;

    // Walking time: the trigger zone's playback (counts its loops as one), the Timeline playing, or always.
    bool Moving => m_Trigger != null ? m_Trigger.isPlaying
                 : timeline != null ? timeline.state == PlayState.Playing
                 : walkSpeed > 0f;

    void Awake()
    {
        if (path != null && path.Spline != null)
        {
            m_Length = path.CalculateLength();       // world metres
            m_LocalLength = path.Spline.GetLength(); // the spline's own units
        }
        if (timeline != null)
        {
            m_Trigger = FindObjectsByType<TimelineTrigger>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(t => t.timeline == timeline);
            if (m_Trigger != null) m_Trigger.started += Restart;
        }
    }

    void OnDestroy() { if (m_Trigger != null) m_Trigger.started -= Restart; }

    void OnEnable()
    {
        if (!stopOnBump || Character.GetComponentInChildren<WalkPathSensor>() != null) return;
        // No sensor set up in the editor: a capsule around the character, above the floor.
        AddSensor(Character, 0.25f, 1.4f, 0.3f).owner = this;
    }

    /// <summary>Creates the "Bump sensor" child: a trigger capsule (radius, height, gap above the floor).</summary>
    public static WalkPathSensor AddSensor(Transform character, float radius, float height, float lift)
    {
        var go = new GameObject("Bump sensor");
        go.transform.SetParent(character, false);
        var cap = go.AddComponent<CapsuleCollider>();
        cap.isTrigger = true;
        cap.radius = radius;
        cap.height = height;
        cap.center = new Vector3(0, lift + height / 2f, 0);
        var rb = go.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        return go.AddComponent<WalkPathSensor>();
    }

    /// <summary>Called by the Bump sensor.</summary>
    public void Bump(Collider other)
    {
        if (!stopOnBump) return;
        string ignored = m_Done ? "already stopped"
                       : !Moving ? "not walking"
                       : other.isTrigger ? "trigger collider"
                       : other.transform.IsChildOf(Character) ? "part of the character"
                       : path != null && other.transform.IsChildOf(path.transform) ? "part of the path"
                       : null;
        if (logBumps)
            Debug.Log(Character.name + " bumps into " + Where(other) + (ignored != null ? "  (ignored: " + ignored + ")" : "  → stops"), other);
        if (ignored != null) return;
        m_Done = true;
        // Back to the first pose, and stop.
        if (m_Trigger != null) m_Trigger.Finish(TimelineTrigger.EndAction.BackToFirstPose);
        else if (timeline != null) { timeline.time = 0; timeline.Evaluate(); timeline.Pause(); }
        Place(m_Distance);
    }

    // "Wall (in Kitchen/Walls)" so the object is easy to find.
    static string Where(Collider c)
    {
        var parent = c.transform.parent;
        string chain = "";
        for (int i = 0; parent != null && i < 3; i++, parent = parent.parent) chain = parent.name + (chain.Length > 0 ? "/" + chain : "");
        return "'" + c.name + "'" + (chain.Length > 0 ? " (in " + chain + ")" : "");
    }

    void Start() => Place(0);

    void Restart()
    {
        m_Distance = 0;
        m_Done = false;
    }

    // After the animation has been applied, put the character on the path (this replaces any root motion).
    void LateUpdate()
    {
        if (!Ready) return;
        bool moving = Moving;
        if (!moving && !m_WasMoving) return;               // waiting: costs nothing
        if (moving)
        {
            if (!m_WasMoving && m_Trigger == null && m_Done) Restart();   // a Timeline started again
            if (!m_Done) Advance();
        }
        Place(m_Distance);                                 // also once more after the end, over the final pose
        m_WasMoving = moving;
    }

    void Advance()
    {
        if (walkSpeed > 0f)
        {
            m_Distance += walkSpeed * Time.deltaTime;
            if (m_Distance < m_Length) return;
            m_Distance = m_Length;   // end of the path: waits there while the Timeline carries on
            m_Done = true;
        }
        else if (timeline != null && timeline.duration > 0)
        {
            // Spread over the playback: all the trigger zone's loops, otherwise one Timeline length.
            float part = Mathf.Clamp01((float)(timeline.time / timeline.duration));
            int loops = m_Trigger != null ? m_Trigger.loops : 0;
            m_Distance = loops > 0 ? (m_Trigger.loopsDone + part) / loops * m_Length : part * m_Length;
        }
    }

    void Place(float distance)
    {
        if (!Ready) return;
        float d = path.Spline.Closed ? Mathf.Repeat(distance, m_Length) : Mathf.Clamp(distance, 0f, m_Length);
        float t = path.Spline.ConvertIndexUnit(d * m_LocalLength / m_Length, PathIndexUnit.Distance, PathIndexUnit.Normalized);
        path.Evaluate(t, out float3 pos, out float3 tangent, out float3 up);
        var c = Character;
        c.position = pos;
        var forward = Vector3.ProjectOnPlane(tangent, Vector3.up);
        if (forward.sqrMagnitude > 1e-6f) c.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
    }
}
