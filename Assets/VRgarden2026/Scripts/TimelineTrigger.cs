using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/// <summary>
/// Plays a Timeline when the player (tagged "Player") walks into this trigger collider.
/// Saves resources: until it plays, and after it ends, the characters' Animators are switched off
/// (or the characters are hidden), so they cost nothing while nobody is watching.
/// To make a character walk along a path while it plays, add a Walk Path (Tools › Animation › Walk Path).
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

    /// <summary>Set by another script (e.g. a Walk Path) that needs the Timeline to repeat until it calls Finish().</summary>
    [System.NonSerialized] public bool repeatUntilFinished;
    public event System.Action started, finished;
    public bool isPlaying => m_Playing;
    /// <summary>Loops already played in this playback.</summary>
    public int loopsDone => loops == 0 ? 0 : loops - m_LoopsLeft;

    readonly List<Animator> m_Animators = new List<Animator>();
    readonly List<Renderer> m_Renderers = new List<Renderer>();      // what gets hidden
    int m_LoopsLeft;
    bool m_Playing, m_Played, m_Finishing;
    EndAction? m_EndOverride;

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
    }

    void Start()
    {
        if (timeline == null) return;
        timeline.Stop();
        if (hiddenUntilTriggered) SetVisible(false);
        else Freeze(0);   // show the first pose, then stop animating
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
        SetVisible(true);
        foreach (var a in m_Animators) if (a != null) a.enabled = true;
        timeline.time = 0;
        timeline.Play();
        started?.Invoke();
    }

    /// <summary>Ends the playback now, with the 'At the end' action.</summary>
    public void Finish()
    {
        if (!m_Playing) return;
        m_Finishing = true;
        timeline.Stop();   // → OnStopped
    }

    /// <summary>Ends the playback now with this end action instead (e.g. back to the first pose after a bump).</summary>
    public void Finish(EndAction how)
    {
        if (!m_Playing) return;
        m_EndOverride = how;
        Finish();
    }

    void OnStopped(PlayableDirector d)
    {
        if (!m_Playing) return;
        bool again = !m_Finishing && (repeatUntilFinished || loops == 0 || --m_LoopsLeft > 0);
        if (again) { timeline.time = 0; timeline.Play(); return; }
        m_Playing = false;
        m_Finishing = false;
        var end = m_EndOverride ?? atTheEnd;
        m_EndOverride = null;
        switch (end)
        {
            case EndAction.HideCharacters: SetVisible(false); break;
            case EndAction.KeepLastPose: Freeze(timeline.duration); break;
            case EndAction.BackToFirstPose: Freeze(0); break;
        }
        finished?.Invoke();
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

    // ------------------------------------------------------------------ Scene view look
    // Visible while you work in the Scene view (click it to select and move it), see-through so it reads
    // as a special object, and hidden as soon as you press Play. Nothing is ever drawn in the headset.

    static readonly Color k_Fill = new Color(0.1f, 0.75f, 1f, 0.18f);
    static readonly Color k_Edge = new Color(0.1f, 0.75f, 1f, 0.9f);

    void OnDrawGizmos()
    {
        if (Application.isPlaying) return;
        var col = GetComponent<Collider>();
        if (col == null || !col.enabled) return;
        DrawShape(col, k_Fill, k_Edge);
#if UNITY_EDITOR
        var top = col.bounds.center + Vector3.up * col.bounds.extents.y;
        UnityEditor.Handles.Label(top, "▶ " + (timeline != null ? timeline.name : "no Timeline"));
#endif
    }

    void OnDrawGizmosSelected()
    {
        if (Application.isPlaying) return;
        var col = GetComponent<Collider>();
        if (col == null) return;
        DrawShape(col, new Color(1f, 0.75f, 0.1f, 0.22f), new Color(1f, 0.75f, 0.1f, 1f));   // brighter when selected
    }

    static void DrawShape(Collider col, Color fill, Color edge)
    {
        var t = col.transform;
        switch (col)
        {
            case BoxCollider b:
                Gizmos.matrix = t.localToWorldMatrix;
                Gizmos.color = fill; Gizmos.DrawCube(b.center, b.size);
                Gizmos.color = edge; Gizmos.DrawWireCube(b.center, b.size);
                break;
            case SphereCollider sp:
            {
                float r = sp.radius * Mathf.Max(Mathf.Abs(t.lossyScale.x), Mathf.Abs(t.lossyScale.y), Mathf.Abs(t.lossyScale.z));
                Vector3 c = t.TransformPoint(sp.center);
                Gizmos.matrix = Matrix4x4.identity;
                Gizmos.color = fill; Gizmos.DrawSphere(c, r);
                Gizmos.color = edge; Gizmos.DrawWireSphere(c, r);
                break;
            }
            default:   // capsule, mesh…: its bounds
            {
                var bounds = col.bounds;
                Gizmos.matrix = Matrix4x4.identity;
                Gizmos.color = fill; Gizmos.DrawCube(bounds.center, bounds.size);
                Gizmos.color = edge; Gizmos.DrawWireCube(bounds.center, bounds.size);
                break;
            }
        }
        Gizmos.matrix = Matrix4x4.identity;
    }
}
