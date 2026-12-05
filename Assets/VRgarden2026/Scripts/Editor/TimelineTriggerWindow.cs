using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;

/// <summary>
/// Tools › Animation › Timeline Trigger Zone.
/// Choose a Timeline and a collider (or create a box): walking into the collider plays the Timeline,
/// a set number of times, then the characters are hidden or frozen so they cost nothing.
/// </summary>
public class TimelineTriggerWindow : EditorWindow
{
    static readonly string[] k_EndNames = { "Hide characters (lightest)", "Keep last pose", "Back to first pose" };

    PlayableDirector m_Timeline;
    Collider m_Collider;
    int m_Loops = 1;
    bool m_PlayAgain = true, m_Hidden;
    TimelineTrigger.EndAction m_End = TimelineTrigger.EndAction.HideCharacters;
    string m_Message = "";
    Vector2 m_Scroll;

    [MenuItem("Tools/Animation/Timeline Trigger Zone", false, 1004)]
    static void Open()
    {
        var w = GetWindow<TimelineTriggerWindow>("Timeline Trigger");
        w.minSize = new Vector2(340, 360);
    }

    void OnEnable() { LoadFromSelection(); EditorSceneManager.sceneOpened += (s, m) => Repaint(); }
    void OnSelectionChange() { LoadFromSelection(); Repaint(); }
    void OnHierarchyChange() => Repaint();

    // Selecting a trigger (or a Timeline) fills the window, so it can be edited.
    void LoadFromSelection()
    {
        var go = Selection.activeGameObject;
        if (go == null || EditorUtility.IsPersistent(go)) return;
        var t = go.GetComponent<TimelineTrigger>();
        if (t != null)
        {
            m_Collider = go.GetComponent<Collider>();
            m_Timeline = t.timeline;
            m_Loops = t.loops; m_PlayAgain = t.playAgain; m_Hidden = t.hiddenUntilTriggered; m_End = t.atTheEnd;
            return;
        }
        var d = go.GetComponent<PlayableDirector>();
        if (d != null) m_Timeline = d;
        var c = go.GetComponent<Collider>();
        if (c != null && d == null) m_Collider = c;
    }

    void OnGUI()
    {
        GUILayout.Label("Timeline Trigger Zone", new GUIStyle(EditorStyles.boldLabel) { fontSize = 15 });
        EditorGUILayout.LabelField("Walk into the zone: the Timeline plays, then the characters are hidden or frozen. Until then they don't animate.", EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.Space(4);

        using (new EditorGUILayout.HorizontalScope())
        {
            m_Timeline = (PlayableDirector)EditorGUILayout.ObjectField(new GUIContent("Timeline", "The object with the Playable Director (drag it from the Hierarchy)."), m_Timeline, typeof(PlayableDirector), true);
            SelectButton(m_Timeline);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Collider = (Collider)EditorGUILayout.ObjectField(new GUIContent("Trigger zone", "Any collider in the scene, e.g. a Box Collider. It becomes an invisible trigger."), m_Collider, typeof(Collider), true);
            SelectButton(m_Collider);
        }
        if (m_Collider == null)
            using (new EditorGUI.DisabledScope(m_Timeline == null))
                if (GUILayout.Button(new GUIContent("Create a trigger box", "A 2 × 2.5 × 2 m box on the floor in front of the Scene view camera. Move and scale it where the player should walk in.")))
                    CreateBox();

        EditorGUILayout.Space(6);
        m_Loops = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("Loops", "How many times the Timeline plays. 0 = loops forever."), m_Loops));
        if (m_Loops == 0) EditorGUILayout.LabelField("   0 = loops forever: the end option is never used.", EditorStyles.miniLabel);
        m_End = (TimelineTrigger.EndAction)EditorGUILayout.Popup(new GUIContent("At the end", "Hide characters: lightest, nothing is drawn or animated.\nKeep last pose / Back to first pose: still visible, but frozen (no animation cost)."), (int)m_End, k_EndNames);
        m_Hidden = EditorGUILayout.ToggleLeft(new GUIContent("Hidden until triggered", "The characters appear when the player walks in. Off: they wait, frozen in their first pose."), m_Hidden);
        m_PlayAgain = EditorGUILayout.ToggleLeft(new GUIContent("Play again when the player comes back", "Off: plays only the first time."), m_PlayAgain);

        EditorGUILayout.Space(6);
        bool existing = m_Collider != null && m_Collider.GetComponent<TimelineTrigger>() != null;
        using (new EditorGUI.DisabledScope(m_Timeline == null || m_Collider == null))
            if (GUILayout.Button(existing ? "Update trigger" : "Set up trigger", GUILayout.Height(28))) Apply();
        if (!string.IsNullOrEmpty(m_Message)) EditorGUILayout.HelpBox(m_Message, MessageType.Info);

        // Triggers already in the scene
        var all = FindObjectsByType<TimelineTrigger>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(t => t.name).ToArray();
        EditorGUILayout.Space(8);
        GUILayout.Label("Triggers in this scene (" + all.Length + ")", EditorStyles.boldLabel);
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        foreach (var t in all)
            using (new EditorGUILayout.HorizontalScope())
            {
                string info = (t.timeline != null ? t.timeline.name : "no Timeline") + " · " + (t.loops == 0 ? "loops" : t.loops + "×");
                GUILayout.Label(new GUIContent(t.name + "  →  " + info, "Select it to edit its settings here."), GUILayout.MinWidth(100));
                if (GUILayout.Button("Select", GUILayout.Width(60))) { Selection.activeGameObject = t.gameObject; EditorGUIUtility.PingObject(t.gameObject); }
            }
        EditorGUILayout.EndScrollView();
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

    void CreateBox()
    {
        var go = new GameObject("Trigger - " + m_Timeline.name);
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(2f, 2.5f, 2f);
        box.center = new Vector3(0, 1.25f, 0);
        var sv = SceneView.lastActiveSceneView;
        Vector3 pos = m_Timeline.transform.position;
        if (sv != null)
        {
            var cam = sv.camera.transform;
            pos = cam.position + Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized * 4f;
            pos.y = Physics.Raycast(pos + Vector3.up, Vector3.down, out var hit, 50f) ? hit.point.y : m_Timeline.transform.position.y;
        }
        go.transform.position = pos;
        Undo.RegisterCreatedObjectUndo(go, "Create trigger box");
        m_Collider = box;
        Selection.activeGameObject = go;
        m_Message = "Box created. Move and scale it, then press Set up trigger.";
    }

    void Apply()
    {
        var go = m_Collider.gameObject;
        var t = go.GetComponent<TimelineTrigger>();
        if (t == null) t = Undo.AddComponent<TimelineTrigger>(go);
        Undo.RecordObject(t, "Timeline trigger");
        Undo.RecordObject(m_Collider, "Timeline trigger");
        Undo.RecordObject(m_Timeline, "Timeline trigger");
        t.timeline = m_Timeline;
        t.loops = m_Loops;
        t.playAgain = m_PlayAgain;
        t.hiddenUntilTriggered = m_Hidden;
        t.atTheEnd = m_End;
        m_Collider.isTrigger = true;
        m_Timeline.playOnAwake = false;
        EditorUtility.SetDirty(t);
        EditorUtility.SetDirty(m_Timeline);
        EditorSceneManager.MarkSceneDirty(go.scene);

        int other = FindObjectsByType<TimelineTrigger>(FindObjectsInactive.Include, FindObjectsSortMode.None).Count(x => x != t && x.timeline == m_Timeline);
        m_Message = "'" + go.name + "' plays '" + m_Timeline.name + "' " + (m_Loops == 0 ? "in a loop" : m_Loops == 1 ? "once" : m_Loops + " times") +
                    ". Play on Awake was turned off on the Timeline." + (other > 0 ? "\nNote: " + other + " other trigger(s) also play this Timeline." : "");
    }
}
