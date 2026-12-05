using System;
using System.Collections.Generic;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using Object = UnityEngine.Object;

/// <summary>
/// Draws the beginner-friendly scene report for the SceneStatus component.
/// Everything is read-only: it only looks at the scene and project settings.
/// </summary>
[CustomEditor(typeof(SceneStatus))]
public class SceneStatusEditor : Editor
{
    enum Level { Info, Good, Warn, Bad, Off }

    class Row
    {
        public Level level;
        public string label, value, tip;
        public Object target;
        public Color? swatch;
        public bool plain;   // listed item: no dot, normal (not bold) text
        public Object issueTarget; // what "Select" opens in Things to check when the line itself has no button
        public Object[] selectMany; // "Select" selects several objects at once
        public bool noDiscard;      // never offer Discard for this line
        public bool boldValue;      // show the value (middle column) in bold
    }

    class Section
    {
        public string title, intro;
        public bool hidden;   // only feeds "Things to check", not shown as its own section
        public readonly List<Row> rows = new List<Row>();

        public Row Add(Level level, string label, string value, string tip = null, Object target = null, Color? swatch = null)
        {
            var r = new Row { level = level, label = label, value = value, tip = tip, target = target, swatch = swatch };
            rows.Add(r);
            return r;
        }
    }

    List<Section> m_Sections;
    double m_LastGather;
    static GUIStyle s_Wrap, s_WrapBold, s_Tip, s_Title, s_SectionTitle, s_Dot;

    const string k_TipsPref = "SceneStatus.ShowTips";

    public override bool RequiresConstantRepaint() => Application.isPlaying;

    // ------------------------------------------------------------------ drawing

    public override void OnInspectorGUI()
    {
        InitStyles();
        double interval = Application.isPlaying ? 0.5 : 2.0;
        if (m_Sections == null || EditorApplication.timeSinceStartup - m_LastGather > interval)
            Refresh();

        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField("Scene Status", s_Title);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Refresh", GUILayout.Width(55))) Refresh();
        }
        GUILayout.Space(8);   // space between heading and body

        // Colour legend: a dot and one word each.
        using (new EditorGUILayout.HorizontalScope())
        {
            foreach (var (lvl, word) in new[] { (Level.Good, "fine"), (Level.Warn, "check"), (Level.Bad, "problem"), (Level.Off, "off"), (Level.Info, "info") })
            {
                DrawDot(lvl);
                GUILayout.Label(word, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                GUILayout.Space(6);
            }
            GUILayout.FlexibleSpace();
        }
        if (Application.isPlaying)
            EditorGUILayout.LabelField("Play mode: values update live.", EditorStyles.miniLabel);

        EditorGUILayout.Space(6);
        DrawIssues();

        foreach (var s in m_Sections)
            DrawSection(s);
    }

    void Refresh()
    {
        m_Sections = Gather();
        m_LastGather = EditorApplication.timeSinceStartup;
    }

    void DrawIssues()
    {
        var ignored = LoadIgnored();
        var issues = new List<(Section s, Row r)>();
        int discarded = 0;
        foreach (var s in m_Sections)
            foreach (var r in s.rows)
                if (r.level == Level.Warn || r.level == Level.Bad)
                {
                    if (s.title == k_ModelsTitle && ignored.Contains(KeyOf(s, r))) discarded++;
                    else issues.Add((s, r));
                }

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            if (issues.Count == 0)
                DrawDotLabel(Level.Good, "No issues found.");
            else
            {
                int bad = issues.Count(i => i.r.level == Level.Bad);
                EditorGUILayout.LabelField($"Things to check: {issues.Count}" + (bad > 0 ? $" ({bad} likely problem{(bad > 1 ? "s" : "")})" : ""), EditorStyles.boldLabel);
                // Likely problems first, then the rest in report order (camera → … → models summary → models).
                foreach (var (s, r) in issues.OrderByDescending(i => i.r.level == Level.Bad))
                {
                    bool discardColumn = issues.Any(i => i.s.title == k_ModelsTitle) || discarded > 0;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawDot(r.level);
                        EditorGUILayout.LabelField(new GUIContent(r.label.Trim(), r.tip), EditorStyles.boldLabel, GUILayout.Width(150));
                        EditorGUILayout.LabelField(new GUIContent(r.value.Trim(), r.tip), s_Wrap);
                        // Discard (imported models only) sits left of Select; Select is always fully to the right,
                        // like in the sections below. Other lines keep an empty slot so the columns line up.
                        if (s.title == k_ModelsTitle && !r.noDiscard)
                        {
                            if (GUILayout.Button(new GUIContent("Discard", "Ignore this model in this scene. Use 'Restore' below to bring it back."), EditorStyles.miniButton, GUILayout.Width(56)))
                            {
                                ignored.Add(KeyOf(s, r));
                                SaveIgnored(ignored);
                                GUIUtility.ExitGUI();
                            }
                        }
                        else if (discardColumn) ButtonSpace(56);

                        var select = r.target != null ? r.target : r.issueTarget;
                        if (r.selectMany != null && r.selectMany.Length > 0)
                        {
                            if (GUILayout.Button(new GUIContent("Select", "Select all of them."), EditorStyles.miniButton, GUILayout.Width(50)))
                                Selection.objects = r.selectMany.Select(o => o is Component c ? (Object)c.gameObject : o).ToArray();
                        }
                        else if (select == null) ButtonSpace(50);
                        else if (GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(50)))
                            Ping(select);
                    }
                }
            }

            if (discarded > 0)
            {
                // Same columns as the issues: number in the second column, Restore under the Select buttons.
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(18);
                    EditorGUILayout.LabelField("", GUILayout.Width(150));
                    EditorGUILayout.LabelField($"{discarded} discarded", s_Wrap);
                    // Restore is 5 px wider than Select (so the word fits); the gap shrinks by the same amount
                    // to keep its right edge in line with the Select buttons.
                    ButtonSpace(51);
                    if (GUILayout.Button(new GUIContent("Restore", "Show the discarded models again."), EditorStyles.miniButton, GUILayout.Width(55)))
                    {
                        SaveIgnored(new HashSet<string>());
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }
        EditorGUILayout.Space(4);
    }

    /// <summary>An empty slot exactly the size of a mini button (keeps button columns aligned).</summary>
    static void ButtonSpace(float width) =>
        GUILayoutUtility.GetRect(width, EditorGUIUtility.singleLineHeight, EditorStyles.miniButton, GUILayout.Width(width));


    // Discarded issues are remembered per scene (on this computer).
    static string IgnoreKey() =>
        "SceneStatus.Ignored." + Application.dataPath.GetHashCode() + "." + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;

    static HashSet<string> LoadIgnored()
    {
        string raw = EditorPrefs.GetString(IgnoreKey(), "");
        return new HashSet<string>(raw.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
    }

    static void SaveIgnored(HashSet<string> keys) => EditorPrefs.SetString(IgnoreKey(), string.Join("\n", keys));

    static string KeyOf(Section s, Row r)
    {
        string id = r.target != null ? GlobalObjectId.GetGlobalObjectIdSlow(r.target).ToString() : "";
        return s.title + "|" + r.label.Trim() + "|" + id;
    }

    void DrawSection(Section s)
    {
        if (s.hidden) return;
        string key = "SceneStatus.Fold." + s.title;
        var ignored = LoadIgnored();
        int warnings = s.rows.Count(r => (r.level == Level.Warn || r.level == Level.Bad) && !ignored.Contains(KeyOf(s, r)));
        string title = s.title + (warnings > 0 ? $"   ({warnings} to check)" : "");

        bool open = SessionState.GetBool(key, true);
        bool newOpen = EditorGUILayout.Foldout(open, title, true, s_SectionTitle);
        if (newOpen != open) SessionState.SetBool(key, newOpen);
        if (!newOpen) return;

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            if (!string.IsNullOrEmpty(s.intro))
                EditorGUILayout.LabelField(s.intro, s_Tip);
            foreach (var r in s.rows)
                DrawRow(r);
        }
        EditorGUILayout.Space(4);
    }

    void DrawRow(Row r)
    {
        // Tips are shown on hover only.
        using (new EditorGUILayout.HorizontalScope())
        {
            // Detail lines (no label) and plain list items have no dot of their own.
            if (string.IsNullOrEmpty(r.label) || r.plain) GUILayout.Space(18); else DrawDot(r.level);
            EditorGUILayout.LabelField(new GUIContent(r.label, r.tip), r.plain ? EditorStyles.label : EditorStyles.boldLabel, GUILayout.Width(150));
            if (r.swatch.HasValue)
            {
                var rect = GUILayoutUtility.GetRect(16, 14, GUILayout.Width(16), GUILayout.Height(14));
                rect.y += 2;
                EditorGUI.DrawRect(rect, r.swatch.Value);
            }
            EditorGUILayout.LabelField(new GUIContent(r.value, r.tip), r.boldValue ? s_WrapBold : s_Wrap);
            if (r.target != null && GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(50)))
                Ping(r.target);
        }
    }

    void DrawDotLabel(Level level, string text)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            DrawDot(level);
            EditorGUILayout.LabelField(text, s_Wrap);
        }
    }

    static void DrawDot(Level level)
    {
        var prev = GUI.contentColor;
        GUI.contentColor = LevelColor(level);
        GUILayout.Label("●", s_Dot, GUILayout.Width(14));
        GUI.contentColor = prev;
    }

    static Color LevelColor(Level l)
    {
        switch (l)
        {
            case Level.Good: return new Color(0.30f, 0.80f, 0.35f);
            case Level.Warn: return new Color(1.00f, 0.70f, 0.10f);
            case Level.Bad: return new Color(0.95f, 0.30f, 0.25f);
            case Level.Off: return new Color(0.55f, 0.55f, 0.55f);
            default: return new Color(0.45f, 0.65f, 1.00f);
        }
    }

    static void Ping(Object o)
    {
        Selection.activeObject = o is Component c ? c.gameObject : o;
        EditorGUIUtility.PingObject(o);
    }

    static void InitStyles()
    {
        if (s_Wrap != null) return;
        s_Wrap = new GUIStyle(EditorStyles.label) { wordWrap = true, richText = true };
        s_WrapBold = new GUIStyle(EditorStyles.boldLabel) { wordWrap = true, richText = true };
        s_Tip = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true, fontStyle = FontStyle.Italic };
        s_Title = VRgardenStyles.Title;
        s_SectionTitle = new GUIStyle(EditorStyles.foldoutHeader) { fontStyle = FontStyle.Bold };
        s_Dot = new GUIStyle(EditorStyles.label) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
    }

    // ------------------------------------------------------------------ data

    static T[] FindAll<T>() where T : Object =>
        Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);

    static bool IsType(object o, string typeName)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType)
            if (t.Name == typeName) return true;
        return false;
    }

    static string Path(Component c)
    {
        var names = new List<string>();
        for (var t = c.transform; t != null; t = t.parent) names.Insert(0, t.name);
        return string.Join("/", names);
    }

    List<Section> Gather()
    {
        var list = new List<Section>();
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        var origin = FindAll<XROrigin>().FirstOrDefault(o => o.isActiveAndEnabled) ?? FindAll<XROrigin>().FirstOrDefault();
        Camera cam = origin != null && origin.Camera != null ? origin.Camera : Camera.main;

        try { list.Add(CameraSection(cam, urp)); } catch (Exception e) { list.Add(ErrorSection("Camera", e)); }
        try { list.Add(AudioSection(cam)); } catch (Exception e) { list.Add(ErrorSection("Audio", e)); }
        try { list.Add(LocomotionSection(origin)); } catch (Exception e) { list.Add(ErrorSection("Locomotion", e)); }
        try { list.Add(SunSection(urp)); } catch (Exception e) { list.Add(ErrorSection("Directional light (sun)", e)); }
        try { list.Add(VolumeSection(cam)); } catch (Exception e) { list.Add(ErrorSection("Post-processing volumes", e)); }
        try { list.Add(HandsSection(origin)); } catch (Exception e) { list.Add(ErrorSection("Hands & interaction", e)); }
        try { list.Add(LightsSection(cam, urp)); } catch (Exception e) { list.Add(ErrorSection("Lights & Forward+", e)); }
        try { list.Add(LightListSection()); } catch (Exception e) { list.Add(ErrorSection("Lights", e)); }
        try { list.Add(InteractablesSection()); } catch (Exception e) { list.Add(ErrorSection("Scene interactables", e)); }
        try { list.Add(ModelsSection(origin)); } catch (Exception e) { list.Add(ErrorSection("Imported models (FBX)", e)); }

        // Every issue gets a Select button in "Things to check": fall back to the most useful object per section.
        var sun = FindAll<Light>().Where(l => l.type == LightType.Directional && l.isActiveAndEnabled).OrderByDescending(l => l.intensity).FirstOrDefault();
        var volume = FindAll<Volume>().Where(v => v.isActiveAndEnabled && v.isGlobal).OrderByDescending(v => v.priority).FirstOrDefault();
        Object locomotion = origin != null ? (Object)(origin.transform.Find("Locomotion") ?? origin.transform) : null;
        foreach (var s in list)
        {
            Object fallback =
                s.title == "Camera" ? (urp != null ? (Object)urp : cam) :
                s.title == "Audio" ? cam :
                s.title == "Locomotion" ? locomotion :
                s.title.StartsWith("Directional") ? (sun != null ? (Object)sun : urp) :
                s.title.StartsWith("Post-processing") ? (volume != null ? (Object)volume : cam) :
                s.title.StartsWith("Hands") ? (origin != null ? (Object)origin : null) :
                s.title.StartsWith("Lights") ? urp :
                null;
            foreach (var r in s.rows)
                if ((r.level == Level.Warn || r.level == Level.Bad) && r.target == null)
                    r.issueTarget = fallback;
        }
        return list;
    }

    static Section ErrorSection(string title, Exception e)
    {
        var s = new Section { title = title };
        s.Add(Level.Info, "Could not read", e.Message, "This part of the report hit an unexpected setup. The scene itself is not affected.");
        return s;
    }

    // ---------------------------------------------------------------- camera

    Section CameraSection(Camera cam, UniversalRenderPipelineAsset urp)
    {
        var s = new Section { title = "Camera" };
        if (cam == null)
        {
            s.Add(Level.Bad, "VR camera", "None found", "Add an XR Origin (XR Rig) to the scene; it contains the camera that follows the headset.");
            return s;
        }
        s.Add(Level.Info, "Camera", "XR camera", null, cam);

        // Extra cameras (often imported with an FBX) render the scene again or take over the view.
        foreach (var other in FindAll<Camera>().Where(c => c != cam && c.isActiveAndEnabled))
        {
            bool fromModel = IsFromModelFile(other.gameObject);
            s.Add(Level.Warn, "Extra camera", other.name + (fromModel ? " (imported with an FBX)" : ""),
                "Only the XR camera should render. Delete this camera" + (fromModel ? ", or untick 'Import Cameras' in the FBX import settings." : "."), other);
        }

        // (Pipeline asset is listed just before the opaque texture, below.)

        s.Add(Level.Info, "Field of view", $"{cam.fieldOfView:0}°",
            "In VR the headset decides the real field of view (around 90-110°). This value is only used in the Game view without a headset.");

        float near = cam.nearClipPlane, far = cam.farClipPlane;
        Level nearLevel = near > 0.05f ? Level.Warn : near < 0.005f ? Level.Warn : Level.Good;
        string nearTip = near > 0.05f
            ? "Objects closer than this are cut off. Above 5 cm your own hands and things you hold up to your face disappear. 0.01 m is a good VR value."
            : near < 0.005f
                ? "Very small near clip values reduce depth precision: distant surfaces can flicker. 0.01 m is a good VR value."
                : "Nearest distance the camera draws. 1 cm lets you bring objects close to your eyes.";
        s.Add(nearLevel, "Clipping: near", $"{near:0.###} m", nearTip);
        s.Add(far > 3000f ? Level.Warn : Level.Good, "Clipping: far", $"{far:0} m",
            far > 3000f
                ? "Very large far values reduce depth precision (surfaces flicker). Use the smallest distance that still shows your scene."
                : "Anything further away than this is not drawn.");

        if (urp != null)
        {
            s.Add(Level.Info, "Pipeline asset", urp.name,
                "Opaque/depth textures, shadows and light limits come from this URP asset.", urp);

            var data = cam.GetUniversalAdditionalCameraData();
            bool opaque = data.requiresColorOption == CameraOverrideOption.UsePipelineSettings ? urp.supportsCameraOpaqueTexture : data.requiresColorOption == CameraOverrideOption.On;
            bool depth = data.requiresDepthOption == CameraOverrideOption.UsePipelineSettings ? urp.supportsCameraDepthTexture : data.requiresDepthOption == CameraOverrideOption.On;
            string from(CameraOverrideOption o) => "";

            // Water systems such as KWS, KWS2 or R.A.M 3 need both textures for refraction and soft edges.
            string water = WaterPackages();
            if (water != null)
            {
                s.Add(opaque ? Level.Good : Level.Bad, "Opaque texture", (opaque ? "Activated" : "Off") + from(data.requiresColorOption),
                    $"Required by {water} (water refraction). " + (opaque ? "" : "Turn it on in the URP asset, otherwise the water won't render correctly."));
                s.Add(depth ? Level.Good : Level.Bad, "Depth texture", (depth ? "Activated" : "Off") + from(data.requiresDepthOption),
                    $"Required by {water} (water depth and shore edges). " + (depth ? "" : "Turn it on in the URP asset."));
            }
            else
            {
                s.Add(opaque ? Level.Warn : Level.Good, "Opaque texture", (opaque ? "Activated" : "Off") + from(data.requiresColorOption),
                    opaque
                        ? "Copies the screen after opaque objects are drawn. Only needed for refraction, distortion or frosted-glass shaders (Scene Color node), or water systems. It costs GPU time, twice in VR; turn it off if you don't use such shaders."
                        : "Off: fine unless a shader uses the Scene Color node (refraction / distortion).");
                s.Add(Level.Info, "Depth texture", (depth ? "Activated" : "Off") + from(data.requiresDepthOption),
                    depth
                        ? "Gives shaders the distance of what is behind them: needed for soft particles, depth fade (e.g. soft water edges) and some effects. Small cost."
                        : "Off: soft particles, depth-fade water edges and Scene Depth shaders won't work.");
            }

            bool hasEffects = FindAll<Volume>().Any(v => v.isActiveAndEnabled && v.sharedProfile != null && v.sharedProfile.components.Any(c => c.active));
            // Select button goes to the Global Volume that is applied (highest priority).
            var globalVolume = FindAll<Volume>().Where(v => v.isActiveAndEnabled && v.isGlobal)
                                                .OrderByDescending(v => v.priority).FirstOrDefault();
            if (data.renderPostProcessing)
                s.Add(Level.Good, "Post-processing", globalVolume != null && globalVolume.sharedProfile != null ? globalVolume.sharedProfile.name : "On",
                    "The camera shows effects from Volumes (bloom, tonemapping...).", globalVolume);
            else
                s.Add(hasEffects ? Level.Bad : Level.Info, "Post-processing", "Off on the camera",
                    hasEffects ? "Your Volumes contain effects, but the camera's 'Post Processing' box is unticked, so you won't see them." : "No post-processing on this camera.", cam);
        }
        return s;
    }

    static string s_WaterCache;
    static double s_WaterCacheTime = -100;

    /// <summary>Names of installed water packages that need the opaque and depth textures (null if none).</summary>
    static string WaterPackages()
    {
        if (EditorApplication.timeSinceStartup - s_WaterCacheTime < 30) return s_WaterCache;
        s_WaterCacheTime = EditorApplication.timeSinceStartup;

        var found = new List<string>();
        bool kws = false, kws2 = false, ram = false;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = asm.GetTypes(); } catch { continue; }
            foreach (var t in types)
            {
                string n = t.FullName ?? "";
                if (n.StartsWith("KWS2") || n.Contains(".KWS2")) kws2 = true;
                else if (n.StartsWith("KWS.") || n.Contains(".KWS.") || n == "KWS") kws = true;
                if (t.Name == "RamSpline" || t.Name == "LakePolygon" || t.Name == "RamTerrainManager") ram = true;
            }
        }
        foreach (var g in AssetDatabase.FindAssets("t:Folder"))
        {
            string p = AssetDatabase.GUIDToAssetPath(g).ToLowerInvariant();
            string leaf = System.IO.Path.GetFileName(p);
            if (leaf == "kws2" || p.Contains("kws2")) kws2 = true;
            else if (leaf == "kws" || p.Contains("kriptofx/watersystem")) kws = true;
            if (leaf.Contains("r.a.m") || p.Contains("river auto material")) ram = true;
        }
        if (kws) found.Add("KWS");
        if (kws2) found.Add("KWS2");
        if (ram) found.Add("R.A.M 3");
        s_WaterCache = found.Count > 0 ? string.Join(" / ", found) : null;
        return s_WaterCache;
    }

    // ----------------------------------------------------------------- audio

    Section AudioSection(Camera cam)
    {
        var s = new Section { title = "Audio" };
        var listeners = FindAll<AudioListener>().Where(l => l.isActiveAndEnabled).ToArray();
        if (listeners.Length == 0)
            s.Add(Level.Bad, "Audio Listener", "None active", "Without an Audio Listener you hear nothing. Add one to the XR camera.");
        else if (listeners.Length > 1)
            s.Add(Level.Warn, "Audio Listener", $"{listeners.Length} active: " + string.Join(", ", listeners.Select(l => l.name)),
                "Unity can only use one and logs a warning every frame. Keep only the one on the XR camera.", listeners[1]);
        else
        {
            bool onCam = cam != null && listeners[0].gameObject == cam.gameObject;
            s.Add(onCam ? Level.Good : Level.Warn, "Audio Listener", onCam ? "XR camera" : listeners[0].name,
                onCam ? "Sound is heard from your head position." : "It should sit on the XR camera so sounds move with your head.", listeners[0]);
        }

        // Every object that plays sound, each with its own Select button.
        var sources = FindAll<AudioSource>().Where(a => a.gameObject.scene.IsValid()).OrderBy(a => a.name).ToArray();
        s.Add(Level.Info, "Audio sources", sources.Length == 0 ? "None" : sources.Length.ToString(),
            "3D sounds (Spatial Blend = 1) come from their position and get louder as you approach: best for VR. 2D sounds play the same everywhere (music, narration).");
        foreach (var a in sources)
        {
            bool on = a.isActiveAndEnabled;
            string clip = "no clip";
            if (a.clip != null)
            {
                string ext = System.IO.Path.GetExtension(AssetDatabase.GetAssetPath(a.clip)).TrimStart('.').ToUpperInvariant();
                clip = a.clip.name + (ext.Length > 0 ? " · " + ext : "");
            }
            s.Add(on ? Level.Info : Level.Off, "   " + a.name,
                (a.spatialBlend > 0.5f ? "3D" : "2D") + " · " + clip + (on ? "" : " · off"), null, a).plain = true;
        }
        return s;
    }

    // ------------------------------------------------------------ locomotion

    Section LocomotionSection(XROrigin origin)
    {
        var s = new Section { title = "Locomotion" };
        var providers = origin != null ? origin.GetComponentsInChildren<LocomotionProvider>(true) : FindAll<LocomotionProvider>();
        if (providers.Length == 0)
        {
            s.Add(Level.Warn, "Providers", "None", "The player can only move by physically walking. Add Move / Turn / Teleport providers under XR Origin > Locomotion.");
            return s;
        }

        var stickUse = new Dictionary<string, List<string>>();
        foreach (var p in providers)
        {
            bool on = p.isActiveAndEnabled;
            string label = Friendly(p, out string detail, out string[] sticks);
            if (on)
                foreach (var st in sticks)
                {
                    if (!stickUse.TryGetValue(st, out var users)) stickUse[st] = users = new List<string>();
                    users.Add(label);
                }
            string state = on && Application.isPlaying && p.locomotionState == LocomotionState.Moving ? "; moving" : "";
            bool gravityOff = IsType(p, "GravityProvider") && !Bool(new SerializedObject(p), "m_UseGravity");
            string tip = string.IsNullOrEmpty(detail) ? null : char.ToUpper(detail[0]) + detail.Substring(1);
            s.Add(on && !gravityOff ? Level.Good : Level.Off, label, Short(p) + state, tip, p);
        }

        foreach (var kv in stickUse.Where(k => k.Value.Count > 1))
            s.Add(Level.Warn, "Stick conflict", $"The {kv.Key} is used by: {string.Join(", ", kv.Value)}",
                "Two providers on the same thumbstick fight each other. Usually: left stick = move, right stick = turn.");
        return s;
    }

    static string Friendly(LocomotionProvider p, out string detail, out string[] sticks)
    {
        var so = new SerializedObject(p);
        sticks = new string[0];

        if (IsType(p, "SwimLocomotionProvider"))
        {
            detail = "hold both grips and do breaststroke while inside the Water volume.";
            return "Swim";
        }
        if (IsType(p, "ContinuousMoveProvider"))
        {
            sticks = Sticks(so, "m_LeftHandMoveInput", "m_RightHandMoveInput");
            detail = $"joystick movement with the {Describe(sticks)}, {Float(so, "m_MoveSpeed"):0.#} m/s.";
            return "Move";
        }
        if (IsType(p, "ContinuousTurnProvider"))
        {
            sticks = Sticks(so, "m_LeftHandTurnInput", "m_RightHandTurnInput");
            detail = $"smooth turning with the {Describe(sticks)}, {Float(so, "m_TurnSpeed"):0}°/s.";
            return "Smooth turn";
        }
        if (IsType(p, "SnapTurnProvider"))
        {
            sticks = Sticks(so, "m_LeftHandTurnInput", "m_RightHandTurnInput");
            detail = $"turns in steps of {Float(so, "m_TurnAmount"):0}° with the {Describe(sticks)}.";
            return "Snap turn";
        }
        if (IsType(p, "TeleportationProvider"))
        {
            detail = "point at a teleport area/anchor and release to jump there.";
            return "Teleport";
        }
        if (IsType(p, "TwoHandedGrabMoveProvider"))
        {
            detail = "grab the air with both hands to move/rotate yourself.";
            return "Two-handed grab move";
        }
        if (IsType(p, "GrabMoveProvider"))
        {
            var ctrl = so.FindProperty("m_ControllerTransform");
            string hand = ctrl != null && ctrl.objectReferenceValue != null ? ctrl.objectReferenceValue.name : "a hand";
            detail = $"grab the air with {hand} and pull yourself.";
            return "Grab move";
        }
        if (IsType(p, "ClimbProvider"))
        {
            detail = "grab objects with a Climb Interactable to climb.";
            return "Climb";
        }
        if (IsType(p, "GravityProvider"))
        {
            bool g = Bool(so, "m_UseGravity");
            detail = g ? "pulls you down and keeps you on the floor." : "gravity is switched off: you float.";
            return "Gravity";
        }
        if (IsType(p, "JumpProvider"))
        {
            detail = $"jump with {JumpButton(so)}, {Float(so, "m_JumpHeight"):0.##} m high.";
            return "Jump";
        }
        detail = p.GetType().Name;
        return ObjectNames.NicifyVariableName(p.GetType().Name);
    }

    /// <summary>Very short description for the middle column, e.g. "Left joystick; 2.5 m/s".</summary>
    static string Short(LocomotionProvider p)
    {
        var so = new SerializedObject(p);
        if (IsType(p, "SwimLocomotionProvider")) return "Both grips; in Water; B/Y = get out";
        if (IsType(p, "ContinuousMoveProvider"))
            return $"{Joystick(Sticks(so, "m_LeftHandMoveInput", "m_RightHandMoveInput"))}; {Float(so, "m_MoveSpeed"):0.#} m/s";
        if (IsType(p, "ContinuousTurnProvider"))
            return $"{Joystick(Sticks(so, "m_LeftHandTurnInput", "m_RightHandTurnInput"))}; {Float(so, "m_TurnSpeed"):0}°/s";
        if (IsType(p, "SnapTurnProvider"))
            return $"{Joystick(Sticks(so, "m_LeftHandTurnInput", "m_RightHandTurnInput"))}; {Float(so, "m_TurnAmount"):0}°";
        if (IsType(p, "TwoHandedGrabMoveProvider")) return "Both grips";
        if (IsType(p, "GrabMoveProvider"))
        {
            var ctrl = so.FindProperty("m_ControllerTransform");
            string n = ctrl != null && ctrl.objectReferenceValue != null ? ctrl.objectReferenceValue.name : "";
            return n.Contains("Left") ? "Left grip" : n.Contains("Right") ? "Right grip" : "Grip";
        }
        if (IsType(p, "ClimbProvider")) return "Grip on climbables";
        if (IsType(p, "JumpProvider")) return $"{JumpButtonShort(so)}; {Float(so, "m_JumpHeight"):0.##} m";
        return "";
    }

    static string Joystick(string[] sticks) =>
        sticks.Length == 0 ? "No joystick" : sticks.Length == 2 ? "Both joysticks" : sticks[0] == "left stick" ? "Left joystick" : "Right joystick";

    static string JumpButtonShort(SerializedObject so)
    {
        string b = JumpButton(so);
        if (b.Contains("A button")) return "Right button A";
        if (b.Contains("B button")) return "Right button B";
        if (b.Contains("X button")) return "Left button X";
        if (b.Contains("Y button")) return "Left button Y";
        return b;
    }


    static string[] Sticks(SerializedObject so, string left, string right)
    {
        var l = new List<string>();
        if (InputUsed(so, left)) l.Add("left stick");
        if (InputUsed(so, right)) l.Add("right stick");
        return l.ToArray();
    }

    static string Describe(string[] sticks) =>
        sticks.Length == 0 ? "no stick (no input assigned)" : sticks.Length == 2 ? "left and right sticks" : sticks[0];

    static bool InputUsed(SerializedObject so, string field)
    {
        var mode = so.FindProperty(field + ".m_InputSourceMode");
        if (mode == null) return false;
        return mode.enumNames[mode.enumValueIndex] != "Unused";
    }

    static string JumpButton(SerializedObject so)
    {
        string path = null;
        var reference = so.FindProperty("m_JumpInput.m_InputActionReferencePerformed");
        var mode = so.FindProperty("m_JumpInput.m_InputSourceMode");
        string m = mode != null ? mode.enumNames[mode.enumValueIndex] : "";
        if (m == "InputActionReference" && reference != null && reference.objectReferenceValue != null)
            return reference.objectReferenceValue.name;
        var bindings = so.FindProperty("m_JumpInput.m_InputActionPerformed.m_SingletonActionBindings");
        if (bindings != null && bindings.arraySize > 0)
            path = bindings.GetArrayElementAtIndex(0).FindPropertyRelative("m_Path").stringValue;
        if (string.IsNullOrEmpty(path)) return "no button assigned";
        bool right = path.Contains("RightHand"), left = path.Contains("LeftHand");
        if (path.Contains("PrimaryButton")) return right ? "the A button (right controller)" : left ? "the X button (left controller)" : "the primary button";
        if (path.Contains("SecondaryButton")) return right ? "the B button (right controller)" : left ? "the Y button (left controller)" : "the secondary button";
        return path;
    }

    static float Float(SerializedObject so, string f) { var p = so.FindProperty(f); return p != null ? p.floatValue : 0f; }
    static bool Bool(SerializedObject so, string f) { var p = so.FindProperty(f); return p != null && p.boolValue; }

    // ----------------------------------------------------------- sun light

    Section SunSection(UniversalRenderPipelineAsset urp)
    {
        var s = new Section { title = "Directional light (sun)" };
        var suns = FindAll<Light>().Where(l => l.type == LightType.Directional).ToArray();
        var active = suns.Where(l => l.isActiveAndEnabled).ToArray();
        if (active.Length == 0)
        {
            s.Add(Level.Warn, "Directional light", suns.Length > 0 ? "Exists but is switched off" : "None",
                "Without a directional light the scene is lit only by the sky/ambient light and nothing casts a sun shadow.", suns.FirstOrDefault());
            return s;
        }
        if (active.Length > 1)
            s.Add(Level.Warn, "Directional lights", $"{active.Length} active",
                "Only one is the 'main light'; the others are extra cost and their shadows may be ignored. Usually keep one.", active[1]);

        var sun = active.OrderByDescending(l => l.intensity).First();
        s.Add(Level.Info, "Light", sun.name + (RenderSettings.sun == sun ? " (set as Sun in Lighting settings)" : ""), null, sun);
        s.Add(Level.Info, "Mode", sun.lightmapBakeType.ToString(),
            sun.lightmapBakeType == LightmapBakeType.Realtime ? "Realtime: lights everything live, nothing baked."
            : sun.lightmapBakeType == LightmapBakeType.Mixed ? "Mixed: indirect light is baked into lightmaps, direct light and shadows stay live. Remember to bake (Window > Rendering > Lighting)."
            : "Baked: only lights static objects through lightmaps; moving objects get no direct light from it.");
        s.Add(Level.Info, "Intensity", sun.intensity.ToString("0.##"));

        Color filter = sun.color;
        s.Add(Level.Info, "Filter colour", "", "The colour tint of the light (Light > Color / Filter).", null, filter);

        bool tempOn = GraphicsSettings.lightsUseColorTemperature && sun.useColorTemperature;
        if (tempOn)
        {
            Color tempColor = Mathf.CorrelatedColorTemperatureToRGB(sun.colorTemperature);
            s.Add(Level.Info, "Temperature", Kelvin(sun.colorTemperature),
                "Lower Kelvin = warmer/orange (sunset ≈ 2000-3000 K), 6500 K = neutral daylight, higher = cooler/blue.", null, tempColor);
            Color result = new Color(filter.r * tempColor.r, filter.g * tempColor.g, filter.b * tempColor.b);
            s.Add(Level.Info, "Resulting colour", "", "Filter × Temperature: the colour the light actually has.", null, result);
        }
        else
            s.Add(Level.Off, "Temperature", "Not used",
                GraphicsSettings.lightsUseColorTemperature ? "Tick 'Use Color Temperature' on the light to set its colour in Kelvin." : "Colour temperature is disabled in the Graphics settings.");

        bool pipelineSoft = urp != null && urp.supportsSoftShadows;
        switch (sun.shadows)
        {
            case LightShadows.None:
                s.Add(Level.Warn, "Shadows", "None", "Objects without shadows look like they float. Set Shadow Type to Soft Shadows.");
                break;
            case LightShadows.Hard:
                s.Add(Level.Info, "Shadows", "Hard shadows", "Sharp-edged shadows. Soft shadows look more natural.");
                break;
            default:
                s.Add(pipelineSoft ? Level.Good : Level.Warn, "Soft shadows", pipelineSoft ? "Activated" : "Light asks for soft shadows, but they are disabled in the pipeline asset",
                    pipelineSoft ? "Smooth shadow edges." : "Enable 'Soft Shadows' in the URP asset (Lighting/Shadows), otherwise shadows render hard.", pipelineSoft ? null : urp);
                break;
        }
        if (urp != null && sun.shadows != LightShadows.None)
            s.Add(Level.Info, "Shadow distance", $"{urp.shadowDistance:0} m", "Shadows are only drawn up to this distance from the camera. Smaller = sharper and cheaper.");
        return s;
    }

    static string Kelvin(float k) =>
        k < 3000 ? "warm, orange" : k < 5000 ? "warm white" : k < 7000 ? "neutral daylight" : "cool, bluish";

    // --------------------------------------------------------------- volume

    Section VolumeSection(Camera cam)
    {
        var s = new Section { title = "Post-processing volumes" };
        var vols = FindAll<Volume>();
        if (vols.Length == 0)
        {
            s.Add(Level.Info, "Volumes", "None");
            return s;
        }

        var winner = vols.Where(v => v.isActiveAndEnabled && v.isGlobal && v.sharedProfile != null)
                         .OrderByDescending(v => v.priority).FirstOrDefault();
        string[] uncomfortable = { "MotionBlur", "DepthOfField", "LensDistortion", "ChromaticAberration", "PaniniProjection" };

        foreach (var v in vols.OrderByDescending(v => v.isActiveAndEnabled).ThenByDescending(v => v.priority))
        {
            bool on = v.isActiveAndEnabled;
            string profile = v.sharedProfile != null ? v.sharedProfile.name : "no profile";
            var effects = new List<string>();
            var risky = new List<string>();
            if (v.sharedProfile != null)
                foreach (var c in v.sharedProfile.components.Where(c => c.active))
                {
                    string effect = ObjectNames.NicifyVariableName(c.GetType().Name);
                    var tm = c as Tonemapping;
                    if (tm != null) effect += " (" + (tm.mode.value == TonemappingMode.ACES ? "ACES" : tm.mode.value.ToString()) + ")";
                    effects.Add(effect);
                    if (uncomfortable.Contains(c.GetType().Name)) risky.Add(effect);
                }

            string value = v.sharedProfile == null ? "No profile" : effects.Count > 0 ? string.Join("; ", effects) : "No effects";
            s.Add(on ? Level.Good : Level.Off, v.name + (v == winner && vols.Length > 1 ? "  ★" : ""), value, $"Profile: {profile}", v);
            if (on)
                foreach (var r in risky)
                    s.Add(Level.Warn, "      " + r, "can cause discomfort in VR");
        }

        if (cam != null)
        {
            var data = cam.GetUniversalAdditionalCameraData();
            if (!data.renderPostProcessing && winner != null)
                s.Add(Level.Bad, "Camera", "Post Processing is off on the VR camera", null, cam);
        }
        return s;
    }

    // ---------------------------------------------------------------- hands

    Section HandsSection(XROrigin origin)
    {
        var s = new Section { title = "Hands & interaction" };
        if (origin == null)
        {
            s.Add(Level.Bad, "XR Origin", "None found");
            return s;
        }

        var interactors = origin.GetComponentsInChildren<XRBaseInteractor>(true).Where(i => !(i is XRSocketInteractor)).ToArray();
        foreach (var hand in new[] { InteractorHandedness.Left, InteractorHandedness.Right })
        {
            var mine = interactors.Where(i => i.handedness == hand).ToArray();
            string side = hand == InteractorHandedness.Left ? "Left hand" : "Right hand";
            var activeKinds = mine.Where(i => i.isActiveAndEnabled).Select(i => Kind(i, out _)).ToArray();
            s.Add(activeKinds.Length > 0 ? Level.Good : Level.Bad, side,
                activeKinds.Length > 0 ? string.Join(" + ", activeKinds) : "No active interactor").boldValue = true;

            foreach (var i in mine)
                s.Add(i.isActiveAndEnabled ? Level.Good : Level.Off, "   " + Kind(i, out _),
                    LayerNames(i.interactionLayers), null, i);
        }

        foreach (var i in interactors.Where(i => i.handedness == InteractorHandedness.None))
            s.Add(Level.Warn, Kind(i, out _), $"'{i.name}' has no Handedness set", null, i);

        var managers = FindAll<XRInteractionManager>();
        if (managers.Length > 1)
            s.Add(Level.Warn, "Interaction Manager", $"{managers.Length} in the scene", null, managers[1]);
        return s;
    }

    static string Kind(XRBaseInteractor i, out string what)
    {
        if (IsType(i, "XRPokeInteractor")) { what = "press buttons with the fingertip."; return "Poke"; }
        if (IsType(i, "XRDirectInteractor")) { what = "touch an object and hold grip to grab it."; return "Direct"; }
        if (IsType(i, "NearFarInteractor")) { what = "ray for far objects plus near grabbing."; return "Near-Far (ray)"; }
        if (IsType(i, "XRRayInteractor")) { what = "point a ray and grab from a distance."; return "Ray"; }
        if (IsType(i, "XRGazeInteractor")) { what = "select by looking."; return "Gaze"; }
        what = "";
        return ObjectNames.NicifyVariableName(i.GetType().Name);
    }

    static string LayerNames(InteractionLayerMask mask)
    {
        if (mask.value == -1) return "Everything";
        var names = new List<string>();
        for (int b = 0; b < 32; b++)
            if ((mask.value & (1 << b)) != 0)
            {
                string n = InteractionLayerMask.LayerToName(b);
                names.Add(string.IsNullOrEmpty(n) ? "#" + b : n);
            }
        return names.Count == 0 ? "Nothing" : string.Join(", ", names);
    }

    // --------------------------------------------------------------- lights

    Section LightsSection(Camera cam, UniversalRenderPipelineAsset urp)
    {
        var s = new Section { title = "Lights & Forward+" };
        var lights = FindAll<Light>();
        var active = lights.Where(l => l.isActiveAndEnabled).ToArray();
        var extra = active.Where(l => l.type != LightType.Directional && l.lightmapBakeType != LightmapBakeType.Baked).ToArray();
        var baked = active.Where(l => l.lightmapBakeType == LightmapBakeType.Baked).ToArray();

        string mode = RenderingPath(cam, urp);
        int limit = UniversalRenderPipeline.maxVisibleAdditionalLights;

        if (mode == "ForwardPlus")
            s.Add(Level.Good, "Rendering path", "Forward+", null, urp);
        else if (mode == "Forward")
            s.Add(Level.Info, "Rendering path", $"Forward (max {(urp != null ? urp.maxAdditionalLightsCount : 4)} extra lights per object)", null, urp);
        else
            s.Add(Level.Info, "Rendering path", mode, null, urp);

        if (urp != null && urp.additionalLightsRenderingMode == LightRenderingMode.Disabled)
            s.Add(Level.Bad, "Additional lights", "Disabled in the pipeline asset", null, urp);

        int used = extra.Length;
        Level level = used > limit ? Level.Bad : used > limit * 0.75f ? Level.Warn : Level.Good;
        s.Add(Level.Info, "Real-time lights", $"{active.Count(l => l.type == LightType.Directional)} directional + {used} extra");
        s.Add(level, "Remaining", $"{Mathf.Max(0, limit - used)} of {limit}");
        if (baked.Length > 0)
            s.Add(Level.Info, "Baked lights", baked.Length.ToString());

        int shadowCasters = extra.Count(l => l.shadows != LightShadows.None);
        s.Add(shadowCasters > 4 ? Level.Warn : Level.Info, "Extra lights with shadows", shadowCasters.ToString());

        return s;
    }

    /// <summary>Every light in the scene with its values (separate from the light settings).</summary>
    Section LightListSection()
    {
        var s = new Section { title = "Lights" };
        var lights = FindAll<Light>();
        if (lights.Length == 0) { s.Add(Level.Info, "Lights", "None"); return s; }
        // Active lights first; within them the directional light (sun) first, then the others by name.
        foreach (var l in lights.OrderByDescending(l => l.isActiveAndEnabled)
                                .ThenByDescending(l => l.type == LightType.Directional)
                                .ThenBy(l => l.name))
        {
            bool on = l.isActiveAndEnabled;
            Level info = on ? Level.Info : Level.Off;
            bool hugeRange = on && l.type != LightType.Directional && l.range > 50f;
            // One line with the light's name (and the only Select button), then its values.
            s.Add(hugeRange ? Level.Warn : info, l.name,
                $"{l.type} · {l.lightmapBakeType}" + (on ? "" : " · off") + (hugeRange ? " · very large range" : ""), null, l, l.color);
            s.Add(info, "", $"Intensity: {l.intensity:0.##}");
            if (l.type != LightType.Directional)
                s.Add(info, "", "Range: " + (l.range >= 1000f ? $"{l.range:N0} m" : $"{l.range:0.#} m"));
            s.Add(info, "", $"Shadows: {l.shadows}");
        }
        return s;
    }

    static string RenderingPath(Camera cam, UniversalRenderPipelineAsset urp)
    {
        if (urp == null) return "Built-in / other pipeline";
        var so = new SerializedObject(urp);
        var list = so.FindProperty("m_RendererDataList");
        int index = so.FindProperty("m_DefaultRendererIndex").intValue;
        if (cam != null)
        {
            var camData = new SerializedObject(cam.GetUniversalAdditionalCameraData());
            var ri = camData.FindProperty("m_RendererIndex");
            if (ri != null && ri.intValue >= 0) index = ri.intValue;
        }
        if (list == null || index < 0 || index >= list.arraySize) return "Unknown";
        var data = list.GetArrayElementAtIndex(index).objectReferenceValue as UniversalRendererData;
        return data != null ? data.renderingMode.ToString() : "Unknown";
    }

    // --------------------------------------------------------- interactables

    Section InteractablesSection()
    {
        var s = new Section { title = "Scene interactables" };
        var all = FindAll<XRBaseInteractable>().Where(i => i.gameObject.scene.IsValid()).ToArray();
        var sockets = FindAll<XRSocketInteractor>();
        var handInteractors = FindAll<XRBaseInteractor>().Where(i => !(i is XRSocketInteractor) && i.isActiveAndEnabled).ToArray();
        int handMask = handInteractors.Aggregate(0, (m, i) => m | i.interactionLayers.value);
        int pokeMask = handInteractors.Where(i => IsType(i, "XRPokeInteractor")).Aggregate(0, (m, i) => m | i.interactionLayers.value);

        // Totals: only the kinds that are actually used.
        int grab = all.Count(i => i is XRGrabInteractable);
        int poke = all.Count(i => i.GetComponent("XRPokeFilter") != null);
        int climb = all.Count(i => IsType(i, "ClimbInteractable"));
        int teleport = all.Count(i => IsType(i, "BaseTeleportationInteractable"));
        int other = all.Length - grab - poke - climb - teleport;
        var parts = new List<string>();
        if (grab > 0) parts.Add($"{grab} grabbable");
        if (poke > 0) parts.Add($"{poke} poke button{(poke > 1 ? "s" : "")}");
        if (climb > 0) parts.Add($"{climb} climbable");
        if (teleport > 0) parts.Add($"{teleport} teleport");
        if (other > 0) parts.Add($"{other} other");
        if (sockets.Length > 0) parts.Add($"{sockets.Length} socket{(sockets.Length > 1 ? "s" : "")}");
        s.Add(Level.Info, "Totals", parts.Count > 0 ? string.Join(" · ", parts) : "None");

        foreach (var i in all.OrderBy(i => i.name))
        {
            string kind = i is XRGrabInteractable ? "Grabbable"
                : i.GetComponent("XRPokeFilter") != null ? "Poke button"
                : IsType(i, "ClimbInteractable") ? "Climbable"
                : IsType(i, "BaseTeleportationInteractable") ? "Teleport target"
                : ObjectNames.NicifyVariableName(i.GetType().Name);
            int mask = i.interactionLayers.value;
            bool isPoke = i.GetComponent("XRPokeFilter") != null;
            bool reachable = isPoke ? (mask & pokeMask) != 0 : (mask & handMask) != 0;
            bool hasCollider = i.GetComponentsInChildren<Collider>(true).Length > 0;
            bool on = i.isActiveAndEnabled;

            string problem = !hasCollider ? "  (no collider)" : !reachable ? "  (no hand uses its layer)" : "";
            Level level = !on ? Level.Off : problem.Length > 0 ? Level.Bad : Level.Good;
            s.Add(level, "   " + i.name, kind + (on ? "" : " · off") + problem, null, i);
            s.Add(on ? Level.Info : Level.Off, "", LayerNames(i.interactionLayers));
        }
        return s;
    }

    // ------------------------------------------------------- imported models

    const string k_ModelsTitle = "Imported models (FBX)";

    static readonly string[] k_ModelExt = { ".fbx", ".obj", ".blend", ".dae", ".3ds", ".max", ".ma", ".mb" };

    static bool IsModelPath(string path) =>
        !string.IsNullOrEmpty(path) && k_ModelExt.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    /// <summary>True if this object is (part of) an instance of an imported model file such as an FBX.</summary>
    static bool IsFromModelFile(GameObject go)
    {
        var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
        if (root != null && IsModelPath(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root))) return true;
        var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
        return source != null && IsModelPath(AssetDatabase.GetAssetPath(source));
    }

    /// <summary>Models (FBX...) placed in the scene, flagging those without any collider.</summary>
    Section ModelsSection(XROrigin origin)
    {
        var s = new Section { title = k_ModelsTitle };
        var roots = new Dictionary<GameObject, string>();

        void Consider(Component c, Mesh mesh)
        {
            if (mesh == null || !c.gameObject.activeInHierarchy) return;
            if (origin != null && c.transform.IsChildOf(origin.transform)) return;   // hand models etc.
            string path = AssetDatabase.GetAssetPath(mesh);
            if (!IsModelPath(path)) return;
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(c.gameObject) ?? c.gameObject;
            if (!roots.ContainsKey(root)) roots[root] = System.IO.Path.GetFileName(path);
        }
        foreach (var mf in FindAll<MeshFilter>()) Consider(mf, mf.sharedMesh);
        foreach (var sm in FindAll<SkinnedMeshRenderer>()) Consider(sm, sm.sharedMesh);

        // This section is not drawn on its own: its lines only appear in "Things to check".
        s.hidden = true;
        var missing = roots.Keys.Where(r => r.GetComponentsInChildren<Collider>(true).Length == 0)
                                .OrderBy(r => r.name).ToList();

        // Summary first, always shown while any model has no collider (discarding a model hides its own
        // line, but the problem is still there, so it still counts here).
        var summary = s.Add(missing.Count > 0 ? Level.Warn : Level.Good, "Models in scene",
            missing.Count > 0 ? missing.Count + " no collider" : "All have a collider");
        foreach (var r in missing)
            s.Add(Level.Warn, r.name, "No collider", null, r);
        // (summary value and colour are set above)
        summary.noDiscard = true;
        summary.selectMany = missing.Cast<Object>().ToArray();
        return s;
    }

}
