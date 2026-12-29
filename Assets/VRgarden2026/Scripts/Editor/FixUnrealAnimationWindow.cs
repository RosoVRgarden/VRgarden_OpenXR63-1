using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools › Animation › Fix Animations.
/// Animation FBX files made for an Unreal skeleton (pelvis, spine_01, thigh_l …) or downloaded from Mixamo
/// (mixamorig:Hips …) are imported as Generic, so they only play on a character with exactly the same bones. This re-imports them as Humanoid
/// (avatar created from the file), so Unity retargets them onto any Humanoid character, e.g. a UE5 clip
/// on a UE4 mannequin. Works on selected files or a whole folder.
/// </summary>
public class FixUnrealAnimationWindow : EditorWindow
{
    enum State { NeedsFix, Humanoid, NotSupported, CharacterModel }
    static readonly System.Text.RegularExpressions.Regex k_Mixamo = new System.Text.RegularExpressions.Regex(@"^mixamorig\d*:hips$");
    static readonly string[] k_LoopWords = { "walk", "run", "jog", "idle", "loop", "sprint", "breath", "swim" };

    class Item
    {
        public string path;
        public State state;
        public string info;
        public bool include;
        public int clips;
        public string skeleton;   // "Unreal" or "Mixamo"
    }

    DefaultAsset m_Folder;
    bool m_Subfolders = true;
    bool m_IncludeModels;
    bool m_BakeRotation = true, m_BakeY = true, m_BakeXZ;
    bool m_LoopCycles = true;
    bool m_StandingPose = true;
    bool m_ShowHelp;
    List<Item> m_Items = new List<Item>();
    Dictionary<string, ModelImporterAnimationType> m_Undo = new Dictionary<string, ModelImporterAnimationType>();
    Dictionary<string, HumanDescription> m_UndoPose = new Dictionary<string, HumanDescription>();
    Vector2 m_Scroll;
    string m_Report;
    GameObject m_Character;   // Mouth stays open: the character to fix
    string m_MouthReport;

    [MenuItem("Tools/Animation/Fix Animations", false, -999995)]
    static void OpenWindow() => Open(Selection.objects.Where(o =>
    {
        // Models or folders selected in the Project window are loaded straight away.
        string p = AssetDatabase.GetAssetPath(o);
        return !string.IsNullOrEmpty(p) && (AssetDatabase.IsValidFolder(p) || AssetImporter.GetAtPath(p) is ModelImporter);
    }).ToArray());

    static void Open(Object[] selection)
    {
        var w = GetWindow<FixUnrealAnimationWindow>("Fix Animations");
        w.minSize = new Vector2(420, 360);
        if (selection != null && selection.Length > 0) w.LoadSelection(selection);
    }

    void OnEnable() => titleContent = new GUIContent("Fix Animations");
    void OnSelectionChange() => Repaint();

    // ------------------------------------------------------------------ UI

    void OnGUI()
    {
        VRgardenStyles.Banner("Fix Animations", "Change Unreal and Mixamo clips to Unity Humanoid format.");
        VRgardenStyles.BeginSection("Files", "Drop one clip, or check a whole folder or the files selected in the Project window.");

        // Drop the clip (or its FBX) that doesn't play: it is checked straight away.
        var drop = EditorGUILayout.ObjectField(new GUIContent("Drop a clip", "Drag the animation clip that doesn't play (from the Project window, the Animation Browser or the Timeline), or its FBX file. It is checked straight away."), null, typeof(Object), false);
        if (drop is UnityEngine.Timeline.AnimationPlayableAsset tl) drop = tl.clip;          // a clip dragged from the Timeline
        if (drop != null)
        {
            LoadSelection(new[] { drop });
            if (m_Items.Count == 0) m_Report = "'" + drop.name + "' is not from an FBX/model file, so there is no rig to fix.";
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            m_Folder = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("Select a folder", "Drag a folder to check all the animation files in it."), m_Folder, typeof(DefaultAsset), false);
            if (m_Folder != null && !AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(m_Folder))) m_Folder = null;
            using (new EditorGUI.DisabledScope(m_Folder == null))
                if (GUILayout.Button("Scan folder", GUILayout.Width(90))) ScanFolder();
        }
        GUILayout.Space(6);   // space below Select a folder
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Subfolders = EditorGUILayout.ToggleLeft("Subfolders", m_Subfolders, GUILayout.Width(95));
            if (GUILayout.Button(new GUIContent("Use selected files", "The FBX files (or folders) selected in the Project window."), GUILayout.Width(130))) LoadSelection(Selection.objects);
        }
        GUILayout.Space(4);
        m_IncludeModels = EditorGUILayout.ToggleLeft(new GUIContent("Also change character models (files with a mesh)",
            "Off: only animation files are changed. A character model's rig type is used by its prefabs and Animators, so change it only on purpose."), m_IncludeModels);
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("Root motion", "Baked = the character stays where the Timeline / Animator puts it instead of being moved by the clip.");
        m_ShowHelp = EditorGUILayout.Foldout(m_ShowHelp, "What is root motion?", true);
        if (m_ShowHelp)
            EditorGUILayout.HelpBox(
                "Root motion is the movement of the whole character built into a clip: a walk that moves it forward, a turn that rotates it. " +
                "Baked (ticked) = that movement stays inside the pose, and the character stays where the Timeline, the Walk Path or the Animator puts it.\n\n" +
                "• Rotation (usually on): the clip can't turn the character. Untick it for turns that should really rotate it.\n" +
                "• Height (usually on): the character can't sink or float. Untick it for jumps, climbing or sitting down.\n" +
                "• Position (usually off): walks on the spot. Tick it when something else moves the character (e.g. the Walk Path), so the clip and the path don't both push it forward.\n\n" +
                "Position and Loop work together, they are not opposites: Position decides where the character goes (on the spot or carried forward), Loop decides how long it moves (repeats or plays once). " +
                "With the Walk Path, tick both: the clip walks on the spot, the path moves the character, and the loop keeps the legs moving for the whole walk.\n\n" +
                "Fix: re-imports the ticked files below as Humanoid with these options. Undo last fix: puts them back.", MessageType.None);
        GUILayout.Space(6);   // space after "What is root motion?"
        using (new EditorGUILayout.HorizontalScope())
        {
            m_BakeRotation = EditorGUILayout.ToggleLeft(new GUIContent("Rotation", "Ticked: the clip can't turn the character (it keeps facing the way you set it). Untick for turn animations."), m_BakeRotation, GUILayout.Width(80));
            m_BakeY = EditorGUILayout.ToggleLeft(new GUIContent("Height (Y)", "Ticked: the character can't sink into the floor or float. Untick for jumps, climbing or sitting down."), m_BakeY, GUILayout.Width(90));
            m_BakeXZ = EditorGUILayout.ToggleLeft(new GUIContent("Position (XZ)", "Ticked: walks on the spot. Tick it when something else moves the character, like the Walk Path."), m_BakeXZ);
        }
        m_LoopCycles = EditorGUILayout.ToggleLeft(new GUIContent("Loop walk, run and idle clips",
            "Clips whose name contains walk, run, jog, idle, loop, sprint, breath or swim get Loop Time, so they repeat when stretched on the Timeline instead of freezing after one cycle. Other clips are left as they are."), m_LoopCycles);
        m_StandingPose = EditorGUILayout.ToggleLeft(new GUIContent("Straighten the set-up pose",
            "A clip downloaded on its own (e.g. a Mixamo walk without a T-pose) sets its avatar up from its first frame, often with bent knees. " +
            "On other characters the knees then bend backwards and the feet cross. Ticked: the legs are set straight and the arms out to the sides before the clip is converted."), m_StandingPose);
        VRgardenStyles.EndSection();

        MouthSection();

        VRgardenStyles.BeginSection("Files to fix", "● needs fixing · ✔ already Humanoid · – not an Unreal or Mixamo file. Untick a file to leave it out.", GUILayout.ExpandHeight(true));
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll, GUILayout.ExpandHeight(true));
        if (m_Items.Count == 0) EditorGUILayout.HelpBox("Choose a folder and press Scan folder, or select FBX files and press Use selected files.", MessageType.Info);
        foreach (var it in m_Items)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                bool canFix = it.state == State.NeedsFix || (it.state == State.CharacterModel && m_IncludeModels);
                using (new EditorGUI.DisabledScope(!canFix))
                    it.include = EditorGUILayout.Toggle(it.include && canFix, GUILayout.Width(16));
                var c = GUI.color;
                GUI.color = it.state == State.NeedsFix ? new Color(1f, 0.75f, 0.3f) : it.state == State.Humanoid ? new Color(0.5f, 0.9f, 0.5f) : Color.gray;
                GUILayout.Label(it.state == State.NeedsFix ? "●" : it.state == State.Humanoid ? "✔" : "–", GUILayout.Width(14));
                GUI.color = c;
                GUILayout.Label(new GUIContent(System.IO.Path.GetFileName(it.path), it.path), GUILayout.MinWidth(120));
                GUILayout.Label(new GUIContent(it.info, it.info), EditorStyles.miniLabel, GUILayout.Width(200));
                if (GUILayout.Button("Select", GUILayout.Width(50))) { var o = AssetDatabase.LoadMainAssetAtPath(it.path); Selection.activeObject = o; EditorGUIUtility.PingObject(o); }
            }
        }
        EditorGUILayout.EndScrollView();

        int n = m_Items.Count(i => i.include && (i.state == State.NeedsFix || (i.state == State.CharacterModel && m_IncludeModels)));
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(n == 0))
                if (GUILayout.Button("Fix " + n + " file" + (n == 1 ? "" : "s"), GUILayout.Height(28))) Fix();
            using (new EditorGUI.DisabledScope(m_Undo.Count == 0))
                if (GUILayout.Button(new GUIContent("Undo last fix", "Puts the files of the last fix back to their previous rig type."), GUILayout.Height(28), GUILayout.Width(110))) UndoLast();
        }
        if (!string.IsNullOrEmpty(m_Report)) EditorGUILayout.HelpBox(m_Report, MessageType.None);
        VRgardenStyles.EndSection();
    }

    // ------------------------------------------------------------------ mouth stays open

    void MouthSection()
    {
        VRgardenStyles.BeginSection("Mouth stays open", "Clips without jaw movement (Mixamo, many Unreal clips) leave the mouth of a character with a jaw bone hanging open. This frees the jaw from the animations and puts it back in the model's own closed position.");
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Character = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Character", "The character in the scene (or its prefab) whose mouth stays open when it is animated."), m_Character, typeof(GameObject), true);
            using (new EditorGUI.DisabledScope(m_Character == null))
                if (GUILayout.Button(new GUIContent("Close mouth", "Removes the Jaw from the character's Humanoid avatar (the clips no longer move it), then sets the jaw back to the model's own position, in the scene and in its prefab."), GUILayout.Width(95)))
                    m_MouthReport = CloseMouth(m_Character);
        }
        if (!string.IsNullOrEmpty(m_MouthReport)) { GUILayout.Space(2); GUILayout.Label(m_MouthReport, EditorStyles.wordWrappedMiniLabel); }
        VRgardenStyles.EndSection();
    }

    /// <summary>Unmaps the Jaw from the avatar's model file and puts the jaw bone back in the model's rest pose (scene object and prefab).</summary>
    static string CloseMouth(GameObject go)
    {
        var animator = go.GetComponentInChildren<Animator>(true) ?? go.GetComponentInParent<Animator>();
        if (animator == null || animator.avatar == null) return "'" + go.name + "' has no Animator with an avatar.";
        string modelPath = AssetDatabase.GetAssetPath(animator.avatar);
        var imp = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (imp == null) return "The avatar of '" + go.name + "' does not come from a model file, so it can't be changed here.";

        // 1. The clips no longer move the jaw: remove it from the Humanoid mapping.
        var hd = imp.humanDescription;
        string jawName = hd.human.Where(h => h.humanName == "Jaw").Select(h => h.boneName).FirstOrDefault();
        bool unmapped = !string.IsNullOrEmpty(jawName);
        if (unmapped)
        {
            hd.human = hd.human.Where(h => h.humanName != "Jaw").ToArray();
            imp.humanDescription = hd;
            imp.SaveAndReimport();
        }

        // 2. The jaw's own position in the model (the pose the face was made in, mouth closed).
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        var bones = model != null ? model.GetComponentsInChildren<Transform>(true) : new Transform[0];
        var rest = bones.FirstOrDefault(t => t.name == jawName) ?? bones.FirstOrDefault(t => t.name.ToLowerInvariant().Contains("jaw"));
        if (rest == null) return unmapped ? "Jaw removed from the avatar, but no jaw bone was found in " + System.IO.Path.GetFileName(modelPath) + "." : "No jaw bone found: the open mouth comes from something else (e.g. a blendshape).";

        int fixedCount = 0;
        string assetPath = AssetDatabase.GetAssetPath(go);
        if (string.IsNullOrEmpty(assetPath))   // an object in the scene
        {
            var jaw = animator.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == rest.name);
            if (jaw != null)
            {
                Undo.RecordObject(jaw, "Close mouth");
                jaw.localRotation = rest.localRotation;
                jaw.localPosition = rest.localPosition;
                PrefabUtility.RecordPrefabInstancePropertyModifications(jaw);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(jaw.gameObject.scene);
                fixedCount++;
            }
            string prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(animator.gameObject);
            if (!string.IsNullOrEmpty(prefab) && prefab != modelPath && FixPrefabJaw(prefab, rest)) fixedCount++;
            animator.Rebind();
        }
        else if (assetPath != modelPath && FixPrefabJaw(assetPath, rest)) fixedCount++;

        return (unmapped ? "Jaw removed from the avatar of " + System.IO.Path.GetFileName(modelPath) + "; " : "The jaw was already free; ")
            + "jaw set back to the model's closed position" + (fixedCount > 1 ? " (scene and prefab)" : "") + ". Save the scene to keep it.";
    }

    static bool FixPrefabJaw(string path, Transform rest)
    {
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var jaw = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == rest.name);
            if (jaw == null || (jaw.localRotation == rest.localRotation && jaw.localPosition == rest.localPosition)) return false;
            jaw.localRotation = rest.localRotation;
            jaw.localPosition = rest.localPosition;
            PrefabUtility.SaveAsPrefabAsset(root, path);
            return true;
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    // ------------------------------------------------------------------ find files

    void ScanFolder()
    {
        string folder = AssetDatabase.GetAssetPath(m_Folder);
        var paths = AssetDatabase.FindAssets("t:Model", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => m_Subfolders || System.IO.Path.GetDirectoryName(p).Replace('\\', '/') == folder);
        Build(paths);
    }

    void LoadSelection(Object[] objects)
    {
        var paths = new List<string>();
        foreach (var o in objects)
        {
            string p = AssetDatabase.GetAssetPath(o);
            if (string.IsNullOrEmpty(p)) continue;
            if (AssetDatabase.IsValidFolder(p)) { m_Folder = (DefaultAsset)AssetDatabase.LoadMainAssetAtPath(p); paths.AddRange(AssetDatabase.FindAssets("t:Model", new[] { p }).Select(AssetDatabase.GUIDToAssetPath)); }
            else if (AssetImporter.GetAtPath(p) is ModelImporter) paths.Add(p);
        }
        Build(paths);
    }

    void Build(IEnumerable<string> paths)
    {
        m_Items = paths.Distinct().Select(Inspect).Where(i => i != null).OrderBy(i => i.state).ThenBy(i => i.path).ToList();
        int fix = m_Items.Count(i => i.state == State.NeedsFix);
        m_Report = m_Items.Count + " model files: " + fix + " to fix, " + m_Items.Count(i => i.state == State.Humanoid) + " already Humanoid.";
        Repaint();
    }

    static Item Inspect(string path)
    {
        var imp = AssetImporter.GetAtPath(path) as ModelImporter;
        if (imp == null) return null;
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        int clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Count(c => !c.name.StartsWith("__preview__"));
        var names = root != null ? new HashSet<string>(root.GetComponentsInChildren<Transform>(true).Select(t => t.name.ToLowerInvariant())) : new HashSet<string>();
        // Bone names may carry an exporter prefix, e.g. "rig_Manny1:pelvis": compare the part after the last ':'.
        var bare = new HashSet<string>(names.Select(n => n.Substring(n.LastIndexOf(':') + 1)));
        bool unreal = bare.Contains("pelvis") && bare.Contains("spine_01") && (bare.Contains("thigh_l") || bare.Contains("thigh_r"));
        bool mixamo = !unreal && names.Any(n => k_Mixamo.IsMatch(n));
        bool hasMesh = root != null && root.GetComponentInChildren<SkinnedMeshRenderer>(true) != null;
        var it = new Item { path = path, clips = clips, include = true, skeleton = unreal ? "Unreal" : mixamo ? "Mixamo" : null };
        if (!unreal && !mixamo) { it.state = State.NotSupported; it.info = "not an Unreal or Mixamo skeleton"; }
        else if (imp.animationType == ModelImporterAnimationType.Human && !hasMesh && (clips == 0 || BrokenAvatar(imp, path)))
        {
            // Humanoid, but its avatar is missing or copied from another skeleton that doesn't match: Unity imports no animation.
            it.state = State.NeedsFix;
            it.info = it.skeleton + " · Humanoid, wrong avatar (no animation) → fix";
        }
        else if (imp.animationType == ModelImporterAnimationType.Human && !hasMesh && PoseProblem(imp, path, false) is string bent)
        {
            it.state = State.NeedsFix;
            it.info = it.skeleton + " · Humanoid, set up with " + bent + " → straighten";
        }
        else if (imp.animationType == ModelImporterAnimationType.Human)
        {
            var av = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
            it.state = State.Humanoid; it.info = it.skeleton + " · Humanoid" + (av != null && !av.isValid ? " (avatar invalid!)" : "") + " · " + clips + " clip" + (clips == 1 ? "" : "s");
        }
        else if (hasMesh) { it.state = State.CharacterModel; it.info = it.skeleton + " · " + imp.animationType + " character model"; }
        else if (clips == 0) { it.state = State.NotSupported; it.info = it.skeleton + " · no animation"; }
        else { it.state = State.NeedsFix; it.info = it.skeleton + " · " + imp.animationType + " → Humanoid · " + clips + " clip" + (clips == 1 ? "" : "s"); }
        return it;
    }

    static bool BrokenAvatar(ModelImporter imp, string path)
    {
        if (imp.avatarSetup == ModelImporterAvatarSetup.CopyFromOther)
            return imp.sourceAvatar == null || !imp.sourceAvatar.isValid || !imp.sourceAvatar.isHuman;
        var av = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
        return av == null || !av.isValid;
    }

    // Root motion, loop and a readable name for each clip of the file.
    void SetUpClips(ModelImporter imp, string path, ModelImporterClipAnimation[] clips)
    {
        string file = System.IO.Path.GetFileNameWithoutExtension(path);
        foreach (var c in clips)
        {
            c.lockRootRotation = m_BakeRotation; c.keepOriginalOrientation = true;
            c.lockRootHeightY = m_BakeY; c.keepOriginalPositionY = true;
            c.lockRootPositionXZ = m_BakeXZ; c.keepOriginalPositionXZ = true;
            string n = (c.name + " " + file).ToLowerInvariant();
            if (m_LoopCycles && k_LoopWords.Any(n.Contains)) c.loopTime = true;
            // Unreal exports often name the clip "Take 001": use the file name instead (easier to find on the Timeline).
            if (clips.Length == 1 && c.name.StartsWith("Take ")) c.name = file;
        }
        imp.clipAnimations = clips;
    }

    // ------------------------------------------------------------------ fix

    void Fix()
    {
        var targets = m_Items.Where(i => i.include && (i.state == State.NeedsFix || (i.state == State.CharacterModel && m_IncludeModels))).ToList();
        m_Undo.Clear();
        int ok = 0;
        var problems = new List<string>();
        var secondPass = new List<string>();
        try
        {
            AssetDatabase.StartAssetEditing();
            for (int k = 0; k < targets.Count; k++)
            {
                var it = targets[k];
                EditorUtility.DisplayProgressBar("Fix Animations", System.IO.Path.GetFileName(it.path), (float)k / targets.Count);
                var imp = (ModelImporter)AssetImporter.GetAtPath(it.path);
                m_Undo[it.path] = imp.animationType;
                imp.animationType = ModelImporterAnimationType.Human;
                imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;   // Unity maps Unreal and Mixamo bone names by itself
                imp.sourceAvatar = null;
                var clips = imp.clipAnimations.Length > 0 ? imp.clipAnimations : imp.defaultClipAnimations;
                if (clips.Length == 0) secondPass.Add(it.path);   // a broken import lists no clips yet: set them up after re-importing
                else SetUpClips(imp, it.path, clips);
                imp.SaveAndReimport();
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            EditorUtility.ClearProgressBar();
        }
        foreach (var path in secondPass)
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(path);
            var clips = imp.defaultClipAnimations;
            if (clips.Length == 0) continue;
            SetUpClips(imp, path, clips);
            imp.SaveAndReimport();
        }

        int straightened = 0;
        m_UndoPose.Clear();
        if (m_StandingPose)
            foreach (var it in targets)
            {
                var imp = (ModelImporter)AssetImporter.GetAtPath(it.path);
                var before = imp.humanDescription;
                if (PoseProblem(imp, it.path, true) == null) continue;
                m_UndoPose[it.path] = before;
                imp.SaveAndReimport();
                straightened++;
            }

        foreach (var it in targets)
        {
            var av = AssetDatabase.LoadAllAssetsAtPath(it.path).OfType<Avatar>().FirstOrDefault();
            if (av != null && av.isValid && av.isHuman) ok++;
            else problems.Add(System.IO.Path.GetFileName(it.path));
        }
        m_Report = "Fixed " + ok + " of " + targets.Count + " file(s): now Humanoid." +
                   (problems.Count > 0 ? "\nCould not make a valid Humanoid avatar for: " + string.Join(", ", problems) + ". Open its Rig tab › Configure… to check the bones." : "");
        Debug.Log("[Fix Animations] " + m_Report);
        Build(m_Items.Select(i => i.path).ToList());
        m_Report = "Fixed " + ok + " of " + targets.Count + " file(s)." + (straightened > 0 ? " " + straightened + " set up standing straight." : "") +
                   (problems.Count > 0 ? " Problems: " + string.Join(", ", problems) : "");
    }

    // ------------------------------------------------------------------ set-up pose

    /// The pose a Humanoid avatar is set up from must stand straight: legs straight down, arms out to the sides.
    /// A clip downloaded without a T-pose is set up from its first frame instead. Returns what is off
    /// (e.g. "knees bent 40°"), or null when the pose is fine. apply = straighten it in the importer (then re-import).
    static string PoseProblem(ModelImporter imp, string path, bool apply)
    {
        var hd = imp.humanDescription;
        if (hd.human == null || hd.human.Length == 0 || hd.skeleton == null || hd.skeleton.Length == 0) return null;
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) return null;
        var go = Object.Instantiate(asset);
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var byName = new Dictionary<string, Transform>();
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (t != go.transform && !byName.ContainsKey(t.name)) byName[t.name] = t;
            foreach (var sb in hd.skeleton)
                if (byName.TryGetValue(sb.name, out var t)) { t.localPosition = sb.position; t.localRotation = sb.rotation; }
            var human = new Dictionary<string, Transform>();
            foreach (var hb in hd.human)
                if (byName.TryGetValue(hb.boneName, out var t)) human[hb.humanName] = t;
            Transform B(string n) => human.TryGetValue(n, out var t) ? t : null;

            var up = go.transform.up;
            var lArm = B("LeftUpperArm"); var rArm = B("RightUpperArm");
            Vector3 leftward = lArm != null && rArm != null ? Vector3.ProjectOnPlane(lArm.position - rArm.position, up).normalized : -go.transform.right;
            var forward = Vector3.Cross(up, leftward);

            float knee = 0f, arm = 0f;
            foreach (var side in new[] { "Left", "Right" })
            {
                var u = B(side + "UpperLeg"); var l = B(side + "LowerLeg"); var f = B(side + "Foot");
                if (u != null && l != null && f != null) knee = Mathf.Max(knee, Vector3.Angle(l.position - u.position, f.position - l.position));
                var a = B(side + "UpperArm"); var fa = B(side + "LowerArm"); var h = B(side + "Hand");
                var outward = side == "Left" ? leftward : -leftward;
                if (a != null && fa != null) arm = Mathf.Max(arm, Vector3.Angle(fa.position - a.position, outward));
                if (fa != null && h != null) arm = Mathf.Max(arm, Vector3.Angle(h.position - fa.position, outward));
            }
            var parts = new List<string>();
            // Motion-capture rest poses often have knees bent 15–25°: that is fine. A set-up taken from an animation's
            // first frame (e.g. a Mixamo walk without a T-pose) bends them much more (Remy@Walking: 40°).
            if (knee >= 30f) parts.Add("knees bent " + Mathf.RoundToInt(knee) + "°");
            if (arm >= 15f) parts.Add("arms " + Mathf.RoundToInt(arm) + "° from a T-pose");
            if (parts.Count == 0) return null;
            if (!apply) return string.Join(", ", parts);

            foreach (var side in new[] { "Left", "Right" })
            {
                Point(B(side + "UpperLeg"), B(side + "LowerLeg"), -up);
                Point(B(side + "LowerLeg"), B(side + "Foot"), -up);
                var foot = B(side + "Foot"); var toes = B(side + "Toes");
                if (foot != null && toes != null)
                {
                    var d = toes.position - foot.position;
                    float h = Vector3.Dot(d, up);
                    Point(foot, toes, forward * Vector3.ProjectOnPlane(d, up).magnitude + up * h);   // toes straight ahead, same tilt
                }
                var outward = side == "Left" ? leftward : -leftward;
                Point(B(side + "UpperArm"), B(side + "LowerArm"), outward);
                Point(B(side + "LowerArm"), B(side + "Hand"), outward);
            }
            var skeleton = hd.skeleton;
            for (int i = 0; i < skeleton.Length; i++)
                if (byName.TryGetValue(skeleton[i].name, out var t)) skeleton[i].rotation = t.localRotation;
            hd.skeleton = skeleton;
            imp.humanDescription = hd;
            return string.Join(", ", parts);
        }
        finally { Object.DestroyImmediate(go); }
    }

    /// Turns bone a so that its child b lies in the given direction.
    static void Point(Transform a, Transform b, Vector3 direction)
    {
        if (a == null || b == null) return;
        a.rotation = Quaternion.FromToRotation(b.position - a.position, direction) * a.rotation;
    }

    void UndoLast()
    {
        try
        {
            AssetDatabase.StartAssetEditing();
            foreach (var kv in m_Undo)
            {
                var imp = AssetImporter.GetAtPath(kv.Key) as ModelImporter;
                if (imp == null) continue;
                imp.animationType = kv.Value;
                if (kv.Value != ModelImporterAnimationType.Human) imp.avatarSetup = kv.Value == ModelImporterAnimationType.Generic ? ModelImporterAvatarSetup.NoAvatar : imp.avatarSetup;
                imp.SaveAndReimport();
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        foreach (var kv in m_UndoPose)
        {
            if (!(AssetImporter.GetAtPath(kv.Key) is ModelImporter imp) || imp.animationType != ModelImporterAnimationType.Human) continue;
            imp.humanDescription = kv.Value;
            imp.SaveAndReimport();
        }
        m_UndoPose.Clear();
        int count = m_Undo.Count;
        m_Undo.Clear();
        Build(m_Items.Select(i => i.path).ToList());
        m_Report = "Put " + count + " file(s) back to their previous rig type.";
    }
}
