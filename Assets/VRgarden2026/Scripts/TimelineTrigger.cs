using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using UnityEngine.Splines;
using Unity.Mathematics;

/// <summary>
/// Plays a Timeline when the player (tagged "Player") walks into this trigger collider.
/// Saves resources: until it plays, and after it ends, the characters' Animators are switched off
/// (or the characters are hidden), so they cost nothing while nobody is watching.
/// Optional path: the character walks along a spline while the Timeline plays, either spread over the
/// whole playback, or at a walk speed (then the Timeline repeats until the end of the path).
/// Set it up with Tools › Animation › Timeline Trigger Zone, or add it to any object with a collider.
/// </summary>
[RequireComponent(typeof(Collider))]
public class TimelineTrigger : MonoBehaviour
{
    public enum EndAction { HideCharacters, KeepLastPose, BackToFirstPose }

    [Tooltip("The Timeline (Playable Director) to play.")]
    public PlayableDirector timeline;
    [Tooltip("Tag of the object that counts as the player (the XR Origin).")]
    public string playerTag = "Player";
    [Tooltip("How many times the Timeline plays. 0 = loops forever.")]
    [Min(0)] public int loops = 1;
    [Tooltip("Play again each time the player walks in (after the previous play has ended). Off: only the first time.")]
    public bool playAgain = true;
    [Tooltip("Hide the characters until the player walks in.")]
    public bool hiddenUntilTriggered;
    [Tooltip("What happens when the last loop ends.\nHide characters: lightest, nothing is drawn or animated.\nKeep last pose / Back to first pose: the characters stay visible but frozen (no animation cost).")]
    public EndAction atTheEnd = EndAction.HideCharacters;

    [Header("Path (optional)")]
    [Tooltip("A spline the character walks along while the Timeline plays.")]
    public SplineContainer path;
    [Tooltip("The object moved along the path. Empty: the first character the Timeline animates.")]
    public Transform walker;
    [Tooltip("Walk speed in metres per second, to match the walking animation (no sliding feet): the Timeline repeats until the end of the path, Loops is not used (0 = keep walking round).\n0 = the walk is spread over the whole playback (all loops).")]
    [Min(0)] public float walkSpeed;

    readonly List<Animator> m_Animators = new List<Animator>();
    readonly List<Renderer> m_Renderers = new List<Renderer>();      // what gets hidden
    int m_LoopsLeft;
    bool m_Playing, m_Played, m_PathDone;
    float m_Elapsed, m_PathLength, m_LocalLength, m_Distance;

    bool HasPath => path != null && Walker != null && m_PathLength > 0.01f;
    bool BySpeed => walkSpeed > 0f;
    Transform Walker => walker != null ? walker : m_Animators.Count > 0 && m_Animators[0] != null ? m_Animators[0].transform : null;

    void Reset() => GetComponent<Collider>().isTrigger = true;

    void Awake()
    {
        GetComponent<Collider>().isTrigger = true;
        var rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();   // trigger events with any player collider
        rb.isKinematic = true;
        rb.useGravity = false;
        var r = GetComponent<Renderer>();
        if (r != null) r.enabled = false;                              // the zone is invisible

        if (timeline == null) { Debug.LogWarning(name + ": no Timeline to play.", this); enabled = false; return; }
        timeline.playOnAwake = false;
        timeline.extrapolationMode = DirectorWrapMode.None;            // stops at the end, so loops can be counted
        timeline.stopped += OnStopped;
        FindCharacters();
        if (path != null && path.Spline != null)
        {
            m_PathLength = path.CalculateLength();       // world metres
            m_LocalLength = path.Spline.GetLength();     // the spline's own units
        }
    }

    void Start()
    {
        if (timeline == null) return;
        timeline.Stop();
        if (hiddenUntilTriggered) SetVisible(false);
        else Freeze(0);   // show the first pose, then stop animating
        PlaceOnPath(0);
    }

    void OnDestroy() { if (timeline != null) timeline.stopped -= OnStopped; }

    // Every object the Timeline animates. Hiding switches their renderers off (not the objects themselves,
    // because the Timeline is often on the character).
    void FindCharacters()
    {
        if (timeline.playableAsset == null) return;
        foreach (var output in timeline.playableAsset.outputs)
        {
            if (output.sourceObject is ActivationTrack) continue;      // the Timeline shows/hides those itself
            var b = output.sourceObject == null ? null : timeline.GetGenericBinding(output.sourceObject);
            GameObject go = b is Component c ? c.gameObject : b as GameObject;
            if (go == null) continue;
            foreach (var rend in go.GetComponentsInChildren<Renderer>(true))
                if (rend.enabled && !rend.transform.IsChildOf(transform) && !m_Renderers.Contains(rend)) m_Renderers.Add(rend);
            var a = b as Animator;
            if (a != null && !m_Animators.Contains(a))
            {
                a.cullingMode = AnimatorCullingMode.CullCompletely;    // no animation work when out of view
                m_Animators.Add(a);
            }
        }
    }

    void OnTriggerEnter(Collider other)
    {
        if (m_Playing || (m_Played && !playAgain) || !IsPlayer(other)) return;
        m_Playing = true;
        m_Played = true;
        m_LoopsLeft = loops;
        m_PathDone = false;
        m_Elapsed = 0;
        SetVisible(true);
        foreach (var a in m_Animators) if (a != null) a.enabled = true;
        timeline.time = 0;
        timeline.Play();
    }

    void OnStopped(PlayableDirector d)
    {
        if (!m_Playing) return;
        // With a walk speed the Timeline repeats until the walk is over; otherwise it counts the loops.
        bool again = !m_PathDone && (HasPath && BySpeed || loops == 0 || --m_LoopsLeft > 0);
        if (again) { timeline.time = 0; timeline.Play(); return; }
        m_Playing = false;
        switch (atTheEnd)
        {
            case EndAction.HideCharacters: SetVisible(false); break;
            case EndAction.KeepLastPose: Freeze(timeline.duration); PlaceOnPath(m_Distance); break;
            case EndAction.BackToFirstPose: Freeze(0); PlaceOnPath(0); break;
        }
    }

    // After the animation has been applied, put the character on the path (this replaces any root motion).
    void LateUpdate()
    {
        if (!m_Playing || !HasPath || timeline.duration <= 0) return;
        if (BySpeed)
        {
            m_Elapsed += Time.deltaTime;
            m_Distance = walkSpeed * m_Elapsed;
            if (m_Distance >= m_PathLength && loops != 0)
            {
                m_Distance = m_PathLength;
                PlaceOnPath(m_Distance);
                m_PathDone = true;
                timeline.Stop();           // ends the playback (OnStopped)
                return;
            }
            if (loops == 0) m_Distance = Mathf.Repeat(m_Distance, m_PathLength);   // keep walking: start again
        }
        else
        {
            // Spread over the playback: loops played so far + how far into this one.
            float part = (float)(timeline.time / timeline.duration);
            int total = Mathf.Max(1, loops);
            int done = loops == 0 ? 0 : loops - m_LoopsLeft;
            m_Distance = (done + part) / total * m_PathLength;
        }
        PlaceOnPath(m_Distance);
    }

    void PlaceOnPath(float distance)
    {
        if (!HasPath) return;
        float d = path.Spline.Closed ? Mathf.Repeat(distance, m_PathLength) : Mathf.Clamp(distance, 0f, m_PathLength);
        float t = path.Spline.ConvertIndexUnit(d * m_LocalLength / m_PathLength, PathIndexUnit.Distance, PathIndexUnit.Normalized);
        path.Evaluate(t, out float3 pos, out float3 tangent, out float3 up);
        var w = Walker;
        w.position = pos;
        var forward = Vector3.ProjectOnPlane(tangent, Vector3.up);
        if (forward.sqrMagnitude > 1e-6f) w.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
    }

    // Poses the characters at this time, then switches their Animators off: the pose stays, the cost goes.
    void Freeze(double time)
    {
        foreach (var a in m_Animators) if (a != null) a.enabled = true;
        timeline.time = time;
        timeline.Evaluate();
        foreach (var a in m_Animators) if (a != null) a.enabled = false;
    }

    void SetVisible(bool on)
    {
        foreach (var rend in m_Renderers) if (rend != null) rend.enabled = on;
        if (!on) foreach (var a in m_Animators) if (a != null) a.enabled = false;
    }

    bool IsPlayer(Collider other)
    {
        if (other.CompareTag(playerTag)) return true;
        var rb = other.attachedRigidbody;
        return rb != null && rb.CompareTag(playerTag);
    }

    void OnDrawGizmos()
    {
        var box = GetComponent<BoxCollider>();
        if (box == null) return;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = m_Playing ? new Color(0.2f, 1f, 0.3f, 0.25f) : new Color(1f, 0.6f, 0.1f, 0.2f);
        Gizmos.DrawCube(box.center, box.size);
        Gizmos.color = new Color(Gizmos.color.r, Gizmos.color.g, Gizmos.color.b, 0.9f);
        Gizmos.DrawWireCube(box.center, box.size);
    }
}
