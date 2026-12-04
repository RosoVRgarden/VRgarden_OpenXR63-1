using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools › VRgarden › Fix Unreal Animation (also right-click › VRgarden › Fix Unreal Animation).
/// Animation FBX files made for an Unreal skeleton (pelvis, spine_01, thigh_l …) are imported as Generic,
/// so they only play on a character with exactly the same bones. This re-imports them as Humanoid
/// (avatar created from the file), so Unity retargets them onto any Humanoid character, e.g. a UE5 clip
/// on a UE4 mannequin. Works on selected files or a whole folder.
/// </summary>
public class FixUnrealAnimationWindow : EditorWindow
{
    enum State { NeedsFix, Humanoid, NotUnreal, CharacterModel }

    class Item
    {
        public string path;
        public State state;
        public string info;
        public bool include;
        public int clips;
    }

    DefaultAsset m_Folder;
    bool m_Subfolders = true;
    bool m_IncludeModels;
    bool m_BakeRotation = true, m_BakeY = true, m_BakeXZ;
    List<Item> m_Items = new List<Item>();
    Dictionary<string, ModelImporterAnimationType> m_Undo = new Dictionary<string, ModelImporterAnimationType>();
    Vector2 m_Scroll;
    string m_Report;

    [MenuItem("Tools/Animation/Fix Unreal Animation", false, 1002)]
    static void OpenWindow() => Open(Selection.objects.Where(o =>
    {
        // Models or folders selected in the Project window are loaded straight away.
        string p = AssetDatabase.GetAssetPath(o);
        return !string.IsNullOrEmpty(p) && (AssetDatabase.IsValidFolder(p) || AssetImporter.GetAtPath(p) is ModelImporter);
    }).ToArray());

    static void Open(Object[] selection)
    {
        var w = GetWindow<FixUnrealAnimationWindow>("Fix Unreal Animation");
        w.minSize = new Vector2(420, 360);
        if (selection != null && selection.Length > 0) w.LoadSelection(selection);
    }

    void OnSelectionChange() => Repaint();

    // ------------------------------------------------------------------ UI

    void OnGUI()
    {
        GUILayout.Label("Fix Unreal Animation", new GUIStyle(EditorStyles.boldLabel) { fontSize = 15 });
        EditorGUILayout.LabelField("Unreal-skeleton clips (pelvis, spine_01 …) become Humanoid, so they play on any Humanoid character.", EditorStyles.wordWrappedMiniLabel);
        GUILayout.Space(4);

        using (new EditorGUILayout.HorizontalScope())
        {
            m_Folder = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("Folder", "Drag a folder to check all the animation files in it."), m_Folder, typeof(DefaultAsset), false);
            if (m_Folder != null && !AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(m_Folder))) m_Folder = null;
            using (new EditorGUI.DisabledScope(m_Folder == null))
                if (GUILayout.Button("Scan folder", GUILayout.Width(90))) ScanFolder();
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Subfolders = EditorGUILayout.ToggleLeft("Subfolders", m_Subfolders, GUILayout.Width(95));
            if (GUILayout.Button(new GUIContent("Use selected files", "The FBX files (or folders) selected in the Project window."), GUILayout.Width(130))) LoadSelection(Selection.objects);
        }
        m_IncludeModels = EditorGUILayout.ToggleLeft(new GUIContent("Also change character models (files with a mesh)",
            "Off: only animation files are changed. A character model's rig type is used by its prefabs and Animators, so change it only on purpose."), m_IncludeModels);

        GUILayout.Space(4);
        EditorGUILayout.LabelField(new GUIContent("Root motion (Bake Into Pose)", "Baked = the character stays where the Timeline / Animator puts it instead of being moved by the clip."), EditorStyles.boldLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            m_BakeRotation = EditorGUILayout.ToggleLeft(new GUIContent("Rotation", "The clip doesn't turn the character."), m_BakeRotation, GUILayout.Width(80));
            m_BakeY = EditorGUILayout.ToggleLeft(new GUIContent("Height (Y)", "The character doesn't sink or float."), m_BakeY, GUILayout.Width(90));
            m_BakeXZ = EditorGUILayout.ToggleLeft(new GUIContent("Position (XZ)", "The character stays in place (e.g. walking on the spot)."), m_BakeXZ);
        }

        GUILayout.Space(4);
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
                GUILayout.Label(it.info, EditorStyles.miniLabel, GUILayout.Width(170));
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
        bool unreal = names.Contains("pelvis") && names.Contains("spine_01") && (names.Contains("thigh_l") || names.Contains("thigh_r"));
        bool hasMesh = root != null && root.GetComponentInChildren<SkinnedMeshRenderer>(true) != null;
        var it = new Item { path = path, clips = clips, include = true };
        if (!unreal) { it.state = State.NotUnreal; it.info = "not an Unreal skeleton"; }
        else if (imp.animationType == ModelImporterAnimationType.Human)
        {
            var av = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
            it.state = State.Humanoid; it.info = "Humanoid" + (av != null && !av.isValid ? " (avatar invalid!)" : "") + " · " + clips + " clip" + (clips == 1 ? "" : "s");
        }
        else if (hasMesh) { it.state = State.CharacterModel; it.info = imp.animationType + " character model"; }
        else if (clips == 0) { it.state = State.NotUnreal; it.info = "no animation"; }
        else { it.state = State.NeedsFix; it.info = imp.animationType + " → Humanoid · " + clips + " clip" + (clips == 1 ? "" : "s"); }
        return it;
    }

    // ------------------------------------------------------------------ fix

    void Fix()
    {
        var targets = m_Items.Where(i => i.include && (i.state == State.NeedsFix || (i.state == State.CharacterModel && m_IncludeModels))).ToList();
        m_Undo.Clear();
        int ok = 0;
        var problems = new List<string>();
        try
        {
            AssetDatabase.StartAssetEditing();
            for (int k = 0; k < targets.Count; k++)
            {
                var it = targets[k];
                EditorUtility.DisplayProgressBar("Fix Unreal Animation", System.IO.Path.GetFileName(it.path), (float)k / targets.Count);
                var imp = (ModelImporter)AssetImporter.GetAtPath(it.path);
                m_Undo[it.path] = imp.animationType;
                imp.animationType = ModelImporterAnimationType.Human;
                imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;   // Unity maps Unreal bone names by itself
                var clips = imp.clipAnimations.Length > 0 ? imp.clipAnimations : imp.defaultClipAnimations;
                foreach (var c in clips)
                {
                    c.lockRootRotation = m_BakeRotation; c.keepOriginalOrientation = true;
                    c.lockRootHeightY = m_BakeY; c.keepOriginalPositionY = true;
                    c.lockRootPositionXZ = m_BakeXZ; c.keepOriginalPositionXZ = true;
                }
                imp.clipAnimations = clips;
                imp.SaveAndReimport();
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            EditorUtility.ClearProgressBar();
        }

        foreach (var it in targets)
        {
            var av = AssetDatabase.LoadAllAssetsAtPath(it.path).OfType<Avatar>().FirstOrDefault();
            if (av != null && av.isValid && av.isHuman) ok++;
            else problems.Add(System.IO.Path.GetFileName(it.path));
        }
        m_Report = "Fixed " + ok + " of " + targets.Count + " file(s): now Humanoid." +
                   (problems.Count > 0 ? "\nCould not make a valid Humanoid avatar for: " + string.Join(", ", problems) + ". Open its Rig tab › Configure… to check the bones." : "");
        Debug.Log("[Fix Unreal Animation] " + m_Report);
        Build(m_Items.Select(i => i.path).ToList());
        m_Report = "Fixed " + ok + " of " + targets.Count + " file(s)." + (problems.Count > 0 ? " Problems: " + string.Join(", ", problems) : "");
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
        int count = m_Undo.Count;
        m_Undo.Clear();
        Build(m_Items.Select(i => i.path).ToList());
        m_Report = "Put " + count + " file(s) back to their previous rig type.";
    }
}
