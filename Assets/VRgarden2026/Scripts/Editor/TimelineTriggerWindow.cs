using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;

/// <summary>
/// Tools › Animation › Multi Trigger Zone.
/// Start zones play their Timelines when the player walks in (a set number of times, then the characters
/// are hidden or frozen so they cost nothing). Stop zones stop them. One zone can control several Timelines.
/// </summary>
public class TimelineTriggerWindow : EditorWindow
{
    static readonly string[] k_EndNames = { "Hide characters (lightest)", "Keep last pose", "Back to first pose" };
    static readonly string[] k_StopNames = { "Hide characters (lightest)", "Freeze where they are", "Back to first pose" };
    static readonly string[] k_DoNames = { "Fire trigger", "Play state", "Bool on", "Bool off", "Switch off" };
    static readonly string[] k_ObjectDoNames = { "Turn off", "Turn on", "Toggle" };

    TimelineTrigger.ZoneType m_Type = TimelineTrigger.ZoneType.Start;
    List<PlayableDirector> m_Timelines = new List<PlayableDirector> { null };
    List<TimelineTrigger.AnimatorAction> m_Animators = new List<TimelineTrigger.AnimatorAction>();
    List<TimelineTrigger.ObjectAction> m_Objects = new List<TimelineTrigger.ObjectAction>();
    bool m_SwitchBack, m_Debug;
    bool m_ChangeEnv, m_NoSkybox = true;
    List<TimelineTrigger.PlantAction> m_Plants = new List<TimelineTrigger.PlantAction>();
    Color m_Background = new Color(0.12f, 0.12f, 0.12f);
    Color m_Sky = new Color(0.45f, 0.45f, 0.5f), m_Equator = new Color(0.3f, 0.3f, 0.3f), m_Ground = new Color(0.15f, 0.14f, 0.12f), m_Flat = new Color(0.3f, 0.3f, 0.3f);
    Collider m_Collider;
    int m_Loops = 1;
    bool m_PlayAgain = true, m_Hidden;
    TimelineTrigger.EndAction m_End = TimelineTrigger.EndAction.HideCharacters;
    TimelineTrigger.EndAction m_WhenStopped = TimelineTrigger.EndAction.KeepLastPose;
    string m_Message = "";
    Vector2 m_Page;

    IEnumerable<PlayableDirector> Chosen => m_Timelines.Where(t => t != null).Distinct();
    IEnumerable<TimelineTrigger.AnimatorAction> ChosenAnimators => m_Animators.Where(a => a.animator != null);
    IEnumerable<TimelineTrigger.ObjectAction> ChosenObjects => m_Objects.Where(o => o.target != null);
    IEnumerable<TimelineTrigger.PlantAction> ChosenPlants => m_Plants.Where(p => p.plant != null);
    bool HasTargets => Chosen.Any() || ChosenAnimators.Any() || ChosenObjects.Any() || ChosenPlants.Any() || m_ChangeEnv;
    bool IsStart => m_Type == TimelineTrigger.ZoneType.Start;

    [MenuItem("Tools/Animation/Multi Trigger Zone", false, 1004)]
    static void Open()
    {
        var w = GetWindow<TimelineTriggerWindow>("Multi Trigger Zone");
        w.minSize = new Vector2(340, 380);
    }

    void OnEnable() { LoadFromSelection(); EditorSceneManager.sceneOpened += (s, m) => Repaint(); }
    void OnSelectionChange() { LoadFromSelection(); Repaint(); }
    void OnHierarchyChange() => Repaint();

    // Selecting a zone (or a Timeline) fills the window, so it can be edited.
    void LoadFromSelection()
    {
        var go = Selection.activeGameObject;
        if (go == null || EditorUtility.IsPersistent(go)) return;
        var t = go.GetComponent<TimelineTrigger>();
        if (t != null)
        {
            m_Collider = go.GetComponent<Collider>();
            m_Type = t.zoneType;
            m_Timelines = t.Timelines.ToList();
            if (m_Timelines.Count == 0) m_Timelines.Add(null);
            m_Animators = t.Animators.Select(a => new TimelineTrigger.AnimatorAction { animator = a.animator, action = a.action, name = a.name }).ToList();
            m_Objects = t.Objects.Select(o => new TimelineTrigger.ObjectAction { target = o.target, part = o.part, action = o.action }).ToList();
            m_SwitchBack = t.switchBackWhenLeaving;
            m_Debug = t.debugMessages;
            m_Plants = t.Plants.Select(p => new TimelineTrigger.PlantAction { plant = p.plant, stagesPerVisit = p.stagesPerVisit }).ToList();
            m_ChangeEnv = t.changeEnvironment; m_NoSkybox = t.turnOffSkybox; m_Background = t.backgroundColor;
            m_Sky = t.skyColor; m_Equator = t.equatorColor; m_Ground = t.groundColor; m_Flat = t.ambientColor;
            m_Background = t.BackgroundColor;
            m_Loops = t.loops; m_PlayAgain = t.playAgain; m_Hidden = t.hiddenUntilTriggered; m_End = t.atTheEnd; m_WhenStopped = t.whenStopped;
            return;
        }
        var d = go.GetComponent<PlayableDirector>();
        if (d != null && !m_Timelines.Contains(d))
        {
            int empty = m_Timelines.IndexOf(null);
            if (empty >= 0) m_Timelines[empty] = d; else m_Timelines.Add(d);
        }
        var c = go.GetComponent<Collider>();
        if (c != null && d == null) m_Collider = c;
    }

    void OnGUI()
    {
        VRgardenStyles.Banner("Multi Trigger Zone", "Walk into the zone to start or stop timeline(s), animator(s), object(s), Wild Harvest plant(s), the environment lighting and/or event(s).");
        m_Page = EditorGUILayout.BeginScrollView(m_Page);   // the whole window scrolls when it is small

        // Type
        VRgardenStyles.BeginSection("Zone type", "Start zone: walking in plays. Stop zone: walking in stops.");
        m_Type = (TimelineTrigger.ZoneType)GUILayout.Toolbar((int)m_Type, new[] {
            new GUIContent("▶  Start zone", "Walking in plays the Timelines."),
            new GUIContent("■  Stop zone", "Walking in stops the Timelines straight away.") }, GUILayout.Height(24));
        VRgardenStyles.EndSection();

        // Timelines
        VRgardenStyles.BeginSection("Timeline(s)", "The objects with a Playable Director (drag them from the Hierarchy). One zone can control several.");
        for (int i = 0; i < m_Timelines.Count; i++)
            using (new EditorGUILayout.HorizontalScope())
            {
                m_Timelines[i] = (PlayableDirector)EditorGUILayout.ObjectField(m_Timelines[i], typeof(PlayableDirector), true);
                SelectButton(m_Timelines[i]);
                using (new EditorGUI.DisabledScope(m_Timelines.Count == 1 && m_Timelines[0] == null))
                    if (GUILayout.Button(new GUIContent("–", "Remove this Timeline from the zone."), GUILayout.Width(22)))
                    {
                        m_Timelines.RemoveAt(i);
                        if (m_Timelines.Count == 0) m_Timelines.Add(null);
                        GUIUtility.ExitGUI();
                    }
            }
        GUILayout.Space(4);
        if (GUILayout.Button(new GUIContent("+ Add a Timeline", "Another Timeline for the same zone."), GUILayout.Width(130))) m_Timelines.Add(null);
        VRgardenStyles.EndSection();

        // Animators (animations without a Timeline)
        VRgardenStyles.BeginSection("Animator(s)", "Animations without a Timeline (an Animator Controller): fire a trigger, play a state, set a bool, or switch the Animator off.");
        for (int i = 0; i < m_Animators.Count; i++)
        {
            var a = m_Animators[i];
            using (new EditorGUILayout.HorizontalScope())
            {
                a.animator = (Animator)EditorGUILayout.ObjectField(a.animator, typeof(Animator), true);
                a.action = (TimelineTrigger.AnimatorDo)EditorGUILayout.Popup((int)a.action, k_DoNames, GUILayout.Width(90));
                if (GUILayout.Button(new GUIContent("–", "Remove this Animator from the zone."), GUILayout.Width(22))) { m_Animators.RemoveAt(i); GUIUtility.ExitGUI(); }
            }
            if (a.action != TimelineTrigger.AnimatorDo.SwitchOff)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(14);
                    var options = NameOptions(a.animator, a.action);
                    string what = a.action == TimelineTrigger.AnimatorDo.PlayState ? "State" : a.action == TimelineTrigger.AnimatorDo.FireTrigger ? "Trigger" : "Bool";
                    if (options != null && options.Length > 0)
                    {
                        int k = System.Array.IndexOf(options, a.name);
                        if (k < 0) { k = 0; a.name = options[0]; }
                        a.name = options[EditorGUILayout.Popup(what, k, options)];
                    }
                    else
                    {
                        a.name = EditorGUILayout.TextField(new GUIContent(what, "The name as written in the Animator window."), a.name);
                        if (a.animator != null) GUILayout.Label("(none found)", EditorStyles.miniLabel, GUILayout.Width(70));
                    }
                }
        }
        if (m_Animators.Count > 0) GUILayout.Space(4);
        if (GUILayout.Button(new GUIContent("+ Add an Animator", "An Animator (e.g. a door or an object with an Animator Controller) for the same zone."), GUILayout.Width(130)))
            m_Animators.Add(new TimelineTrigger.AnimatorAction());
        VRgardenStyles.EndSection();

        // Objects: turn an object, or a script / renderer / collider inside it, off or on
        VRgardenStyles.BeginSection("Object(s)", "Turn an object off or on when the player walks in (e.g. the Water System when walking indoors), or only one script, renderer or collider inside it.");
        for (int i = 0; i < m_Objects.Count; i++)
        {
            var o = m_Objects[i];
            using (new EditorGUILayout.HorizontalScope())
            {
                var before = o.target;
                o.target = (GameObject)EditorGUILayout.ObjectField(o.target, typeof(GameObject), true);
                if (o.target != before) o.part = null;
                o.action = (TimelineTrigger.ObjectDo)EditorGUILayout.Popup((int)o.action, k_ObjectDoNames, GUILayout.Width(80));
                SelectButton(o.target);
                if (GUILayout.Button(new GUIContent("–", "Remove this object from the zone."), GUILayout.Width(22))) { m_Objects.RemoveAt(i); GUIUtility.ExitGUI(); }
            }
            if (o.target != null)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(14);
                    var parts = Parts(o.target);
                    var labels = new[] { "Whole object" }.Concat(parts.Select(p => PartName(o.target, p))).ToArray();
                    int k = o.part == null ? 0 : System.Array.IndexOf(parts, o.part) + 1;
                    if (k < 0) k = 0;
                    k = EditorGUILayout.Popup(new GUIContent("What", "Whole object: the object and everything in it. Or one script, renderer or collider found inside it."), k, labels);
                    o.part = k == 0 ? null : parts[k - 1];
                }
        }
        if (m_Objects.Count > 0) GUILayout.Space(4);
        if (GUILayout.Button(new GUIContent("+ Add an object", "Another object for the same zone: drag it from the Hierarchy (e.g. Water System) into the new box; its scripts are then offered under What."), GUILayout.Width(130)))
            m_Objects.Add(new TimelineTrigger.ObjectAction());
        VRgardenStyles.EndSection();

        // Plants (Wild Harvest crops): grow a number of stages per visit
        VRgardenStyles.BeginSection("Wild Harvest", "Wild Harvest plants (e.g. P_Tomato) that grow a number of stages each time the player walks through. After their last stage they start again.");
        for (int i = 0; i < m_Plants.Count; i++)
        {
            var p = m_Plants[i];
            using (new EditorGUILayout.HorizontalScope())
            {
                p.plant = PlantRoot((GameObject)EditorGUILayout.ObjectField(p.plant, typeof(GameObject), true));
                int max = StageCount(p.plant);
                GUILayout.Label(new GUIContent("Stages", "How many growth stages it gains per visit" + (max > 0 ? " (the plant has " + max + ")." : ".")), GUILayout.Width(44));
                p.stagesPerVisit = Mathf.Clamp(EditorGUILayout.IntField(p.stagesPerVisit, GUILayout.Width(32)), 1, 20);
                SelectButton(p.plant);
                if (GUILayout.Button(new GUIContent("–", "Remove this plant from the zone."), GUILayout.Width(22))) { m_Plants.RemoveAt(i); GUIUtility.ExitGUI(); }
            }
            if (p.plant != null && !CanGrow(p.plant))
                EditorGUILayout.LabelField("   No \"" + TimelineTrigger.PlantGrowthEvent + "\" event found in its Script Machine: it won't grow.", EditorStyles.wordWrappedMiniLabel);
            else if (p.plant != null && StageCount(p.plant) > 0 && p.stagesPerVisit > StageCount(p.plant))
                EditorGUILayout.HelpBox(p.plant.name + " has only " + StageCount(p.plant) + " stages: growing " + p.stagesPerVisit + " per visit goes past the last stage and starts again.", MessageType.Warning);
        }
        if (m_Plants.Count > 0) GUILayout.Space(4);
        if (GUILayout.Button(new GUIContent("+ Add a Wild Harvest", "Another Wild Harvest plant for the same zone: drag it (or any part of it) from the Hierarchy into the new box."), GUILayout.Width(150)))
            m_Plants.Add(new TimelineTrigger.PlantAction());
        if (m_Plants.Count > 0)
            EditorGUILayout.LabelField("   Update zone switches off the plants' own triggers (click, collision, timer): only zones grow them.", EditorStyles.wordWrappedMiniLabel);
        VRgardenStyles.EndSection();

        // Environment lighting (Lighting window › Environment)
        VRgardenStyles.BeginSection("Environment lighting", "Change the scene's sky and ambient light when the player walks in, e.g. indoors: turn off the skybox and light the scene with a gradient or a colour.");
        m_ChangeEnv = EditorGUILayout.ToggleLeft(new GUIContent("Change the environment lighting", "Lighting window › Environment, changed while the game runs."), m_ChangeEnv);
        if (m_ChangeEnv)
        {
            GUILayout.Space(4);
            m_NoSkybox = EditorGUILayout.ToggleLeft(new GUIContent("Turn off the skybox", "Removes the Skybox material. The camera shows its background colour instead."), m_NoSkybox);
            GUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent("Camera Background", "What the player sees where the sky was (Camera › Environment › Background)."), GUILayout.Width(130));
                m_Background = EditorGUILayout.ColorField(m_Background);
                var cam = Camera.main;
                using (new EditorGUI.DisabledScope(cam == null))
                    if (GUILayout.Button(new GUIContent("Select", "Select the Main Camera (its Environment › Background)."), GUILayout.Width(55)))
                    { Selection.activeGameObject = cam.gameObject; EditorGUIUtility.PingObject(cam.gameObject); }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent("Lighting Color", "The ambient light from every direction (Lighting window › Environment › Environment Lighting)."), GUILayout.Width(130));
                m_Flat = EditorGUILayout.ColorField(GUIContent.none, m_Flat, true, false, true);
                if (GUILayout.Button(new GUIContent("Select", "Open the Lighting window on its Environment tab."), GUILayout.Width(55)))
                    OpenLightingEnvironment();
            }
        }
        VRgardenStyles.EndSection();


        // Event: call functions on any object
        VRgardenStyles.BeginSection("Event(s)", "Call a function on any object when the player walks in: press +, drag the object into the box, then choose the function (e.g. GameObject › SetActive, AudioSource › Play, or a function of your own script).");
        var zone = m_Collider != null ? m_Collider.GetComponent<TimelineTrigger>() : null;
        if (zone != null)
        {
            // Edits the zone directly (saved straight away, Undo works).
            var so = new SerializedObject(zone);
            so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("whenPlayerEntersZone"), new GUIContent("When the player walks in"));
            so.ApplyModifiedProperties();
        }
        else EditorGUILayout.LabelField("   Press Set up zone first, then add functions here.", EditorStyles.miniLabel);
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("Trigger zone", "Any collider in the scene, e.g. a Box Collider. It becomes an invisible trigger.");
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Collider = (Collider)EditorGUILayout.ObjectField(new GUIContent("", "Any collider in the scene, e.g. a Box Collider. It becomes an invisible trigger."), m_Collider, typeof(Collider), true);
            SelectButton(m_Collider);
        }
        if (m_Collider == null)
            GUILayout.Space(6);
        if (m_Collider == null)
            using (new EditorGUI.DisabledScope(false))
                if (GUILayout.Button(new GUIContent("Create a trigger box", "A 2 × 2.5 × 2 m box on the floor in front of the Scene view camera. Move and scale it where the player should walk in.")))
                    CreateBox();
        VRgardenStyles.EndSection();

        // Options
        VRgardenStyles.BeginSection(IsStart ? "When it plays" : "When it stops");
        if (IsStart)
        {
            m_Loops = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("Loops", "How many times the Timelines play. 0 = loops forever (until a Stop zone)."), m_Loops));
            if (m_Loops == 0) EditorGUILayout.LabelField("   0 = loops forever, until a Stop zone stops it.", EditorStyles.miniLabel);
            m_End = (TimelineTrigger.EndAction)EditorGUILayout.Popup(new GUIContent("At the end", "When the last loop ends (or a Stop zone stops it with its own choice).\nHide characters: lightest, nothing is drawn or animated.\nKeep last pose / Back to first pose: still visible, but frozen (no animation cost)."), (int)m_End, k_EndNames);
            m_Hidden = EditorGUILayout.ToggleLeft(new GUIContent("Hidden until triggered", "The characters appear when the player walks in. Off: they wait, frozen in their first pose."), m_Hidden);
            m_PlayAgain = EditorGUILayout.ToggleLeft(new GUIContent("Play again when the player comes back", "Off: plays only the first time."), m_PlayAgain);
        }
        else
        {
            m_WhenStopped = (TimelineTrigger.EndAction)EditorGUILayout.Popup(new GUIContent("When stopped", "What the characters do when the player walks in.\nHide characters: lightest.\nFreeze where they are: the pose they had at that moment.\nBack to first pose: the Timeline's first pose."), (int)m_WhenStopped, k_StopNames);
            var unstarted = Chosen.Where(d => !StartZones().Any(z => z.Timelines.Contains(d))).Select(d => d.name).ToArray();
            if (unstarted.Length > 0)
                EditorGUILayout.LabelField("   No Start zone plays " + string.Join(", ", unstarted) + ": it is stopped if it plays on its own.", EditorStyles.wordWrappedMiniLabel);
        }
        if (m_Objects.Count > 0 || m_ChangeEnv)
            m_SwitchBack = EditorGUILayout.ToggleLeft(new GUIContent("Switch object/environment back when player comes back", "When the player walks back out of the zone, the objects and the environment lighting go back as they were (e.g. the water and the sky come back outside)."), m_SwitchBack);
        EditorGUI.BeginChangeCheck();
        m_Debug = EditorGUILayout.ToggleLeft(new GUIContent("Debug messages (Console)", "In Play mode, the zone writes in the Console what it sees and does: something entering or leaving, and everything it starts or stops. Click a message to select the zone. Applies at once."), m_Debug);
        if (EditorGUI.EndChangeCheck() && m_Collider != null)
        {
            var debugZone = m_Collider.GetComponent<TimelineTrigger>();
            if (debugZone != null) { Undo.RecordObject(debugZone, "Debug messages"); debugZone.debugMessages = m_Debug; EditorUtility.SetDirty(debugZone); }
        }
        VRgardenStyles.EndSection();

        EditorGUILayout.Space(4);
        bool existing = m_Collider != null && m_Collider.GetComponent<TimelineTrigger>() != null;
        using (new EditorGUI.DisabledScope(m_Collider == null))
            if (GUILayout.Button(existing ? "Update zone" : "Set up zone", GUILayout.Height(28))) Apply();
        if (!string.IsNullOrEmpty(m_Message)) EditorGUILayout.HelpBox(m_Message, MessageType.Info);

        // Zones already in the scene
        var all = FindObjectsByType<TimelineTrigger>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(t => t.zoneType).ThenBy(t => t.name).ToArray();
        EditorGUILayout.Space(6);
        VRgardenStyles.BeginSection("Zones in this scene (" + all.Length + ")");
        foreach (var t in all)
            using (new EditorGUILayout.HorizontalScope())
            {
                var names = t.Timelines.Select(d => d.name).Concat(t.Animators.Select(x => x.animator.name)).Concat(t.Objects.Select(x => x.target.name)).Concat(t.Plants.Select(x => x.plant.name)).ToArray();
                bool start = t.zoneType == TimelineTrigger.ZoneType.Start;
                string info = (start ? "▶ " : "■ ") + (names.Length > 0 ? string.Join(", ", names) : "nothing yet") + (start ? " · " + (t.loops == 0 ? "loops" : t.loops + "×") : "");
                GUILayout.Label(new GUIContent(t.name + "  →  " + info, "Select it to edit its settings here."), GUILayout.MinWidth(100));
                if (GUILayout.Button("Select", GUILayout.Width(60))) { Selection.activeGameObject = t.gameObject; EditorGUIUtility.PingObject(t.gameObject); }
            }
        VRgardenStyles.EndSection();
        EditorGUILayout.EndScrollView();
    }

    /// <summary>The trigger/bool parameters or state names of the Animator's controller, for the name pop-up.</summary>
    static string[] NameOptions(Animator animator, TimelineTrigger.AnimatorDo action)
    {
        var rac = animator != null ? animator.runtimeAnimatorController : null;
        if (rac is AnimatorOverrideController ov) rac = ov.runtimeAnimatorController;
        var ac = rac as UnityEditor.Animations.AnimatorController;
        if (ac == null) return null;
        if (action == TimelineTrigger.AnimatorDo.PlayState)
        {
            var names = new List<string>();
            void Add(UnityEditor.Animations.AnimatorStateMachine sm)
            {
                foreach (var st in sm.states) names.Add(st.state.name);
                foreach (var sub in sm.stateMachines) Add(sub.stateMachine);
            }
            foreach (var layer in ac.layers) Add(layer.stateMachine);
            return names.Distinct().ToArray();
        }
        var type = action == TimelineTrigger.AnimatorDo.FireTrigger ? AnimatorControllerParameterType.Trigger : AnimatorControllerParameterType.Bool;
        return ac.parameters.Where(p => p.type == type).Select(p => p.name).ToArray();
    }

    /// <summary>Opens the Lighting window on its Environment tab.</summary>
    static void OpenLightingEnvironment()
    {
        EditorApplication.ExecuteMenuItem("Window/Rendering/Lighting");
        var type = typeof(Editor).Assembly.GetType("UnityEditor.LightingWindow");
        var window = type != null ? Resources.FindObjectsOfTypeAll(type).FirstOrDefault() as EditorWindow : null;
        if (window == null) return;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        var names = type.GetField("m_ModeStrings", flags)?.GetValue(window) as GUIContent[];
        int index = names == null ? -1 : System.Array.FindIndex(names, c => c != null && c.text == "Environment");
        if (index >= 0) type.GetMethod("SetSelectedTabIndex", flags)?.Invoke(window, new object[] { index });
        window.Repaint();
    }

    /// <summary>How many growth stages the plant has (its Growth Stages list), or 0 if unknown.</summary>
    static int StageCount(GameObject plant)
    {
        var comp = plant != null ? plant.GetComponent<Unity.VisualScripting.Variables>() : null;
        if (comp == null) return 0;
        var vars = comp.declarations;
        return vars.IsDefined("Growth Stages") && vars.Get("Growth Stages") is System.Collections.IList list ? list.Count : 0;
    }

    /// <summary>The object holding the plant's Script Machine (a child dropped in finds its plant).</summary>
    static GameObject PlantRoot(GameObject go)
    {
        if (go == null) return null;
        for (var t = go.transform; t != null; t = t.parent)
            if (CanGrow(t.gameObject)) return t.gameObject;
        return go;
    }

    /// <summary>Has a Script Machine whose graph listens for the "Plant Growth" custom event.</summary>
    static bool CanGrow(GameObject go)
    {
        foreach (var sm in go.GetComponents<Unity.VisualScripting.ScriptMachine>())
        {
            var graph = sm.nest != null ? sm.nest.graph : null;
            if (graph == null) continue;
            foreach (var u in graph.units)
                if (u is Unity.VisualScripting.CustomEvent ce && ce.defaultValues.TryGetValue("name", out var n) && (n as string) == TimelineTrigger.PlantGrowthEvent) return true;
        }
        return false;
    }

    /// <summary>What can be switched inside an object: its scripts, renderers and colliders (and its children's).</summary>
    static Component[] Parts(GameObject go) =>
        go.GetComponentsInChildren<Component>(true).Where(c => c != null && (c is Behaviour || c is Renderer || c is Collider)).ToArray();

    static string PartName(GameObject root, Component c)
    {
        string type = ObjectNames.NicifyVariableName(c.GetType().Name) + (c is MonoBehaviour ? " (script)" : "");
        return c.gameObject == root ? type : c.gameObject.name + " › " + type;
    }

    static IEnumerable<TimelineTrigger> StartZones() =>
        FindObjectsByType<TimelineTrigger>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(z => z.zoneType == TimelineTrigger.ZoneType.Start);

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
        Component first = Chosen.Any() ? (Component)Chosen.First() : ChosenAnimators.Any() ? ChosenAnimators.First().animator : ChosenObjects.Any() ? ChosenObjects.First().target.transform : ChosenPlants.Any() ? ChosenPlants.First().plant.transform : null;
        var go = new GameObject((IsStart ? "Start" : "Stop") + (first != null ? " - " + first.name : " zone"));
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(2f, 2.5f, 2f);
        box.center = new Vector3(0, 1.25f, 0);
        var sv = SceneView.lastActiveSceneView;
        Vector3 pos = first != null ? first.transform.position : Vector3.zero;
        if (sv != null)
        {
            var cam = sv.camera.transform;
            pos = cam.position + Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized * 4f;
            pos.y = Physics.Raycast(pos + Vector3.up, Vector3.down, out var hit, 50f) ? hit.point.y : pos.y;
        }
        go.transform.position = pos;
        Undo.RegisterCreatedObjectUndo(go, "Create trigger box");
        m_Collider = box;
        Selection.activeGameObject = go;
        m_Message = "Box created. Move and scale it, then press Set up zone.";
    }

    void Apply()
    {
        var go = m_Collider.gameObject;
        var t = go.GetComponent<TimelineTrigger>();
        if (t == null) t = Undo.AddComponent<TimelineTrigger>(go);
        Undo.RecordObject(t, "Timeline trigger");
        Undo.RecordObject(m_Collider, "Timeline trigger");
        var list = Chosen.ToList();
        t.zoneType = m_Type;
        t.timelines = list;
        t.animators = ChosenAnimators.Select(a => new TimelineTrigger.AnimatorAction { animator = a.animator, action = a.action, name = a.name }).ToList();
        t.objects = ChosenObjects.Select(o => new TimelineTrigger.ObjectAction { target = o.target, part = o.part, action = o.action }).ToList();
        t.switchBackWhenLeaving = m_SwitchBack;
        t.debugMessages = m_Debug;
        t.plants = ChosenPlants.Select(p => new TimelineTrigger.PlantAction { plant = p.plant, stagesPerVisit = p.stagesPerVisit }).ToList();
        // The plants grow only from zones from now on: their own click, collision and timer triggers are switched off.
        foreach (var p in t.Plants)
        {
            var vars = p.plant.GetComponent<Unity.VisualScripting.Variables>();
            if (vars == null) continue;
            Undo.RecordObject(vars, "Plant triggers off");
            TimelineTrigger.SetOwnTriggers(p.plant, false);
            EditorUtility.SetDirty(vars);
            PrefabUtility.RecordPrefabInstancePropertyModifications(vars);
        }
        t.changeEnvironment = m_ChangeEnv; t.turnOffSkybox = m_NoSkybox; t.backgroundColor = m_Background;
        t.background = TimelineTrigger.BackgroundSource.Custom; t.environmentSource = TimelineTrigger.EnvironmentSource.Color;
        t.skyColor = m_Sky; t.equatorColor = m_Equator; t.groundColor = m_Ground; t.ambientColor = m_Flat;
        t.loops = m_Loops;
        t.playAgain = m_PlayAgain;
        t.hiddenUntilTriggered = m_Hidden;
        t.atTheEnd = m_End;
        t.whenStopped = m_WhenStopped;
        m_Collider.isTrigger = true;
        if (IsStart)
            foreach (var d in list) { Undo.RecordObject(d, "Timeline trigger"); d.playOnAwake = false; EditorUtility.SetDirty(d); }
        EditorUtility.SetDirty(t);
        EditorSceneManager.MarkSceneDirty(go.scene);

        string names = string.Join(", ", list.Select(d => "'" + d.name + "'").Concat(t.animators.Select(a => "'" + a.animator.name + "' (" + k_DoNames[(int)a.action].ToLower() + (a.action == TimelineTrigger.AnimatorDo.SwitchOff ? "" : " " + a.name) + ")"))
            .Concat(t.plants.Select(p => "'" + p.plant.name + "' (grows " + p.stagesPerVisit + " stage" + (p.stagesPerVisit == 1 ? "" : "s") + " per visit)"))
            .Concat(m_ChangeEnv ? new[] { "the environment lighting (" + (m_NoSkybox ? "skybox off, " : "") + "one colour)" } : new string[0])
            .Concat(t.objects.Select(o => "'" + o.target.name + (o.part != null ? " › " + ObjectNames.NicifyVariableName(o.part.GetType().Name) : "") + "' (" + k_ObjectDoNames[(int)o.action].ToLower() + (t.switchBackWhenLeaving ? ", back when leaving" : "") + ")")));
        if (IsStart && list.Count > 0)
        {
            int other = StartZones().Count(x => x != t && x.Timelines.Any(list.Contains));
            m_Message = "'" + go.name + "' plays " + names + " " + (m_Loops == 0 ? "in a loop" : m_Loops == 1 ? "once" : m_Loops + " times") +
                        ". Play on Awake was turned off." + (other > 0 ? "\nNote: " + other + " other Start zone(s) also play some of these Timelines." : "");
        }
        else if (names.Length > 0) m_Message = "'" + go.name + "' " + (IsStart ? "starts " : "stops ") + names + ".";
        else m_Message = "'" + go.name + "' is set up. Add the functions to call under Event.";
    }
}
