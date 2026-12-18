using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.Rendering;

/// <summary>
/// A zone the player walks into (tagged "Player"):
///  • Start zone: plays its Timelines (a set number of loops), then hides or freezes the characters.
///  • Stop zone: stops its Timelines straight away.
/// One zone can control several Timelines, and also Animators (fire a trigger, play a state, set a bool),
/// for animations that don't use a Timeline, switch objects (or scripts inside them) off or on, and call functions on any object (When the player walks in). Until a Timeline plays, and after it ends, its characters'
/// Animators are switched off (or the characters hidden), so they cost nothing while nobody is watching.
/// Set it up with Tools › Animation › Multi Trigger Zone, or add it to any object with a collider.
/// </summary>
[RequireComponent(typeof(Collider))]
public class TimelineTrigger : MonoBehaviour
{
    public enum ZoneType { Start, Stop }
    public enum EndAction { HideCharacters, KeepLastPose, BackToFirstPose }   // same order as TimelineRunner.EndAction
    public enum AnimatorDo { FireTrigger, PlayState, BoolOn, BoolOff, SwitchOff }
    public enum ObjectDo { TurnOff, TurnOn, Toggle }
    public enum EnvironmentSource { Gradient, Color }
    public enum BackgroundSource { SameAsEnvironment, Custom }

    /// <summary>A growing plant (Wild Harvest crops: a Script Machine with the "Plant Growth" event) and how many stages it grows per visit.</summary>
    [System.Serializable]
    public class PlantAction
    {
        public GameObject plant;
        [Tooltip("How many growth stages the plant gains each time the player walks through.")]
        [Min(1)] public int stagesPerVisit = 1;
    }
    public const string PlantGrowthEvent = "Plant Growth";
    /// <summary>The plant's own ways to grow (Wild Harvest variables): turned off once a zone grows it.</summary>
    public static readonly string[] PlantOwnTriggers = { "Mouse Down Trigger", "Collision Trigger", "Timer Trigger" };

    /// <summary>What the zone does to one object (or one script, renderer or collider inside it) when the player walks in.</summary>
    [System.Serializable]
    public class ObjectAction
    {
        public GameObject target;
        [Tooltip("Empty = the whole object. Otherwise one script, renderer or collider of the object (or of one of its children).")]
        public Component part;
        public ObjectDo action = ObjectDo.TurnOff;
    }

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
    [Tooltip("Objects (or scripts inside them) this zone turns off or on, e.g. the Water System when the player walks indoors.")]
    public List<ObjectAction> objects = new List<ObjectAction>();
    [Tooltip("Switch the objects and the environment lighting back as they were when the player walks out of the zone.")]
    public bool switchBackWhenLeaving;

    [Tooltip("Plants that grow each time the player walks through (Wild Harvest crops, e.g. P_Tomato).")]
    public List<PlantAction> plants = new List<PlantAction>();

    [Header("Environment lighting")]
    [Tooltip("Change the scene's environment lighting (Lighting window › Environment) when the player walks in, e.g. indoors.")]
    public bool changeEnvironment;
    [Tooltip("Turn off the Skybox material: the background shows the colour below instead.")]
    public bool turnOffSkybox = true;
    [Tooltip("The camera background when the skybox is off.\nSame as environment: the Ambient Color, or the gradient's Equator Color (the horizon).\nCustom: the colour below.")]
    public BackgroundSource background = BackgroundSource.SameAsEnvironment;
    [Tooltip("The camera background when it is Custom.")]
    public Color backgroundColor = new Color(0.12f, 0.12f, 0.12f);

    /// <summary>The camera background colour used when the skybox is off.</summary>
    public Color BackgroundColor => background == BackgroundSource.Custom ? backgroundColor
        : environmentSource == EnvironmentSource.Color ? ambientColor : equatorColor;
    [Tooltip("Gradient: sky, equator and ground colours. Color: one colour from every direction.")]
    public EnvironmentSource environmentSource = EnvironmentSource.Gradient;
    [ColorUsage(false, true)] public Color skyColor = new Color(0.45f, 0.45f, 0.5f);
    [ColorUsage(false, true)] public Color equatorColor = new Color(0.3f, 0.3f, 0.3f);
    [ColorUsage(false, true)] public Color groundColor = new Color(0.15f, 0.14f, 0.12f);
    [ColorUsage(false, true)] public Color ambientColor = new Color(0.3f, 0.3f, 0.3f);
    [Tooltip("Functions called when the player walks in: drag an object, then choose one of its functions (e.g. a light's SetActive, an AudioSource's Play, your own script).")]
    public UnityEvent whenPlayerEntersZone = new UnityEvent();
    [SerializeField, HideInInspector] PlayableDirector timeline;   // older single-Timeline zones: moved into the list
    [Tooltip("Tag of the object that counts as the player (the XR Origin).")]
    public string playerTag = "Player";
    [Tooltip("Write in the Console what the zone sees and does: something entering or leaving, and everything it starts or stops. For testing; turn it off when it works.")]
    public bool debugMessages;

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
    public IEnumerable<ObjectAction> Objects => (objects ?? new List<ObjectAction>()).Where(o => o != null && o.target != null);
    public IEnumerable<PlantAction> Plants => (plants ?? new List<PlantAction>()).Where(p => p != null && p.plant != null);
    int m_PlayerInside;   // player colliders inside the zone (the XR Origin can have several)

    // The environment as it was before this zone changed it (to switch back).
    class SavedEnvironment
    {
        public Material skybox; public AmbientMode mode; public Color sky, equator, ground, flat;
        public Camera camera; public CameraClearFlags clear; public Color background;
    }
    SavedEnvironment m_SavedEnvironment;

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
        if (!Timelines.Any() && !Animators.Any() && !Objects.Any() && !Plants.Any() && !changeEnvironment && whenPlayerEntersZone.GetPersistentEventCount() == 0) { Debug.LogWarning(name + ": nothing to " + (zoneType == ZoneType.Start ? "start." : "stop."), this); enabled = false; return; }
        if (zoneType == ZoneType.Start)
            foreach (var t in Timelines) TimelineRunner.For(t);       // takes the Timelines over (no Play on Awake)
        // Only zones grow the plants: their own click, collision and timer triggers stay off.
        foreach (var p in Plants) SetOwnTriggers(p.plant, false);
    }

    void Start()
    {
        if (zoneType != ZoneType.Start) return;
        foreach (var t in Timelines) TimelineRunner.For(t).Prepare(hiddenUntilTriggered);
    }

    void OnTriggerEnter(Collider other)
    {
        if (!enabled) return;
        if (!IsPlayer(other))
        {
            Say(other.name + " entered");
            return;
        }
        bool firstIn = m_PlayerInside++ == 0;   // objects switch once per visit, not once per player collider
        if (firstIn) Say("Player entered");
        if (zoneType == ZoneType.Stop)
        {
            foreach (var t in Timelines) { TimelineRunner.For(t).Stop((TimelineRunner.EndAction)whenStopped); Say(t.name + " stopped"); }
            RunAnimators();
            if (firstIn) { RunObjects(false); ChangeEnvironment(); GrowPlants(); }
            InvokeEvents();
            return;
        }
        if (m_Played && !playAgain) { Say("Already played"); return; }
        RunAnimators();
        if (firstIn) { RunObjects(false); ChangeEnvironment(); GrowPlants(); }
        InvokeEvents();
        bool any = false;
        foreach (var t in Timelines)
        {
            var r = TimelineRunner.For(t);
            if (r.isPlaying) { Say(t.name + " still playing"); continue; }
            r.Play(loops, (TimelineRunner.EndAction)atTheEnd);
            Say(t.name + " started");
            any = true;
        }
        if (any || Animators.Any() || Objects.Any() || Plants.Any() || changeEnvironment || whenPlayerEntersZone.GetPersistentEventCount() > 0) m_Played = true;
    }

    void OnTriggerExit(Collider other)
    {
        if (!enabled) return;
        if (!IsPlayer(other)) { Say(other.name + " left"); return; }
        if (m_PlayerInside == 0) return;
        if (--m_PlayerInside > 0) return;
        Say("Player left");
        if (switchBackWhenLeaving) { RunObjects(true); RestoreEnvironment(); }
    }

    void InvokeEvents()
    {
        int n = whenPlayerEntersZone.GetPersistentEventCount();
        if (n == 0) return;
        whenPlayerEntersZone.Invoke();
        for (int i = 0; i < n; i++)
        {
            var target = whenPlayerEntersZone.GetPersistentTarget(i);
            Say((target != null ? target.name : "?") + "." + whenPlayerEntersZone.GetPersistentMethodName(i) + " called");
        }
    }

    /// <summary>Each plant grows by its number of stages (after the last stage, Wild Harvest crops start again).</summary>
    void GrowPlants()
    {
        foreach (var p in Plants)
        {
            var target = GrowthEventTarget(p.plant);
            var vars = Unity.VisualScripting.Variables.Object(p.plant);
            bool gate = vars.IsDefined("Collision Trigger");
            if (gate) vars.Set("Collision Trigger", true);   // the graph only listens while it is on: open it just for this
            for (int i = 0; i < Mathf.Max(1, p.stagesPerVisit); i++)
                Unity.VisualScripting.CustomEvent.Trigger(target, PlantGrowthEvent);
            if (gate) vars.Set("Collision Trigger", false);
            Say(p.plant.name + " grows");
        }
    }

    /// <summary>Turns the plant's own growth triggers (click, collision, timer) on or off.</summary>
    public static void SetOwnTriggers(GameObject plant, bool on)
    {
        var vars = Unity.VisualScripting.Variables.Object(plant);
        foreach (var name in PlantOwnTriggers)
            if (vars.IsDefined(name)) vars.Set(name, on);
    }

    /// <summary>Wild Harvest crops listen for "Plant Growth" on the parent of their growth stages (e.g. "Salad Crop"), not on the plant itself.</summary>
    static GameObject GrowthEventTarget(GameObject plant)
    {
        var vars = Unity.VisualScripting.Variables.Object(plant);
        if (vars.IsDefined("Growth Stages") && vars.Get("Growth Stages") is System.Collections.IList stages)
            foreach (var s in stages)
                if (s is GameObject stage && stage.transform.parent != null) return stage.transform.parent.gameObject;
        return plant;
    }

    /// <summary>Lighting window › Environment: skybox off (camera background colour), gradient or colour lighting.</summary>
    void ChangeEnvironment()
    {
        if (!changeEnvironment) return;
        var cam = Camera.main;
        if (m_SavedEnvironment == null)
            m_SavedEnvironment = new SavedEnvironment
            {
                skybox = RenderSettings.skybox, mode = RenderSettings.ambientMode,
                sky = RenderSettings.ambientSkyColor, equator = RenderSettings.ambientEquatorColor, ground = RenderSettings.ambientGroundColor, flat = RenderSettings.ambientLight,
                camera = cam, clear = cam != null ? cam.clearFlags : CameraClearFlags.Skybox, background = cam != null ? cam.backgroundColor : Color.black,
            };
        if (turnOffSkybox)
        {
            RenderSettings.skybox = null;
            if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = BackgroundColor; }
        }
        if (environmentSource == EnvironmentSource.Gradient)
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = skyColor;
            RenderSettings.ambientEquatorColor = equatorColor;
            RenderSettings.ambientGroundColor = groundColor;
        }
        else
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambientColor;
        }
        DynamicGI.UpdateEnvironment();
        Say("Environment changed");
    }

    void RestoreEnvironment()
    {
        var s = m_SavedEnvironment;
        if (s == null) return;
        RenderSettings.skybox = s.skybox;
        RenderSettings.ambientMode = s.mode;
        RenderSettings.ambientSkyColor = s.sky; RenderSettings.ambientEquatorColor = s.equator; RenderSettings.ambientGroundColor = s.ground;
        RenderSettings.ambientLight = s.flat;
        if (s.camera != null) { s.camera.clearFlags = s.clear; s.camera.backgroundColor = s.background; }
        DynamicGI.UpdateEnvironment();
        m_SavedEnvironment = null;
        Say("Environment back");
    }

    /// <summary>Turns the objects (or their parts) off / on / over. back = undo it (the player walked out).</summary>
    void RunObjects(bool back)
    {
        foreach (var o in Objects)
        {
            bool on = o.part != null ? IsOn(o.part) : o.target.activeSelf;
            bool want = o.action == ObjectDo.Toggle ? !on : (o.action == ObjectDo.TurnOn) != back;
            if (o.part == null) o.target.SetActive(want);
            else SetOn(o.part, want);
            Say(o.target.name + (o.part != null ? " " + o.part.GetType().Name : "") + (want ? " on" : " off"));
        }
    }

    static bool IsOn(Component c) => c is Behaviour b ? b.enabled : c is Renderer r ? r.enabled : c is Collider col ? col.enabled : true;

    static void SetOn(Component c, bool on)
    {
        if (c is Behaviour b) b.enabled = on;
        else if (c is Renderer r) r.enabled = on;
        else if (c is Collider col) col.enabled = on;
    }

    void RunAnimators()
    {
        foreach (var a in Animators)
        {
            var anim = a.animator;
            if (a.action == AnimatorDo.SwitchOff) { anim.enabled = false; Say(anim.name + " animator off"); continue; }
            anim.enabled = true;
            switch (a.action)
            {
                case AnimatorDo.FireTrigger: anim.SetTrigger(a.name); break;
                case AnimatorDo.PlayState: anim.CrossFadeInFixedTime(a.name, 0.2f); break;
                case AnimatorDo.BoolOn: anim.SetBool(a.name, true); break;
                case AnimatorDo.BoolOff: anim.SetBool(a.name, false); break;
            }
            Say(anim.name + " " + a.name + (a.action == AnimatorDo.BoolOn ? " on" : a.action == AnimatorDo.BoolOff ? " off" : ""));
        }
    }

    /// <summary>A Console message, when Debug messages is on. Click it to select the zone.</summary>
    void Say(string message)
    {
        if (debugMessages) Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, this, "{0}", "<b>" + name + "</b>  " + message);   // no stack trace under it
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
        names.AddRange((objects ?? new List<ObjectAction>()).Where(o => o != null && o.target != null).Select(o => (o.action == ObjectDo.TurnOff ? "off: " : o.action == ObjectDo.TurnOn ? "on: " : "toggle: ") + o.target.name));
        if (changeEnvironment) names.Add("environment " + (environmentSource == EnvironmentSource.Gradient ? "gradient" : "colour"));
        names.AddRange((plants ?? new List<PlantAction>()).Where(p => p != null && p.plant != null).Select(p => "grow +" + Mathf.Max(1, p.stagesPerVisit) + ": " + p.plant.name));
        UnityEditor.Handles.Label(top, (stop ? "■ Stop: " : "▶ ") + (names.Count > 0 ? string.Join(", ", names) : "nothing yet"));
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
