using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Checks an imported model (FBX, OBJ...) for lightmapping: lightmap UVs, geometry, import settings,
/// its instances in the open scene, and recommends Lighting window settings.
/// Select the model in the Project window or an instance of it in the scene.
/// Hover over a line to see the recommendation. Based on Unity's Lightmapping Troubleshooting Guide.
/// </summary>
public class ModelLightmapCheckWindow : EditorWindow
{
    const string k_GuideUrl = "https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/Troubleshooting";
    const int k_Grid = 512;              // UV rasterisation grid for the overlap test
    const float k_TargetTexels = 2e6f;   // a comfortable lightmap budget for a VR scene

    enum Level { Info, Good, Warn, Bad, Off }

    class Row
    {
        public Level level;
        public string label, value, tip;
        public Object[] targets;
        public string button;
        public Action action;
    }

    class Section
    {
        public string title;
        public readonly List<Row> rows = new List<Row>();

        public Row Add(Level level, string label, string value, string tip = null, params Object[] targets)
        {
            var r = new Row { level = level, label = label, value = value, tip = tip, targets = targets };
            rows.Add(r);
            return r;
        }
    }

    class MeshInfo
    {
        public Mesh mesh;
        public string name;
        public bool hasUV1, usesUV0;
        public float overlap, outside;     // fraction of covered UV area
        public float area;                 // world-space surface area (m²)
        public float openEdges;            // fraction of edges with only one face
        public float size;                 // diagonal of the world bounds (m)
        public bool thin;
        public int triangles;
        public string error;
    }

    GameObject m_Model;
    List<Section> m_Sections;
    Vector2 m_Scroll;
    GUIStyle m_Dot, m_Value, m_Title, m_LegendText;

    [MenuItem("Tools/Material/Lightmap Model Check", false, -999995)]
    static void Open()
    {
        var w = GetWindow<ModelLightmapCheckWindow>("Lightmap Model Check");
        w.minSize = new Vector2(460, 360);
        w.UseSelection();
    }

    void OnSelectionChange()
    {
        var m = ModelFrom(Selection.activeObject);
        if (m != null && m != m_Model)
        {
            m_Model = m;
            Analyse();
            Repaint();
        }
    }

    void UseSelection()
    {
        var m = ModelFrom(Selection.activeObject);
        if (m != null) m_Model = m;
        Analyse();
    }

    /// <summary>The model asset (root GameObject of an FBX/OBJ...) for a selected asset or scene object.</summary>
    static GameObject ModelFrom(Object o)
    {
        if (o == null) return null;
        string path = AssetDatabase.GetAssetPath(o);
        if (string.IsNullOrEmpty(path) && o is GameObject go)
        {
            var src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
            if (src != null) path = AssetDatabase.GetAssetPath(src);
            if (string.IsNullOrEmpty(path))
            {
                // A loose mesh in the scene: use the asset of its mesh.
                var mf = go.GetComponentInChildren<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) path = AssetDatabase.GetAssetPath(mf.sharedMesh);
            }
        }
        if (string.IsNullOrEmpty(path) || !(AssetImporter.GetAtPath(path) is ModelImporter)) return null;
        return AssetDatabase.LoadMainAssetAtPath(path) as GameObject;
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
        m_Dot = new GUIStyle(EditorStyles.label) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
        m_Value = new GUIStyle(EditorStyles.label) { wordWrap = true };
        m_Title = new GUIStyle(VRgardenStyles.Title) { fontSize = 13 };
    }

    void OnGUI()
    {
        InitStyles();
        VRgardenStyles.Banner("Lightmap Model Check", "Is this model ready for baked lighting?");
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("Guide", "Open the VRgarden Troubleshooting page (wiki)"), EditorStyles.miniButton, GUILayout.Width(55)))
                Application.OpenURL(k_GuideUrl);
            if (GUILayout.Button("Refresh", EditorStyles.miniButton, GUILayout.Width(55)))
                Analyse();
        }
        GUILayout.Space(2);

        VRgardenStyles.BeginSection("Model", "Select an FBX in the Project window, or an instance of it in the scene.");
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUI.BeginChangeCheck();
            var picked = EditorGUILayout.ObjectField("Model", m_Model, typeof(GameObject), false) as GameObject;
            if (EditorGUI.EndChangeCheck())
            {
                m_Model = ModelFrom(picked);
                Analyse();
            }
        }

        GUILayout.Space(3);   // the legend (fine, check, problem, info) a little lower
        using (new EditorGUILayout.HorizontalScope())
        {
            Legend(Level.Good, "fine");
            Legend(Level.Warn, "check");
            Legend(Level.Bad, "problem");
            Legend(Level.Info, "info");
            GUILayout.FlexibleSpace();
        }
        VRgardenStyles.EndSection();

        if (m_Model == null)
        {
            EditorGUILayout.HelpBox("Select an FBX in the Project window, or an instance of it in the scene.", MessageType.Info);
            return;
        }
        if (m_Sections == null) Analyse();

        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        foreach (var s in m_Sections)
        {
            if (s.rows.Count == 0) continue;
            if (VRgardenStyles.BeginFoldSection("LightmapCheck.Fold." + s.title, s.title))
                foreach (var r in s.rows.ToArray()) DrawRow(r);
            VRgardenStyles.EndSection();
        }
        EditorGUILayout.Space(8);
        EditorGUILayout.EndScrollView();
    }

    void Legend(Level l, string text)
    {
        var old = m_Dot.normal.textColor;
        m_Dot.normal.textColor = ColorOf(l);
        GUILayout.Label("●", m_Dot, GUILayout.Width(14));
        m_Dot.normal.textColor = old;
        if (m_LegendText == null) m_LegendText = new GUIStyle(EditorStyles.miniLabel) { contentOffset = new Vector2(0, 1) };   // text 1 point lower than its circle
        GUILayout.Label(text, m_LegendText, GUILayout.ExpandWidth(false));
        GUILayout.Space(6);
    }

    void DrawRow(Row r)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            var old = m_Dot.normal.textColor;
            m_Dot.normal.textColor = ColorOf(r.level);
            GUILayout.Label(new GUIContent("●", r.tip), m_Dot, GUILayout.Width(14));
            m_Dot.normal.textColor = old;

            GUILayout.Label(new GUIContent(r.label, r.tip), GUILayout.Width(170));
            GUILayout.Label(new GUIContent(r.value, r.tip), m_Value);

            if (r.action != null)
            {
                if (GUILayout.Button(new GUIContent(r.button, r.tip), EditorStyles.miniButton, GUILayout.Width(50)))
                {
                    r.action();
                    Analyse();
                    GUIUtility.ExitGUI();
                }
            }
            else
            {
                var valid = r.targets == null ? null : r.targets.Where(t => t != null).ToArray();
                if (valid != null && valid.Length > 0)
                {
                    if (GUILayout.Button(new GUIContent("Select", valid.Length > 1 ? $"Select all {valid.Length}" : null),
                            EditorStyles.miniButton, GUILayout.Width(50)))
                    {
                        Selection.objects = valid;
                        EditorGUIUtility.PingObject(valid[0]);
                    }
                }
                else GUILayout.Space(54);
            }
        }
    }

    // ------------------------------------------------------------- analysis

    static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : word.EndsWith("sh") ? "es" : "s")}";

    static string Texels(float t) => t < 1e5f ? $"{t / 1000f:0} thousand" : $"{t / 1e6f:0.##} million";

    void Analyse()
    {
        m_Sections = new List<Section>();
        if (m_Model == null) return;

        string path = AssetDatabase.GetAssetPath(m_Model);
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null) return;

        bool hasSettings = Lightmapping.TryGetLightingSettings(out LightingSettings ls) && ls != null;
        float res = hasSettings ? ls.lightmapResolution : 40f;
        int maxSize = hasSettings ? ls.lightmapMaxSize : 1024;

        // Measure the model as it would appear in the scene (import scale included).
        var meshes = MeasureModel(m_Model);
        float totalArea = meshes.Sum(m => m.area);
        var bounds = WorldBounds(m_Model);

        m_Sections.Add(ModelSection(path, importer, meshes, bounds));
        m_Sections.Add(ImportSection(importer, meshes, res));
        m_Sections.Add(UVSection(importer, meshes));
        m_Sections.Add(GeometrySection(meshes));
        m_Sections.Add(MaterialsSection(meshes));
        m_Sections.Add(SceneSection(path, meshes, res));
        m_Sections.Add(RecommendSection(hasSettings, ls, meshes, totalArea, res, maxSize));
    }

    // 1. What is this model?
    Section ModelSection(string path, ModelImporter importer, List<MeshInfo> meshes, Bounds b)
    {
        var s = new Section { title = "Model" };
        s.Add(Level.Info, "File", System.IO.Path.GetFileName(path), path + "\nSelect: the file in the Project window (import settings).", m_Model);
        s.Add(Level.Info, "Meshes", $"{Plural(meshes.Count, "mesh")} · {meshes.Sum(m => m.triangles):N0} triangles");

        var size = b.size;
        string dims = $"{size.x:0.##} × {size.y:0.##} × {size.z:0.##} m";
        float biggest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        if (biggest < 0.05f)
            s.Add(Level.Warn, "Size", dims,
                "Very small: the file was probably modelled in millimetres or centimetres. Tick Convert Units, or raise Scale Factor in the Model import tab, so 1 unit = 1 metre. Lightmap resolution is per metre.");
        else if (biggest > 1000f)
            s.Add(Level.Warn, "Size", dims,
                "Very large: check the units (Convert Units / Scale Factor in the Model import tab). Lightmap resolution is per metre, so a wrong scale gives huge or tiny lightmaps.");
        else
            s.Add(Level.Good, "Size", dims, "Lightmap resolution is in texels per metre, so the model must have its real size.");
        return s;
    }

    // 2. Import settings that matter for lighting
    Section ImportSection(ModelImporter importer, List<MeshInfo> meshes, float res)
    {
        var s = new Section { title = "Import settings" };
        bool anyNoUV1 = meshes.Any(m => !m.hasUV1);

        if (importer.generateSecondaryUV)
        {
            s.Add(Level.Good, "Generate Lightmap UVs", "On", "Unity unwraps the model for lightmaps when importing. (Unity guide ch. 9)");
            bool calc = importer.secondaryUVMarginMethod == ModelImporterSecondaryUVMarginMethod.Calculate;
            var row = s.Add(calc ? Level.Good : Level.Info, "Margin Method",
                calc ? $"Calculate · min resolution {importer.secondaryUVMinLightmapResolution:0}" : $"Manual · Pack Margin {importer.secondaryUVPackMargin:0.#}",
                calc
                    ? "Unity calculates the space between UV islands for this lightmap resolution. Keep Min Lightmap Resolution at or below the Lighting window's resolution. (Unity guide ch. 10)"
                    : "Set Margin Method to Calculate and Min Lightmap Resolution to the Lighting window's resolution, so islands don't bleed into each other. (Unity guide ch. 10)");
            if (!calc || importer.secondaryUVMinLightmapResolution > res + 0.01f)
            {
                row.level = Level.Warn;
                row.button = "Fix";
                row.action = () =>
                {
                    importer.secondaryUVMarginMethod = ModelImporterSecondaryUVMarginMethod.Calculate;
                    importer.secondaryUVMinLightmapResolution = Mathf.Max(1f, res);
                    importer.SaveAndReimport();
                };
            }
        }
        else if (anyNoUV1)
        {
            bool uv0Clean = meshes.All(m => m.error == null && m.overlap <= 0.02f && m.outside <= 0.01f);
            var row = s.Add(uv0Clean ? Level.Warn : Level.Bad, "Generate Lightmap UVs", "Off · no lightmap UVs in the file",
                uv0Clean
                    ? "Unity bakes with the texture UVs. They don't overlap here, but there is no space between UV islands, so seams can bleed. Fix ticks Generate Lightmap UVs with Margin Method: Calculate. (Unity guide ch. 9, 10)"
                    : "Without lightmap UVs Unity bakes with the texture UVs, which overlap here: blotchy, garbled lightmaps. Fix ticks Generate Lightmap UVs with Margin Method: Calculate. (Unity guide ch. 9)");
            row.button = "Fix";
            row.action = () => EnableLightmapUVs(importer, res);
        }
        else
            s.Add(Level.Info, "Generate Lightmap UVs", "Off · the file has its own lightmap UVs",
                "The model brings its own second UV set from the 3D software. Check the results below; if they overlap, tick Generate Lightmap UVs. (Unity guide ch. 9)");

        // Cameras and lights coming with the file
        var cams = m_Model.GetComponentsInChildren<Camera>(true);
        var lights = m_Model.GetComponentsInChildren<Light>(true);
        if (cams.Length > 0 || lights.Length > 0)
        {
            var row = s.Add(Level.Warn, "Cameras & lights", $"{Plural(cams.Length, "camera")} · {Plural(lights.Length, "light")} in the file",
                "Cameras and lights exported from the 3D software come into the scene with the model: an extra camera can take over the VR view and extra lights change the bake. Fix unticks Import Cameras and Import Lights.");
            row.button = "Fix";
            row.action = () =>
            {
                importer.importCameras = false;
                importer.importLights = false;
                importer.SaveAndReimport();
            };
        }
        else
            s.Add(Level.Good, "Cameras & lights", "None");

        if (importer.importNormals == ModelImporterNormals.None)
            s.Add(Level.Warn, "Normals", "None", "Without normals the lighting is wrong. Set Normals to Import or Calculate.");
        return s;
    }

    // 3. Quality of the UVs used for the lightmap
    Section UVSection(ModelImporter importer, List<MeshInfo> meshes)
    {
        var s = new Section { title = "Lightmap UVs" };
        var failed = meshes.Where(m => m.error != null).ToArray();
        foreach (var f in failed) s.Add(Level.Info, f.name, "Not checked: " + f.error);

        var ok = meshes.Where(m => m.error == null).ToArray();
        if (ok.Length == 0) return s;

        var overlapping = ok.Where(m => m.overlap > 0.02f).ToArray();
        var outside = ok.Where(m => m.outside > 0.01f).ToArray();
        string source = importer.generateSecondaryUV ? "generated by Unity" : ok.Any(m => m.usesUV0) ? "texture UVs (no UV1)" : "UV1 from the file";
        s.Add(Level.Info, "Checked", $"{Plural(ok.Length, "mesh")} · {source}");

        if (overlapping.Length == 0)
            s.Add(Level.Good, "Overlap", "None", "No UV islands overlap, so each surface gets its own lightmap texels. (Unity guide ch. 9)");
        else
        {
            var worst = overlapping.OrderByDescending(m => m.overlap).First();
            s.Add(worst.overlap > 0.1f ? Level.Bad : Level.Warn, "Overlap", $"{Plural(overlapping.Length, "mesh")} · worst {worst.overlap:P0} ({worst.name})",
                "Overlapping lightmap UVs share texels: light and shadow from one face appear on another. Tick Generate Lightmap UVs, or fix UV1 in the 3D software. Check with the UV Overlap Scene view mode. (Unity guide ch. 9)",
                overlapping.Select(m => (Object)m.mesh).ToArray());
        }

        if (outside.Length > 0)
            s.Add(Level.Bad, "Outside 0-1", Plural(outside.Length, "mesh"),
                "Lightmap UVs must stay inside the 0-1 square; parts outside get wrong lighting. Tick Generate Lightmap UVs, or fix UV1. (Unity guide ch. 9)",
                outside.Select(m => (Object)m.mesh).ToArray());
        return s;
    }

    // 4. Geometry that causes lightmap artefacts
    Section GeometrySection(List<MeshInfo> meshes)
    {
        var s = new Section { title = "Geometry" };
        var ok = meshes.Where(m => m.error == null).ToArray();

        var open = ok.Where(m => m.openEdges > 0.05f).ToArray();
        if (open.Length > 0)
            s.Add(Level.Info, "Open meshes", Plural(open.Length, "mesh") + " with holes or open edges",
                "Rays escaping through open faces see back faces and give black (invalid) texels. Close the meshes and weld vertices in the 3D software, or give thin walls thickness. Check with the Texel Validity Scene view mode. (Unity guide ch. 15)",
                open.Select(m => (Object)m.mesh).ToArray());
        else if (ok.Length > 0)
            s.Add(Level.Good, "Open meshes", "None");

        var thin = ok.Where(m => m.thin).ToArray();
        if (thin.Length > 0)
            s.Add(Level.Info, "Flat parts", Plural(thin.Length, "mesh"),
                "Single planes (glass, curtains, leaves) seen from behind give invalid texels. Set their material's Render Face to Both, or give them thickness. (Unity guide ch. 15)",
                thin.Select(m => (Object)m.mesh).ToArray());

        var small = ok.Where(m => m.size < 0.3f).ToArray();
        if (small.Length > 0)
            s.Add(Level.Info, "Small parts", Plural(small.Length, "mesh") + " under 30 cm",
                "Small parts waste lightmap space. In the scene, set their Receive Global Illumination to Light Probes (keep Contribute GI on). (Unity guide ch. 1, 25)",
                small.Select(m => (Object)m.mesh).ToArray());
        return s;
    }

    // 4b. Materials: one line each, with how much light they reflect
    Section MaterialsSection(List<MeshInfo> meshes)
    {
        var s = new Section { title = "Materials" };
        // Materials of the instances in the scene (they may be remapped), otherwise of the model asset.
        var sceneRenderers = SceneRenderers(meshes).Cast<Renderer>().ToArray();
        var renderers = sceneRenderers.Length > 0 ? sceneRenderers : m_Model.GetComponentsInChildren<Renderer>(true);
        var mats = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray();
        bool hasProbe = Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length > 0;

        const string about = "Reflectivity: how much light the surface mirrors when seen straight on (estimated from Metallic and the base colour); " +
            "the rest shows its own colour. Smoothness decides whether reflections are blurred (matte) or sharp (mirror-like).";
        foreach (var m in mats)
        {
            bool metalMap = HasMap(m, "_MetallicGlossMap");
            float metal = m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f;
            float smooth = m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness") : 0f;
            bool half = !metalMap && metal > 0.1f && metal < 0.9f;
            bool dark = IsVeryDark(m);
            bool bareMetal = (metalMap || metal >= 0.9f) && !hasProbe;

            string tip = about;
            if (half) tip = "Half metal: Metallic between 0.1 and 0.9 is rare in real materials. A metallic surface loses its colour and only reflects its surroundings, so in a dim room it looks almost black. Use 0 for wood, paint, plaster, stone, fabric; 1 only for bare metal. (Unity guide ch. 2)\n\n" + tip;
            if (dark) tip = "Very dark colour: darker than about RGB 50 (coal), it absorbs almost all light and bounces nothing. (Unity guide ch. 2)\n\n" + tip;
            if (bareMetal) tip = "Metal without a Reflection Probe reflects only the sky and looks wrong indoors. Add a Reflection Probe and bake. (Unity guide ch. 2)\n\n" + tip;

            string value = metalMap
                ? $"Metallic map · Smoothness ×{smooth:0.##} ({Reflectivity(m, metal, smooth, true)})"
                : $"Metallic {metal:0.##} · Smoothness {smooth:0.##} ({Reflectivity(m, metal, smooth, false)})";
            s.Add(half ? Level.Warn : dark || bareMetal ? Level.Info : Level.Good, m.name, value, tip, m);
        }
        return s;
    }

    /// <summary>Rough share of light mirrored at normal incidence (F0) and how sharp the reflection is.</summary>
    static string Reflectivity(Material m, float metal, float smooth, bool metalMap)
    {
        string look = smooth < 0.2f ? "matte" : smooth < 0.5f ? "satin" : smooth < 0.8f ? "glossy" : "mirror-like";
        if (metalMap) return "varies across the surface, read from the texture";
        string colorProp = m.HasProperty("_BaseColor") ? "_BaseColor" : m.HasProperty("_Color") ? "_Color" : null;
        Color c = colorProp != null ? m.GetColor(colorProp).linear : Color.gray;
        float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
        float f0 = Mathf.Lerp(0.04f, Mathf.Max(0.04f, lum), metal);   // non-metals reflect about 4 %
        return $"reflects about {f0 * 100f:0}%, {look}";
    }

    static bool HasMap(Material m, string prop) => m.HasProperty(prop) && m.GetTexture(prop) != null;

    static bool IsVeryDark(Material m)
    {
        string colorProp = m.HasProperty("_BaseColor") ? "_BaseColor" : m.HasProperty("_Color") ? "_Color" : null;
        if (colorProp == null) return false;
        if (HasMap(m, "_BaseMap") || HasMap(m, "_MainTex")) return false; // can't judge a texture
        var c = m.GetColor(colorProp);
        return c.a > 0.5f && c.maxColorComponent < 50f / 255f;
    }

    // 5. The model's instances in the open scene
    Section SceneSection(string path, List<MeshInfo> meshes, float res)
    {
        var s = new Section { title = "In this scene" };
        var renderers = SceneRenderers(meshes);
        if (renderers.Length == 0)
        {
            s.Add(Level.Off, "Instances", "Not in the open scene", "Drag the model into the scene to check its renderers.");
            return s;
        }

        var roots = renderers.Select(r => PrefabUtility.GetOutermostPrefabInstanceRoot(r.gameObject) ?? r.gameObject).Distinct().ToArray();
        s.Add(Level.Info, "Instances", Plural(roots.Length, "instance"), null, roots.Cast<Object>().ToArray());

        var lightPositions = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
            .Where(l => l.type != LightType.Directional).Select(l => l.transform.position).ToArray();
        // Only lamp-sized parts (under 2 m): a room shell also 'contains' its lights but doesn't block them.
        var aroundLight = renderers.Where(r => r.bounds.size.magnitude < 2f && lightPositions.Any(lp => r.bounds.Contains(lp))).ToArray();
        // Animated, physics or interactable parts move: they must not be static.
        var moving = renderers.Where(Moves).ToArray();
        var staticParts = renderers.Where(IsStatic).ToArray();
        var notStatic = renderers.Where(r => !IsStatic(r) && !aroundLight.Contains(r) && !moving.Contains(r)).ToArray();

        string state = staticParts.Length == renderers.Length ? "Static · baked lightmaps"
            : staticParts.Length == 0 ? "Not static · realtime + light probes"
            : $"Partly static · {staticParts.Length} of {renderers.Length} parts baked";
        string tip = "Static (Contribute GI and Reflection Probe Static ticked): baked into lightmaps and reflections; the lighting is free at runtime, but the object must not move. " +
            "Not static: lit in realtime and by Light Probes; use it for objects with a script, grabbable or animated objects.\n\n";
        if (notStatic.Length > 0)
            tip += $"{Plural(notStatic.Length, "part")} that don't move are not static, so they aren't baked and don't bounce light. " +
                   "To fix: tick Static (top right of the Inspector), or in its dropdown tick Contribute Global Illumination and Reflection Probe Static, then press Generate Lighting. " +
                   "The Fix button does it for you (parts under 30 cm get Light Probes).";
        else if (staticParts.Length > 0)
            tip += "After moving or changing static parts, press Generate Lighting again.";
        else
            tip += "If this model never moves, tick Static and press Generate Lighting to bake it.";
        tip += " (Unity guide ch. 1, 2)";
        var staticRow = s.Add(notStatic.Length > 0 ? Level.Warn : Level.Good, "Static", state, tip, GameObjectsOf(renderers));
        if (notStatic.Length > 0)
        {
            staticRow.button = "Fix";
            staticRow.action = () => MakeStatic(notStatic);
        }

        var notBakedYet = staticParts.Where(r => r.receiveGI == ReceiveGI.Lightmaps && r.lightmapIndex < 0 && !Lightmapping.isRunning).ToArray();
        if (notBakedYet.Length > 0)
        {
            var bakeRow = s.Add(Level.Warn, "Not baked yet", Plural(notBakedYet.Length, "static part"),
                "These parts are static but have no lightmap yet (made static after the last bake). Open opens the Lighting window: press Generate Lighting there.");
            bakeRow.button = "Open";
            bakeRow.action = () => EditorApplication.ExecuteMenuItem("Window/Rendering/Lighting");
        }
        if (moving.Length > 0)
            s.Add(Level.Info, "Moving parts", Plural(moving.Length, "part") + " (script, grabbable, animated or physics)",
                "These parts have a script, are grabbable, animated or physics objects, so they are assumed to move and must stay not static. They get baked light from the light probes. Parts without any of these should be static. (Unity guide ch. 2)",
                GameObjectsOf(moving));
        var lampOff = aroundLight.Where(r => !IsStatic(r)).ToArray();
        if (lampOff.Length > 0)
            s.Add(Level.Good, "Around a light", Plural(lampOff.Length, "part") + " kept out of the bake",
                "These parts contain a light (e.g. a lamp shade). Leaving them not static stops them blocking the light during the bake; light probes still light them. (Unity guide ch. 1, 14)",
                GameObjectsOf(lampOff));
        var lampOn = aroundLight.Except(lampOff).ToArray();
        if (lampOn.Length > 0)
            s.Add(Level.Warn, "Around a light", Plural(lampOn.Length, "part") + " contain a light",
                "A light inside this static mesh is blocked during the bake and can create fireflies. Untick Static (Contribute GI) on the lamp part, or move the light out of it. (Unity guide ch. 1, 14)",
                GameObjectsOf(lampOn));

        var smallLightmapped = renderers.Where(r => r.receiveGI == ReceiveGI.Lightmaps && r.bounds.size.magnitude < 0.3f &&
                                                   (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0).ToArray();
        if (smallLightmapped.Length > 0)
        {
            var row = s.Add(Level.Info, "Small parts in lightmaps", Plural(smallLightmapped.Length, "renderer"),
                "Small parts are better lit by light probes. Fix sets their Receive Global Illumination to Light Probes. (Unity guide ch. 1, 25)");
            row.button = "Fix";
            row.action = () =>
            {
                Undo.RecordObjects(smallLightmapped, "Small parts to light probes");
                foreach (var r in smallLightmapped) r.receiveGI = ReceiveGI.LightProbes;
            };
        }

        // Lightmap space this model takes at the current resolution
        float area = 0f;
        foreach (var r in renderers.Where(r => r.receiveGI == ReceiveGI.Lightmaps))
        {
            var info = meshes.FirstOrDefault(m => m.mesh == r.GetComponent<MeshFilter>().sharedMesh);
            if (info != null) area += info.area * r.scaleInLightmap * Mathf.Pow(ScaleRatio(r), 2);
        }
        float texels = area * res * res;
        s.Add(texels > 4e6f ? Level.Warn : Level.Info, "Lightmap space", $"About {Texels(texels)} texels at {res:0} texels/m",
            "Estimated from the surface area. About 1-2 million for the whole scene bakes quickly; 8 million or more is slow. Lower Scale In Lightmap on parts seen from far away. (Unity guide ch. 11, 24)");
        return s;
    }

    // 6. Recommended Lighting window settings for this model
    Section RecommendSection(bool hasSettings, LightingSettings ls, List<MeshInfo> meshes, float totalArea, float res, int maxSize)
    {
        var s = new Section { title = "Recommended lighting settings" };
        if (!hasSettings)
        {
            s.Add(Level.Bad, "Lighting Settings", "None", "Window > Rendering > Lighting > New Lighting Settings. (Unity guide ch. 1)");
            return s;
        }

        // Resolution that keeps this model within a comfortable texel budget.
        float suggested = totalArea > 0f ? Mathf.Sqrt(k_TargetTexels / totalArea) : res;
        suggested = Mathf.Clamp(Mathf.Round(suggested / 5f) * 5f, 5f, 40f);
        bool resOk = res <= suggested * 1.5f && res >= suggested * 0.5f;
        s.Add(resOk ? Level.Good : Level.Info, "Lightmap Resolution", $"{res:0} now · about {suggested:0} for this model",
            $"For about {totalArea:0} m² of surface, {suggested:0} texels/m keeps the model near {k_TargetTexels / 1e6f:0} million texels. Higher is sharper but each doubling makes the bake about 4 times longer. Use Scale In Lightmap to give important surfaces more detail. (Unity guide ch. 11, 24)");

        // A single big mesh needs a larger atlas.
        float biggestTexels = meshes.Count > 0 ? meshes.Max(m => m.area) * res * res : 0f;
        int needSize = biggestTexels > 1024f * 1024f * 0.6f ? (biggestTexels > 2048f * 2048f * 0.6f ? 4096 : 2048) : 1024;
        s.Add(maxSize >= needSize ? Level.Good : Level.Warn, "Max Lightmap Size", $"{maxSize} now · {needSize} needed",
            "The largest mesh must fit in one lightmap. If it doesn't, Unity shrinks it and it looks blurry. (Unity guide ch. 11)");

        s.Add(ls.lightmapPadding >= 2 ? Level.Good : Level.Warn, "Lightmap Padding", ls.lightmapPadding + " texels",
            "At least 2 texels between objects in the lightmap, to avoid bleeding. (Unity guide ch. 10)");

        bool directional = ls.directionalityMode.ToString() != "NonDirectional";
        s.Add(directional ? Level.Good : Level.Warn, "Directional Mode", directional ? "Directional" : "Non-Directional",
            "Directional keeps the model's normal-map detail in baked light. (Unity guide ch. 4)");

        s.Add(ls.lightmapCompression.ToString() == "LowQuality" ? Level.Warn : Level.Good, "Compression", ObjectNames.NicifyVariableName(ls.lightmapCompression.ToString()),
            "Normal or High quality avoids banding. (Unity guide ch. 19)");

        s.Add(ls.indirectSampleCount >= 256 ? Level.Good : Level.Warn, "Indirect Samples", ls.indirectSampleCount.ToString(),
            "Use 128-256 while testing and 512-1024 for the final bake, with filtering on. (Unity guide ch. 13, 24)");
        return s;
    }

    /// <summary>
    /// A part is assumed to move if it, or its parents up to the model's instance root, has a script
    /// (including grabbable/interactable components), an Animator/Animation or a Rigidbody. Everything else should be static.
    /// </summary>
    static bool Moves(Component c)
    {
        var root = PrefabUtility.GetOutermostPrefabInstanceRoot(c.gameObject);
        Transform stop = root != null ? root.transform : (c.transform.parent != null ? c.transform.parent : c.transform);
        for (Transform t = c.transform; t != null; t = t.parent)
        {
            foreach (var comp in t.GetComponents<Component>())
                if (comp is MonoBehaviour || comp is Animator || comp is Animation || comp is Rigidbody) return true;
            if (t == stop) break;
        }
        return false;
    }

    static Object[] GameObjectsOf(IEnumerable<Component> comps) => comps.Select(c => (Object)c.gameObject).Distinct().ToArray();

    const StaticEditorFlags k_LightingStatic = StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic;

    /// <summary>Static for lighting = Contribute GI and Reflection Probe Static both ticked.</summary>
    static bool IsStatic(Component r) => (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & k_LightingStatic) == k_LightingStatic;

    /// <summary>The model's renderers in the open scene (found by their meshes).</summary>
    static MeshRenderer[] SceneRenderers(List<MeshInfo> meshes)
    {
        var set = new HashSet<Mesh>(meshes.Select(m => m.mesh));
        return Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
            .Where(r => { var mf = r.GetComponent<MeshFilter>(); return mf != null && mf.sharedMesh != null && set.Contains(mf.sharedMesh); })
            .ToArray();
    }

    // ------------------------------------------------------------- actions

    static void EnableLightmapUVs(ModelImporter importer, float res)
    {
        importer.generateSecondaryUV = true;
        importer.secondaryUVMarginMethod = ModelImporterSecondaryUVMarginMethod.Calculate;
        importer.secondaryUVMinLightmapResolution = Mathf.Max(1f, res);
        importer.SaveAndReimport();
    }

    static void MakeStatic(MeshRenderer[] renderers)
    {
        Undo.RecordObjects(renderers.Select(r => (Object)r.gameObject).Concat(renderers).ToArray(), "Contribute GI");
        foreach (var r in renderers)
        {
            var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject) | k_LightingStatic;
            GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags);
            r.receiveGI = r.bounds.size.magnitude < 0.3f ? ReceiveGI.LightProbes : ReceiveGI.Lightmaps;
        }
    }

    // ------------------------------------------------------------ measuring

    static float ScaleRatio(MeshRenderer r)
    {
        // Instances can be scaled in the scene: compare with the asset's own size.
        var src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(r.transform);
        if (src == null) return 1f;
        float a = r.transform.lossyScale.magnitude, b = src.lossyScale.magnitude;
        return b > 0f ? a / b : 1f;
    }

    static Bounds WorldBounds(GameObject model)
    {
        var rs = model.GetComponentsInChildren<Renderer>(true);
        if (rs.Length == 0) return new Bounds();
        // Asset renderers report bounds in their own space; build from mesh bounds and transforms.
        var b = new Bounds();
        bool init = false;
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var mb = mf.sharedMesh.bounds;
            var m = mf.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var w = m.MultiplyPoint3x4(c);
                if (!init) { b = new Bounds(w, Vector3.zero); init = true; } else b.Encapsulate(w);
            }
        }
        return b;
    }

    static List<MeshInfo> MeasureModel(GameObject model)
    {
        var list = new List<MeshInfo>();
        var seen = new HashSet<Mesh>();
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = mf.sharedMesh;
            if (mesh == null || !seen.Add(mesh)) continue;
            list.Add(Measure(mesh, mf.transform.localToWorldMatrix));
        }
        foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mesh = smr.sharedMesh;
            if (mesh == null || !seen.Add(mesh)) continue;
            var info = Measure(mesh, smr.transform.localToWorldMatrix);
            list.Add(info);
        }
        return list;
    }

    static MeshInfo Measure(Mesh mesh, Matrix4x4 toWorld)
    {
        var info = new MeshInfo { mesh = mesh, name = mesh.name };
        try
        {
            var verts = mesh.vertices;
            var tris = mesh.triangles;
            info.triangles = tris.Length / 3;
            info.hasUV1 = mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1);
            var uvs = new List<Vector2>();
            mesh.GetUVs(info.hasUV1 ? 1 : 0, uvs);
            info.usesUV0 = !info.hasUV1;

            // World-space size and area
            var w = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++) w[i] = toWorld.MultiplyPoint3x4(verts[i]);
            if (w.Length > 0)
            {
                var b = new Bounds(w[0], Vector3.zero);
                foreach (var p in w) b.Encapsulate(p);
                info.size = b.size.magnitude;
            }
            double area = 0;
            for (int t = 0; t < tris.Length; t += 3)
                area += Vector3.Cross(w[tris[t + 1]] - w[tris[t]], w[tris[t + 2]] - w[tris[t]]).magnitude * 0.5;
            info.area = (float)area;

            // Flat mesh (a plane): smallest local extent tiny compared to the largest
            var ext = mesh.bounds.size;
            float min = Mathf.Min(ext.x, Mathf.Min(ext.y, ext.z)), max = Mathf.Max(ext.x, Mathf.Max(ext.y, ext.z));
            info.thin = max > 0f && min / max < 0.001f;

            info.openEdges = OpenEdgeFraction(verts, tris);

            if (uvs.Count == verts.Length && uvs.Count > 0) RasteriseUVs(uvs, tris, out info.overlap, out info.outside);
            else info.error = "no UVs";
        }
        catch (Exception e)
        {
            info.error = e.Message;
        }
        return info;
    }

    /// <summary>Fraction of edges used by only one triangle (positions welded), i.e. holes and open borders.</summary>
    static float OpenEdgeFraction(Vector3[] verts, int[] tris)
    {
        if (tris.Length == 0) return 0f;
        var ids = new int[verts.Length];
        var weld = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < verts.Length; i++)
        {
            var k = new Vector3Int(Mathf.RoundToInt(verts[i].x * 10000f), Mathf.RoundToInt(verts[i].y * 10000f), Mathf.RoundToInt(verts[i].z * 10000f));
            if (!weld.TryGetValue(k, out int id)) { id = weld.Count; weld[k] = id; }
            ids[i] = id;
        }
        var edges = new Dictionary<long, int>();
        for (int t = 0; t < tris.Length; t += 3)
            for (int e = 0; e < 3; e++)
            {
                int a = ids[tris[t + e]], b = ids[tris[t + (e + 1) % 3]];
                if (a == b) continue;
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                edges.TryGetValue(key, out int c);
                edges[key] = c + 1;
            }
        if (edges.Count == 0) return 0f;
        return edges.Count(kv => kv.Value == 1) / (float)edges.Count;
    }

    /// <summary>Rasterises the UV triangles on a grid: overlap = pixels covered twice or more, outside = area outside 0-1.</summary>
    static void RasteriseUVs(List<Vector2> uvs, int[] tris, out float overlap, out float outside)
    {
        var count = new byte[k_Grid * k_Grid];
        long covered = 0, multiple = 0;
        double inArea = 0, outArea = 0;
        for (int t = 0; t < tris.Length; t += 3)
        {
            Vector2 a = uvs[tris[t]], b = uvs[tris[t + 1]], c = uvs[tris[t + 2]];
            float triArea = Mathf.Abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) * 0.5f;
            bool inside01 = InUnit(a) && InUnit(b) && InUnit(c);
            if (inside01) inArea += triArea; else { outArea += triArea; continue; }
            if (triArea <= 0f) continue;

            int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) * k_Grid), 0, k_Grid - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) * k_Grid), 0, k_Grid - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) * k_Grid), 0, k_Grid - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) * k_Grid), 0, k_Grid - 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var p = new Vector2((x + 0.5f) / k_Grid, (y + 0.5f) / k_Grid);
                    if (!InTriangle(p, a, b, c)) continue;
                    int i = y * k_Grid + x;
                    if (count[i] == 0) covered++;
                    else if (count[i] == 1) multiple++;
                    if (count[i] < 255) count[i]++;
                }
        }
        overlap = covered > 0 ? multiple / (float)covered : 0f;
        double total = inArea + outArea;
        outside = total > 0 ? (float)(outArea / total) : 0f;
    }

    static bool InUnit(Vector2 p) => p.x >= -0.001f && p.x <= 1.001f && p.y >= -0.001f && p.y <= 1.001f;

    static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
        float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
        float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }
}
