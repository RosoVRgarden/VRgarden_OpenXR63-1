using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Splines;
using UnityEngine.Timeline;

/// <summary>
/// Tools › Animation › Walk Path.
/// Makes a character walk along a spline, at the speed of its walking animation, while its Timeline plays
/// (works with the Timeline Trigger Zone).
/// </summary>
public class WalkPathWindow : EditorWindow
{

    Transform m_Character;
    PlayableDirector m_Timeline;
    SplineContainer m_Path;
    float m_Speed = 1f;
    bool m_StopOnBump, m_LogBumps;
    string m_Message = "";
    Vector2 m_Scroll;

    [MenuItem("Tools/Animation/Walk Path", false, 1005)]
    static void Open()
    {
        var w = GetWindow<WalkPathWindow>("Walk Path");
        w.minSize = new Vector2(340, 340);
    }

    void OnEnable() => LoadFromSelection();
    void OnSelectionChange() { LoadFromSelection(); Repaint(); }
    void OnHierarchyChange() => Repaint();

    // Selecting a character (or one that already walks) fills the window.
    void LoadFromSelection()
    {
        var go = Selection.activeGameObject;
        if (go == null || EditorUtility.IsPersistent(go)) return;
        var walk = go.GetComponentInParent<WalkPath>();
        if (walk != null)
        {
            var ch = walk.character != null ? walk.character : walk.transform;
            // Keep a path made for this character that isn't saved on it yet.
            if (walk.path != null || ch != m_Character) m_Path = walk.path;
            m_Character = ch;
            m_Timeline = walk.timeline; m_Speed = walk.walkSpeed; m_StopOnBump = walk.stopOnBump; m_LogBumps = walk.logBumps;
            return;
        }
        var animator = go.GetComponentInParent<Animator>();
        if (animator == null) return;
        if (m_Character != animator.transform) { m_Character = animator.transform; m_Path = null; }
        m_Timeline = TimelineOf(animator) ?? m_Timeline;
    }

    /// <summary>The Timeline in the scene that animates this character.</summary>
    static PlayableDirector TimelineOf(Animator animator)
    {
        foreach (var d in FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (d.playableAsset is TimelineAsset ta)
                foreach (var t in ta.GetOutputTracks().OfType<AnimationTrack>())
                {
                    var b = d.GetGenericBinding(t);
                    if (b == animator || (b is GameObject g && g == animator.gameObject)) return d;
                }
        return null;
    }

    void OnGUI()
    {
        VRgardenStyles.Banner("Walk Path", "The character walks along a spline, facing the way it goes, while its Timeline plays.");
        VRgardenStyles.BeginSection("Character", "The character that walks, and the Timeline that makes it walk.");

        using (new EditorGUILayout.HorizontalScope())
        {
            m_Character = (Transform)EditorGUILayout.ObjectField(new GUIContent("Character", "Select it in the Hierarchy, or drag it here."), m_Character, typeof(Transform), true);
            SelectButton(m_Character);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Timeline = (PlayableDirector)EditorGUILayout.ObjectField(new GUIContent("Timeline", "Walks only while this Timeline plays (e.g. started by a Timeline Trigger Zone). Empty: walks from the start of the game."), m_Timeline, typeof(PlayableDirector), true);
            SelectButton(m_Timeline);
        }
        var trigger = m_Timeline != null ? FindObjectsByType<TimelineTrigger>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(t => t.zoneType == TimelineTrigger.ZoneType.Start && t.Timelines.Contains(m_Timeline)) : null;
        EditorGUILayout.LabelField("   " + (m_Timeline == null ? "No Timeline: walks as soon as the game starts." : trigger != null ? "Started by the zone '" + trigger.name + "'." : "No trigger zone plays this Timeline yet."), EditorStyles.miniLabel);
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("Path", "The spline to walk along, and how fast.");

        using (new EditorGUILayout.HorizontalScope())
        {
            m_Path = (SplineContainer)EditorGUILayout.ObjectField(new GUIContent("Path", "A Spline object in the scene (GameObject › Spline)."), m_Path, typeof(SplineContainer), true);
            SelectButton(m_Path);
        }
        if (m_Path == null)
            using (new EditorGUI.DisabledScope(m_Character == null))
                if (GUILayout.Button(new GUIContent("Create a path", "A straight 4 m spline starting at the character. Select it and use the Spline tool (Scene view toolbar) to move points and add new ones.")))
                    CreatePath();

        EditorGUILayout.Space(4);
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Speed = Mathf.Max(0f, EditorGUILayout.FloatField(new GUIContent("Walk speed (m/s)", "Match the walking animation so the feet don't slide.\n0 = the walk is spread over the Timeline's playback."), m_Speed));
            using (new EditorGUI.DisabledScope(m_Timeline == null))
                if (GUILayout.Button(new GUIContent("From clip", "Reads the speed of the walk in the character's first clip on the Timeline."), GUILayout.Width(70))) SpeedFromClip();
        }
        m_StopOnBump = EditorGUILayout.ToggleLeft(new GUIContent("Stop when it bumps into something",
            "A 'Bump sensor' capsule is put around the character. When it touches something solid (a wall, an object, the player) the character stops and goes back to the first pose of its animation. Trigger zones and the floor are ignored."), m_StopOnBump);
        if (m_StopOnBump)
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(18);
                m_LogBumps = EditorGUILayout.ToggleLeft(new GUIContent("Log bumps in the Console", "While playing, writes 'Character bumps into …' for everything the sensor touches (and why it is ignored, if it is). Click the message to select the object."), m_LogBumps);
            }
        DrawInfo(trigger);
        VRgardenStyles.EndSection();

        EditorGUILayout.Space(4);
        bool existing = m_Character != null && m_Character.GetComponent<WalkPath>() != null;
        using (new EditorGUI.DisabledScope(m_Character == null || m_Path == null || (m_Speed <= 0f && m_Timeline == null)))
            if (GUILayout.Button(existing ? "Update walk" : "Set up walk", GUILayout.Height(28))) Apply();
        if (m_Speed <= 0f && m_Timeline == null) EditorGUILayout.LabelField("   Speed 0 needs a Timeline to spread the walk over.", EditorStyles.miniLabel);
        if (!string.IsNullOrEmpty(m_Message)) EditorGUILayout.HelpBox(m_Message, MessageType.Info);

        // Walks already in the scene
        var all = FindObjectsByType<WalkPath>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(w => w.name).ToArray();
        EditorGUILayout.Space(6);
        VRgardenStyles.BeginSection("Walk paths in this scene (" + all.Length + ")", null, GUILayout.ExpandHeight(true));
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        foreach (var w in all)
            using (new EditorGUILayout.HorizontalScope())
            {
                string info = (w.path != null ? w.path.name : "no path") + " · " + (w.walkSpeed > 0 ? w.walkSpeed.ToString("0.##") + " m/s" : "fit to Timeline");
                GUILayout.Label(new GUIContent(w.name + "  →  " + info, "Select it to edit its settings here."), GUILayout.MinWidth(100));
                if (GUILayout.Button("Select", GUILayout.Width(60))) { Selection.activeGameObject = w.gameObject; EditorGUIUtility.PingObject(w.gameObject); }
            }
        EditorGUILayout.EndScrollView();
        VRgardenStyles.EndSection();
    }

    void DrawInfo(TimelineTrigger trigger)
    {
        if (m_Path == null) return;
        float length = m_Path.CalculateLength();
        double dur = m_Timeline != null ? m_Timeline.duration : 0;
        string info = "Path " + length.ToString("0.0") + " m";
        if (m_Speed > 0)
        {
            info += " at " + m_Speed.ToString("0.##") + " m/s = " + (length / m_Speed).ToString("0.0") + " s";
            if (dur > 0) info += ", about " + Mathf.Max(1, Mathf.CeilToInt((float)(length / m_Speed / dur))) + " × the " + dur.ToString("0.0") + " s Timeline";
            info += ".";
        }
        else if (dur > 0)
        {
            int loops = trigger != null ? trigger.loops : 0;
            double total = dur * Mathf.Max(1, loops);
            info += " over " + total.ToString("0.0") + " s = " + (length / total).ToString("0.00") + " m/s" + (loops == 0 ? " (once per loop)" : "") + ".";
        }
        else if (m_Timeline != null) info += " · the Timeline is empty.";
        EditorGUILayout.LabelField(info, EditorStyles.wordWrappedMiniLabel);
    }

    AnimationClip FirstClip()
    {
        var ta = m_Timeline != null ? m_Timeline.playableAsset as TimelineAsset : null;
        if (ta == null) return null;
        var animator = m_Character != null ? m_Character.GetComponentInParent<Animator>() : null;
        foreach (var track in ta.GetOutputTracks().OfType<AnimationTrack>())
        {
            var b = m_Timeline.GetGenericBinding(track);
            if (animator != null && b != animator && !(b is GameObject g && g == animator.gameObject)) continue;
            foreach (var c in track.GetClips()) if (c.animationClip != null) return c.animationClip;
        }
        return null;
    }

    void SpeedFromClip()
    {
        var clip = FirstClip();
        if (clip == null) { m_Message = "No animation clip for this character on the Timeline."; return; }
        var v = clip.averageSpeed;
        float speed = new Vector2(v.x, v.z).magnitude;
        if (speed < 0.05f)
        {
            m_Message = "'" + clip.name + "' walks on the spot (no forward motion in the clip): set the speed by eye, about 1 m/s for a walk, 3 m/s for a run.";
            return;
        }
        m_Speed = Mathf.Round(speed * 100f) / 100f;
        m_Message = "'" + clip.name + "' moves at " + m_Speed + " m/s.";
    }

    void CreatePath()
    {
        var go = new GameObject("Path - " + m_Character.name);
        go.transform.position = m_Character.position;
        var container = go.AddComponent<SplineContainer>();
        var fwd = Vector3.ProjectOnPlane(m_Character.forward, Vector3.up).normalized;
        if (fwd == Vector3.zero) fwd = Vector3.forward;
        container.Spline = new Spline(new[] { new BezierKnot(Vector3.zero), new BezierKnot(fwd * 2f), new BezierKnot(fwd * 4f) }, false);
        container.Spline.SetTangentMode(TangentMode.AutoSmooth);
        Undo.RegisterCreatedObjectUndo(go, "Create path");
        m_Path = container;
        var walk = m_Character.GetComponent<WalkPath>();
        if (walk != null)
        {
            // Already walking: link the new path straight away.
            Undo.RecordObject(walk, "Create path");
            walk.path = container;
            EditorUtility.SetDirty(walk);
        }
        Selection.activeGameObject = go;
        m_Message = "Path created" + (walk != null ? " and linked to '" + m_Character.name + "'" : "") + ". With it selected, use the Spline tool in the Scene view toolbar to move points or add new ones" + (walk != null ? "." : ", then press Set up walk.");
    }

    void Apply()
    {
        var go = m_Character.gameObject;
        var w = go.GetComponent<WalkPath>();
        if (w == null) w = Undo.AddComponent<WalkPath>(go);
        Undo.RecordObject(w, "Walk path");
        w.path = m_Path;
        w.character = null;   // the component sits on the character itself
        w.timeline = m_Timeline;
        w.walkSpeed = m_Speed;
        w.stopOnBump = m_StopOnBump;
        w.logBumps = m_LogBumps;
        string extra = "";
        if (m_StopOnBump && go.GetComponentInChildren<WalkPathSensor>() == null) { AddBumpCollider(go, w); extra = " A 'Bump sensor' (capsule collider) was added under the character: adjust it in the Inspector if needed."; }
        EditorUtility.SetDirty(w);
        EditorSceneManager.MarkSceneDirty(go.scene);
        m_Message = "'" + go.name + "' walks along '" + m_Path.name + "'" + (m_Timeline != null ? " while '" + m_Timeline.name + "' plays." : " from the start of the game.") + extra;
    }

    /// <summary>A trigger capsule fitted to the character's body, starting above the feet so the floor doesn't count.</summary>
    static void AddBumpCollider(GameObject go, WalkPath walk)
    {
        var t = go.transform;
        var rends = go.GetComponentsInChildren<Renderer>();
        float height = 1.7f, width = 0.5f;
        if (rends.Length > 0)
        {
            var b = rends[0].bounds;
            foreach (var r in rends) b.Encapsulate(r.bounds);
            float scale = Mathf.Max(0.0001f, t.lossyScale.y);
            height = b.size.y / scale;
            width = Mathf.Min(b.size.x, b.size.z) / scale;
        }
        float lift = Mathf.Min(0.3f, height * 0.2f);            // gap above the floor
        float radius = Mathf.Clamp(width * 0.5f, 0.15f, 0.4f);
        var sensor = WalkPath.AddSensor(t, radius, Mathf.Max(radius * 2f, height - lift), lift);
        sensor.owner = walk;
        Undo.RegisterCreatedObjectUndo(sensor.gameObject, "Bump sensor");
    }

    static void SelectButton(Object o)
    {
        using (new EditorGUI.DisabledScope(o == null))
            if (GUILayout.Button("Select", GUILayout.Width(55)))
            {
                var go = o is Component c ? c.gameObject : o as GameObject;
                Selection.activeGameObject = go;
                EditorGUIUtility.PingObject(go);
            }
    }
}
