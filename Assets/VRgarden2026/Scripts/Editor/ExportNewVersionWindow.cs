using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools › VRgarden › Export New Version as Package.
/// Lists every asset changed since a date (by default the last export) and exports them as a .unitypackage
/// to update students' copies of the project. Scenes and their baked lighting are never exported,
/// so the students' own scenes are not overwritten.
/// </summary>
public class ExportNewVersionWindow : EditorWindow
{
    const string k_LastExportKey = "VRgarden.LastExportDate";
    const string k_DefaultSince = "2026-11-03";

    string m_Since;
    Vector2 m_Scroll;
    List<Entry> m_Entries = new List<Entry>();
    string m_Message;
    bool m_AddScenePrefabs = true;
    const string k_PrefabFolder = "Assets/VRgarden Update Prefabs";

    class Entry { public string path; public DateTime modified; public bool include = true; }

    [MenuItem("Tools/Utils/Export New Version as Package", false, -999975)]
    static void Open()
    {
        var w = GetWindow<ExportNewVersionWindow>("Export New Version");
        w.minSize = new Vector2(460, 420);
    }

    void OnEnable()
    {
        m_Since = EditorPrefs.GetString(k_LastExportKey, k_DefaultSince);
        Scan();
    }

    void OnGUI()
    {
        VRgardenStyles.Banner("Export New Version as Package", "The assets changed since the last export, packed for the student computers.");
        VRgardenStyles.BeginSection("Changes", "Never exported: scenes, baked lighting, samples, VRgarden Animations, VRgarden Sounds.", GUILayout.ExpandHeight(true));
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField(new GUIContent("Changes since", "Assets modified after this day (yyyy-mm-dd). Starts at the date of the last export."), GUILayout.Width(100));
            string s = EditorGUILayout.DelayedTextField(m_Since, GUILayout.Width(100));
            if (s != m_Since) { m_Since = s; RequestScan(false); }
            if (GUILayout.Button(new GUIContent("Refresh", "Imports files changed on disk, then lists the changes again."), GUILayout.Width(65))) RequestScan(true);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("All", GUILayout.Width(40))) m_Entries.ForEach(e => e.include = true);
            if (GUILayout.Button("None", GUILayout.Width(45))) m_Entries.ForEach(e => e.include = false);
        }
        EditorGUILayout.LabelField(new GUIContent("Never exported: scenes, baked lighting, samples, VRgarden Animations, VRgarden Sounds.", "Scenes (.unity), LightingData, lightmaps and reflection probe images belong to a scene, so the students' scenes stay as they are. The VRgarden Animations and VRgarden Sounds folders are never included, not even when something uses their clips."), EditorStyles.miniLabel);

        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        string folder = null;
        foreach (var e in m_Entries)
        {
            string f = Path.GetDirectoryName(e.path).Replace('\\', '/');
            if (f != folder) { folder = f; EditorGUILayout.LabelField(f, EditorStyles.boldLabel); }
            using (new EditorGUILayout.HorizontalScope())
            {
                e.include = EditorGUILayout.ToggleLeft(Path.GetFileName(e.path), e.include);
                GUILayout.Label(e.modified.ToString("dd MMM HH:mm"), EditorStyles.miniLabel, GUILayout.Width(80));
                if (GUILayout.Button("Select", GUILayout.Width(55))) EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(e.path));
            }
        }
        if (m_Entries.Count == 0) EditorGUILayout.HelpBox("Nothing changed since " + m_Since + ".", MessageType.Info);
        EditorGUILayout.EndScrollView();
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("Scene objects");
        var objs = SceneObjects();
        m_AddScenePrefabs = EditorGUILayout.ToggleLeft(new GUIContent("Add scene objects as prefabs: " + (objs.Count == 0 ? "none found" : string.Join(", ", objs.Select(o => o.name).ToArray())),
            "The XR Origin, boat, water, Scene Status and Lighting Check of the open scene are saved as prefabs in '" + k_PrefabFolder + "', added to the package, then the folder is moved to the Trash. The scene itself is not changed."), m_AddScenePrefabs);
        VRgardenStyles.EndSection();

        // ---- Tools: every VRgarden tool, whatever its date
        var toolFolders = ToolFolders();
        VRgardenStyles.BeginSection("Tools", "Every VRgarden tool, to put them in another project. Remove older copies of the tools from that project first, or Unity finds each tool twice.");
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(new GUIContent("All the VRgarden tools: " + string.Join(", ", toolFolders.Select(f => Path.GetFileName(f)).ToArray()) + " (" + ToolFiles(toolFolders).Count + " files).",
                string.Join("\n", toolFolders.ToArray())), EditorStyles.wordWrappedLabel);
            using (new EditorGUI.DisabledScope(toolFolders.Count == 0))
                if (GUILayout.Button(new GUIContent("Export tools…", "Export all the tools as one .unitypackage, whatever their date. Doesn't change the date of the last export."), GUILayout.Width(110))) ExportTools(toolFolders);
        }
        VRgardenStyles.EndSection();
        GUILayout.Space(4);

        int count = m_Entries.Count(e => e.include);
        using (new EditorGUI.DisabledScope(count == 0))
            if (GUILayout.Button("Export " + count + " assets as package…", GUILayout.Height(28))) Export();
        if (!string.IsNullOrEmpty(m_Message)) EditorGUILayout.HelpBox(m_Message, MessageType.Info);
    }

    // Rebuilding the list while the window is being drawn makes Unity keep the old picture until the next redraw.
    // So the scan runs right after this frame, then the window redraws at once.
    void RequestScan(bool importChanges)
    {
        EditorApplication.delayCall += () =>
        {
            if (this == null) return;
            if (importChanges) AssetDatabase.Refresh();   // files saved by other apps are not imported yet
            Scan();
            Repaint();
        };
        GUIUtility.ExitGUI();
    }

    void OnFocus() => Repaint();

    void Scan()
    {
        m_Entries.Clear();
        m_Message = null;
        if (!DateTime.TryParse(m_Since, out DateTime since)) { m_Message = "Write the date as yyyy-mm-dd."; return; }
        since = since.Date.AddDays(1);   // changes made after that day
        string root = Path.GetDirectoryName(Application.dataPath);
        foreach (var full in Directory.GetFiles(Application.dataPath, "*", SearchOption.AllDirectories))
        {
            string path = "Assets" + full.Substring(Application.dataPath.Length).Replace('\\', '/');
            if (Excluded(path)) continue;
            DateTime m = Modified(full);
            if (m < since) continue;
            m_Entries.Add(new Entry { path = path, modified = m });
        }
        m_Entries = m_Entries.OrderBy(e => Path.GetDirectoryName(e.path)).ThenBy(e => e.path).ToList();
    }

    static readonly string[] k_Libraries = { "VRgarden Animations", "VRgarden Sounds", "AnimationShowroom" };   // libraries and the showroom stay out of student updates

    static bool Excluded(string path)
    {
        string name = Path.GetFileName(path);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".meta" || name.StartsWith(".")) return true;                      // meta files go with their asset; .DS_Store
        if (ext == ".unity" || ext == ".unitypackage") return true;                   // scenes, packages
        if (name == "LightingData.asset" || name.StartsWith("Lightmap-") || name.StartsWith("ReflectionProbe-")) return true; // baked lighting of a scene
        if (path.Contains("/Samples/") || path.StartsWith("Assets/UnityPackages/")) return true;
        if (name == "OpenXR Package Settings.asset") return true;                      // each project keeps its own OpenXR settings
        // Libraries shared separately (too big): any folder with these names, anywhere in Assets, any capitals.
        if (path.Split('/').Any(part => k_Libraries.Any(l => part.Equals(l, System.StringComparison.OrdinalIgnoreCase)))) return true;
        if (AssetDatabase.AssetPathToGUID(path) == "") return true;                        // not an asset Unity knows
        return false;
    }

    void Export()
    {
        string defaultName = "VRgarden_Update_" + DateTime.Now.ToString("yyyy-MM-dd") + ".unitypackage";
        string file = EditorUtility.SaveFilePanel("Export New Version as Package", Path.GetDirectoryName(Application.dataPath), defaultName, "unitypackage");
        if (string.IsNullOrEmpty(file)) return;

        // The chosen assets, plus anything new they use (e.g. a new material on a prefab), never scenes.
        var paths = new HashSet<string>(m_Entries.Where(e => e.include).Select(e => e.path));
        var prefabs = m_AddScenePrefabs ? SavePrefabs() : new List<string>();
        paths.UnionWith(prefabs);
        foreach (var p in paths.ToArray())
            foreach (var d in AssetDatabase.GetDependencies(p, true))
                if (d.StartsWith("Assets/") && !Excluded(d) && IsNewer(d)) paths.Add(d);

        AssetDatabase.ExportPackage(paths.ToArray(), file, ExportPackageOptions.Default);
        if (AssetDatabase.IsValidFolder(k_PrefabFolder)) AssetDatabase.MoveAssetToTrash(k_PrefabFolder);   // only needed inside the package
        EditorPrefs.SetString(k_LastExportKey, DateTime.Now.ToString("yyyy-MM-dd"));
        m_Message = "Exported " + paths.Count + " assets to " + file + ". Next time, changes since today are listed.";
        EditorUtility.RevealInFinder(file);
    }

    /// <summary>The folders holding the VRgarden tools: Scripts (runtime and Editor), Texel Density Checker and GoDNAUnity (used by MetaHuman Import), next to this script.</summary>
    List<string> ToolFolders()
    {
        // This script is in <VRgarden folder>/Scripts/Editor.
        string self = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this));
        string root = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(self))).Replace('\\', '/');
        return new[] { "Scripts", "TexelDensityChecker", "GoDNAUnity" }.Select(n => root + "/" + n).Where(AssetDatabase.IsValidFolder).ToList();
    }

    static List<string> ToolFiles(List<string> folders) =>
        folders.Count == 0 ? new List<string>() : AssetDatabase.FindAssets("", folders.ToArray()).Select(AssetDatabase.GUIDToAssetPath).Where(p => !AssetDatabase.IsValidFolder(p)).Distinct().ToList();

    void ExportTools(List<string> folders)
    {
        string file = EditorUtility.SaveFilePanel("Export VRgarden tools", Path.GetDirectoryName(Application.dataPath), "VRgarden_Tools_" + DateTime.Now.ToString("yyyy-MM-dd") + ".unitypackage", "unitypackage");
        if (string.IsNullOrEmpty(file)) return;
        var files = ToolFiles(folders);
        AssetDatabase.ExportPackage(files.ToArray(), file, ExportPackageOptions.Default);
        m_Message = "Exported " + files.Count + " tool files to " + file + ".";
        EditorUtility.RevealInFinder(file);
    }

    /// <summary>Objects of the open scene that students need as prefabs (they are not in the package otherwise).</summary>
    static List<GameObject> SceneObjects()
    {
        var list = new List<GameObject>();
        foreach (var typeName in new[] { "Unity.XR.CoreUtils.XROrigin", "RowingBoat", "SceneStatus", "LightingCheck" })
        {
            var t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(typeName)).FirstOrDefault(x => x != null);
            if (t == null) continue;
            foreach (var o in UnityEngine.Object.FindObjectsByType(t, FindObjectsSortMode.None))
                if (o is Component c && !list.Contains(c.gameObject)) list.Add(c.gameObject);
        }
        GameObject[] water;
        try { water = GameObject.FindGameObjectsWithTag("water"); } catch (UnityException) { water = new GameObject[0]; }
        foreach (var w in water) if (!list.Contains(w)) list.Add(w);
        return list;
    }

    List<string> SavePrefabs()
    {
        var saved = new List<string>();
        if (!AssetDatabase.IsValidFolder(k_PrefabFolder)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(k_PrefabFolder));
        foreach (var go in SceneObjects())
        {
            string name = go.name.Trim('*', ' ');
            if (go.GetComponent<Unity.XR.CoreUtils.XROrigin>() != null) name = "XR Origin (VRgarden)";
            string path = AssetDatabase.GenerateUniqueAssetPath(k_PrefabFolder + "/" + name + ".prefab");
            PrefabUtility.SaveAsPrefabAsset(go, path, out bool ok);   // a copy: the scene object is not linked to it
            if (!ok) continue;
            saved.Add(path);
            foreach (var d in AssetDatabase.GetDependencies(path, true))
                if (d != path && d.StartsWith("Assets/") && !Excluded(d) && IsNewer(d)) saved.Add(d);   // only what changed, e.g. a new material
        }
        return saved;
    }

    bool IsNewer(string assetPath)
    {
        if (!DateTime.TryParse(m_Since, out DateTime since)) return false;
        string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
        return File.Exists(full) && Modified(full) >= since.Date.AddDays(1);
    }

    // The asset or its .meta (import settings, e.g. Generate Lightmap UVs), whichever changed last.
    static DateTime Modified(string fullPath)
    {
        DateTime m = File.GetLastWriteTime(fullPath);
        string meta = fullPath + ".meta";
        if (File.Exists(meta)) { DateTime mm = File.GetLastWriteTime(meta); if (mm > m) m = mm; }
        return m;
    }
}
