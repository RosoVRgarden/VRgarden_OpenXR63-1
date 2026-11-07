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
    }

    class Section
    {
        public string title, intro;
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
    static GUIStyle s_Wrap, s_Tip, s_Title, s_SectionTitle, s_Dot;

    const string k_TipsPref = "SceneStatus.ShowTips";

    public override bool RequiresConstantRepaint() => Application.isPlaying;

    // ------------------------------------------------------------------ drawing

    public override void OnInspectorGUI()
    {
        InitStyles();
        double interval = Application.isPlaying ? 0.5 : 2.0;
        if (m_Sections == null || EditorApplication.timeSinceStartup - m_LastGather > interval)
            Refresh();

        EditorGUILayout.LabelField("Scene Status", s_Title);
        EditorGUILayout.LabelField(
            "A quick overview of the VR settings in this scene. " +
            "Green = fine, amber = worth checking, red = probably a problem, grey = switched off, blue = information. " +
            "Hover over a line for more detail.", s_Wrap);

        using (new EditorGUILayout.HorizontalScope())
        {
            bool tips = EditorPrefs.GetBool(k_TipsPref, true);
            bool newTips = EditorGUILayout.ToggleLeft("Show tips under each line", tips);
            if (newTips != tips) EditorPrefs.SetBool(k_TipsPref, newTips);
            if (GUILayout.Button("Refresh", GUILayout.Width(80))) Refresh();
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
        var issues = new List<(Section s, Row r)>();
        foreach (var s in m_Sections)
            foreach (var r in s.rows)
                if (r.level == Level.Warn || r.level == Level.Bad)
                    issues.Add((s, r));

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            if (issues.Count == 0)
            {
                DrawDotLabel(Level.Good, "No issues found.");
                return;
            }

            int bad = issues.Count(i => i.r.level == Level.Bad);
            EditorGUILayout.LabelField($"Things to check: {issues.Count}" + (bad > 0 ? $" ({bad} likely problem{(bad > 1 ? "s" : "")})" : ""), EditorStyles.boldLabel);
            foreach (var (s, r) in issues.OrderByDescending(i => i.r.level))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawDot(r.level);
                    EditorGUILayout.LabelField(new GUIContent($"{s.title} › {r.label}: {r.value}", r.tip), s_Wrap);
                    if (r.target != null && GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(50)))
                        Ping(r.target);
                }
            }
        }
        EditorGUILayout.Space(4);
    }

    void DrawSection(Section s)
    {
        string key = "SceneStatus.Fold." + s.title;
        int warnings = s.rows.Count(r => r.level == Level.Warn || r.level == Level.Bad);
        string title = s.title + (warnings > 0 ? $"   ({warnings} to check)" : "");

        bool open = SessionState.GetBool(key, true);
        bool newOpen = EditorGUILayout.Foldout(open, title, true, s_SectionTitle);
        if (newOpen != open) SessionState.SetBool(key, newOpen);
        if (!newOpen) return;

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            if (!string.IsNullOrEmpty(s.intro))
                EditorGUILayout.LabelField(s.intro, s_Tip);
            bool tips = EditorPrefs.GetBool(k_TipsPref, true);
            foreach (var r in s.rows)
                DrawRow(r, tips);
        }
        EditorGUILayout.Space(4);
    }

    void DrawRow(Row r, bool showTips)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            DrawDot(r.level);
            EditorGUILayout.LabelField(new GUIContent(r.label, r.tip), EditorStyles.boldLabel, GUILayout.Width(150));
            if (r.swatch.HasValue)
            {
                var rect = GUILayoutUtility.GetRect(16, 14, GUILayout.Width(16), GUILayout.Height(14));
                rect.y += 2;
                EditorGUI.DrawRect(rect, r.swatch.Value);
            }
            EditorGUILayout.LabelField(new GUIContent(r.value, r.tip), s_Wrap);
            if (r.target != null && GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(50)))
                Ping(r.target);
        }
        if (showTips && !string.IsNullOrEmpty(r.tip))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(18);
                EditorGUILayout.LabelField(r.tip, s_Tip);
            }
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
        s_Tip = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true, fontStyle = FontStyle.Italic };
        s_Title = new GUIStyle(EditorStyles.boldLabel) { fontSize = 15 };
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
        try { list.Add(InteractablesSection()); } catch (Exception e) { list.Add(ErrorSection("Scene interactables", e)); }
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
        var s = new Section { title = "Camera", intro = "The VR camera is your head. These settings decide what you see and how far." };
        if (cam == null)
        {
            s.Add(Level.Bad, "VR camera", "None found", "Add an XR Origin (XR Rig) to the scene; it contains the camera that follows the headset.");
            return s;
        }
        s.Add(Level.Info, "Camera", cam.name + (cam.CompareTag("MainCamera") ? " (Main Camera)" : ""), null, cam);
        if (urp != null)
            s.Add(Level.Info, "Pipeline asset", $"{urp.name} (quality level: {QualitySettings.names[QualitySettings.GetQualityLevel()]})",
                "Opaque/depth textures, shadows and light limits come from this URP asset.", urp);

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
            var data = cam.GetUniversalAdditionalCameraData();
            bool opaque = data.requiresColorOption == CameraOverrideOption.UsePipelineSettings ? urp.supportsCameraOpaqueTexture : data.requiresColorOption == CameraOverrideOption.On;
            bool depth = data.requiresDepthOption == CameraOverrideOption.UsePipelineSettings ? urp.supportsCameraDepthTexture : data.requiresDepthOption == CameraOverrideOption.On;
            string from(CameraOverrideOption o) => o == CameraOverrideOption.UsePipelineSettings ? $" (from {urp.name})" : " (camera override)";

            s.Add(opaque ? Level.Warn : Level.Good, "Opaque texture", (opaque ? "Activated" : "Off") + from(data.requiresColorOption),
                opaque
                    ? "Copies the screen after opaque objects are drawn. Only needed for refraction, distortion or frosted-glass shaders (Scene Color node). It costs GPU time, twice in VR; turn it off if you don't use such shaders."
                    : "Off: fine unless a shader uses the Scene Color node (refraction / distortion).",
                urp);
            s.Add(Level.Info, "Depth texture", (depth ? "Activated" : "Off") + from(data.requiresDepthOption),
                depth
                    ? "Gives shaders the distance of what is behind them: needed for soft particles, depth fade (e.g. soft water edges) and some effects. Small cost."
                    : "Off: soft particles, depth-fade water edges and Scene Depth shaders won't work.",
                urp);

            bool hasEffects = FindAll<Volume>().Any(v => v.isActiveAndEnabled && v.sharedProfile != null && v.sharedProfile.components.Any(c => c.active));
            if (data.renderPostProcessing)
                s.Add(Level.Good, "Post-processing", "On", "The camera shows effects from Volumes (bloom, tonemapping...).");
            else
                s.Add(hasEffects ? Level.Bad : Level.Info, "Post-processing", "Off on the camera",
                    hasEffects ? "Your Volumes contain effects, but the camera's 'Post Processing' box is unticked, so you won't see them." : "No post-processing on this camera.", cam);
        }
        return s;
    }

    // ----------------------------------------------------------------- audio

    Section AudioSection(Camera cam)
    {
        var s = new Section { title = "Audio", intro = "The Audio Listener is your ears. There must be exactly one, on the VR camera." };
        var listeners = FindAll<AudioListener>().Where(l => l.isActiveAndEnabled).ToArray();
        if (listeners.Length == 0)
            s.Add(Level.Bad, "Audio Listener", "None active", "Without an Audio Listener you hear nothing. Add one to the Main Camera.");
        else if (listeners.Length > 1)
            s.Add(Level.Warn, "Audio Listener", $"{listeners.Length} active: " + string.Join(", ", listeners.Select(l => l.name)),
                "Unity can only use one and logs a warning every frame. Keep only the one on the VR camera.", listeners[1]);
        else
        {
            bool onCam = cam != null && listeners[0].gameObject == cam.gameObject;
            s.Add(onCam ? Level.Good : Level.Warn, "Audio Listener", listeners[0].name + (onCam ? " (on the VR camera)" : ""),
                onCam ? "Sound is heard from your head position." : "It should sit on the VR camera so sounds move with your head.", listeners[0]);
        }

        var sources = FindAll<AudioSource>().Where(a => a.isActiveAndEnabled).ToArray();
        int spatial = sources.Count(a => a.spatialBlend > 0.5f);
        s.Add(Level.Info, "Audio sources", $"{sources.Length} ({spatial} 3D, {sources.Length - spatial} 2D)",
            "3D sounds (Spatial Blend = 1) come from their position and get louder as you approach: best for VR. 2D sounds play the same everywhere (music, narration).");
        return s;
    }

    // ------------------------------------------------------------ locomotion

    Section LocomotionSection(XROrigin origin)
    {
        var s = new Section { title = "Locomotion", intro = "Ways the player can move. Green = active, grey = switched off." };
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
            string state = on && Application.isPlaying ? $" · {p.locomotionState}" : "";
            s.Add(on ? Level.Good : Level.Off, label, (on ? "On" + state : "Off") + " — " + detail, null, p);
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
        var s = new Section { title = "Directional light (sun)", intro = "The main light of the scene. Its colour = Filter colour × Temperature." };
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
        s.Add(Level.Info, "Filter colour", "#" + ColorUtility.ToHtmlStringRGB(filter), "The colour tint of the light (Light > Color / Filter).", null, filter);

        bool tempOn = GraphicsSettings.lightsUseColorTemperature && sun.useColorTemperature;
        if (tempOn)
        {
            Color tempColor = Mathf.CorrelatedColorTemperatureToRGB(sun.colorTemperature);
            s.Add(Level.Info, "Temperature", $"{sun.colorTemperature:0} K — {Kelvin(sun.colorTemperature)}",
                "Lower Kelvin = warmer/orange (sunset ≈ 2000-3000 K), 6500 K = neutral daylight, higher = cooler/blue.", null, tempColor);
            Color result = new Color(filter.r * tempColor.r, filter.g * tempColor.g, filter.b * tempColor.b);
            s.Add(Level.Info, "Resulting colour", "#" + ColorUtility.ToHtmlStringRGB(result), "Filter × Temperature: the colour the light actually has.", null, result);
        }
        else
            s.Add(Level.Off, "Temperature", "Not used",
                GraphicsSettings.lightsUseColorTemperature ? "Tick 'Use Color Temperature' on the light to set its colour in Kelvin." : "Colour temperature is disabled in the Graphics settings.");

        bool pipelineSoft = urp != null && urp.supportsSoftShadows;
        switch (sun.shadows)
        {
            case LightShadows.None:
                s.Add(Level.Warn, "Shadows", "None", "Objects without shadows look like they float. Set Shadow Type to Soft Shadows.", sun);
                break;
            case LightShadows.Hard:
                s.Add(Level.Info, "Shadows", "Hard shadows", "Sharp-edged shadows. Soft shadows look more natural.", sun);
                break;
            default:
                s.Add(pipelineSoft ? Level.Good : Level.Warn, "Soft shadows", pipelineSoft ? "Activated" : "Light asks for soft shadows, but they are disabled in the pipeline asset",
                    pipelineSoft ? "Smooth shadow edges." : "Enable 'Soft Shadows' in the URP asset (Lighting/Shadows), otherwise shadows render hard.", pipelineSoft ? (Object)sun : urp);
                break;
        }
        if (urp != null && sun.shadows != LightShadows.None)
            s.Add(Level.Info, "Shadow distance", $"{urp.shadowDistance:0} m", "Shadows are only drawn up to this distance from the camera. Smaller = sharper and cheaper.", urp);
        return s;
    }

    static string Kelvin(float k) =>
        k < 3000 ? "warm, orange" : k < 5000 ? "warm white" : k < 7000 ? "neutral daylight" : "cool, bluish";

    // --------------------------------------------------------------- volume

    Section VolumeSection(Camera cam)
    {
        var s = new Section { title = "Post-processing volumes", intro = "Volumes add screen effects (bloom, colour grading...). Global = everywhere, Local = only inside its collider." };
        var vols = FindAll<Volume>();
        if (vols.Length == 0)
        {
            s.Add(Level.Info, "Volumes", "None", "No post-processing in this scene.");
            return s;
        }

        var winner = vols.Where(v => v.isActiveAndEnabled && v.isGlobal && v.sharedProfile != null)
                         .OrderByDescending(v => v.priority).FirstOrDefault();
        string[] uncomfortable = { "MotionBlur", "DepthOfField", "LensDistortion", "ChromaticAberration", "PaniniProjection" };

        foreach (var v in vols.OrderByDescending(v => v.isActiveAndEnabled).ThenByDescending(v => v.priority))
        {
            bool on = v.isActiveAndEnabled;
            string profile = v.sharedProfile != null ? v.sharedProfile.name : "no profile";
            string effects = v.sharedProfile == null ? "-" :
                string.Join(", ", v.sharedProfile.components.Select(c => ObjectNames.NicifyVariableName(c.GetType().Name) + (c.active ? "" : " (off)")));
            string tag = v == winner ? "  ★ applied" : "";
            s.Add(on ? Level.Good : Level.Off, v.name,
                $"{(on ? "Active" : "Off")}, {(v.isGlobal ? "Global" : "Local")}, priority {v.priority:0.#}, weight {v.weight:0.##}, profile '{profile}': {effects}{tag}",
                v == winner ? "The highest-priority active global volume. Where volumes change the same setting, this one wins." : null, v);

            if (on && v.sharedProfile != null)
                foreach (var c in v.sharedProfile.components.Where(c => c.active && uncomfortable.Contains(c.GetType().Name)))
                    s.Add(Level.Warn, "VR comfort", $"{ObjectNames.NicifyVariableName(c.GetType().Name)} in '{profile}'",
                        "This effect can cause discomfort or blur in a headset. Usually avoided in VR.", v);
        }

        if (cam != null)
        {
            var data = cam.GetUniversalAdditionalCameraData();
            if (!data.renderPostProcessing && winner != null)
                s.Add(Level.Bad, "Camera", "Post Processing is off on the VR camera", "Tick 'Post Processing' on the camera, otherwise none of these effects are visible.", cam);
        }
        return s;
    }

    // ---------------------------------------------------------------- hands

    Section HandsSection(XROrigin origin)
    {
        var s = new Section { title = "Hands & interaction", intro = "Which interactors each hand has. Direct = touch & grip, Poke = fingertip press, Ray = point from a distance." };
        if (origin == null)
        {
            s.Add(Level.Bad, "XR Origin", "None found", "Add an XR Origin (XR Rig) to the scene.");
            return s;
        }

        var interactors = origin.GetComponentsInChildren<XRBaseInteractor>(true).Where(i => !(i is XRSocketInteractor)).ToArray();
        foreach (var hand in new[] { InteractorHandedness.Left, InteractorHandedness.Right })
        {
            var mine = interactors.Where(i => i.handedness == hand).ToArray();
            string side = hand == InteractorHandedness.Left ? "Left hand" : "Right hand";
            var activeKinds = mine.Where(i => i.isActiveAndEnabled).Select(i => Kind(i, out _)).ToArray();
            bool hasRay = activeKinds.Any(k => k.StartsWith("Ray") || k.StartsWith("Near-Far"));

            s.Add(activeKinds.Length > 0 ? Level.Good : Level.Bad, side,
                activeKinds.Length > 0 ? string.Join(" + ", activeKinds) : "No active interactor",
                activeKinds.Length == 0 ? "This hand can't interact with anything." :
                hasRay ? "This hand can reach far objects with a ray." : "Only close-range interaction: no ray for far objects or UI.");

            foreach (var i in mine)
            {
                string kind = Kind(i, out string what);
                bool on = i.isActiveAndEnabled;
                s.Add(on ? Level.Good : Level.Off, "   " + kind, (on ? "On" : "Off") + $" — {what} Layers: {LayerNames(i.interactionLayers)}.", null, i);
            }
        }

        var unassigned = interactors.Where(i => i.handedness == InteractorHandedness.None).ToArray();
        foreach (var i in unassigned)
            s.Add(Level.Warn, Kind(i, out _), $"'{i.name}' has no Handedness set",
                "Set Handedness (Left/Right) on the interactor so haptics and hand-specific features work.", i);

        var managers = FindAll<XRInteractionManager>();
        if (managers.Length > 1)
            s.Add(Level.Warn, "Interaction Manager", $"{managers.Length} in the scene", "Keep a single XR Interaction Manager.", managers[1]);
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
        var s = new Section { title = "Lights & Forward+", intro = "Real-time lights cost GPU time, and VR draws everything twice (one image per eye)." };
        var lights = FindAll<Light>();
        var active = lights.Where(l => l.isActiveAndEnabled).ToArray();
        var extra = active.Where(l => l.type != LightType.Directional && l.lightmapBakeType != LightmapBakeType.Baked).ToArray();
        var baked = active.Where(l => l.lightmapBakeType == LightmapBakeType.Baked).ToArray();

        string mode = RenderingPath(cam, urp);
        int limit = UniversalRenderPipeline.maxVisibleAdditionalLights;

        if (mode == "ForwardPlus")
            s.Add(Level.Good, "Rendering path", "Forward+",
                $"No per-object light limit: every object can receive all nearby lights. Up to {limit} extra lights can be visible per camera.", urp);
        else if (mode == "Forward")
            s.Add(Level.Info, "Rendering path", "Forward",
                $"Each object receives at most {(urp != null ? urp.maxAdditionalLightsCount : 4)} extra lights (Per Object Limit). Switch the renderer to Forward+ if you need many lights.", urp);
        else
            s.Add(Level.Info, "Rendering path", mode, null, urp);

        if (urp != null && urp.additionalLightsRenderingMode == LightRenderingMode.Disabled)
            s.Add(Level.Bad, "Additional lights", "Disabled in the pipeline asset", "Spot and point lights won't light anything. Set Additional Lights to Per Pixel in the URP asset.", urp);

        int used = extra.Length;
        int remaining = limit - used;
        Level level = used > limit ? Level.Bad : used > limit * 0.75f ? Level.Warn : Level.Good;
        s.Add(level, "Real-time lights", $"{active.Count(l => l.type == LightType.Directional)} directional + {used} extra · {Mathf.Max(0, remaining)} of {limit} remaining",
            "Worst case: only lights the camera can see actually count. Even below the limit, each real-time light adds cost, so prefer few lights with a short Range.");
        if (baked.Length > 0)
            s.Add(Level.Info, "Baked lights", baked.Length.ToString(), "Baked lights are free at runtime: they are stored in lightmaps (only after you bake).");

        int shadowCasters = extra.Count(l => l.shadows != LightShadows.None);
        s.Add(shadowCasters > 4 ? Level.Warn : Level.Info, "Extra lights with shadows", shadowCasters.ToString(),
            "Each shadow-casting spot/point light draws the scene again from its own view. Keep this number small in VR.");

        foreach (var l in lights.OrderByDescending(l => l.isActiveAndEnabled).ThenBy(l => l.type))
        {
            bool on = l.isActiveAndEnabled;
            bool hugeRange = l.type != LightType.Directional && l.range > 50f;
            string range = l.type == LightType.Directional ? "" : l.range >= 1000f ? $", range {l.range:N0} m" : $", range {l.range:0.#} m";
            s.Add(!on ? Level.Off : hugeRange ? Level.Warn : Level.Info, "   " + l.name,
                $"{(on ? "" : "Off · ")}{l.type}, {l.lightmapBakeType}, intensity {l.intensity:0.##}{range}, shadows {l.shadows}",
                hugeRange && on ? "Very large Range: the light touches (and costs time on) every object in that radius. Set it just large enough to reach what it should light." : null,
                l, l.color);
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
        var s = new Section { title = "Scene interactables", intro = "Objects the hands can use. An object only reacts if a hand interactor shares one of its interaction layers." };
        var all = FindAll<XRBaseInteractable>().Where(i => i.gameObject.scene.IsValid()).ToArray();
        var sockets = FindAll<XRSocketInteractor>();
        var handInteractors = FindAll<XRBaseInteractor>().Where(i => !(i is XRSocketInteractor) && i.isActiveAndEnabled).ToArray();
        int handMask = handInteractors.Aggregate(0, (m, i) => m | i.interactionLayers.value);
        int pokeMask = handInteractors.Where(i => IsType(i, "XRPokeInteractor")).Aggregate(0, (m, i) => m | i.interactionLayers.value);

        int grab = all.Count(i => i is XRGrabInteractable);
        int poke = all.Count(i => i.GetComponent("XRPokeFilter") != null);
        int climb = all.Count(i => IsType(i, "ClimbInteractable"));
        int teleport = all.Count(i => IsType(i, "BaseTeleportationInteractable"));
        int other = all.Length - grab - poke - climb - teleport;
        s.Add(Level.Info, "Totals", $"{grab} grabbable · {poke} poke buttons · {climb} climbable · {teleport} teleport · {other} other · {sockets.Length} sockets");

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

            Level level = !i.isActiveAndEnabled ? Level.Off : !hasCollider || !reachable ? Level.Bad : Level.Good;
            string tip = !hasCollider ? "No collider: hands can't detect this object. Add a collider."
                : !reachable ? (isPoke ? "No poke interactor (fingertip) uses its interaction layer, so it can't be pressed."
                                       : "No hand interactor uses its interaction layer, so it can't be touched or grabbed.")
                : null;
            s.Add(level, "   " + i.name, $"{kind} — layers: {LayerNames(i.interactionLayers)}" + (i.isActiveAndEnabled ? "" : " (off)"), tip, i);
        }
        return s;
    }
}
