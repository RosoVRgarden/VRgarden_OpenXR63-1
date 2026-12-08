using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;

/// <summary>
/// A zone the player walks into (tagged "Player"):
///  • Start zone: plays its Timelines (a set number of loops), then hides or freezes the characters.
///  • Stop zone: stops its Timelines straight away.
/// One zone can control several Timelines, and also Animators (fire a trigger, play a state, set a bool),
/// for animations that don't use a Timeline, and call functions on any object (When the player walks in). Until a Timeline plays, and after it ends, its characters'
/// Animators are switched off (or the characters hidden), so they cost nothing while nobody is watching.
/// Set it up with Tools › Animation › Timeline Trigger Zone, or add it to any object with a collider.
/// </summary>
[RequireComponent(typeof(Collider))]
public class TimelineTrigger : MonoBehaviour
{
    public enum ZoneType { Start, Stop }
    public enum EndAction { HideCharacters, KeepLastPose, BackToFirstPose }   // same order as TimelineRunner.EndAction
    public enum AnimatorDo { FireTrigger, PlayState, BoolOn, BoolOff, SwitchOff }

    /// <summary>What the zone does to one Animator when the player walks in.</summary>
    [System.Serializable]
    public class AnimatorAction
    {
        public Animator animator;
        [Tooltip("Fire trigger: sets a Trigger parameter.\nPlay state: jumps to a state (blended over 0.2 s).\nBool on / Bool off: sets a Bool parameter.\nSwitch off: stops the Animator (no animation cost).")]
        public AnimatorDo action = AnimatorDo.FireTrigger;
        [Tooltip("The parameter or state name, as in the Animator window.")]
        public string name = "";
    }

    [Tooltip("Start: plays the Timelines. Stop: stops them.")]
    public ZoneType zoneType = ZoneType.Start;
    [Tooltip("The Timelines (Playable Directors) this zone starts or stops.")]
    public List<PlayableDirector> timelines = new List<PlayableDirector>();
    [Tooltip("Animators (animations without a Timeline) this zone controls.")]
    public List<AnimatorAction> animators = new List<AnimatorAction>();
    [Tooltip("Functions called when the player walks in: drag an object, then choose one of its functions (e.g. a light's SetActive, an AudioSource's Play, your own script).")]
    public UnityEvent whenPlayerEntersZone = new UnityEvent();
    [SerializeField, HideInInspector] PlayableDirector timeline;   // older single-Timeline zones: moved into the list
    [Tooltip("Tag of the object that counts as the player (the XR Origin).")]
    public string playerTag = "Player";

    [Header("Start zone")]
    [Tooltip("How many times the Timelines play. 0 = loops forever.")]
    [Min(0)] public int loops = 1;
    [Tooltip("Play again each time the player walks in (after the previous play has ended). Off: only the first time.")]
    public bool playAgain = true;
    [Tooltip("Hide the characters until the player walks in.")]
    public bool hiddenUntilTriggered;
    [Tooltip("What happens when the last loop ends (or a Stop zone stops it).\nHide characters: lightest, nothing is drawn or animated.\nKeep last pose / Back to first pose: the characters stay visible but frozen (no animation cost).")]
    public EndAction atTheEnd = EndAction.HideCharacters;

    [Header("Stop zone")]
    [Tooltip("What the characters do when this zone stops them.\nHide characters: lightest.\nKeep last pose: frozen where they are.\nBack to first pose: frozen in the Timeline's first pose.")]
    public EndAction whenStopped = EndAction.KeepLastPose;

    bool m_Played;

    /// <summary>The Timelines this zone controls (none missing).</summary>
    public IEnumerable<PlayableDirector> Timelines => (timelines ?? new List<PlayableDirector>()).Where(t => t != null);
    public IEnumerable<AnimatorAction> Animators => (animators ?? new List<AnimatorAction>()).Where(a => a != null && a.animator != null);

    void Reset() => GetComponent<Collider>().isTrigger = true;

    void OnValidate() => MoveOldTimeline();

    void MoveOldTimeline()
    {
        if (timeline == null) return;
        if (timelines == null) timelines = new List<PlayableDirector>();
        if (!timelines.Contains(timeline)) timelines.Insert(0, timeline);
        timeline = null;
    }

    void Awake()
    {
        MoveOldTimeline();
        GetComponent<Collider>().isTrigger = true;
        var rb = GetComponent<Rigidbody>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody>();   // trigger events with any player collider
        rb.isKinematic = true;
        rb.useGravity = false;
        var r = GetComponent<Renderer>();
        if (r != null) r.enabled = false;                              // the zone is invisible
        if (!Timelines.Any() && !Animators.Any() && whenPlayerEntersZone.GetPersistentEventCount() == 0) { Debug.LogWarning(name + ": no Timeline or Animator to " + (zoneType == ZoneType.Start ? "start." : "stop."), this); enabled = false; return; }
        if (zoneType == ZoneType.Start)
            foreach (var t in Timelines) TimelineRunner.For(t);       // takes the Timelines over (no Play on Awake)
    }

    void Start()
    {
        if (zoneType != ZoneType.Start) return;
        foreach (var t in Timelines) TimelineRunner.For(t).Prepare(hiddenUntilTriggered);
    }

    void OnTriggerEnter(Collider other)
    {
        if (!enabled || !IsPlayer(other)) return;
        if (zoneType == ZoneType.Stop)
        {
            foreach (var t in Timelines) TimelineRunner.For(t).Stop((TimelineRunner.EndAction)whenStopped);
            RunAnimators();
            whenPlayerEntersZone.Invoke();
            return;
        }
        if (m_Played && !playAgain) return;
        RunAnimators();
        whenPlayerEntersZone.Invoke();
        bool any = false;
        foreach (var t in Timelines)
        {
            var r = TimelineRunner.For(t);
            if (r.isPlaying) continue;
            r.Play(loops, (TimelineRunner.EndAction)atTheEnd);
            any = true;
        }
        if (any || Animators.Any() || whenPlayerEntersZone.GetPersistentEventCount() > 0) m_Played = true;
    }

    void RunAnimators()
    {
        foreach (var a in Animators)
        {
            var anim = a.animator;
            if (a.action == AnimatorDo.SwitchOff) { anim.enabled = false; continue; }
            anim.enabled = true;
            switch (a.action)
            {
                case AnimatorDo.FireTrigger: anim.SetTrigger(a.name); break;
                case AnimatorDo.PlayState: anim.CrossFadeInFixedTime(a.name, 0.2f); break;
                case AnimatorDo.BoolOn: anim.SetBool(a.name, true); break;
                case AnimatorDo.BoolOff: anim.SetBool(a.name, false); break;
            }
        }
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

    static readonly Color k_Fill = new Color(0.1f, 0.75f, 1f, 0.18f);       // start: blue
    static readonly Color k_Edge = new Color(0.1f, 0.75f, 1f, 0.9f);
    static readonly Color k_StopFill = new Color(1f, 0.25f, 0.25f, 0.18f);  // stop: red
    static readonly Color k_StopEdge = new Color(1f, 0.25f, 0.25f, 0.9f);

    void OnDrawGizmos()
    {
        if (Application.isPlaying) return;
        var col = GetComponent<Collider>();
        if (col == null || !col.enabled) return;
        bool stop = zoneType == ZoneType.Stop;
        DrawShape(col, stop ? k_StopFill : k_Fill, stop ? k_StopEdge : k_Edge);
#if UNITY_EDITOR
        var top = col.bounds.center + Vector3.up * col.bounds.extents.y;
        var names = (timelines ?? new List<PlayableDirector>()).Where(t => t != null).Select(t => t.name).ToList();
        if (timeline != null) names.Insert(0, timeline.name);
        names.AddRange((animators ?? new List<AnimatorAction>()).Where(a => a != null && a.animator != null).Select(a => a.animator.name));
        UnityEditor.Handles.Label(top, (stop ? "■ Stop: " : "▶ ") + (names.Count > 0 ? string.Join(", ", names) : "no Timeline"));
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
