using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

/// <summary>
/// Checks the open scene for common lighting and lightmapping problems and recommends fixes,
/// based on Unity's "Lightmapping Troubleshooting Guide" (chapter numbers in the tips).
/// Read-only: it never changes the scene. Hover over a line to see the recommendation.
/// </summary>
public class LightingCheckReport
{
    readonly System.Action m_Repaint;

    public LightingCheckReport(System.Action repaint) { m_Repaint = repaint; }

    const string k_GuideUrl = "https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/Troubleshooting";

    enum Level { Info, Good, Warn, Bad, Off }

    class Row
    {
        public Level level;
        public string label, value, tip;
        public Object[] targets;
        public string button;
        public System.Action action;
        public System.Action select;   // a Select button that opens a settings page (no object to select)
        public Color? swatch;   // a small colour square before the value (the light's colour)
        public bool normalGap;  // a follow-on line with the normal gap above it (not pulled up)
        public bool underLabel; // a follow-on line that starts under the label (no label column)
        public float spaceBefore; // extra space above the line, in points
        public bool rightValue;   // the label takes the line; the colour square and the value sit on the right, next to Select
    }

    class Section
    {
        public string title;
        public string note;   // an information box under the rows
        public readonly List<Row> rows = new List<Row>();

        public Row Add(Level level, string label, string value, string tip = null, params Object[] targets)
        {
            var r = new Row { level = level, label = label, value = value, tip = tip, targets = targets };
            rows.Add(r);
            return r;
        }
    }

    List<Section> m_Sections;
    float m_RightWidth;   // width of the right-hand values in the section being drawn
    GUIStyle m_Note;
    Vector2 m_Scroll;
    bool m_NeedsRefresh = true;
    GUIStyle m_Dot, m_Value, m_Title, m_SectionTitle;

    public void Enable()
    {
        Lightmapping.bakeCompleted += MarkDirty;
        EditorSceneManager.activeSceneChangedInEditMode += OnSceneChanged;
    }

    public void Disable()
    {
        Lightmapping.bakeCompleted -= MarkDirty;
        EditorSceneManager.activeSceneChangedInEditMode -= OnSceneChanged;
    }

    void OnSceneChanged(UnityEngine.SceneManagement.Scene a, UnityEngine.SceneManagement.Scene b) => MarkDirty();

    void MarkDirty()
    {
        m_NeedsRefresh = true;
        m_Repaint?.Invoke();
    }

    // ------------------------------------------------------------------ GUI

    static Color ColorOf(Level l)
    {
        switch (l)
        {
            case Level.Good: return new Color(0.35f, 0.78f, 0.35f);
            case Level.Warn: return new Color(0.98f, 0.62f, 0.15f);
            case Level.Bad: return new Color(0.92f, 0.3f, 0.3f);
            case Level.Off: return new Color(0.5f, 0.5f, 0.5f);
            default: return new Color(0.4f, 0.66f, 0.98f);
        }
    }

    void InitStyles()
    {
        if (m_Dot != null) return;
        m_Dot = new GUIStyle(EditorStyles.label) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
        m_Value = new GUIStyle(EditorStyles.label) { wordWrap = true };
        m_Title = VRgardenStyles.Title;
        m_SectionTitle = new GUIStyle(EditorStyles.foldoutHeader) { fontStyle = FontStyle.Bold };   // same as Scene Status
    }

    public void OnGUI()
    {
        InitStyles();
        if (m_NeedsRefresh || m_Sections == null)
        {
            m_NeedsRefresh = false;
            Analyse();
        }

        VRgardenStyles.Banner("Lighting Check", "The scene's lights, baking and settings, checked for VR.");
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("VR safe", "Open the VRgarden wiki page Light Settings: the recommended values used in the VR safe section"), EditorStyles.miniButton, GUILayout.Width(55)))
                Application.OpenURL("https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/Light-Settings");
            if (GUILayout.Button(new GUIContent("Guide", "Open the VRgarden Troubleshooting page (wiki)"), EditorStyles.miniButton, GUILayout.Width(55)))
                Application.OpenURL(k_GuideUrl);
            if (GUILayout.Button("Refresh", EditorStyles.miniButton, GUILayout.Width(55)))
                Analyse();
        }
        GUILayout.Space(2);

        VRgardenStyles.BeginSection("Summary");
        using (new EditorGUILayout.HorizontalScope())
        {
            Legend(Level.Good, "fine");
            Legend(Level.Warn, "check");
            Legend(Level.Bad, "problem");
            Legend(Level.Off, "off");
            Legend(Level.Info, "info");
            GUILayout.FlexibleSpace();
        }

        EditorGUILayout.Space(4);
        DrawIssues();
        VRgardenStyles.EndSection();

        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        foreach (var s in m_Sections)
            DrawSection(s);
        GUILayout.Space(6);
        if (GUILayout.Button(new GUIContent("Lightmap Model Check", "Open Tools › Optimise › Lightmap Model Check: check the models' lightmap UVs, scale and materials before baking."), GUILayout.Width(160)))
            EditorApplication.ExecuteMenuItem("Tools/Optimise/Lightmap Model Check");
        EditorGUILayout.Space(8);
        EditorGUILayout.EndScrollView();
    }

    /// <summary>A small box listing every line to check (orange) or problem (red), problems first, as in Scene Status.</summary>
    void DrawIssues()
    {
        var issues = new List<(Section s, Row r)>();
        foreach (var sec in m_Sections)
            foreach (var r in sec.rows)
                if (r.level == Level.Warn || r.level == Level.Bad) issues.Add((sec, r));

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            if (issues.Count == 0)
            {
                using (new EditorGUILayout.HorizontalScope()) { Dot(Level.Good, null); GUILayout.Label("No issues found.", m_Value); }
                return;
            }
            int bad = issues.Count(i => i.r.level == Level.Bad);
            EditorGUILayout.LabelField($"Things to check: {issues.Count}" + (bad > 0 ? $" ({bad} likely problem{(bad > 1 ? "s" : "")})" : ""), EditorStyles.boldLabel);
            foreach (var (sec, r) in issues.OrderByDescending(i => i.r.level == Level.Bad))
                using (new EditorGUILayout.HorizontalScope())
                {
                    Dot(r.level, r.tip);
                    string label = string.IsNullOrEmpty(r.label) ? sec.title : r.label.Trim();
                    EditorGUILayout.LabelField(new GUIContent(label, r.tip + (string.IsNullOrEmpty(r.tip) ? "" : "\n") + "Section: " + sec.title), EditorStyles.boldLabel, GUILayout.Width(150));
                    EditorGUILayout.LabelField(new GUIContent(r.value.Trim(), r.tip), m_Value);
                    var valid = r.targets == null ? null : r.targets.Where(t => t != null).ToArray();
                    if (r.select != null)
                    {
                        if (GUILayout.Button(new GUIContent("Select", r.tip), EditorStyles.miniButton, GUILayout.Width(50))) r.select();
                    }
                    else if (valid != null && valid.Length > 0)
                    {
                        if (GUILayout.Button(new GUIContent("Select", valid.Length > 1 ? $"Select all {valid.Length}" : null), EditorStyles.miniButton, GUILayout.Width(50)))
                        {
                            Selection.objects = valid;
                            EditorGUIUtility.PingObject(valid[0]);
                            if (valid[0] is GameObject || valid[0] is Component) SceneView.FrameLastActiveSceneView();
                        }
                    }
                    else GUILayout.Space(54);
                }
        }
    }

    void Dot(Level l, string tip)
    {
        var old = m_Dot.normal.textColor;
        m_Dot.normal.textColor = ColorOf(l);
        GUILayout.Label(new GUIContent("●", tip), m_Dot, GUILayout.Width(14));
        m_Dot.normal.textColor = old;
    }

    // Same look as Scene Status: a bold foldout header (click to hide/show) and the rows in a highlighted box.
    void DrawSection(Section s)
    {
        if (s.rows.Count == 0) return;
        int warnings = s.rows.Count(r => r.level == Level.Warn || r.level == Level.Bad);
        string title = s.title + (warnings > 0 ? $"   ({warnings} to check)" : "");
        if (VRgardenStyles.BeginFoldSection("LightingCheck.Fold." + s.title, title))
        {
            // Values shown on the right all get the width of the longest, so their colour squares line up.
            m_RightWidth = 0;
            foreach (var r in s.rows) if (r.rightValue) m_RightWidth = Mathf.Max(m_RightWidth, EditorStyles.label.CalcSize(new GUIContent(r.value)).x);
            foreach (var r in s.rows) DrawRow(r);
            if (!string.IsNullOrEmpty(s.note))
            {
                if (m_Note == null) m_Note = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(6, 6, 8, 8), wordWrap = true, fontSize = 11 };   // padding
                GUILayout.Space(6);
                GUILayout.Label(new GUIContent(s.note, EditorGUIUtility.IconContent("console.infoicon").image), m_Note);
            }
        }
        VRgardenStyles.EndSection();
    }

    void Legend(Level l, string text)
    {
        var old = m_Dot.normal.textColor;
        m_Dot.normal.textColor = ColorOf(l);
        GUILayout.Label("●", m_Dot, GUILayout.Width(14));
        m_Dot.normal.textColor = old;
        GUILayout.Label(text, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
        GUILayout.Space(6);
    }

    void DrawRow(Row r)
    {
        // Follow-on lines (no label) sit closer to the line they continue.
        if (string.IsNullOrEmpty(r.label) && !r.normalGap) GUILayout.Space(-5);
        if (r.spaceBefore > 0) GUILayout.Space(r.spaceBefore);
        using (new EditorGUILayout.HorizontalScope())
        {
            // Follow-on lines (no label, e.g. "0 mixed" under Modes) have no dot of their own.
            if (string.IsNullOrEmpty(r.label)) GUILayout.Space(18);
            else
            {
                var old = m_Dot.normal.textColor;
                m_Dot.normal.textColor = ColorOf(r.level);
                GUILayout.Label(new GUIContent("●", r.tip), m_Dot, GUILayout.Width(14));
                m_Dot.normal.textColor = old;
            }

            if (r.rightValue)
            {
                GUILayout.Label(new GUIContent(r.label, r.tip), GUILayout.MinWidth(60));
                GUILayout.FlexibleSpace();
            }
            else if (!r.underLabel) GUILayout.Label(new GUIContent(r.label, r.tip), GUILayout.Width(170));
            if (r.swatch.HasValue)
            {
                var rect = GUILayoutUtility.GetRect(16, 14, GUILayout.Width(16), GUILayout.Height(14));
                rect.y += 2;
                EditorGUI.DrawRect(rect, r.swatch.Value);
            }
            if (r.rightValue) GUILayout.Label(new GUIContent(r.value, r.tip), EditorStyles.label, GUILayout.Width(m_RightWidth));
            else GUILayout.Label(new GUIContent(r.value, r.tip), m_Value);

            var valid = r.targets == null ? null : r.targets.Where(t => t != null).ToArray();
            if (r.action != null)
            {
                if (GUILayout.Button(new GUIContent(r.button, r.tip), EditorStyles.miniButton, GUILayout.Width(50))) r.action();
            }
            else if (valid != null && valid.Length > 0)
            {
                if (GUILayout.Button(new GUIContent("Select", valid.Length > 1 ? $"Select all {valid.Length}" : null),
                        EditorStyles.miniButton, GUILayout.Width(50)))
                {
                    Selection.objects = valid;
                    EditorGUIUtility.PingObject(valid[0]);
                    if (valid[0] is GameObject || valid[0] is Component) SceneView.FrameLastActiveSceneView();
                }
            }
            else GUILayout.Space(54);
        }
    }

    // ------------------------------------------------------------- analysis

    static T[] FindAll<T>() where T : Object =>
        Object.FindObjectsByType<T>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

    static bool ContributesGI(GameObject go) =>
        (GameObjectUtility.GetStaticEditorFlags(go) & StaticEditorFlags.ContributeGI) != 0;

    /// Opens the Lighting window on one of its tabs (Scene, Environment, Baked Lightmaps…).
    static void OpenLightingTab(string tab)
    {
        EditorApplication.ExecuteMenuItem("Window/Rendering/Lighting");
        var type = typeof(Editor).Assembly.GetType("UnityEditor.LightingWindow");
        var window = type != null ? Resources.FindObjectsOfTypeAll(type).FirstOrDefault() as EditorWindow : null;
        if (window == null) return;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        var names = type.GetField("m_ModeStrings", flags)?.GetValue(window) as GUIContent[];
        int index = names == null ? -1 : System.Array.FindIndex(names, c => c != null && c.text == tab);
        if (index >= 0) type.GetMethod("SetSelectedTabIndex", flags)?.Invoke(window, new object[] { index });
        window.Repaint();
    }

    static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    void Analyse()
    {
        m_Sections = new List<Section>();
        Physics.SyncTransforms();

        bool hasSettings = Lightmapping.TryGetLightingSettings(out LightingSettings ls) && ls != null;

        var lights = FindAll<Light>().Where(l => l.isActiveAndEnabled).ToArray();
        var bakedLights = lights.Where(l => l.lightmapBakeType != LightmapBakeType.Realtime).ToArray();
        var renderers = FindAll<MeshRenderer>().Where(r => r.enabled).ToArray();
        var contributors = renderers.Where(r => ContributesGI(r.gameObject)).ToArray();
        var lightmapped = contributors.Where(r => r.receiveGI == ReceiveGI.Lightmaps).ToArray();
        var dynamicRenderers = renderers.Where(r => !ContributesGI(r.gameObject)).Cast<Renderer>()
            .Concat(FindAll<SkinnedMeshRenderer>().Where(r => r.enabled)).ToArray();

        bool bakedGI = hasSettings && ls.bakedGI;
        bool baked = Lightmapping.lightingDataAsset != null;

        m_Sections.Add(VRSafeSection(hasSettings, ls, lights));
        m_Sections.Add(SettingsSection(hasSettings, ls, bakedLights, contributors));
        m_Sections.Add(BakeSection(bakedGI, baked, bakedLights, contributors));
        m_Sections.Add(EnvironmentSection(hasSettings, ls, renderers));
        m_Sections.Add(LightsSection(hasSettings, ls, lights, bakedLights));
        m_Sections.Add(ObjectsSection(bakedGI, contributors, lightmapped));
        m_Sections.Add(ProbesSection(hasSettings ? ls : null, renderers, contributors, dynamicRenderers));
        // Moved from Scene Status, at the bottom:
        try { m_Sections.Add(ForwardPlusSection()); } catch (Exception e) { m_Sections.Add(ErrorSection("Lights & Forward+", e)); }
        try { m_Sections.Add(AllLightsSection()); } catch (Exception e) { m_Sections.Add(ErrorSection("All lights", e)); }
    }

    static Section ErrorSection(string title, Exception e)
    {
        var s = new Section { title = title };
        s.Add(Level.Info, "Could not read", e.Message, "This part of the report hit an unexpected setup. The scene itself is not affected.");
        return s;
    }

    // ------------------------------------------------- lights & Forward+ (from Scene Status)

    Section ForwardPlusSection()
    {
        var s = new Section { title = "Lights & Forward+" };
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        var cams = FindAll<Camera>();
        Camera cam = cams.FirstOrDefault(c => c.CompareTag("MainCamera") && c.targetTexture == null) ?? cams.FirstOrDefault();
        var active = FindAll<Light>().Where(l => l.isActiveAndEnabled).ToArray();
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

    /// <summary>Every light in the scene (also the inactive ones) with its values.</summary>
    Section AllLightsSection()
    {
        var s = new Section { title = "All lights" };
        var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(l => l.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(l)).ToArray();
        if (lights.Length == 0) { s.Add(Level.Info, "Lights", "None"); return s; }
        // Active lights first; within them the directional light (sun) first, then the others by name.
        foreach (var l in lights.OrderByDescending(l => l.isActiveAndEnabled)
                                .ThenByDescending(l => l.type == LightType.Directional)
                                .ThenBy(l => l.name))
        {
            bool on = l.isActiveAndEnabled;
            Level info = on ? Level.Info : Level.Off;
            bool hugeRange = on && l.type != LightType.Directional && l.range > 50f;
            // One line: "Spot: (I) 34.8 / (R) 6 m / (S) Soft" (the directional light keeps its name), then the colour, the mode and Select on the right.
            string values = (l.type == LightType.Directional ? l.name : l.type.ToString()) + ": " + $"(I) {l.intensity:0.##}"
                + (l.type != LightType.Directional ? " / (R) " + (l.range >= 1000f ? $"{l.range:N0} m" : $"{l.range:0.#} m") : "")
                + $" / (S) {l.shadows}";
            var row = s.Add(hugeRange ? Level.Warn : info, values,
                l.lightmapBakeType + (on ? "" : " · off") + (hugeRange ? " · very large range" : ""),
                l.name + (hugeRange ? ": the range is over 50 m, so the light reaches far more objects than it needs to, which costs performance." : ""), l);
            row.swatch = l.color;
            row.rightValue = true;
            if (s.rows.Count > 1) row.spaceBefore = 2;
        }
        // What the letters mean, in an information box at the bottom.
        s.note = "(I)ntensity: how bright the light is.\n(R)ange: how far a spot or point light reaches.\n(S)hadows: None, Hard or Soft.";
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

    // 0. VR safe: the project's settings against the recommendations of the VRgarden wiki page "Light Settings" (PCVR values).
    const string k_Wiki = " (VRgarden wiki: Light Settings)";

    Section VRSafeSection(bool hasSettings, LightingSettings ls, Light[] lights)
    {
        var s = new Section { title = "VR safe" };
        if (hasSettings && ls.bakedGI)
        {
            // Mixed Lighting
            string mode = ls.mixedBakeMode.ToString();
            const string mixedAbout = "Shadowmask: baked shadows in the distance, realtime shadows close to the camera; up to 4 overlapping Mixed lights. " +
                "Baked Indirect: realtime direct light, baked bounce light; good with moving lights, moderate cost. " +
                "Subtractive: cheapest, but only the directional light casts realtime shadows. (Unity guide ch. 7)";
            Row mixedRow;
            if (mode == "Shadowmask")
                mixedRow = s.Add(Level.Good, "Mixed Lighting", "Shadowmask (Shadowmask)", "Recommended: the best compromise for large environments.\n\n" + mixedAbout + k_Wiki);
            else
                mixedRow = s.Add(Level.Info, "Mixed Lighting", (mode == "IndirectOnly" ? "Baked Indirect" : "Subtractive") + " (Shadowmask)",
                    "Shadowmask is recommended for large environments. It only matters if you use Mixed lights.\n\n" + mixedAbout + k_Wiki);
            mixedRow.button = "Select";
            mixedRow.action = () => EditorApplication.ExecuteMenuItem("Window/Rendering/Lighting");

            // Samples and bounces
            int d = ls.directSampleCount, ind = ls.indirectSampleCount, env = ls.environmentSampleCount, b = ls.maxBounces;
            s.Add(d < 32 ? Level.Warn : d <= 64 ? Level.Good : Level.Info, "Direct Samples", d + " (32–64)",
                (d < 32 ? "Too low: baked shadows will be noisy.\n\n" : d > 64 ? "Higher than needed: longer bakes.\n\n" : "") +
                "Rays for direct light: they set how clean baked shadows are. Raise it only if soft baked shadows are noisy. (Unity guide ch. 13)" + k_Wiki);
            s.Add(ind < 32 ? Level.Warn : ind >= 256 && ind <= 512 ? Level.Good : Level.Info, "Indirect Samples", ind + " (256–512)",
                (ind < 32 ? "Too low: noisy bounce light and bright speckles (fireflies).\n\n" : ind < 256 ? "Quick-test value (32–128): use 256–512 for the final bake; denoisers need at least 256.\n\n" : ind > 512 ? "High-end value (500–2000+): smoother but much longer bakes.\n\n" : "") +
                "Rays for bounced light: low = noisy, high = smooth. If fireflies remain, raise it further and use a denoiser (OIDN). (Unity guide ch. 13, 14, 16)" + k_Wiki);
            s.Add(env < 32 || env > 128 ? Level.Warn : Level.Good, "Environment Samples", env + " (32–128)",
                (env < 32 ? "Too low: sky lighting will be noisy.\n\n" : env > 128 ? "Higher than needed: longer bakes for no visible gain. Set it between 32 and 128.\n\n" : "") +
                "Rays for the skybox / environment lighting. Raise it if sky lighting is noisy (check by turning off the other lights). (Unity guide ch. 13)" + k_Wiki);
            s.Add(b == 0 ? Level.Bad : b < 2 ? Level.Warn : b <= 3 ? Level.Good : Level.Info, "Bounces", b + " (2–3)",
                (b == 0 ? "No bounce light will be baked.\n\n" : b < 2 ? "Too few: flat, dark interiors.\n\n" : b > 3 ? "Slower bakes: 5–10 only for interiors with bright walls.\n\n" : "") +
                "How many times light bounces: more = more realistic, and the bake time grows with each bounce. (Unity guide ch. 1, 24)" + k_Wiki);

            // Resolution, padding, size
            float res = ls.lightmapResolution;
            s.Add(res < 5f ? Level.Warn : res < 20f ? Level.Info : res <= 40f ? Level.Good : res <= 60f ? Level.Info : Level.Warn, "Lightmap Resolution", res.ToString("0.#") + " (20–40)",
                (res < 20f ? "Low: blurry or stepped shadows and light leaks.\n\n" : res > 60f ? "Too high: much more memory and much longer bakes (80–120 is for close-up high-end interiors).\n\n" : res > 40f ? "PC/console range (40–60): sharper but heavier.\n\n" : "") +
                "Texels per metre. Doubling it makes the bake about 4 times longer: give important surfaces more detail with Scale In Lightmap instead. (Unity guide ch. 11, 12, 18)" + k_Wiki);
            int pad = ls.lightmapPadding;
            s.Add(pad < 2 ? Level.Warn : pad <= 4 ? Level.Good : Level.Info, "Lightmap Padding", pad + " (2–4)",
                (pad < 2 ? "Too small: seams and light bleeding between objects.\n\n" : pad > 4 ? "More than needed: wastes lightmap space.\n\n" : "") +
                "Space between objects in the lightmap; more helps with bright or emissive surfaces. (Unity guide ch. 10)" + k_Wiki);
            int size = ls.lightmapMaxSize;
            s.Add(size == 1024 || size == 2048 ? Level.Good : Level.Info, "Max Lightmap Size", size + " (1024–2048)",
                (size >= 4096 ? "For large, detailed scenes: more memory per lightmap.\n\n" : size < 1024 ? "Small: many lightmaps, large objects may look blurry.\n\n" : "") +
                "Resolution of each lightmap texture: larger = fewer maps but more memory each. Raise it if large objects (terrain, floors) look blurry. (Unity guide ch. 11)" + k_Wiki);

            // Ambient occlusion
            if (ls.ao)
            {
                bool strong = ls.aoExponentIndirect > 2f || ls.aoExponentDirect > 1f;
                s.Add(strong ? Level.Warn : Level.Good, "Ambient Occlusion", $"On · indirect {ls.aoExponentIndirect:0.#} · direct {ls.aoExponentDirect:0.#} · {ls.aoMaxDistance:0.#} m",
                    (strong ? "Strong: AO is easily overdone, corners become dirty and dark. " : "") + "Adds depth to corners in the lightmap. Factor = intensity, Max Distance = range of the darkening." + k_Wiki);
            }
            else
                s.Add(Level.Off, "Ambient Occlusion", "Off", "Baked AO adds depth to corners for free at runtime; it can be overdone easily." + k_Wiki);

            // Compression
            string comp = ls.lightmapCompression.ToString();
            s.Add(comp == "LowQuality" ? Level.Warn : comp == "None" ? Level.Info : Level.Good, "Compression", Nice(comp),
                (comp == "LowQuality" ? "Low quality causes banding and blocky lightmaps: use Normal or High Quality.\n\n" : comp == "None" ? "Off: more memory.\n\n" : "") +
                "Compression saves memory and is usually safe to leave on; if you see banding, use High Quality or None. (Unity guide ch. 19)" + k_Wiki);
        }
        else
            s.Add(Level.Off, "Baked GI", "Off · bake settings not used", "The lightmapping recommendations apply when Baked Global Illumination is on." + k_Wiki);

        // Rendering path and MSAA (URP)
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            var so = new SerializedObject(urp);
            var list = so.FindProperty("m_RendererDataList");
            int index = so.FindProperty("m_DefaultRendererIndex").intValue;
            var data = list != null && index < list.arraySize ? list.GetArrayElementAtIndex(index).objectReferenceValue as UniversalRendererData : null;
            if (data != null)
            {
                string path = data.renderingMode.ToString();
                bool deferred = path.StartsWith("Deferred");
                s.Add(deferred ? Level.Warn : Level.Good, "Rendering Path", path.Replace("Plus", "+") + " (Forward+)",
                    (deferred ? "Deferred is not VR friendly: no MSAA and high memory. Use Forward+ for PCVR or Forward for mobile VR. " : path == "Forward" ? "Forward: few lights, low cost, best for mobile VR. " : "Forward+: many lights, good for PCVR and indoor scenes; still bake lights where you can. ") + "Set it in the URP Renderer asset." + k_Wiki, data);
            }
            int msaa = urp.msaaSampleCount;
            s.Add(msaa >= 4 ? Level.Good : msaa == 2 ? Level.Info : Level.Warn, "MSAA", (msaa <= 1 ? "Off" : msaa + "x") + " (4x)",
                (msaa <= 1 ? "Turn on Anti Aliasing (MSAA) in the URP asset, 4x is a good choice: jagged edges are very visible in the headset. " : msaa == 2 ? "2x: 4x gives cleaner edges in VR. " : "") + "MSAA is important in a headset." + k_Wiki, urp);
        }

        // Many realtime lights: bake them
        int realtime = lights.Count(l => l.lightmapBakeType == LightmapBakeType.Realtime && l.type != LightType.Directional);
        if (realtime > 8)
            s.Add(Level.Info, "Realtime lights", realtime + " (8 or fewer, sun not counted)",
                "Many realtime lights are costly. Bake the ones that never move or change." + k_Wiki);
        // The recommended value in brackets is only useful when the setting differs from it;
        // any setting outside the recommendation is orange (check), never just blue (info).
        foreach (var r in s.rows)
        {
            if (r.level == Level.Good) r.value = System.Text.RegularExpressions.Regex.Replace(r.value, @"\s*\([^()]*\)$", "");
            else if (r.level == Level.Info) r.level = Level.Warn;
        }
        return s;
    }

    // 1. Lighting Settings asset (Lighting window > Scene tab)
    Section SettingsSection(bool hasSettings, LightingSettings ls, Light[] bakedLights, MeshRenderer[] contributors)
    {
        var s = new Section { title = "Lighting settings" };
        if (!hasSettings)
        {
            s.Add(Level.Bad, "Lighting Settings", "None",
                "Window > Rendering > Lighting > Scene: click New Lighting Settings. Without an asset Unity bakes with hidden defaults. (Unity guide ch. 1)");
            return s;
        }

        s.Add(Level.Good, "Lighting Settings", ls.name, "The Lighting Settings asset used by this scene.", ls);

        bool needsBake = bakedLights.Length > 0 || contributors.Length > 0;
        if (!ls.bakedGI)
        {
            s.Add(needsBake && bakedLights.Length > 0 ? Level.Warn : Level.Off, "Baked GI", "Off",
                bakedLights.Length > 0
                    ? "Some lights are Baked or Mixed, but Baked Global Illumination is off, so they bake nothing. Turn it on in the Lighting window. (Unity guide ch. 1)"
                    : "Only realtime lighting. Turn on Baked Global Illumination for soft indirect light (bounce) on static objects. (Unity guide ch. 1)");
            return s;
        }

        s.Add(Level.Good, "Baked GI", "On");
        if (ls.realtimeGI)
            s.Add(Level.Warn, "Realtime GI", "On",
                "Realtime GI together with Baked GI makes bakes much longer and costs performance at runtime. Turn it off unless you need it. (Unity guide ch. 24)");
        string mapper = ls.lightmapper.ToString();
        bool gpu = mapper.EndsWith("GPU");
        var mapperRow = s.Add(gpu ? Level.Good : Level.Warn, "Lightmapper", mapper.Replace("Progressive", "Progressive ").Replace("UnityCompute", "Unity Compute "),
            (gpu ? "GPU bakes much faster. " : "CPU bakes are much slower: switch to a GPU lightmapper in the Lighting window (Scene tab). ") +
            "If a bake fails or looks wrong, try the other one and update the graphics driver. (Unity guide ch. 1)");
        mapperRow.button = "Select";
        mapperRow.action = () => OpenLightingTab("Scene");


#pragma warning disable 618 // Auto Generate is marked obsolete in Unity 6.3 but still shown in the Lighting window
        if (ls.autoGenerate)
            s.Add(Level.Warn, "Auto Generate", "On",
                "Untick Auto Generate in the Lighting window and bake with Generate Lighting. Auto baking re-bakes after every change and can give unexpected environment lighting. (Unity guide ch. 8)");
#pragma warning restore 618

        if (ls.indirectScale <= 0f)
            s.Add(Level.Bad, "Indirect Intensity", "0", "Indirect light and emissive surfaces bake black. Set Indirect Intensity to 1. (Unity guide ch. 1, 3)");
        else if (ls.indirectScale > 1f)
            s.Add(Level.Warn, "Indirect Intensity", ls.indirectScale.ToString("0.##"),
                "Values above 1 are not physically correct. Prefer 1 and adjust the lights instead. (Unity guide ch. 1)");

        bool nonDirectional = ls.directionalityMode.ToString() == "NonDirectional";
        s.Add(nonDirectional ? Level.Warn : Level.Good, "Directional Mode", nonDirectional ? "Non-Directional" : "Directional",
            nonDirectional
                ? "Normal maps look flat on lightmapped surfaces. Set Directional Mode to Directional. (Unity guide ch. 4)"
                : "Directional lightmaps keep some normal-map detail. For full specular response use Mixed lights. (Unity guide ch. 4, 5)");

        bool filtered = ls.filteringMode.ToString() != "None";
        string denoise = ls.denoiserTypeIndirect.ToString().Replace("OpenImage", "OIDN");
        if (!filtered)
            s.Add(ls.indirectSampleCount < 1024 ? Level.Warn : Level.Info, "Filtering", "None",
                "Fine for debugging, but with few samples the result will be noisy. Use Auto, or Advanced with a denoiser (OIDN works everywhere). (Unity guide ch. 13)");
        else
            s.Add(Level.Good, "Filtering", Nice(ls.filteringMode.ToString()) + (ls.filteringMode.ToString() == "Advanced" ? " · " + denoise : ""),
                "Too much Gaussian filtering causes leaks and blur; prefer more samples and a denoiser. (Unity guide ch. 16, 17, 18)");

        bool solidSky = RenderSettings.ambientMode != AmbientMode.Skybox || RenderSettings.skybox == null;
        if (ls.environmentImportanceSampling && solidSky)
            s.Add(Level.Warn, "Importance Sampling", "On",
                "With a colour or gradient environment, importance sampling adds noise. Turn it off. (Unity guide ch. 14)");
        return s;
    }

    // 2. Is the scene baked, and does it match the lights?
    Section BakeSection(bool bakedGI, bool baked, Light[] bakedLights, MeshRenderer[] contributors)
    {
        var s = new Section { title = "Bake" };
        if (Lightmapping.isRunning)
        {
            s.Add(Level.Info, "Status", "Baking…");
            return s;
        }

        int maps = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;
        if (!baked)
        {
            if (bakedGI && (bakedLights.Length > 0 || contributors.Length > 0))
                s.Add(Level.Warn, "Status", "Not baked",
                    "Lighting > Generate Lighting. Until then Baked lights do nothing and static objects get no bounce light. (Unity guide ch. 1)");
            else
                s.Add(Level.Off, "Status", "No baked lighting");
        }
        else
        {
            s.Add(Level.Good, "Status", maps > 0 ? "Baked · " + Plural(maps, "lightmap") : "Baked · probes and sky only", "Baked data: " + Lightmapping.lightingDataAsset.name,
                Lightmapping.lightingDataAsset);
            if (maps > 0) AddTexels(s, maps);
            if (bakedLights.Length == 0 && maps > 0)
                s.Add(Level.Warn, "Lights", "No Baked or Mixed light now",
                    "The scene has baked data, but every light is Realtime now. If you changed a light's mode (e.g. the sun for the Sun Controller), the old lightmaps still contain that light. Re-bake, or use Clear Baked Data.");
            if (!bakedGI && maps > 0)
                s.Add(Level.Warn, "Baked GI", "Off, but old lightmaps remain",
                    "Baked data from an earlier bake is still used. Re-bake or use Clear Baked Data in the Lighting window.");
        }

        if (UnityEngine.SceneManagement.SceneManager.sceneCount > 1)
            s.Add(Level.Info, "Active scene", UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                "With several scenes open, lighting settings come from the active scene. Make the lighting scene active before baking. (Unity guide ch. 2)");
        return s;
    }

    // 3. Environment (sky / ambient / reflections)
    Section EnvironmentSection(bool hasSettings, LightingSettings ls, MeshRenderer[] renderers)
    {
        var s = new Section { title = "Environment" };
        var mode = RenderSettings.ambientMode;
        string source = mode == AmbientMode.Skybox ? "Skybox" : mode == AmbientMode.Trilight ? "Gradient" : "Colour";

        if (mode == AmbientMode.Skybox && RenderSettings.skybox == null)
            s.Add(Level.Warn, "Environment", "Skybox source, but no skybox",
                "Assign a skybox material or switch the source to Colour or Gradient. (Unity guide ch. 8)");
        else
            s.Add(Level.Info, "Environment", source + (mode == AmbientMode.Skybox ? " · " + RenderSettings.skybox.name : ""),
                "If shadows look too blue or coloured, the sky adds ambient light. Lower Intensity Multiplier, or use a darker Colour source. (Unity guide ch. 8)",
                mode == AmbientMode.Skybox ? RenderSettings.skybox : null);

        if (RenderSettings.ambientIntensity <= 0f && mode == AmbientMode.Skybox)
            s.Add(Level.Info, "Intensity Multiplier", "0", "No ambient light from the sky.");

        // Reflection Bounces: 1 is enough for VR; each extra bounce renders the reflection probes again.
        int rb = RenderSettings.reflectionBounces;
        bool hasMetal = renderers.Any(r => r.sharedMaterials.Any(IsMetallic));
        var bounceRow = s.Add(rb <= 1 ? Level.Good : rb == 2 ? Level.Warn : Level.Bad, "Reflection Bounces", rb <= 1 ? rb.ToString() : rb + " (1)",
            (rb <= 1 ? "1 bounce: reflections show the scene, but a reflective object seen inside another one's reflection looks black. That is fine in most VR scenes."
                     : "Each extra bounce renders the reflection probes again: longer probe bakes and more memory. Set it back to 1 under Environment Reflections" +
                       (rb == 2 ? ", unless metal objects really need to show each other's reflections." : ".")) +
            (hasMetal && rb <= 1 ? " This scene has metallic materials: if two of them face each other and look black, try 2." : "") + " (Unity guide ch. 2)");
        bounceRow.button = "Select";
        bounceRow.action = () => OpenLightingTab("Environment");

        // Screen Space Ambient Occlusion (URP renderer feature): costly in VR, flag it so it can be turned off later.
        var urp = GraphicsSettings.currentRenderPipeline;
        if (urp != null)
        {
            var list = new SerializedObject(urp).FindProperty("m_RendererDataList");
            for (int i = 0; list != null && i < list.arraySize; i++)
            {
                var rd = list.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableRendererData;
                if (rd == null) continue;
                foreach (var f in rd.rendererFeatures)
                {
                    if (f == null || !f.isActive || f.GetType().Name != "ScreenSpaceAmbientOcclusion") continue;
                    var settings = new SerializedObject(f).FindProperty("m_Settings.Downsample");
                    bool down = settings != null && settings.boolValue;
                    s.Add(Level.Warn, "SSAO", "On in " + rd.name + (down ? " · downsampled" : ""),
                        "Screen Space Ambient Occlusion darkens corners in realtime, but it is rendered for both eyes and costs GPU time in VR. " +
                        (down ? "" : "Tick Downsample to roughly halve its cost. ") +
                        "If the frame rate drops, select the renderer and untick the Screen Space Ambient Occlusion feature. With baked lighting, baked Ambient Occlusion in the Lighting window is free at runtime.", rd);
                }
            }
        }
        return s;
    }

    // 4. Lights
    Section LightsSection(bool hasSettings, LightingSettings ls, Light[] lights, Light[] bakedLights)
    {
        var s = new Section { title = "Lights" };
        int rt = lights.Count(l => l.lightmapBakeType == LightmapBakeType.Realtime);
        int mixed = lights.Count(l => l.lightmapBakeType == LightmapBakeType.Mixed);
        int bk = lights.Count(l => l.lightmapBakeType == LightmapBakeType.Baked);
        // One line per mode, each selecting its own lights.
        const string modesTip = "Baked: cheapest, no realtime specular. Mixed: baked bounce + realtime light. Realtime: fully dynamic, no bounce unless baked separately. (Unity guide ch. 5, 7)";
        s.Add(Level.Info, "Modes", rt + " realtime", modesTip, GameObjects(lights.Where(l => l.lightmapBakeType == LightmapBakeType.Realtime).ToArray()));
        s.Add(Level.Info, "", mixed + " mixed", modesTip, GameObjects(lights.Where(l => l.lightmapBakeType == LightmapBakeType.Mixed).ToArray()));
        s.Add(Level.Info, "", bk + " baked", modesTip, GameObjects(lights.Where(l => l.lightmapBakeType == LightmapBakeType.Baked).ToArray()));

        // Light that contributes nothing to the bake
        var noBake = bakedLights.Where(l => l.intensity <= 0f || l.color.maxColorComponent <= 0.01f).ToArray();
        if (noBake.Length > 0)
            s.Add(Level.Bad, "No light", Plural(noBake.Length, "light") + " with 0 intensity or black colour",
                "Baked or Mixed lights with no intensity bake nothing. (Unity guide ch. 1)", GameObjects(noBake));

        var noBounce = bakedLights.Where(l => l.bounceIntensity <= 0f).ToArray();
        if (noBounce.Length > 0)
            s.Add(Level.Warn, "Indirect Multiplier", Plural(noBounce.Length, "light") + " at 0",
                "These lights give no bounce light. Set Indirect Multiplier to 1. (Unity guide ch. 1)", GameObjects(noBounce));

        var overBounce = bakedLights.Where(l => l.bounceIntensity > 1f).ToArray();
        if (overBounce.Length > 0)
            s.Add(Level.Warn, "Indirect Multiplier", Plural(overBounce.Length, "light") + " above 1",
                "Values above 1 are not physically correct. (Unity guide ch. 1)", GameObjects(overBounce));

        // Light placed inside geometry
        var inside = lights.Where(l => l.type != LightType.Directional && InsideGeometry(l)).ToArray();
        if (inside.Length > 0)
            s.Add(Level.Warn, "Inside geometry", Plural(inside.Length, "light"),
                "These lights sit inside a collider (e.g. inside a lamp model). Their light is blocked and can create fireflies. Move them slightly out of the mesh, or exclude the lamp from the bake. (Unity guide ch. 1, 14)",
                GameObjects(inside));

        // Hard stair-stepped baked shadows
        var hard = lights.Where(l => l.lightmapBakeType == LightmapBakeType.Baked && l.shadows != LightShadows.None &&
                                     (l.type == LightType.Directional ? l.shadowAngle <= 0f : l.shadowRadius <= 0f)).ToArray();
        if (hard.Length > 0)
            s.Add(Level.Info, "Baked shadow softness", Plural(hard.Length, "light") + " with hard shadows",
                "Hard baked shadows show stair steps at low resolution. Raise Baked Shadow Angle (directional, e.g. 0.5) or Radius, then raise Direct Samples. (Unity guide ch. 12)",
                GameObjects(hard));

        if (hasSettings && ls.bakedGI && ls.lightmapper.ToString() == "ProgressiveCPU" && bakedLights.Length > 8)
            s.Add(Level.Info, "Many baked lights", Plural(bakedLights.Length, "light") + " · CPU lightmapper",
                "With the CPU lightmapper, many or far-apart baked lights slow the bake. Group them, use fewer, or switch to Progressive GPU. (Unity guide ch. 25)");

        if (hasSettings && ls.bakedGI)
        {
            string mode = ls.mixedBakeMode.ToString();
            var mixedLights = lights.Where(l => l.lightmapBakeType == LightmapBakeType.Mixed).ToArray();
            if (mode == "Shadowmask")
            {
                var crowded = mixedLights.Where(l => mixedLights.Count(o => Overlap(l, o)) >= 4).ToArray();
                if (crowded.Length > 0)
                    s.Add(Level.Warn, "Mixed overlap", Plural(crowded.Length, "light") + " overlap 4 or more others",
                        "Shadowmask allows only 4 overlapping Mixed lights; extra ones fall back to Baked. Check with the Light Overlap Scene view mode, reduce Range, or make some Baked. (Unity guide ch. 7)",
                        GameObjects(crowded));
            }
            else if (mode == "Subtractive" && mixedLights.Any(l => l.type != LightType.Directional))
                s.Add(Level.Info, "Subtractive", "Only the directional light casts realtime shadows",
                    "In Subtractive mode, Mixed point and spot lights behave like Baked lights for shadows. (Unity guide ch. 7)");

            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null && mixedLights.Length > 0 && !urp.supportsMixedLighting)
                s.Add(Level.Bad, "URP Mixed Lighting", "Off in " + urp.name,
                    "Mixed lights need Mixed Lighting ticked in the URP asset (Lighting section). (Unity guide ch. 1)", urp);
        }
        foreach (var r in s.rows.Skip(1)) r.spaceBefore += 2;   // 2 pt between the lines
        return s;
    }

    // 5. Static objects that are lightmapped
    Section ObjectsSection(bool bakedGI, MeshRenderer[] contributors, MeshRenderer[] lightmapped)
    {
        var s = new Section { title = "Static objects (GI)" };
        int byProbes = contributors.Length - lightmapped.Length;
        if (contributors.Length == 0)
        {
            s.Add(bakedGI ? Level.Warn : Level.Off, "Static", "No objects",
                "Nothing will be baked. Tick Static (Contribute Global Illumination and Reflection Probe Static) on walls, floors and other non-moving objects. (Unity guide ch. 1)");
            return s;
        }
        const string staticTip = "Static = Contribute GI and Reflection Probe Static ticked. Lightmaps for large static surfaces; Light Probes for small props save lightmap space. (Unity guide ch. 1)";
        s.Add(Level.Info, "Static", lightmapped.Length + " lightmapped", staticTip, GameObjects(lightmapped));
        s.Add(Level.Info, "", byProbes + " by light probes", staticTip, GameObjects(contributors.Where(r => r.receiveGI == ReceiveGI.LightProbes).ToArray()));

        // Static for lighting needs both flags: Contribute GI alone is baked but missing from reflection probes.
        var noReflection = contributors.Where(r => (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ReflectionProbeStatic) == 0).ToArray();
        if (noReflection.Length > 0)
            s.Add(Level.Warn, "Partly static", Plural(noReflection.Length, "object") + " without Reflection Probe Static",
                "These objects have Contribute GI but not Reflection Probe Static: they are baked into lightmaps but missing from baked reflections. Tick Static (top right of the Inspector), or tick Reflection Probe Static in its dropdown, then Generate Lighting.",
                GameObjects(noReflection));

        // No second UV set
        var noUV = lightmapped.Where(r => !HasLightmapUVs(r)).ToArray();
        if (noUV.Length > 0)
            s.Add(Level.Warn, "No lightmap UVs", Plural(noUV.Length, "object"),
                "These meshes have no second UV channel, so Unity bakes with their texture UVs, which usually overlap: blotchy or garbled lightmaps. Model: tick Generate Lightmap UVs in the import settings. ProBuilder: Lightmap UVs > Generate. Custom UVs go in UV1. (Unity guide ch. 9)",
                GameObjects(noUV));

        // Small objects in lightmaps
        var small = lightmapped.Where(r => r.bounds.size.magnitude < 0.3f).ToArray();
        if (small.Length > 0)
            s.Add(Level.Info, "Small in lightmaps", Plural(small.Length, "object") + " under 30 cm",
                "Set Receive Global Illumination to Light Probes on small props: they still contribute bounce light but use no lightmap space. (Unity guide ch. 1)",
                GameObjects(small));

        var zero = lightmapped.Where(r => r.scaleInLightmap <= 0f).ToArray();
        if (zero.Length > 0)
            s.Add(Level.Warn, "Scale In Lightmap", Plural(zero.Length, "object") + " at 0",
                "These objects get no lightmap space and render dark. Use 1, or switch them to Light Probes. (Unity guide ch. 11)", GameObjects(zero));

        // Stretched texels
        var stretched = lightmapped.Where(r => NonUniform(r.transform.lossyScale) > 4f).ToArray();
        if (stretched.Length > 0)
            s.Add(Level.Info, "Stretched", Plural(stretched.Length, "object") + " with very non-uniform scale",
                "Stretched objects get stretched texels (blurry in one direction). Prefer modelling to size, or raise Scale In Lightmap. (Unity guide ch. 11)",
                GameObjects(stretched));

        // Far from the origin
        var far = contributors.Where(r => r.bounds.center.magnitude > 2000f).ToArray();
        if (far.Length > 0)
            s.Add(Level.Warn, "Far from origin", Plural(far.Length, "object") + " beyond 2 km",
                "Precision errors cause black or invalid texels far from the origin. Move the scene closer to 0,0,0. (Unity guide ch. 15)", GameObjects(far));

        // Thin one-sided meshes
        var thin = lightmapped.Where(r => IsThin(r) && r.sharedMaterials.Any(m => m != null && IsSingleSided(m) && !m.doubleSidedGI)).ToArray();
        if (thin.Length > 0)
            s.Add(Level.Info, "One-sided thin meshes", Plural(thin.Length, "object"),
                "Planes, curtains and leaves seen from behind give invalid (black) texels. Set Render Face to Both on the material, or give walls thickness. Don't do it everywhere: it darkens intersections. (Unity guide ch. 15, 18)",
                GameObjects(thin));

        // Very dark albedo
        var dark = contributors.Where(r => r.sharedMaterials.Any(IsVeryDark)).ToArray();
        if (dark.Length > 0)
            s.Add(Level.Info, "Very dark materials", Plural(dark.Length, "object"),
                "Albedo darker than about RGB 50 (coal) absorbs almost all bounce light. Keep base colours physically plausible. (Unity guide ch. 2)",
                GameObjects(dark));

        // Emissive materials
        var emissive = contributors.SelectMany(r => r.sharedMaterials.Where(m => m != null && m.IsKeywordEnabled("_EMISSION")).Select(m => new { r, m })).ToArray();
        var notBaked = emissive.Where(e => (e.m.globalIlluminationFlags & MaterialGlobalIlluminationFlags.BakedEmissive) == 0).Select(e => e.r).Distinct().ToArray();
        if (notBaked.Length > 0)
            s.Add(Level.Info, "Emission not baked", Plural(notBaked.Length, "object"),
                "These emissive materials glow but don't light their surroundings. Set Global Illumination to Baked on the material if they should. (Unity guide ch. 3)",
                GameObjects(notBaked));
        var tinyEmit = emissive.Where(e => (e.m.globalIlluminationFlags & MaterialGlobalIlluminationFlags.BakedEmissive) != 0 && e.r.bounds.size.magnitude < 0.2f)
            .Select(e => e.r).Distinct().ToArray();
        if (tinyEmit.Length > 0)
            s.Add(Level.Warn, "Small baked emitters", Plural(tinyEmit.Length, "object"),
                "Small, bright baked emitters cause fireflies. Set their material's Global Illumination to None, or use a light instead. (Unity guide ch. 14)",
                GameObjects(tinyEmit));

        // Lower LODs in lightmaps
        var lodLightmapped = new List<Renderer>();
        foreach (var g in FindAll<LODGroup>())
        {
            var lods = g.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (var r in lods[i].renderers)
                    if (r is MeshRenderer mr && mr.enabled && ContributesGI(mr.gameObject) && mr.receiveGI == ReceiveGI.Lightmaps) lodLightmapped.Add(mr);
        }
        if (lodLightmapped.Count > 0)
            s.Add(Level.Info, "Lower LODs lightmapped", Plural(lodLightmapped.Count, "renderer"),
                "Lightmap only LOD0 and set the lower LODs to Receive GI: Light Probes. The switch is rarely visible and the bake is faster. (Unity guide ch. 25)",
                GameObjects(lodLightmapped));

        // Custom shaders
        var custom = contributors.Where(r => r.sharedMaterials.Any(m => m != null && m.shader != null && IsCustomShader(m.shader))).ToArray();
        if (custom.Length > 0)
            s.Add(Level.Info, "Custom shaders", Plural(custom.Length, "object"),
                "If these objects stay unlit after baking, test with URP/Lit: the custom shader may not support lightmaps (LIGHTMAP_ON). (Unity guide ch. 1)",
                GameObjects(custom));
        foreach (var r in s.rows.Skip(1)) r.spaceBefore += 2;   // 2 pt between the lines
        return s;
    }

    // 6. Light probes and reflection probes
    Section ProbesSection(LightingSettings ls, MeshRenderer[] renderers, MeshRenderer[] contributors, Renderer[] dynamicRenderers)
    {
        var s = new Section { title = "Probes" };
        var groups = FindAll<LightProbeGroup>().Where(g => g.enabled).ToArray();
        int probeCount = groups.Sum(g => g.probePositions != null ? g.probePositions.Length : 0);
        var apvType = Type.GetType("UnityEngine.Rendering.ProbeVolume, Unity.RenderPipelines.Core.Runtime");
        var apvs = apvType != null ? Object.FindObjectsByType(apvType, FindObjectsInactive.Exclude, FindObjectsSortMode.None) : new Object[0];
        bool hasProbes = groups.Length > 0 || apvs.Length > 0;

        int needProbes = dynamicRenderers.Length + contributors.Count(r => r.receiveGI == ReceiveGI.LightProbes);
        if (hasProbes)
            s.Add(Level.Good, "Light probes", apvs.Length > 0 ? Plural(apvs.Length, "probe volume") : Plural(probeCount, "probe") + " in " + Plural(groups.Length, "group"),
                "Place probes densely where light changes (doorways, shadows) and where the player and moving objects go. (Unity guide ch. 2)",
                groups.Length > 0 ? GameObjects(groups) : apvs.Select(a => (Object)((Component)a).gameObject).ToArray());
        // No light probes: no longer reported (not every scene needs a Light Probe Group).

        var probesOff = dynamicRenderers.Where(r => r.lightProbeUsage == LightProbeUsage.Off && r.gameObject.layer != LayerMask.NameToLayer("UI")).ToArray();
        if (hasProbes && probesOff.Length > 0)
            s.Add(Level.Info, "Probes off", Plural(probesOff.Length, "moving object"),
                "Light Probes is Off on these renderers, so they ignore baked light. Set it to Blend Probes. (Unity guide ch. 2)", GameObjects(probesOff));

        if (groups.Length > 0)
        {
            var noDering = groups.Where(g => !g.dering).ToArray();
            if (noDering.Length > 0)
                s.Add(Level.Info, "Remove Ringing", "Off on " + Plural(noDering.Length, "group"),
                    "If probe-lit objects show odd dark or bright patches near strong lights, tick Remove Ringing (it blurs probes slightly). Leave it off if you see no ringing. (Unity guide ch. 20)",
                    GameObjects(noDering));

            float spacing = ProbeSpacing(groups);
            if (spacing > 2.5f)
                s.Add(Level.Info, "Probe spacing", "About " + spacing.ToString("0.#") + " m",
                    "Sparse probes let light leak: an object near a bright probe looks too bright. Add probes where light changes and two rows on each side of walls; Anchor Override on a renderer picks where it samples. (Unity guide ch. 21)",
                    GameObjects(groups));

            var scenes = groups.Select(g => g.gameObject.scene).Distinct().Count();
            if (scenes > 1)
                s.Add(Level.Info, "Probes in several scenes", scenes + " loaded scenes",
                    "When scenes with probes are loaded or unloaded at runtime, call LightProbes.Tetrahedralize(), or probe-lit objects use the wrong probes. (Unity guide ch. 23)");
        }

        if (ls != null && ls.bakedGI && hasProbes)
        {
            var prop = typeof(LightingSettings).GetProperty("lightProbeSampleCountMultiplier");
            if (prop != null)
            {
                float mult = Convert.ToSingle(prop.GetValue(ls, null));
                s.Add(mult <= 1f ? Level.Info : Level.Good, "Probe Sample Multiplier", mult.ToString("0.#"),
                    "If probe-lit objects flicker as they move, raise Light Probe Sample Multiplier in the Lighting window (the guide goes from 1 to 32). If it is missing, untick Use legacy Light Probe sample counts in Project Settings > Graphics. (Unity guide ch. 22)");
            }
        }

        var refl = FindAll<ReflectionProbe>().Where(p => p.enabled).ToArray();
        var metal = renderers.Where(r => r.sharedMaterials.Any(IsMetallic)).ToArray();
        if (refl.Length == 0)
        {
            if (metal.Length > 0)
                s.Add(Level.Warn, "Reflection probes", "None",
                    $"{Plural(metal.Length, "metallic object")} reflect only the sky and look wrong indoors. Add Reflection Probes around them and bake. (Unity guide ch. 2)",
                    GameObjects(metal));
            else
                s.Add(Level.Off, "Reflection probes", "None");
        }
        else
        {
            s.Add(Level.Good, "Reflection probes", Plural(refl.Length, "probe"), null, GameObjects(refl));
            var unbaked = refl.Where(p => p.mode == ReflectionProbeMode.Baked && p.bakedTexture == null).ToArray();
            if (unbaked.Length > 0)
                s.Add(Level.Warn, "Not baked", Plural(unbaked.Length, "reflection probe"),
                    "Baked reflection probes show nothing until you Generate Lighting. (Unity guide ch. 2)", GameObjects(unbaked));
        }
        return s;
    }

    // ------------------------------------------------------------- helpers

    static Object[] GameObjects<T>(IEnumerable<T> comps) where T : Component =>
        comps.Where(c => c != null).Select(c => (Object)c.gameObject).Distinct().ToArray();

    static string Nice(string enumName) => ObjectNames.NicifyVariableName(enumName);

    // Average distance from each probe to its nearest neighbour (sampled for big groups).
    static float ProbeSpacing(LightProbeGroup[] groups)
    {
        var pts = groups.SelectMany(g => g.probePositions.Select(pp => g.transform.TransformPoint(pp))).ToArray();
        if (pts.Length < 2) return 0f;
        int step = Mathf.Max(1, pts.Length / 300);
        float sum = 0f; int n = 0;
        for (int i = 0; i < pts.Length; i += step)
        {
            float best = float.MaxValue;
            for (int j = 0; j < pts.Length; j++) if (j != i) best = Mathf.Min(best, (pts[i] - pts[j]).sqrMagnitude);
            sum += Mathf.Sqrt(best); n++;
        }
        return sum / n;
    }

    // Occupied texels of the baked lightmaps (exact when Unity exposes it, otherwise the atlas size).
    static void AddTexels(Section s, int maps)
    {
        long texels = 0; bool exact = false;
        var method = typeof(Lightmapping).GetMethod("GetLightmapConvergence", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        try
        {
            if (method != null)
            {
                for (int i = 0; i < maps; i++)
                {
                    var conv = method.Invoke(null, new object[] { i });
                    var field = conv.GetType().GetField("occupiedTexelCount");
                    if (field == null) { texels = 0; break; }
                    texels += Convert.ToInt64(field.GetValue(conv));
                }
                exact = texels > 0;
            }
        }
        catch (Exception) { texels = 0; }
        if (!exact)
        {
            texels = 0;
            foreach (var lm in LightmapSettings.lightmaps)
                if (lm.lightmapColor != null) texels += (long)lm.lightmapColor.width * lm.lightmapColor.height;
        }
        float m = texels / 1000000f;
        s.Add(m >= 8f ? Level.Warn : m > 1f ? Level.Info : Level.Good, exact ? "Occupied texels" : "Lightmap texels", m.ToString("0.##") + " million",
            "About 1 million bakes quickly; 8 million or more makes every bake slow. Lower the resolution, light small props with probes and don't bake hidden faces. (Unity guide ch. 24, 25)");
    }

    static bool HasLightmapUVs(MeshRenderer r)
    {
        var mf = r.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return true; // nothing to check
        if (mf.sharedMesh.HasVertexAttribute(VertexAttribute.TexCoord1)) return true;
        // Built-in Plane and Quad have clean texture UVs, which Unity uses for the lightmap.
        if (AssetDatabase.GetAssetPath(mf.sharedMesh) == "Library/unity default resources" &&
            (mf.sharedMesh.name == "Plane" || mf.sharedMesh.name == "Quad")) return true;
        // An imported model with "Generate Lightmap UVs" gets them at import.
        var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(mf.sharedMesh)) as ModelImporter;
        return importer != null && importer.generateSecondaryUV;
    }

    static float NonUniform(Vector3 s)
    {
        s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        float min = Mathf.Min(s.x, Mathf.Min(s.y, s.z));
        float max = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
        return min <= 0.0001f ? 0f : max / min;
    }

    static bool IsThin(MeshRenderer r)
    {
        var mf = r.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return false;
        var size = mf.sharedMesh.bounds.size;
        float min = Mathf.Min(size.x, Mathf.Min(size.y, size.z));
        float max = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        if (max <= 0f || min / max >= 0.001f) return false;
        // Floors and ceilings (thin axis vertical) are seen from one side only: not a problem.
        Vector3 thinAxis = size.x == min ? Vector3.right : size.y == min ? Vector3.up : Vector3.forward;
        return Mathf.Abs(Vector3.Dot(r.transform.TransformDirection(thinAxis).normalized, Vector3.up)) < 0.9f;
    }

    static bool IsSingleSided(Material m) => !m.HasProperty("_Cull") || Mathf.RoundToInt(m.GetFloat("_Cull")) == 2;

    static bool IsMetallic(Material m)
    {
        if (m == null) return false;
        if (m.HasProperty("_MetallicGlossMap") && m.GetTexture("_MetallicGlossMap") != null) return true;
        return m.HasProperty("_Metallic") && m.GetFloat("_Metallic") >= 0.5f;
    }

    static bool IsVeryDark(Material m)
    {
        if (m == null) return false;
        string colorProp = m.HasProperty("_BaseColor") ? "_BaseColor" : m.HasProperty("_Color") ? "_Color" : null;
        if (colorProp == null) return false;
        string texProp = m.HasProperty("_BaseMap") ? "_BaseMap" : m.HasProperty("_MainTex") ? "_MainTex" : null;
        if (texProp != null && m.GetTexture(texProp) != null) return false; // can't judge a texture
        var c = m.GetColor(colorProp);
        return c.a > 0.5f && c.maxColorComponent < 50f / 255f;
    }

    static bool IsCustomShader(Shader sh)
    {
        string n = sh.name;
        return !(n.StartsWith("Universal Render Pipeline/") || n.StartsWith("Shader Graphs/") || n.StartsWith("Hidden/") ||
                 n.StartsWith("Standard") || n.StartsWith("Legacy Shaders/") || n.StartsWith("Nature/") || n.StartsWith("TerrainEngine/"));
    }

    static bool InsideGeometry(Light l)
    {
        var hits = Physics.OverlapSphere(l.transform.position, 0.02f, ~0, QueryTriggerInteraction.Ignore);
        return hits.Any(c => !c.transform.IsChildOf(l.transform) && !(c is CharacterController) &&
                             c.gameObject.isStatic && !(c is TerrainCollider));
    }

    static bool Overlap(Light a, Light b)
    {
        if (a == b) return false;
        if (a.type == LightType.Directional || b.type == LightType.Directional) return true;
        return Vector3.Distance(a.transform.position, b.transform.position) < a.range + b.range;
    }
}
