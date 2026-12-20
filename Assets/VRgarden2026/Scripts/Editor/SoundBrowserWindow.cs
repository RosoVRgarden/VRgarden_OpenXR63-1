using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools › Audio › Sound Browser.
/// Lists the sounds of a folder (by default the 'VRgarden Sounds' folder, wherever it is in Assets), grouped by
/// subfolder, with a search. Click a sound to hear it, click again to stop. Drag a sound onto an object in the
/// Scene or Hierarchy to give it an Audio Source with that sound.
/// Make an Audio Source: puts the chosen sound in a ready-to-use 3D Audio Source (Play on Awake, Loop, Output Master, Spatial Blend 1,
/// Min/Max Distance 5/10 m), on a new object in front of the Scene view or on an object you choose.
/// Only names and lengths are kept: a sound is loaded when you play or drag it.
/// </summary>
public class SoundBrowserWindow : EditorWindow
{
    const string k_DefaultName = "VRgarden Sounds";
    static readonly string[] k_Extensions = { ".wav", ".mp3", ".ogg", ".aif", ".aiff", ".flac" };

    class Sound { public string path, name; public float length; }
    class Group { public string name, path; public Sound[] sounds; public bool open = true; }

    DefaultAsset m_Folder;
    bool m_Subfolders = true, m_Loop;
    string m_Search = "", m_Status = "", m_Playing;
    List<Group> m_Groups = new List<Group>();
    Vector2 m_Scroll;
    Sound m_DragSound, m_Selected;   // m_Selected: the last sound clicked
    GameObject m_Target;
    const string k_PrefTarget = "VRgarden.SoundBrowser.TargetLufs";
    float m_TargetLufs = -16f;
    string m_NormMessage = "";
    readonly Dictionary<string, string> m_Measured = new Dictionary<string, string>();   // path → "−31.2 LUFS · peak −12.0 dB"
    Vector2 m_DragStart;

    [MenuItem("Tools/Audio/Sound Browser", false, -999997)]
    static void Open()
    {
        var w = GetWindow<SoundBrowserWindow>("Sound Browser");
        w.minSize = new Vector2(320, 300);
    }

    void OnEnable()
    {
        m_Folder = FindDefaultFolder();
        m_TargetLufs = EditorPrefs.GetFloat(k_PrefTarget, -16f);
        Scan();
        EditorApplication.update += WatchPreview;
    }

    void OnDisable()
    {
        EditorApplication.update -= WatchPreview;
        StopPreview();
    }

    // The window may stay open on None: pick the default folder up as soon as it exists.
    void OnFocus()
    {
        if (m_Folder != null) return;
        m_Folder = FindDefaultFolder();
        if (m_Folder != null) Scan();
    }

    /// <summary>A folder called 'VRgarden Sounds' (any capitals) anywhere in Assets.</summary>
    static DefaultAsset FindDefaultFolder()
    {
        var path = AssetDatabase.GetAllAssetPaths()
            .Where(p => p.StartsWith("Assets/") && Path.GetFileName(p).Equals(k_DefaultName, System.StringComparison.OrdinalIgnoreCase) && AssetDatabase.IsValidFolder(p))
            .OrderBy(p => p.Length).FirstOrDefault();
        return path != null ? AssetDatabase.LoadAssetAtPath<DefaultAsset>(path) : null;
    }

    // ------------------------------------------------------------------ UI

    void OnGUI()
    {
        ArrowKeys();
        VRgardenStyles.Banner("Sound Browser", "Click a sound to hear it, click again to stop. Drag it onto an object to give it an Audio Source.");

        using (VRgardenStyles.Section("Import Folder", "The folder whose sounds are listed below. Drag a folder from the Project window, or pick one."))
        {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUI.BeginChangeCheck();
            m_Folder = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("", "Drag a folder from the Project window, or pick one."), m_Folder, typeof(DefaultAsset), false);
            if (EditorGUI.EndChangeCheck())
            {
                if (m_Folder != null && !AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(m_Folder))) m_Folder = null;
                Scan();
            }
            if (GUILayout.Button(new GUIContent("Scan", "List the sounds of the folder again."), GUILayout.Width(60))) Scan();   // same size as Stop
        }
        GUILayout.Space(3);   // Subfolders, Loop and Stop a little lower
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUI.BeginChangeCheck();
            m_Subfolders = EditorGUILayout.ToggleLeft(new GUIContent("Subfolders", "Also list the sounds in the folders inside."), m_Subfolders, GUILayout.Width(95));
            if (EditorGUI.EndChangeCheck()) Scan();
            m_Loop = EditorGUILayout.ToggleLeft(new GUIContent("Loop", "Repeat the sound until you click it again (to check that a background sound loops well)."), m_Loop, GUILayout.Width(60));
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(m_Playing == null))
                if (GUILayout.Button(new GUIContent("■ Stop", "Stop the sound playing."), GUILayout.Width(60))) StopPreview();
        }
        }

        DrawMakeSource();
        DrawNormalise();

        using (VRgardenStyles.Section("Sounds", "Click a sound to hear it, click again to stop. Drag it onto an object to give it an Audio Source. Double-click: show it in the Project window.", GUILayout.ExpandHeight(true)))
        {
        m_Search = EditorGUILayout.TextField(new GUIContent("Search", "Words in the sound's name, e.g. 'forest bird'. All words must match."), m_Search, EditorStyles.toolbarSearchField);
        EditorGUILayout.LabelField(m_Status, EditorStyles.miniLabel);

        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        m_VisibleBuild.Clear();
        string[] words = m_Search.ToLowerInvariant().Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
        bool searching = words.Length > 0, single = m_Groups.Count == 1;
        int shown = 0;
        foreach (var g in m_Groups)
        {
            var sounds = searching ? g.sounds.Where(s => words.All(w => s.name.ToLowerInvariant().Contains(w))).ToArray() : g.sounds;
            if (sounds.Length == 0) continue;
            shown += sounds.Length;
            if (!single)
            {
                var rect = EditorGUILayout.GetControlRect(false, 22);
                EditorGUI.DrawRect(rect, new Color(0.5f, 0.5f, 0.5f, 0.12f));
                var title = new GUIContent(" " + g.name + "  (" + sounds.Length + ")", EditorGUIUtility.IconContent("Folder Icon").image);
                var r = new Rect(rect.x + 2, rect.y + 3, rect.width - 4, 16);
                if (searching) EditorGUI.Foldout(r, true, title, true);       // searching: every group with a match is open
                else g.open = EditorGUI.Foldout(r, g.open, title, true);
                if (!g.open && !searching) continue;
            }
            foreach (var s in sounds) DrawSound(s);
        }
        if (shown == 0)
            EditorGUILayout.HelpBox(m_Folder == null ? "No 'VRgarden Sounds' folder in Assets. Drag a folder into Folder." :
                                    m_Groups.Count == 0 ? "No sounds in this folder." : "Nothing matches '" + m_Search + "'.", MessageType.Info);
        EditorGUILayout.EndScrollView();
        if (Event.current.type == EventType.Repaint)
        {
            m_ViewHeight = GUILayoutUtility.GetLastRect().height;
            m_Visible = new List<Sound>(m_VisibleBuild);
        }
        }

        HandleDragOut();
    }

    List<Sound> m_Visible = new List<Sound>();          // sounds shown in the list, top to bottom (last repaint)
    readonly List<Sound> m_VisibleBuild = new List<Sound>();
    bool m_ScrollToSelected;
    float m_ViewHeight;

    /// <summary>Up / Down arrows: select and play the sound above / below (in the open folders), as in the Animation Browser.</summary>
    void ArrowKeys()
    {
        var ev = Event.current;
        if (ev.type != EventType.KeyDown || (ev.keyCode != KeyCode.UpArrow && ev.keyCode != KeyCode.DownArrow) || m_Visible.Count == 0) return;
        int i = m_Selected == null ? -1 : m_Visible.FindIndex(x => x.path == m_Selected.path);
        i = i < 0 ? 0 : Mathf.Clamp(i + (ev.keyCode == KeyCode.DownArrow ? 1 : -1), 0, m_Visible.Count - 1);
        m_Selected = m_Visible[i];
        Play(m_Selected);
        m_ScrollToSelected = true;
        GUIUtility.keyboardControl = 0;   // leave the search box
        ev.Use();
        Repaint();
    }

    void DrawSound(Sound s)
    {
        bool playing = m_Playing == s.path;
        bool selected = m_Selected != null && m_Selected.path == s.path;
        var rect = EditorGUILayout.GetControlRect(false, 20);
        m_VisibleBuild.Add(s);
        if (selected && m_ScrollToSelected && Event.current.type == EventType.Repaint && m_ViewHeight > 0)
        {
            // Keep the selected sound in view.
            if (rect.y < m_Scroll.y) m_Scroll.y = rect.y;
            else if (rect.yMax > m_Scroll.y + m_ViewHeight) m_Scroll.y = rect.yMax - m_ViewHeight;
            m_ScrollToSelected = false;
            Repaint();
        }
        // Selected: highlighted like a selected row in the Project window (same as the Animation Browser).
        if (selected) EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin ? new Color(0.17f, 0.36f, 0.53f) : new Color(0.23f, 0.45f, 0.69f, 0.6f));
        else if (playing) EditorGUI.DrawRect(rect, new Color(0.2f, 0.6f, 1f, 0.18f));
        var icon = new Rect(rect.x + 4, rect.y + 1, 18, 18);
        var info = new Rect(rect.xMax - 52, rect.y + 1, 50, 18);
        var label = new Rect(icon.xMax + 2, rect.y + 1, info.x - icon.xMax - 6, 18);
        GUI.Label(icon, playing ? "■" : "▶", EditorStyles.centeredGreyMiniLabel);
        GUI.Label(label, new GUIContent(s.name, s.path + "\nClick: play / stop. Drag onto an object: Audio Source with this sound. Double-click: show in the Project window."));
        GUI.Label(info, s.length > 0 ? FormatLength(s.length) : "", EditorStyles.miniLabel);

        var e = Event.current;
        if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
        {
            if (e.clickCount == 2) { var clip = Load(s); if (clip != null) EditorGUIUtility.PingObject(clip); e.Use(); return; }
            m_DragSound = s; m_DragStart = e.mousePosition;
        }
        if (e.type == EventType.MouseUp && e.button == 0 && rect.Contains(e.mousePosition) && m_DragSound == s)
        {
            m_DragSound = null;
            m_Selected = s;
            if (playing) StopPreview(); else Play(s);
            e.Use();
        }
    }

    // ------------------------------------------------------------------ make an Audio Source

    void DrawMakeSource()
    {
        using (VRgardenStyles.Section("Make an Audio Source", "Click a sound below, then press the button: the sound goes into a ready-to-use 3D Audio Source (Play on Awake and Loop on, Output Master, Spatial Blend 1, Min/Max Distance 5/10 m)."))
        {
        using (new EditorGUILayout.HorizontalScope())
        {
            m_Target = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Put on", "An object in the scene that gets the Audio Source (its Audio Source is reused if it has one). Empty: a new object in front of the Scene view camera."), m_Target, typeof(GameObject), true);
            if (m_Target != null && EditorUtility.IsPersistent(m_Target)) m_Target = null;   // scene objects only
            if (GUILayout.Button(new GUIContent("Selected", "Use the object selected in the Hierarchy."), GUILayout.Width(65)) && Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject))
                m_Target = Selection.activeGameObject;
        }
        GUILayout.Space(4);
        using (new EditorGUI.DisabledScope(m_Selected == null))
        {
            string label = m_Selected == null ? "Click a sound below first" : "Make an Audio Source with '" + m_Selected.name + "'";
            if (GUILayout.Button(new GUIContent(label, "Play on Awake and Loop on, Output: Master, Spatial Blend 1 (3D), Min/Max Distance 5 / 10 m."), GUILayout.Height(26)))
                MakeSource(m_Selected);
        }
        }
    }

    void MakeSource(Sound s)
    {
        var clip = Load(s);
        if (clip == null) return;
        GameObject go = m_Target;
        if (go == null)
        {
            go = new GameObject(s.name);
            var sv = SceneView.lastActiveSceneView;
            if (sv != null)
            {
                var cam = sv.camera.transform;
                var pos = cam.position + Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized * 3f;
                if (Physics.Raycast(pos + Vector3.up * 2f, Vector3.down, out var hit, 50f)) pos.y = hit.point.y + 1f;   // 1 m above the floor
                go.transform.position = pos;
            }
            Undo.RegisterCreatedObjectUndo(go, "Make Audio Source");
        }
        var src = go.GetComponent<AudioSource>();
        if (src == null) src = Undo.AddComponent<AudioSource>(go);
        else Undo.RecordObject(src, "Make Audio Source");
        src.clip = clip;
        src.playOnAwake = true;
        src.spatialBlend = 1f;      // 3D: heard from where it is
        src.minDistance = 5f;
        src.maxDistance = 10f;
        src.loop = true;
        src.outputAudioMixerGroup = MasterGroup();
        EditorUtility.SetDirty(src);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
    }

    /// <summary>The 'Master' group of the project's Audio Mixer (VRgarden2026/Audio/AudioMixer first), or null.</summary>
    static UnityEngine.Audio.AudioMixerGroup MasterGroup()
    {
        var paths = AssetDatabase.FindAssets("t:AudioMixer").Select(AssetDatabase.GUIDToAssetPath)
            .OrderBy(p => p.Contains("VRgarden2026") ? 0 : 1);
        foreach (var p in paths)
        {
            var mixer = AssetDatabase.LoadAssetAtPath<UnityEngine.Audio.AudioMixer>(p);
            var g = mixer != null ? mixer.FindMatchingGroups("Master").FirstOrDefault(x => x.name == "Master") : null;
            if (g != null) return g;
        }
        return null;
    }

    // ------------------------------------------------------------------ normalise

    void DrawNormalise()
    {
        using (VRgardenStyles.Section("Normalise", "Makes a sound as loud as the others. Loudness is measured the way the ear hears it (LUFS, the ITU-R BS.1770 / EBU R128 standard), " +
            "silences are ignored, and the peak never goes above -1 dB, so nothing clips. A copy is saved ('_norm'); the original stays as it is."))
        {
        bool wav = m_Selected != null && m_Selected.path.EndsWith(".wav", System.StringComparison.OrdinalIgnoreCase);
        if (m_Selected != null)
        {
            if (!wav) EditorGUILayout.LabelField("   Only .wav sounds can be normalised.", EditorStyles.miniLabel);
            else
            {
                if (!m_Measured.TryGetValue(m_Selected.path, out var m)) m_Measured[m_Selected.path] = m = MeasureText(m_Selected.path);
                EditorGUILayout.LabelField(new GUIContent("   " + m_Selected.name + ":  " + m, "LUFS: loudness as heard (-14 loud, -16 typical for games, -23 quiet). Peak: the loudest sample (0 dB = the maximum)."), EditorStyles.miniLabel);
            }
        }
        EditorGUI.BeginChangeCheck();
        m_TargetLufs = Mathf.Clamp(EditorGUILayout.FloatField(new GUIContent("Target loudness (LUFS)", "-16 suits most game sounds. Higher (e.g. -14) = louder, lower (e.g. -20) = quieter background."), m_TargetLufs), -40f, -6f);
        if (EditorGUI.EndChangeCheck()) EditorPrefs.SetFloat(k_PrefTarget, m_TargetLufs);
        GUILayout.Space(4);
        using (new EditorGUI.DisabledScope(!wav))
            if (GUILayout.Button(new GUIContent(m_Selected == null ? "Click a sound below first" : "Normalise '" + m_Selected.name + "' (save a copy)",
                    "Saves '" + (m_Selected != null ? m_Selected.name : "name") + "_norm.wav' next to the original, with the same import settings."), GUILayout.Height(26)))
                Normalise(m_Selected);
        if (!string.IsNullOrEmpty(m_NormMessage)) EditorGUILayout.HelpBox(m_NormMessage, MessageType.Info);
        }
    }

    static string MeasureText(string path)
    {
        try
        {
            var a = WavLoudness.Read(path);
            WavLoudness.Measure(a, out var lufs, out var peak);
            return double.IsNegativeInfinity(lufs) ? "silent" : lufs.ToString("0.0") + " LUFS · peak " + peak.ToString("0.0") + " dB";
        }
        catch (System.Exception e) { return "can't read: " + e.Message; }
    }

    void Normalise(Sound s)
    {
        try
        {
            EditorUtility.DisplayProgressBar("Normalise", s.name, 0.3f);
            var a = WavLoudness.Read(s.path);
            WavLoudness.Measure(a, out var lufs, out var peak);
            if (double.IsNegativeInfinity(lufs)) { m_NormMessage = "'" + s.name + "' is silent: nothing to normalise."; return; }
            double gain = WavLoudness.GainFor(lufs, peak, m_TargetLufs, -1.0, out bool limited);
            if (System.Math.Abs(gain) < 0.1) { m_NormMessage = "'" + s.name + "' is already at " + lufs.ToString("0.0") + " LUFS: no change needed."; return; }
            EditorUtility.DisplayProgressBar("Normalise", s.name, 0.7f);
            WavLoudness.ApplyGain(a, gain);
            string dir = Path.GetDirectoryName(s.path).Replace('\\', '/');
            string outPath = AssetDatabase.GenerateUniqueAssetPath(dir + "/" + s.name + "_norm.wav");
            WavLoudness.Write(outPath, a);
            AssetDatabase.ImportAsset(outPath);
            CopyImportSettings(s.path, outPath);
            double result = lufs + gain;
            m_NormMessage = "Saved '" + Path.GetFileNameWithoutExtension(outPath) + "': " + (gain > 0 ? "+" : "") + gain.ToString("0.0") + " dB, now " + result.ToString("0.0") + " LUFS" +
                (limited ? " (held back so the peak stays at -1 dB; a sound with sharp peaks can't get louder without clipping)." : ".");
            Scan();
            var made = m_Groups.SelectMany(g => g.sounds).FirstOrDefault(x => x.path == outPath);
            if (made != null) m_Selected = made;
        }
        catch (System.Exception e) { m_NormMessage = "Couldn't normalise '" + s.name + "': " + e.Message; }
        finally { EditorUtility.ClearProgressBar(); Repaint(); }
    }

    static void CopyImportSettings(string from, string to)
    {
        var src = AssetImporter.GetAtPath(from) as AudioImporter;
        var dst = AssetImporter.GetAtPath(to) as AudioImporter;
        if (src == null || dst == null) return;
        dst.forceToMono = src.forceToMono;
        dst.loadInBackground = src.loadInBackground;
        dst.ambisonic = src.ambisonic;
        dst.defaultSampleSettings = src.defaultSampleSettings;
        dst.SaveAndReimport();
    }

    static string FormatLength(float sec) => sec < 60 ? sec.ToString("0.0") + " s" : ((int)sec / 60) + ":" + ((int)sec % 60).ToString("00");

    void HandleDragOut()
    {
        var e = Event.current;
        if (e.type == EventType.MouseDrag && m_DragSound != null && (e.mousePosition - m_DragStart).magnitude > 5f)
        {
            var clip = Load(m_DragSound);
            m_DragSound = null;
            if (clip == null) return;
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = new Object[] { clip };
            DragAndDrop.paths = new[] { AssetDatabase.GetAssetPath(clip) };
            DragAndDrop.StartDrag(clip.name);
            e.Use();
        }
    }

    static AudioClip Load(Sound s) => AssetDatabase.LoadAssetAtPath<AudioClip>(s.path);

    // ------------------------------------------------------------------ preview (Unity's own sound preview)

    static readonly System.Type s_AudioUtil = typeof(Editor).Assembly.GetType("UnityEditor.AudioUtil");

    static void Call(string method, params object[] args)
    {
        var m = s_AudioUtil?.GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)
            .FirstOrDefault(x => x.Name == method && x.GetParameters().Length == args.Length);
        m?.Invoke(null, args);
    }

    static bool PreviewPlaying()
    {
        var m = s_AudioUtil?.GetMethod("IsPreviewClipPlaying", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        return m != null && (bool)m.Invoke(null, null);
    }

    void Play(Sound s)
    {
        var clip = Load(s);
        if (clip == null) return;
        Call("StopAllPreviewClips");
        Call("PlayPreviewClip", clip, 0, m_Loop);
        m_Playing = s.path;
        Repaint();
    }

    void StopPreview()
    {
        Call("StopAllPreviewClips");
        m_Playing = null;
        Repaint();
    }

    // When a sound ends by itself, clear the 'playing' mark.
    void WatchPreview()
    {
        if (m_Playing != null && !PreviewPlaying()) { m_Playing = null; Repaint(); }
    }

    // ------------------------------------------------------------------ scan

    void Scan()
    {
        m_Groups.Clear();
        if (m_Folder == null) { m_Status = "No folder"; Repaint(); return; }
        string folder = AssetDatabase.GetAssetPath(m_Folder);
        var byFolder = new SortedDictionary<string, List<Sound>>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { folder }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (!k_Extensions.Contains(Path.GetExtension(p).ToLowerInvariant())) continue;
            string dir = Path.GetDirectoryName(p).Replace('\\', '/');
            if (!m_Subfolders && dir != folder) continue;
            if (!byFolder.TryGetValue(dir, out var list)) byFolder[dir] = list = new List<Sound>();
            list.Add(new Sound { path = p, name = Path.GetFileNameWithoutExtension(p), length = WavLength(p) });
        }
        foreach (var kv in byFolder)
        {
            string rel = kv.Key.Length > folder.Length ? kv.Key.Substring(folder.Length + 1).Replace("/", " / ") : Path.GetFileName(folder);
            m_Groups.Add(new Group { name = rel, path = kv.Key, sounds = kv.Value.OrderBy(x => x.name, System.StringComparer.OrdinalIgnoreCase).ToArray() });
        }
        int n = m_Groups.Sum(g => g.sounds.Length);
        m_Status = n + " sound" + (n == 1 ? "" : "s") + (m_Groups.Count > 1 ? " in " + m_Groups.Count + " folders" : "");
        Repaint();
    }

    /// <summary>Length of a .wav file read from its header (no loading). 0 for other formats.</summary>
    static float WavLength(string path)
    {
        if (!path.EndsWith(".wav", System.StringComparison.OrdinalIgnoreCase)) return 0;
        try
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                if (new string(r.ReadChars(4)) != "RIFF") return 0;
                r.ReadInt32();
                if (new string(r.ReadChars(4)) != "WAVE") return 0;
                int byteRate = 0;
                while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
                {
                    string id = new string(r.ReadChars(4));
                    int size = r.ReadInt32();
                    long next = r.BaseStream.Position + size + (size & 1);
                    if (id == "fmt ") { r.ReadInt16(); r.ReadInt16(); r.ReadInt32(); byteRate = r.ReadInt32(); }
                    else if (id == "data") return byteRate > 0 ? (float)((uint)size) / byteRate : 0;
                    r.BaseStream.Position = next;
                }
            }
        }
        catch { }
        return 0;
    }
}
