using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools › VRgarden › Animation Browser.
/// Scans a folder for Animator Controllers (and loose animation clips), or lists its clips by subfolder,
/// lets you search them by name,
/// and drag clips onto a Timeline Animation track. Timeline only accepts animation clips:
/// dragging a controller drops all of its clips. With the Timeline Clip Offset Tool open, dropped clips
/// get its offset automatically.
/// </summary>
public class AnimationBrowserWindow : EditorWindow
{
    // Opened by default: the "VRgarden Animations" folder, in Assets or in Assets/_Characters (or anywhere else). None: no folder.
    static readonly string[] k_DefaultFolders = { "Assets/VRgarden Animations", "Assets/_Characters/VRgarden Animations" };

    static string DefaultFolder()
    {
        foreach (var f in k_DefaultFolders) if (AssetDatabase.IsValidFolder(f)) return f;
        return AssetDatabase.FindAssets("VRgarden Animations t:Folder").Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => System.IO.Path.GetFileName(p) == "VRgarden Animations").OrderBy(p => p.Length).FirstOrDefault();
    }
    // Prefixes hidden in the list (the assets keep their names): ctrl_, MCU_ ...
    static readonly Regex k_Prefix = new Regex(@"^((ctrl|mcu)[_\- ]+)+", RegexOptions.IgnoreCase);

    const string k_PrefGroup = "VRgarden.AnimationBrowser.GroupByFolder";
    static readonly string[] k_GroupModes = { "Controllers", "Folders" };

    // Only names and numbers are kept, not the clips themselves: hundreds of clips held in memory
    // slow the whole editor down. A clip is loaded when it is dragged or double-clicked.
    class ClipInfo
    {
        public string path, name;
        public float length, frameRate;
        public bool loop, human;
    }

    static ClipInfo Info(AnimationClip c) => new ClipInfo { path = AssetDatabase.GetAssetPath(c), name = c.name, length = c.length, frameRate = c.frameRate, loop = c.isLooping, human = c.isHumanMotion };

    static AnimationClip Load(ClipInfo i) =>
        AssetDatabase.LoadAllAssetsAtPath(i.path).OfType<AnimationClip>().FirstOrDefault(c => c.name == i.name);

    class ControllerEntry
    {
        public bool controller;                         // false for a clip group (FBX file or folder)
        public bool isFolder;                         // folder group: path is the folder
        public string name, path;
        public ClipInfo[] clips;
        public bool open;
    }

    DefaultAsset m_Folder;
    bool m_Subfolders = true, m_LooseClips = true, m_GroupByFolder;
    string m_Search = "";
    List<ControllerEntry> m_Entries = new List<ControllerEntry>();
    Vector2 m_Scroll;
    string m_Status = "";

    ClipInfo[] m_DragClips;
    string m_DragTitle;
    Vector2 m_DragStart;

    [MenuItem("Tools/Animation/Animation Browser", false, -999999)]
    static void Open()
    {
        var w = GetWindow<AnimationBrowserWindow>("Animation Browser");
        w.minSize = new Vector2(340, 300);
    }

    void OnEnable()
    {
        m_GroupByFolder = true;   // always one group per folder (the controller view was removed)
        var start = DefaultFolder();
        m_Folder = start != null ? AssetDatabase.LoadAssetAtPath<DefaultAsset>(start) : null;
        Scan();
    }

    // The window may stay open on None: pick the default folder up as soon as it exists.
    void OnFocus()
    {
        string start;
        if (m_Folder == null && (start = DefaultFolder()) != null)
        {
            m_Folder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(start);
            Scan();
        }
    }

    static string Display(string assetName)
    {
        string n = k_Prefix.Replace(assetName, "");
        return n.Length > 0 ? n : assetName;
    }

    // ------------------------------------------------------------------ UI

    void OnGUI()
    {
        ArrowKeys();
        VRgardenStyles.Banner("Animation Browser", "Drag a clip onto a Timeline Animation track.");

        VRgardenStyles.BeginSection("Import Folder", "The folder whose animations are listed below. Drag a folder from the Project window, or pick one.");
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUI.BeginChangeCheck();
            m_Folder = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("", "Drag a folder from the Project window, or pick one."), m_Folder, typeof(DefaultAsset), false);
            if (EditorGUI.EndChangeCheck() && m_Folder != null && !AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(m_Folder))) m_Folder = null;
            if (GUILayout.Button("Scan", GUILayout.Width(55))) Scan();
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Subfolders = EditorGUILayout.ToggleLeft(new GUIContent("Subfolders", "Also scan the folders inside."), m_Subfolders, GUILayout.Width(95));
        }
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("Animations", "Drag a clip onto a Timeline Animation track. Double-click: show it in the Project window.", GUILayout.ExpandHeight(true));
        GUILayout.Space(-3);   // search line 3 points higher
        m_Search = EditorGUILayout.TextField(new GUIContent("Search", "Words in a folder or clip name, e.g. 'walk left'. All words must match."), m_Search, EditorStyles.toolbarSearchField);
        EditorGUILayout.LabelField(m_Status, EditorStyles.miniLabel);

        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        m_VisibleBuild.Clear();
        string[] words = m_Search.ToLowerInvariant().Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
        int shown = 0;
        foreach (var e in m_Entries)
        {
            bool ctrlMatch = Matches(e.name, words);
            var clips = ctrlMatch ? e.clips : e.clips.Where(c => Matches(c.name, words)).ToArray();
            if (!ctrlMatch && clips.Length == 0) continue;
            shown++;
            bool searchingClip = words.Length > 0 && !ctrlMatch;   // searching for a clip opens its controller
            bool open = e.open || searchingClip;
            DrawControllerRow(e, clips, ref open);
            if (!searchingClip) e.open = open;
            if (open) foreach (var c in clips) DrawClipRow(c);
        }
        if (shown == 0) EditorGUILayout.HelpBox(m_Entries.Count == 0 ? (m_Folder == null ? "No 'VRgarden Animations' folder in Assets or Assets/_Characters. Drag a folder into Import Folder and press Scan." : "No clips found in this folder.") : "Nothing matches '" + m_Search + "'.", MessageType.Info);
        EditorGUILayout.EndScrollView();
        if (Event.current.type == EventType.Repaint)
        {
            m_ViewHeight = GUILayoutUtility.GetLastRect().height;
            m_Visible = new List<string>(m_VisibleBuild);
        }
        VRgardenStyles.EndSection();

        HandleDragOut();
    }

    void DrawControllerRow(ControllerEntry e, ClipInfo[] clips, ref bool open)
    {
        var rect = EditorGUILayout.GetControlRect(false, 22);
        EditorGUI.DrawRect(rect, new Color(0.5f, 0.5f, 0.5f, 0.12f));
        var fold = new Rect(rect.x + 2, rect.y + 3, 14, 16);
        open = EditorGUI.Foldout(fold, open, GUIContent.none, true);
        var label = new Rect(fold.xMax + 2, rect.y + 2, rect.xMax - fold.xMax - 4, 18);
        var icon = e.isFolder ? EditorGUIUtility.IconContent("Folder Icon").image
                 : e.path.Contains("#") ? EditorGUIUtility.IconContent("AnimationClip Icon").image
                 : AssetDatabase.GetCachedIcon(e.path);   // no loading
        string name = e.isFolder ? e.name : Display(e.name);
        GUI.Label(label, new GUIContent(" " + name + "  (" + clips.Length + ")", icon), EditorStyles.boldLabel);
        DragSource(label, clips, name);
        PingOnDoubleClick(label, e.path.Contains("#") ? null : e.path, null);
    }

    string m_SelectedClip;   // path|name of the clip last clicked
    List<string> m_Visible = new List<string>();        // clips shown in the list, top to bottom (last repaint)
    readonly List<string> m_VisibleBuild = new List<string>();
    bool m_ScrollToSelected;
    float m_ViewHeight;

    /// <summary>Up / Down arrows: select the clip above / below (in the open folders).</summary>
    void ArrowKeys()
    {
        var ev = Event.current;
        if (ev.type != EventType.KeyDown || (ev.keyCode != KeyCode.UpArrow && ev.keyCode != KeyCode.DownArrow) || m_Visible.Count == 0) return;
        int i = m_Visible.IndexOf(m_SelectedClip);
        i = i < 0 ? 0 : Mathf.Clamp(i + (ev.keyCode == KeyCode.DownArrow ? 1 : -1), 0, m_Visible.Count - 1);
        m_SelectedClip = m_Visible[i];
        m_ScrollToSelected = true;
        GUIUtility.keyboardControl = 0;   // leave the search box
        ev.Use();
        Repaint();
    }

    void DrawClipRow(ClipInfo clip)
    {
        var rect = EditorGUILayout.GetControlRect(false, 20);
        var info = new Rect(rect.xMax - 70, rect.y + 1, 68, 18);
        var label = new Rect(rect.x + 22, rect.y + 1, info.x - rect.x - 26, 18);
        // Selected clip: highlighted like a selected row in the Project window.
        string key = clip.path + "|" + clip.name;
        var ev = Event.current;
        if (ev.type == EventType.MouseDown && ev.button == 0 && rect.Contains(ev.mousePosition)) { m_SelectedClip = key; Repaint(); }
        m_VisibleBuild.Add(key);
        if (key == m_SelectedClip && m_ScrollToSelected && ev.type == EventType.Repaint && m_ViewHeight > 0)
        {
            // Keep the selected clip in view.
            if (rect.y < m_Scroll.y) m_Scroll.y = rect.y;
            else if (rect.yMax > m_Scroll.y + m_ViewHeight) m_Scroll.y = rect.yMax - m_ViewHeight;
            m_ScrollToSelected = false;
            Repaint();
        }
        if (key == m_SelectedClip && ev.type == EventType.Repaint)
            EditorGUI.DrawRect(new Rect(rect.x + 18, rect.y, rect.width - 18, rect.height), EditorGUIUtility.isProSkin ? new Color(0.17f, 0.36f, 0.53f) : new Color(0.23f, 0.45f, 0.69f, 0.6f));
        string tip = clip.path + " (" + clip.name + ")\n" + clip.length.ToString("0.00") + " s, " + clip.frameRate + " fps" +
                     (clip.human ? ", humanoid" : "") + (clip.loop ? ", loops" : "") + "\nDrag onto a Timeline Animation track. Double-click: show in the Project window.";
        GUI.Label(label, new GUIContent(Display(clip.name), EditorGUIUtility.IconContent("AnimationClip Icon").image));   // no tip over the clips
        GUI.Label(info, clip.length.ToString("0.0") + "s", EditorStyles.miniLabel);   // e.g. 5.5s
        DragSource(label, new[] { clip }, Display(clip.name));
        PingOnDoubleClick(label, clip.path, clip);
    }

    static void PingOnDoubleClick(Rect rect, string path, ClipInfo clip)
    {
        var ev = Event.current;
        if (path != null && ev.type == EventType.MouseDown && ev.clickCount == 2 && rect.Contains(ev.mousePosition))
        {
            Object obj = clip != null ? Load(clip) : AssetDatabase.LoadMainAssetAtPath(path);
            if (obj != null) EditorGUIUtility.PingObject(obj);
            ev.Use();
        }
    }

    // Search finds the shown name and the real asset name.
    static bool Matches(string assetName, string[] words)
    {
        string n = assetName.ToLowerInvariant() + " " + Display(assetName).ToLowerInvariant();
        return words.All(w => n.Contains(w));
    }

    // ------------------------------------------------------------------ drag to Timeline

    void DragSource(Rect rect, ClipInfo[] clips, string title)
    {
        var e = Event.current;
        if (e.type == EventType.MouseDown && e.button == 0 && e.clickCount == 1 && rect.Contains(e.mousePosition) && clips.Length > 0)
        {
            m_DragClips = clips;
            m_DragTitle = title;
            m_DragStart = e.mousePosition;
        }
    }

    void HandleDragOut()
    {
        var e = Event.current;
        if (e.type == EventType.MouseUp) m_DragClips = null;
        if (e.type == EventType.MouseDrag && m_DragClips != null && (e.mousePosition - m_DragStart).magnitude > 5f)
        {
            var objects = m_DragClips.Select(Load).Where(c => c != null).Cast<Object>().ToArray();   // loaded only now
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = objects;
            DragAndDrop.paths = objects.Select(AssetDatabase.GetAssetPath).ToArray();
            DragAndDrop.StartDrag(m_DragTitle);
            m_DragClips = null;
            e.Use();
        }
    }

    // ------------------------------------------------------------------ scan

    void Scan()
    {
        if (m_Folder == null)   // None: nothing to list until a folder is chosen
        {
            m_Entries.Clear();
            m_Status = "No folder";
            Repaint();
            return;
        }
        string folder = AssetDatabase.GetAssetPath(m_Folder);
        var open = new HashSet<string>(m_Entries.Where(x => x.open).Select(x => x.path));
        m_Entries.Clear();
        if (m_GroupByFolder) { ScanFolders(folder, open); return; }

        var used = new HashSet<AnimationClip>();
        foreach (var guid in AssetDatabase.FindAssets("t:RuntimeAnimatorController", new[] { folder }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (!m_Subfolders && System.IO.Path.GetDirectoryName(p).Replace('\\', '/') != folder) continue;
            var c = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(p);
            if (c == null) continue;
            var clips = c.animationClips.Where(x => x != null).Distinct().OrderBy(x => Display(x.name)).ToArray();
            foreach (var x in clips) used.Add(x);
            m_Entries.Add(new ControllerEntry { controller = true, name = c.name, path = p, clips = clips.Select(Info).ToArray(), open = open.Contains(p) });
        }
        m_Entries = m_Entries.OrderBy(x => Display(x.name)).ToList();

        int loose = 0;
        if (m_LooseClips)
        {
            // Clips no controller uses, grouped by the file they come from (an FBX can hold a whole animation pack).
            var byFile = new SortedDictionary<string, List<AnimationClip>>();
            var seen = new HashSet<AnimationClip>();
            foreach (var guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (!m_Subfolders && System.IO.Path.GetDirectoryName(p).Replace('\\', '/') != folder) continue;
                foreach (var a in AssetDatabase.LoadAllAssetsAtPath(p))
                    if (a is AnimationClip clip && !clip.name.StartsWith("__preview__") && !used.Contains(clip) && seen.Add(clip))
                    {
                        if (!byFile.TryGetValue(p, out var list)) byFile[p] = list = new List<AnimationClip>();
                        list.Add(clip);
                    }
            }
            loose = seen.Count;
            var looseEntries = new List<ControllerEntry>();
            foreach (var kv in byFile)
            {
                // A file with a single clip is listed under one shared group, so the list doesn't fill with one-line groups.
                if (kv.Value.Count == 1) continue;
                looseEntries.Add(new ControllerEntry { name = System.IO.Path.GetFileNameWithoutExtension(kv.Key), path = kv.Key,
                    clips = kv.Value.OrderBy(x => Display(x.name)).Select(Info).ToArray(), open = open.Contains(kv.Key) });
            }
            var singles = byFile.Where(kv => kv.Value.Count == 1).Select(kv => kv.Value[0]).OrderBy(x => Display(x.name)).Select(Info).ToArray();
            if (singles.Length > 0)
                looseEntries.Add(new ControllerEntry { name = "Single clips", path = folder + "#singles", clips = singles, open = open.Contains(folder + "#singles") });
            m_Entries.AddRange(looseEntries.OrderBy(x => Display(x.name)));
        }
        m_Status = m_Entries.Count(x => x.controller) + " controllers, " + (used.Count + loose) + " clips";
        FreeMemory();
        Repaint();
    }

    /// <summary>Every clip in the folder, one group per folder that holds clips, named by its path (e.g. Locomotion / Walk).</summary>
    void ScanFolders(string folder, HashSet<string> open)
    {
        var byFolder = new Dictionary<string, List<AnimationClip>>();
        var seen = new HashSet<AnimationClip>();
        foreach (var guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            string dir = System.IO.Path.GetDirectoryName(p).Replace('\\', '/');
            if (!m_Subfolders && dir != folder) continue;
            foreach (var a in AssetDatabase.LoadAllAssetsAtPath(p))
                if (a is AnimationClip clip && !clip.name.StartsWith("__preview__") && seen.Add(clip))
                {
                    if (!byFolder.TryGetValue(dir, out var list)) byFolder[dir] = list = new List<AnimationClip>();
                    list.Add(clip);
                }
        }
        // Folders every group sits in (e.g. Assets/Animations in a pack) are left out of the names.
        string common = folder;
        if (byFolder.Count > 0)
        {
            var dirs = byFolder.Keys.ToList();
            while (true)
            {
                var first = dirs[0];
                if (first.Length <= common.Length) break;
                int slash = first.IndexOf('/', common.Length + 1);
                string next = slash < 0 ? first : first.Substring(0, slash);
                if (!dirs.All(d => d == next || d.StartsWith(next + "/"))) break;
                if (dirs.Any(d => d == next) && dirs.Count > 1) break;   // keep a folder that holds clips itself as a named group
                common = next;
            }
        }
        foreach (var kv in byFolder.OrderBy(x => x.Key, System.StringComparer.OrdinalIgnoreCase))
        {
            string rel = kv.Key.Length > common.Length ? kv.Key.Substring(common.Length + 1) : "";
            // Inner "VRgarden Animations…" folders are only containers: leave them out of the name.
            rel = string.Join("/", rel.Split('/').Where(x => x.Length > 0 && !x.StartsWith("VRgarden Animations")));
            m_Entries.Add(new ControllerEntry { isFolder = true, path = kv.Key, open = open.Contains(kv.Key),
                name = rel.Length > 0 ? rel.Replace("/", " / ") : System.IO.Path.GetFileName(common),
                clips = kv.Value.OrderBy(x => Display(x.name), System.StringComparer.OrdinalIgnoreCase).Select(Info).ToArray() });
        }
        m_Status = byFolder.Count + " folders, " + seen.Count + " clips";
        FreeMemory();
        Repaint();
    }

    // The scan loaded every clip: let Unity unload the ones nothing else uses.
    static void FreeMemory()
    {
        // Later, not during a script reload (unloading then upsets other packages).
        EditorApplication.delayCall -= Unload;
        EditorApplication.delayCall += Unload;
    }

    static void Unload()
    {
        System.GC.Collect();
        Resources.UnloadUnusedAssets();
    }
}
