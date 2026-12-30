#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/// <summary>
/// Tools › Experimental › MetaHuman Import: a copy of Character Creator Import for MetaHumans exported with the
/// GoDNA Human Exporter. Steps 1–2 import the export folder and build it (GoDNAUnity's GdnaCharacterBuilder);
/// steps 3–4 are the same as in Character Creator Import.
/// Move where a character's Timeline animation clips start, by Shift+clicking in the Scene view.
/// Choose the character and its Timeline asset, then either a single clip or all clips of that
/// character. Shift+click on the ground to place them (or type a position and press Apply).
/// </summary>
public class MetaHumanImportWindow : EditorWindow
{
    const string k_TimelineFolder = "Assets/_Characters/Timelines";
    const string k_CharacterFolder = "Assets/_Characters";

    // ------------------------------------------------------------------ 1. import from GoDNA

    string m_Source;                       // folder chosen on the computer
    string m_SourceGdna, m_SourceMeshes, m_SourceTextures;
    string m_ImportedGdna;                 // asset path of the imported .gdna
    string m_ImportMessage = "";
    string m_BuildMessage = "";
    string m_CharacterName = "";          // name of the character's folder in _Characters

    void DrawImportStep()
    {
        VRgardenStyles.BeginSection("1. Import from MetaHuman (GoDNA)", "The folder exported with the GoDNA Human Exporter: the .gdna file, its meshes folder and its textures folder. It is copied into " + k_CharacterFolder + ".");
        EditorGUILayout.HelpBox("Click Load character from a folder and select the folder exported with GoDNA: it has a .gdna file, a meshes folder and a textures folder.", MessageType.Info);
        GUILayout.Space(4);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("Load character from a folder…", "Pick the folder exported with the GoDNA Human Exporter on your computer."), GUILayout.Height(26)))
            {
                string f = EditorUtility.OpenFolderPanel("GoDNA export folder", string.IsNullOrEmpty(m_Source) ? "" : m_Source, "");
                if (!string.IsNullOrEmpty(f))
                {
                    m_Source = f;
                    CheckSource();
                    m_ImportMessage = "";
                    m_CharacterName = m_SourceGdna != null ? System.IO.Path.GetFileNameWithoutExtension(m_SourceGdna) : System.IO.Path.GetFileName(f.TrimEnd('/', '\\'));
                }
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button(new GUIContent("Clear", "Forget the chosen folder."), GUILayout.Width(60), GUILayout.Height(26)))
            {
                m_Source = m_SourceGdna = m_SourceMeshes = m_SourceTextures = null;
                m_CharacterName = "";
                m_ImportMessage = "";
                GUIUtility.ExitGUI();
            }
        }
        GUILayout.Space(6);
        m_CharacterName = EditorGUILayout.TextField(new GUIContent("Character Name", "Used for the character's folder in " + k_CharacterFolder + "."), m_CharacterName);
        if (!string.IsNullOrEmpty(m_Source))
        {
            EditorGUILayout.LabelField(new GUIContent("   From: " + m_Source, m_Source), EditorStyles.miniLabel);
            Check(m_SourceGdna, "GoDNA file", "the character description (.gdna)");
            Check(m_SourceMeshes, "meshes folder", "the body, face, clothes and hair (.fbx) exported with it");
            Check(m_SourceTextures, "textures folder", "the textures folder exported with it");
            GUILayout.Space(4);
            bool ok = m_SourceGdna != null && m_SourceMeshes != null && m_SourceTextures != null && !string.IsNullOrWhiteSpace(m_CharacterName);
            using (new EditorGUI.DisabledScope(!ok))
                if (GUILayout.Button(new GUIContent("Import into " + k_CharacterFolder, "Copies the whole folder into the project (a new folder if one with that name exists). Its textures and meshes get the right import settings automatically."), GUILayout.Height(26)))
                    ImportSource();
        }
        if (!string.IsNullOrEmpty(m_ImportMessage)) { GUILayout.Space(4); EditorGUILayout.HelpBox(m_ImportMessage, MessageType.Info); }
        VRgardenStyles.EndSection();
    }

    static void Check(string found, string what, string tip)
    {
        var old = GUI.color;
        GUI.color = found != null ? new Color(0.55f, 0.9f, 0.55f) : new Color(1f, 0.5f, 0.45f);
        EditorGUILayout.LabelField(new GUIContent((found != null ? "✔  " : "✖  ") + what + (found != null ? ": " + System.IO.Path.GetFileName(found) : " missing"), tip));
        GUI.color = old;
    }

    void CheckSource()
    {
        m_SourceGdna = m_SourceMeshes = m_SourceTextures = null;
        if (!System.IO.Directory.Exists(m_Source)) return;
        m_SourceGdna = System.IO.Directory.GetFiles(m_Source, "*.gdna").FirstOrDefault();
        var dirs = System.IO.Directory.GetDirectories(m_Source);
        m_SourceMeshes = dirs.FirstOrDefault(d => System.IO.Path.GetFileName(d).ToLowerInvariant() == "meshes");
        m_SourceTextures = dirs.FirstOrDefault(d => System.IO.Path.GetFileName(d).ToLowerInvariant() == "textures");
    }

    void ImportSource()
    {
        if (!AssetDatabase.IsValidFolder(k_CharacterFolder)) AssetDatabase.CreateFolder("Assets", "_Characters");
        string name = string.Join("_", m_CharacterName.Trim().Split(System.IO.Path.GetInvalidFileNameChars()));
        string dest = AssetDatabase.GenerateUniqueAssetPath(k_CharacterFolder + "/" + name);
        try
        {
            EditorUtility.DisplayProgressBar("MetaHuman Import", "Copying " + System.IO.Path.GetFileName(m_Source), 0.2f);
            CopyFolder(m_Source, dest);
            EditorUtility.DisplayProgressBar("MetaHuman Import", "Importing (textures can take a while)", 0.5f);
            AssetDatabase.Refresh();
        }
        catch (System.Exception e) { m_ImportMessage = "Couldn't copy the folder: " + e.Message; return; }
        finally { EditorUtility.ClearProgressBar(); }

        m_ImportedGdna = dest + "/" + System.IO.Path.GetFileName(m_SourceGdna);
        var gdna = AssetDatabase.LoadMainAssetAtPath(m_ImportedGdna);
        if (gdna != null) { Selection.activeObject = gdna; EditorGUIUtility.PingObject(gdna); }
        m_BuildMessage = "";
        m_ImportMessage = "Imported into " + dest + ". Next: build the character (step 2).";
    }

    static void CopyFolder(string from, string to)
    {
        System.IO.Directory.CreateDirectory(to);
        foreach (var f in System.IO.Directory.GetFiles(from))
        {
            string name = System.IO.Path.GetFileName(f);
            // .DS_Store; Unity's .meta and Godot's .import files from other projects
            if (name.StartsWith(".") || name.EndsWith(".meta") || name.EndsWith(".import")) continue;
            System.IO.File.Copy(f, System.IO.Path.Combine(to, name), true);
        }
        foreach (var d in System.IO.Directory.GetDirectories(from))
            if (!System.IO.Path.GetFileName(d).StartsWith(".")) CopyFolder(d, System.IO.Path.Combine(to, System.IO.Path.GetFileName(d)));
    }

    // ------------------------------------------------------------------ 2. build the character

    void DrawBuildStep()
    {
        VRgardenStyles.BeginSection("2. Build the character", "Assembles the body, face, clothes and hair on one skeleton, makes the materials and a Humanoid avatar, and saves a prefab next to the .gdna.");
        EditorGUILayout.HelpBox("Click Build the character. The prefab is saved in the character's folder and placed in the scene, selected, ready for step 3.", MessageType.Info);
        GUILayout.Space(4);

        // MetaHuman faces use up to 8 bone influences per vertex.
        if (QualitySettings.skinWeights != SkinWeights.Unlimited)
        {
            EditorGUILayout.HelpBox("Skin Weights is " + QualitySettings.skinWeights + ". MetaHuman faces need Unlimited, or they deform badly.", MessageType.Warning);
            if (GUILayout.Button(new GUIContent("Set Skin Weights to Unlimited", "Project Settings › Quality › Skin Weights, for every quality level.")))
                SetUnlimitedSkinWeights();
            GUILayout.Space(4);
        }

        var gdna = !string.IsNullOrEmpty(m_ImportedGdna) ? AssetDatabase.LoadMainAssetAtPath(m_ImportedGdna) : null;
        var picked = EditorGUILayout.ObjectField(new GUIContent("GoDNA file", "The imported .gdna (filled in after step 1, or drag one in)."), gdna, typeof(Object), false);
        if (picked != gdna)
        {
            string p = picked != null ? AssetDatabase.GetAssetPath(picked) : null;
            m_ImportedGdna = p != null && p.EndsWith(".gdna", System.StringComparison.OrdinalIgnoreCase) ? p : null;
            m_BuildMessage = picked != null && m_ImportedGdna == null ? "That is not a .gdna file." : "";
        }
        GUILayout.Space(4);
        using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(m_ImportedGdna)))
            if (GUILayout.Button(new GUIContent("Build the character", "Builds (or rebuilds) the prefab and places it in the scene. Rebuilding overwrites the generated meshes, materials and textures."), GUILayout.Height(26)))
                BuildCharacter();
        if (!string.IsNullOrEmpty(m_BuildMessage)) { GUILayout.Space(4); EditorGUILayout.HelpBox(m_BuildMessage, MessageType.Info); }
        VRgardenStyles.EndSection();
    }

    static void SetUnlimitedSkinWeights()
    {
        int current = QualitySettings.GetQualityLevel();
        for (int i = 0; i < QualitySettings.names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.skinWeights = SkinWeights.Unlimited;
        }
        QualitySettings.SetQualityLevel(current, false);
        AssetDatabase.SaveAssets();
    }

    void BuildCharacter()
    {
        GameObject built = null;
        try { built = GoDNA.UnityImport.Editor.GdnaCharacterBuilder.Build(m_ImportedGdna); }
        catch (System.Exception e) { Debug.LogException(e); }
        finally { EditorUtility.ClearProgressBar(); }
        if (built == null)
        {
            m_BuildMessage = "The build stopped: see the Console for the reason.";
            return;
        }
        Selection.activeGameObject = built;   // step 3 picks it up
        EditorGUIUtility.PingObject(built);
        bool human = built.GetComponent<Animator>() is Animator a && a.avatar != null && a.avatar.isHuman;
        m_BuildMessage = "Built " + built.name + " and placed it in the scene." +
                         (human ? " Next: create its Timeline (step 3)." : " It has no Humanoid avatar, so Humanoid clips won't play on it: see the Console.");
    }

    /// <summary>
    /// Opens the Timeline window on this director. If the window is closed it opens as a tab in the bottom panel
    /// (next to the Console / Project / Animation windows), where it usually lives.
    /// </summary>
    static void ShowTimeline(PlayableDirector director)
    {
        var window = Resources.FindObjectsOfTypeAll<TimelineEditorWindow>().FirstOrDefault();
        if (window == null)
        {
            var timelineType = typeof(TimelineEditorWindow).Assembly.GetType("UnityEditor.Timeline.TimelineWindow");
            var dockNextTo = new[] { "UnityEditor.ConsoleWindow", "UnityEditor.ProjectBrowser" }
                .Select(n => typeof(Editor).Assembly.GetType(n)).Concat(new[] { typeof(AnimationWindow) })
                .Where(t => t != null).ToArray();
            var getWindow = typeof(EditorWindow).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "GetWindow" && m.IsGenericMethodDefinition && m.GetParameters().Length == 3
                                     && m.GetParameters()[0].ParameterType == typeof(string) && m.GetParameters()[2].ParameterType == typeof(System.Type[]));
            if (timelineType != null && getWindow != null)
                window = getWindow.MakeGenericMethod(timelineType).Invoke(null, new object[] { "Timeline", true, dockNextTo }) as TimelineEditorWindow;
            if (window == null)
            {
                EditorApplication.ExecuteMenuItem("Window/Sequencing/Timeline");
                window = Resources.FindObjectsOfTypeAll<TimelineEditorWindow>().FirstOrDefault();
            }
        }
        if (window == null) return;
        window.Show();
        window.Focus();
        window.SetTimeline(director);   // the new Timeline, not "select a GameObject"
    }

    /// <summary>A new Timeline for the character: asset, Playable Director on the character, Animation Track bound to its Animator.</summary>
    static TimelineAsset ExistingTimeline(string characterName) =>
        AssetDatabase.LoadAssetAtPath<TimelineAsset>(k_TimelineFolder + "/" + characterName + " Timeline.playable");

    void UseTimeline(TimelineAsset timeline) => BindTimeline(m_Character, timeline, AssetDatabase.GetAssetPath(timeline), "linked to");

    void CreateTimeline()
    {
        var go = m_Character;
        if (!AssetDatabase.IsValidFolder(k_CharacterFolder)) AssetDatabase.CreateFolder("Assets", "_Characters");
        if (!AssetDatabase.IsValidFolder(k_TimelineFolder)) AssetDatabase.CreateFolder(k_CharacterFolder, "Timelines");
        string path = AssetDatabase.GenerateUniqueAssetPath(k_TimelineFolder + "/" + go.name + " Timeline.playable");
        var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
        AssetDatabase.CreateAsset(timeline, path);
        timeline.CreateTrack<AnimationTrack>(null, go.name);
        EditorUtility.SetDirty(timeline);
        AssetDatabase.SaveAssets();
        BindTimeline(go, timeline, path, "created for");
    }

    /// <summary>The character's Playable Director plays this Timeline, and its Animation Track is bound to the character's Animator.</summary>
    void BindTimeline(GameObject go, TimelineAsset timeline, string path, string verb)
    {
        Animator animator = go.GetComponent<Animator>();                 // (not '??': Unity's missing objects aren't C# null)
        if (animator == null) animator = go.GetComponentInChildren<Animator>();
        if (animator == null) animator = Undo.AddComponent<Animator>(go);
        CullWhenUnseen(animator);
        var track = timeline.GetOutputTracks().OfType<AnimationTrack>().FirstOrDefault(t => !t.isSubTrack && t.name == go.name);
        if (track == null) track = timeline.GetOutputTracks().OfType<AnimationTrack>().FirstOrDefault(t => !t.isSubTrack);
        if (track == null) { track = timeline.CreateTrack<AnimationTrack>(null, go.name); EditorUtility.SetDirty(timeline); AssetDatabase.SaveAssets(); }

        var director = go.GetComponent<PlayableDirector>();
        if (director == null) director = Undo.AddComponent<PlayableDirector>(go);
        Undo.RecordObject(director, "Create Timeline");
        director.playableAsset = timeline;
        director.SetGenericBinding(track, animator);
        EditorUtility.SetDirty(director);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);

        m_Timeline = timeline;
        m_Director = director;
        m_SelectedClip = null;
        m_OtherTimelines = null;

        // Show it in the Timeline window, ready for clips to be dragged in.
        Selection.activeGameObject = go;
        ShowTimeline(director);
        Debug.Log("[MetaHuman Import] Timeline '" + path + "' " + verb + " " + go.name + ", with its Animation Track bound to it.", timeline);
    }

    GameObject m_Character;
    TimelineAsset m_Timeline;
    PlayableDirector m_Director;          // found automatically: the director playing this timeline
    TimelineClip m_SelectedClip;
    bool m_ApplyToAllClips = true;

    bool m_SetFacing;
    float m_FacingY;
    Vector3 m_TargetWorld;                // shown and editable in the window
    bool m_HasTarget;                     // a position was applied (Shift+click or typed): new clips can get it too
    const string k_PrefMarkers = "VRgarden.MetaHumanImport.ShowMarkers";
    bool m_ShowMarkers;                   // clip starts and names in the Scene view (always shown while SHIFT is held)
    HashSet<TimelineClip> m_KnownClips;
    TimelineAsset m_KnownTimeline;
    double m_NextWatch;

    Vector3? m_Preview;                   // where Shift+click would land
    Vector2 m_Scroll;
    List<TimelineAsset> m_OtherTimelines; // other timelines that also animate this character

    struct ClipRef { public AnimationTrack track; public TimelineClip clip; public AnimationPlayableAsset asset; }

    [MenuItem("Tools/Experimental/MetaHuman Import", false, -999966)]
    public static void ShowWindow() => GetWindow<MetaHumanImportWindow>("MetaHuman Import");

    // Hook into the Scene view whenever the window exists (also after recompiling or restarting Unity).
    void OnEnable()
    {
        m_ShowMarkers = EditorPrefs.GetBool(k_PrefMarkers, false);
        EditorApplication.update -= WatchNewClips;
        EditorApplication.update += WatchNewClips;
        SceneView.duringSceneGui += OnSceneGUI;
        // Opened with a character selected: fill in the character and its Timeline automatically.
        if (m_Character == null && m_Timeline == null)
            FillFromSelection();
    }

    /// <summary>
    /// Use the object selected in the Hierarchy: find the character (the selected object or one of its
    /// parents) that is bound to an Animation Track, and the Timeline / Playable Director that animates it.
    /// </summary>
    // Selecting a character in the Hierarchy (or any part of it) switches the tool to that character.
    // Other objects (a chair, a light…) are ignored, so the current character stays.
    void OnSelectionChange()
    {
        var selected = Selection.activeGameObject;
        if (selected == null || EditorUtility.IsPersistent(selected)) return;
        if (m_Character != null && selected.transform.IsChildOf(m_Character.transform)) return;   // same character
        if (FillFromSelection(true)) { Repaint(); return; }

        // A character no Timeline animates yet (it has an Animator): show it with no Timeline, so one can be created.
        var animator = selected.GetComponentInParent<Animator>();
        if (animator == null) return;   // not a character: keep the current one
        m_Character = animator.gameObject;
        m_Timeline = null;
        m_Director = null;
        m_SelectedClip = null;
        m_OtherTimelines = null;
        SceneView.RepaintAll();
        Repaint();
    }

    bool FillFromSelection() => FillFromSelection(false);

    /// <param name="onlyAnimated">True: only a character that a Timeline animates (nothing changes otherwise).</param>
    bool FillFromSelection(bool onlyAnimated)
    {
        var selected = Selection.activeGameObject;
        if (selected == null) return false;

        var directors = Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                              .Where(d => d.playableAsset is TimelineAsset).ToList();

        // 1. The selection (or a parent) is a character bound in a timeline.
        for (var t = selected.transform; t != null; t = t.parent)
        {
            foreach (var d in directors)
            {
                var tl = (TimelineAsset)d.playableAsset;
                foreach (var track in tl.GetOutputTracks().OfType<AnimationTrack>())
                {
                    var b = d.GetGenericBinding(track);
                    var boundGo = b is GameObject g ? g : b is Component c ? c.gameObject : null;
                    if (boundGo == t.gameObject)
                    {
                        m_Character = boundGo;
                        m_Timeline = tl;
                        m_Director = d;
                        m_SelectedClip = null;
                        m_OtherTimelines = directors.Where(o => o != d && o.playableAsset != null &&
                            ((TimelineAsset)o.playableAsset).GetOutputTracks().OfType<AnimationTrack>().Any(tr =>
                            { var ob = o.GetGenericBinding(tr); return (ob is GameObject og ? og : ob is Component oc ? oc.gameObject : null) == boundGo; }))
                            .Select(o => (TimelineAsset)o.playableAsset).Distinct().ToList();
                        SceneView.RepaintAll();
                        return true;
                    }
                }
            }
        }

        // 2. Not found in any timeline: still use it as the character (only when asked with Use Selected).
        if (onlyAnimated) return false;
        m_Character = selected;
        m_Timeline = null;          // no Timeline animates it: don't keep the previous character's one
        m_Director = null;
        m_SelectedClip = null;
        m_OtherTimelines = null;
        return true;
    }

    void OnDisable()
    {
        EditorApplication.update -= WatchNewClips;
        SceneView.duringSceneGui -= OnSceneGUI;
        m_Preview = null;
        SceneView.RepaintAll();
    }

    // ================================================================= character checks

    GameObject m_Checked;                               // the character the checks below were made for
    bool m_NoLod;
    readonly List<Texture> m_BigTextures = new List<Texture>();

    /// <summary>Characters stop computing their bones when no camera sees them (Animator › Culling Mode: Cull Update Transforms).</summary>
    static void CullWhenUnseen(Animator animator)
    {
        if (animator == null || animator.cullingMode == AnimatorCullingMode.CullUpdateTransforms) return;
        Undo.RecordObject(animator, "Cull Update Transforms");
        animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
        if (animator.gameObject.scene.IsValid()) UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(animator.gameObject.scene);
    }

    /// <summary>Once per character: set its Animator's culling mode, look for LODs and for textures over 2048, then show warnings.</summary>
    void CheckCharacter()
    {
        if (m_Character == null) return;
        if (m_Checked != m_Character)
        {
            m_Checked = m_Character;
            if (!EditorUtility.IsPersistent(m_Character))
                foreach (var a in m_Character.GetComponentsInChildren<Animator>(true)) CullWhenUnseen(a);
            m_NoLod = m_Character.GetComponentInChildren<LODGroup>(true) == null;
            m_BigTextures.Clear();
            foreach (var r in m_Character.GetComponentsInChildren<Renderer>(true))
                foreach (var mat in r.sharedMaterials)
                    if (mat != null)
                        foreach (var n in mat.GetTexturePropertyNames())
                        {
                            var t = mat.GetTexture(n);
                            if (t != null && (t.width > 2048 || t.height > 2048) && !m_BigTextures.Contains(t)) m_BigTextures.Add(t);
                        }
        }
        if (m_NoLod)
            EditorGUILayout.HelpBox("'" + m_Character.name + "' has no LOD: it is drawn with all its triangles, even far away. MetaHumans are very heavy in VR: export a lower LOD from Unreal, or keep few characters in the scene.", MessageType.Warning);
        if (m_BigTextures.Count > 0)
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.HelpBox(m_BigTextures.Count + " texture" + (m_BigTextures.Count == 1 ? " is" : "s are") + " over 2048 × 2048 (biggest " + m_BigTextures.Max(t => Mathf.Max(t.width, t.height)) + "). They fill the graphics card's memory: set Max Size to 2048 or lower in their import settings.", MessageType.Warning);
                if (GUILayout.Button(new GUIContent("Select", "Select these textures in the Project window."), GUILayout.Width(55), GUILayout.Height(38)))
                    Selection.objects = m_BigTextures.Where(t => t != null).Cast<Object>().ToArray();
            }
        DrawAppearSetting();
    }

    /// <summary>Per character: hidden until the Player comes close (AppearWhenPlayerNear on the character).</summary>
    void DrawAppearSetting()
    {
        if (m_Character == null || EditorUtility.IsPersistent(m_Character)) return;
        var near = m_Character.GetComponent<AppearWhenPlayerNear>();
        GUILayout.Space(4);
        bool want = EditorGUILayout.ToggleLeft(new GUIContent("Appear when the Player is near",
            "The character is hidden until the object tagged Player (the XR Origin) comes closer than the distance below. Its Timeline keeps playing. Set per character."), near != null);
        if (want && near == null) near = Undo.AddComponent<AppearWhenPlayerNear>(m_Character);
        else if (!want && near != null) { Undo.DestroyObjectImmediate(near); near = null; }
        if (near == null) return;
        EditorGUI.BeginChangeCheck();
        float d = EditorGUILayout.Slider(new GUIContent("   Distance (m)", "The character appears when the player is closer than this. Select the character to see the circle in the Scene view."), near.distance, 1f, 30f);
        bool hide = EditorGUILayout.Toggle(new GUIContent("   Hide again when far", "Hide the character again when the player walks away."), near.hideWhenFar);
        bool fade = EditorGUILayout.Toggle(new GUIContent("   Fade in", "Fade the character in when it appears. Untick it if the character looks wrong while fading: it then appears at once."), near.fadeIn);
        if (near.fadeMaterial == null) near.fadeMaterial = AppearWhenPlayerNear.FindOrCreateFadeMaterial();
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(near, "Appear distance");
            near.distance = d;
            near.hideWhenFar = hide;
            near.fadeIn = fade;
            PrefabUtility.RecordPrefabInstancePropertyModifications(near);
        }
    }

    // ================================================================= window

    void OnGUI()
    {
        VRgardenStyles.Banner("MetaHuman Import", "Import a MetaHuman exported with GoDNA (1), build it (2), create a Timeline (3), add some animations (using the Animation Browser), then place the character and its animations in the scene (4).");
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        DrawImportStep();
        DrawBuildStep();
        VRgardenStyles.BeginSection("3. Create a Timeline for the character", "Select the built character in the scene: the tool finds its Timeline, or creates one.");
        EditorGUILayout.HelpBox("With the character selected, press Use Selected in order to create a Timeline that lets you add animation clips. The clips are accessible from Tools > Animation > Animation Browser.", MessageType.Info);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(Selection.activeGameObject == null))
                if (GUILayout.Button(new GUIContent("Use Selected", "Fill in the character selected in the Hierarchy and the Timeline that animates it."), GUILayout.Width(100)))
                    FillFromSelection();
        }

        EditorGUI.BeginChangeCheck();
        m_Character = (GameObject)EditorGUILayout.ObjectField("Character", m_Character, typeof(GameObject), true);
        m_Timeline = (TimelineAsset)EditorGUILayout.ObjectField("Timeline Asset", m_Timeline, typeof(TimelineAsset), false);
        if (EditorGUI.EndChangeCheck())
        {
            m_SelectedClip = null;   // never keep a clip from another timeline/character
            m_OtherTimelines = null;
            m_Director = FindDirector();
        }
        if (m_Director == null && m_Timeline != null) m_Director = FindDirector();
        CheckCharacter();

        if (m_OtherTimelines != null && m_OtherTimelines.Count > 0 && m_Timeline != null)
        {
            EditorGUILayout.LabelField("This character is also animated in:", EditorStyles.miniLabel);
            foreach (var other in m_OtherTimelines.ToList())
                if (GUILayout.Button("Use " + other.name, EditorStyles.miniButton))
                {
                    m_OtherTimelines.Remove(other);
                    m_OtherTimelines.Add(m_Timeline);
                    m_Timeline = other;
                    m_SelectedClip = null;
                    m_Director = FindDirector();
                }
        }

        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.ObjectField(new GUIContent("Playable Director", "Found automatically: the director in the scene that plays this Timeline."), m_Director, typeof(PlayableDirector), true);
        if (m_Character != null && m_Timeline == null)
        {
            GUILayout.Space(6);
            if (string.IsNullOrEmpty(m_Character.scene.path))
                // a prefab or preview scene (or a scene never saved): a Director made here would be lost.
                EditorGUILayout.HelpBox("'" + m_Character.name + "' is in a temporary scene (e.g. a prefab opened for editing), not in your scene. " +
                    "Go back to your scene, drag the built prefab (" + k_CharacterFolder + "/<name>/<name>.prefab) into it, select it, then create its Timeline.", MessageType.Warning);
            else
            {
                var existing = ExistingTimeline(m_Character.name);
                if (existing != null)
                {
                    if (GUILayout.Button(new GUIContent("Use " + existing.name, "A Timeline for this character already exists (" + AssetDatabase.GetAssetPath(existing) + "): the character gets a Playable Director for it, bound to its Animation Track."), GUILayout.Height(26)))
                        UseTimeline(existing);
                    GUILayout.Space(2);
                }
                if (GUILayout.Button(new GUIContent((existing != null ? "Create a new Timeline for " : "Create a Timeline for ") + m_Character.name,
                        "Makes a Timeline asset in " + k_TimelineFolder + ", a Playable Director on the character, and an Animation Track bound to it: drag animations onto that track."), GUILayout.Height(existing != null ? 20 : 26)))
                    CreateTimeline();
            }
        }
        VRgardenStyles.EndSection();

        if (m_Timeline == null || m_Character == null)
        {
            // Part 3 says what to do (select the character, create its Timeline).
            EditorGUILayout.EndScrollView();
            return;
        }
        if (m_Director == null)
        {
            EditorGUILayout.HelpBox("No Playable Director in the open scene uses this Timeline, so the character's tracks can't be found.", MessageType.Warning);
            EditorGUILayout.EndScrollView();
            return;
        }

        var clips = CharacterClips();
        VRgardenStyles.BeginSection("4. Clips Positioning", "Where the character's clips start: Shift+click in the Scene view, or type a position (Manual mode).");
        EditorGUILayout.HelpBox("Hold SHIFT and click in the Scene view to place the clip start.\nA circle shows where it will land (the character itself is ignored).\nAlternatively, you can set the position manually below.", MessageType.Info);
        GUILayout.Space(4);
        if (clips.Count == 0)
        {
            EditorGUILayout.HelpBox($"'{m_Character.name}' has no animation clips in this Timeline yet: drag animations from the Animation Browser tool onto its track in the Timeline window.", MessageType.Info);
            VRgardenStyles.EndSection();
            EditorGUILayout.EndScrollView();
            return;
        }
        m_ApplyToAllClips = EditorGUILayout.ToggleLeft(new GUIContent($"Apply offset to all clips of {m_Character.name} ({clips.Count})",
            "Ticked: Shift+click (or typing a position) moves every clip of the character, and new clips dropped on its track (e.g. from the Animation Browser) get the same position" + (m_SetFacing ? " and facing" : "") + " straight away.\nUnticked: choose one clip below; only that one moves."), m_ApplyToAllClips);

        if (!m_ApplyToAllClips)
        {
            EditorGUILayout.Space();
            GUILayout.Label("Select a Clip to Modify:");
            foreach (var c in clips)
            {
                bool selected = c.clip == m_SelectedClip;
                if (GUILayout.Toggle(selected, $"{c.track.name} › {c.clip.displayName}", "Button") && !selected)
                {
                    m_SelectedClip = c.clip;
                    m_TargetWorld = ClipToWorld(c, c.asset.position);
                    m_FacingY = ClipFacingWorld(c);
                    SceneView.RepaintAll();
                }
            }
        }

        bool ready = m_ApplyToAllClips || m_SelectedClip != null;
        if (!ready) { VRgardenStyles.EndSection(); EditorGUILayout.EndScrollView(); return; }

        EditorGUILayout.Space(4);
        EditorGUI.BeginChangeCheck();
        m_ShowMarkers = EditorGUILayout.ToggleLeft(new GUIContent("Show clip starts in the Scene view", "A circle and the clip name where each clip starts. Off: they only show while you hold SHIFT."), m_ShowMarkers);
        if (EditorGUI.EndChangeCheck()) { EditorPrefs.SetBool(k_PrefMarkers, m_ShowMarkers); SceneView.RepaintAll(); }
        m_SetFacing = EditorGUILayout.ToggleLeft("Set facing direction", m_SetFacing);
        if (m_SetFacing)
            m_FacingY = EditorGUILayout.Slider("Facing (Y angle)", m_FacingY, 0f, 360f);
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("Manual mode", "Type the position where the clips start: they move as you type.");
        // Typing a value moves the clips straight away (no button).
        EditorGUI.BeginChangeCheck();
        m_TargetWorld = EditorGUILayout.Vector3Field("Position", Tidy(m_TargetWorld));
        if (EditorGUI.EndChangeCheck()) ApplyOffset(m_TargetWorld);
        VRgardenStyles.EndSection();

        EditorGUILayout.EndScrollView();
    }

    /// <summary>Rounded to the millimetre, so tiny float leftovers (8.9e-17) read as 0.</summary>
    static Vector3 Tidy(Vector3 v)
    {
        float R(float f) { float x = Mathf.Round(f * 1000f) / 1000f; return x == 0f ? 0f : x; }   // no "-0"
        return new Vector3(R(v.x), R(v.y), R(v.z));
    }

    // ============================================================ scene view

    void OnSceneGUI(SceneView sceneView)
    {
        if (m_Timeline == null || m_Character == null || m_Director == null) return;
        if (!m_ApplyToAllClips && m_SelectedClip == null) return;

        Event e = Event.current;

        // Only take over mouse clicks while SHIFT is held, so normal selection keeps working.
        if (e.type == EventType.Layout && e.shift)
            HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        // Update the preview only when the mouse moves or SHIFT changes (no constant repainting).
        if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag ||
            e.type == EventType.KeyDown || e.type == EventType.KeyUp)
        {
            Vector3? before = m_Preview;
            m_Preview = e.shift ? RaycastIgnoringCharacter(e.mousePosition) : null;
            if (before != m_Preview || e.keyCode == KeyCode.LeftShift || e.keyCode == KeyCode.RightShift) sceneView.Repaint();
        }

        if (e.type == EventType.Repaint)
        {
            // Current clip starts (the ones that will move in orange): when switched on, or while SHIFT is held.
            if (m_ShowMarkers || e.shift)
            {
                var clips = CharacterClips();
                // One name only, so the labels don't pile up: the selected clip, or else the first one on the Timeline.
                var named = !m_ApplyToAllClips && m_SelectedClip != null ? m_SelectedClip
                          : clips.OrderBy(x => x.clip.start).Select(x => x.clip).FirstOrDefault();
                foreach (var c in clips)
                {
                    bool sel = m_ApplyToAllClips || c.clip == m_SelectedClip;
                    Vector3 p = ClipToWorld(c, c.asset.position);
                    Handles.color = sel ? new Color(1f, 0.6f, 0.1f, 0.9f) : new Color(1f, 1f, 1f, 0.4f);
                    Handles.DrawWireDisc(p, Vector3.up, 0.25f);
                    if (c.clip == named) Handles.Label(p + Vector3.up * 0.1f, c.clip.displayName);
                }
            }

            if (m_Preview.HasValue && e.shift)
            {
                Handles.color = new Color(1f, 0.5f, 0f, 0.7f);
                Handles.DrawSolidDisc(m_Preview.Value, Vector3.up, 0.3f);
                if (m_SetFacing)
                    Handles.ArrowHandleCap(0, m_Preview.Value, Quaternion.Euler(0f, m_FacingY, 0f), 0.8f, EventType.Repaint);
            }
        }

        if (e.type == EventType.MouseDown && e.button == 0 && e.shift)
        {
            var hit = RaycastIgnoringCharacter(e.mousePosition);
            if (hit.HasValue)
            {
                m_TargetWorld = hit.Value;
                ApplyOffset(hit.Value);
                Repaint();
                e.Use();
            }
        }
    }

    Vector3? RaycastIgnoringCharacter(Vector2 mouse)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(mouse);
        foreach (var h in Physics.RaycastAll(ray, 1000f).OrderBy(h => h.distance))
            if (!h.transform.IsChildOf(m_Character.transform))
                return h.point;
        return null;
    }

    // ============================================================== apply

    // ========================================================= new clips

    void WatchNewClips()
    {
        if (EditorApplication.timeSinceStartup < m_NextWatch || EditorApplication.isPlayingOrWillChangePlaymode) return;
        m_NextWatch = EditorApplication.timeSinceStartup + 0.25;
        if (m_Timeline == null || m_Character == null || m_Director == null) { m_KnownClips = null; return; }
        var clips = CharacterClips();
        if (m_KnownClips == null || m_KnownTimeline != m_Timeline)
        {
            m_KnownClips = new HashSet<TimelineClip>(clips.Select(c => c.clip));
            m_KnownTimeline = m_Timeline;
            return;
        }
        var added = clips.Where(c => !m_KnownClips.Contains(c.clip)).ToList();
        foreach (var c in clips) m_KnownClips.Add(c.clip);
        if (added.Count > 0 && m_ApplyToAllClips && m_HasTarget) ApplyTo(added, m_TargetWorld, "new clip");
    }

    void ApplyOffset(Vector3 worldPosition)
    {
        var targets = CharacterClips().Where(c => m_ApplyToAllClips || c.clip == m_SelectedClip).ToList();
        if (targets.Count == 0)
        {
            Debug.LogWarning("Character Offset Tool: no clip selected.");
            return;
        }

        m_HasTarget = true;
        m_TargetWorld = Tidy(worldPosition);   // new clips get the same position
        ApplyTo(targets, worldPosition, m_ApplyToAllClips ? null : targets[0].clip.displayName);
        // From now on, only clips added after this point count as new.
        m_KnownClips = new HashSet<TimelineClip>(CharacterClips().Select(c => c.clip));
        m_KnownTimeline = m_Timeline;
    }

    void ApplyTo(List<ClipRef> targets, Vector3 worldPosition, string what)
    {
        // The offsets live on each clip's AnimationPlayableAsset (a sub-asset of the timeline):
        // record and dirty those, so Undo works and the change is saved.
        var objects = new List<Object> { m_Timeline };
        objects.AddRange(targets.Select(t => (Object)t.asset));
        Undo.RecordObjects(objects.ToArray(), "Move Timeline clip offset");

        foreach (var c in targets)
        {
            c.asset.position = WorldToClip(c, worldPosition);
            if (m_SetFacing)
                c.asset.rotation = WorldFacingToClip(c, m_FacingY);
            EditorUtility.SetDirty(c.asset);
        }
        EditorUtility.SetDirty(m_Timeline);

        // Show the result straight away in the Timeline window and the scene.
        TimelineEditor.Refresh(RefreshReason.ContentsModified);
        if (m_Director != null) m_Director.Evaluate();
        SceneView.RepaintAll();

        Debug.Log(what == null
            ? $"Character Offset Tool: moved {targets.Count} clip(s) of {m_Character.name} to {worldPosition}"
            : what == "new clip" ? $"Character Offset Tool: placed new clip '{targets[0].clip.displayName}' at {worldPosition}"
            : $"Character Offset Tool: moved '{what}' to {worldPosition}");
    }

    // ========================================================= helpers

    PlayableDirector FindDirector()
    {
        if (m_Timeline == null) return null;
        var directors = Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                              .Where(d => d.playableAsset == m_Timeline).ToList();
        if (m_Character != null)
        {
            // Prefer the director that actually binds this character.
            var binding = directors.FirstOrDefault(d => m_Timeline.GetOutputTracks().Any(t => IsBoundToCharacter(d, t)));
            if (binding != null) return binding;
        }
        return directors.FirstOrDefault();
    }

    bool IsBoundToCharacter(PlayableDirector d, TrackAsset track)
    {
        if (m_Character == null || d == null) return false;
        var b = d.GetGenericBinding(track);
        if (b is GameObject go) return go == m_Character;
        if (b is Component comp) return comp.gameObject == m_Character;
        return false;
    }

    /// <summary>Clips on the main Animation Tracks bound to the chosen character.</summary>
    List<ClipRef> CharacterClips()
    {
        var list = new List<ClipRef>();
        if (m_Timeline == null || m_Director == null) return list;
        foreach (var track in m_Timeline.GetOutputTracks().OfType<AnimationTrack>())
        {
            if (track.isSubTrack) continue;               // override sub-tracks follow their parent's offsets
            if (!IsBoundToCharacter(m_Director, track)) continue;
            foreach (var clip in track.GetClips())
                if (clip.asset is AnimationPlayableAsset a)
                    list.Add(new ClipRef { track = track, clip = clip, asset = a });
        }
        return list;
    }

    // Clip offsets are relative to the track's space (the track offset, or the character's scene
    // position when the track uses "Apply Scene Offsets"), which itself is in the character's parent space.
    void TrackSpace(AnimationTrack track, out Vector3 basePos, out Quaternion baseRot, out Transform parent)
    {
        parent = m_Character.transform.parent;
        if (track.trackOffset == TrackOffset.ApplySceneOffsets)
        {
            basePos = m_Character.transform.localPosition;
            baseRot = m_Character.transform.localRotation;
        }
        else
        {
            basePos = track.position;
            baseRot = track.rotation;
        }
    }

    Vector3 WorldToClip(ClipRef c, Vector3 world)
    {
        TrackSpace(c.track, out var bp, out var br, out var parent);
        Vector3 local = parent != null ? parent.InverseTransformPoint(world) : world;
        return Quaternion.Inverse(br) * (local - bp);
    }

    Vector3 ClipToWorld(ClipRef c, Vector3 clipPos)
    {
        TrackSpace(c.track, out var bp, out var br, out var parent);
        Vector3 local = bp + br * clipPos;
        return parent != null ? parent.TransformPoint(local) : local;
    }

    Quaternion WorldFacingToClip(ClipRef c, float worldY)
    {
        TrackSpace(c.track, out _, out var br, out var parent);
        Quaternion world = Quaternion.Euler(0f, worldY, 0f);
        Quaternion local = parent != null ? Quaternion.Inverse(parent.rotation) * world : world;
        return Quaternion.Inverse(br) * local;
    }

    float ClipFacingWorld(ClipRef c)
    {
        TrackSpace(c.track, out _, out var br, out var parent);
        Quaternion local = br * c.asset.rotation;
        Quaternion world = parent != null ? parent.rotation * local : local;
        return Mathf.Repeat(world.eulerAngles.y, 360f);
    }
}
#endif