using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

/// <summary>
/// Checks whether a model (FBX) has levels of detail (Unity 6 Mesh LODs or an LOD Group),
/// and lists what is needed for smooth transitions between them.
/// Based on the VRgarden wiki page "LOD". Select the model in the Project window or an instance in the scene.
/// </summary>
public class LODCheckWindow : EditorWindow
{
    const string k_WikiUrl = "https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/LOD";
    const int k_MinTriangles = 256;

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

    [SerializeField] GameObject m_Model;
    Row m_ThisModel;   // made in the Scene group, shown first in Level of detail
    List<Section> m_Sections;
    Vector2 m_Scroll;
    GUIStyle m_Dot, m_Value, m_Title, m_SectionTitle;

    [MenuItem("Tools/Performance/Optimiser", false, 1008)]
    static void Open()
    {
        var w = GetWindow<LODCheckWindow>("Optimiser");
        w.minSize = new Vector2(440, 360);
        w.UseSelection();
    }

    [MenuItem("Assets/VRgarden/Optimiser", false, 2001)]
    static void OpenFromAsset() => Open();

    [MenuItem("Assets/VRgarden/Optimiser", true)]
    static bool OpenFromAssetValidate() => ModelFrom(Selection.activeObject) != null;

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

    void OnFocus() { if (m_Model != null) Analyse(); }

    void UseSelection()
    {
        var m = ModelFrom(Selection.activeObject);
        if (m != null) m_Model = m;
        Analyse();
    }

    /// <summary>The model asset (root of an FBX/OBJ...) for a selected asset or scene object.</summary>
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
        m_Dot = new GUIStyle(EditorStyles.label) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
        m_Value = new GUIStyle(EditorStyles.label) { wordWrap = true };
        m_Title = new GUIStyle(EditorStyles.boldLabel) { fontSize = 15 };
        m_SectionTitle = new GUIStyle(EditorStyles.foldoutHeader) { fontStyle = FontStyle.Bold };
    }

    void OnGUI()
    {
        InitStyles();
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("Optimiser", m_Title);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("Guide", "Open the VRgarden wiki page LOD"), EditorStyles.miniButton, GUILayout.Width(55)))
                Application.OpenURL(k_WikiUrl);
            if (GUILayout.Button("Refresh", EditorStyles.miniButton, GUILayout.Width(55))) Analyse();
        }

        EditorGUI.BeginChangeCheck();
        var picked = EditorGUILayout.ObjectField("Model", m_Model, typeof(GameObject), false) as GameObject;
        if (EditorGUI.EndChangeCheck())
        {
            m_Model = ModelFrom(picked);
            Analyse();
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            Legend(Level.Good, "fine");
            Legend(Level.Warn, "check");
            Legend(Level.Bad, "problem");
            Legend(Level.Info, "info");
            GUILayout.FlexibleSpace();
        }

        if (m_Model == null)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Select an FBX in the Project window, or an instance of it in the scene.", EditorStyles.wordWrappedMiniLabel);
            return;
        }
        if (m_Sections == null) Analyse();

        EditorGUILayout.Space(4);
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        foreach (var s in m_Sections) DrawSection(s);
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("Because VR draws every frame twice, once per eye, a PCVR scene should stay roughly under 1–2 million triangles on screen. " +
            "Standalone Quest has a far lower limit, around 100–300 k.", new GUIStyle(EditorStyles.wordWrappedLabel) { fontSize = 12 });
        EditorGUILayout.EndScrollView();
    }

    void DrawSection(Section s)
    {
        if (s.rows.Count == 0) return;
        string key = "LODCheck.Fold." + s.title;
        int warnings = s.rows.Count(r => r.level == Level.Warn || r.level == Level.Bad);
        bool open = SessionState.GetBool(key, true);
        bool newOpen = EditorGUILayout.Foldout(open, s.title + (warnings > 0 ? $"   ({warnings} to check)" : ""), true, m_SectionTitle);
        if (newOpen != open) SessionState.SetBool(key, newOpen);
        if (!newOpen) return;
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            foreach (var r in s.rows.ToArray()) DrawRow(r);
        EditorGUILayout.Space(4);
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
        using (new EditorGUILayout.HorizontalScope())
        {
            var old = m_Dot.normal.textColor;
            m_Dot.normal.textColor = ColorOf(r.level);
            GUILayout.Label(new GUIContent("●", r.tip), m_Dot, GUILayout.Width(14));
            m_Dot.normal.textColor = old;

            GUILayout.Label(new GUIContent(r.label, r.tip), EditorStyles.boldLabel, GUILayout.Width(170));
            GUILayout.Label(new GUIContent(r.value, r.tip), m_Value);

            var valid = r.targets == null ? null : r.targets.Where(t => t != null).ToArray();
            if (r.action != null)
            {
                if (GUILayout.Button(new GUIContent(r.button, r.tip), EditorStyles.miniButton, GUILayout.Width(r.button == "Measure" ? 60 : 50)))
                {
                    r.action();
                    Analyse();
                    GUIUtility.ExitGUI();
                }
            }
            else if (valid != null && valid.Length > 0)
            {
                if (GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(50)))
                {
                    Selection.objects = valid;
                    EditorGUIUtility.PingObject(valid[0]);
                }
            }
            else GUILayout.Space(54);
        }
    }

    // ------------------------------------------------------------- analysis

    static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : word.EndsWith("sh") ? "es" : "s")}";

    void Analyse()
    {
        m_Sections = new List<Section>();
        if (m_Model == null) return;
        string path = AssetDatabase.GetAssetPath(m_Model);
        var importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null) return;

        var meshes = m_Model.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh)
            .Concat(m_Model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => r.sharedMesh))
            .Where(m => m != null).Distinct().ToArray();
        var instances = SceneRenderers(meshes);
        var lodGroups = m_Model.GetComponentsInChildren<LODGroup>(true)
            .Concat(instances.Select(r => r.GetComponentInParent<LODGroup>()).Where(g => g != null)).Distinct().ToArray();

        m_ThisModel = null;
        m_Sections.Add(SceneSection(meshes, instances));
        var lod = LodSection(path, importer, meshes, lodGroups);
        if (m_ThisModel != null) lod.rows.Insert(0, m_ThisModel);
        m_Sections.Add(lod);
        m_Sections.Add(ChecklistSection(importer, meshes, instances));
    }

    static MeshRenderer[] SceneRenderers(Mesh[] meshes)
    {
        var set = new HashSet<Mesh>(meshes);
        return Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
            .Where(r => { var mf = r.GetComponent<MeshFilter>(); return mf != null && mf.sharedMesh != null && set.Contains(mf.sharedMesh); })
            .ToArray();
    }

    /// <summary>Triangles of the full-detail mesh (LOD 0 when Mesh LODs exist, since the index buffer holds every level).</summary>
    static int Triangles(Mesh m)
    {
        if (m.lodCount > 1) return TrianglesAtLod(m, 0);
        long t = 0;
        for (int s = 0; s < m.subMeshCount; s++) t += m.GetSubMesh(s).indexCount / 3;
        return (int)t;
    }

    /// <summary>Triangles of one Mesh LOD level (all submeshes).</summary>
    static int TrianglesAtLod(Mesh m, int level)
    {
        long t = 0;
        for (int s = 0; s < m.subMeshCount; s++) t += m.GetLod(s, level).indexCount / 3;
        return (int)t;
    }

    // 0. The whole open scene
    /// <summary>How many copies of the model are in the scene: the most used of its meshes (a door of 3 parts placed twice = 2).</summary>
    static int Copies(MeshRenderer[] instances) =>
        instances.Length == 0 ? 0 : instances.GroupBy(r => r.GetComponent<MeshFilter>().sharedMesh).Max(g => g.Count());

    static Mesh MeshOf(Renderer r) => r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;

    static bool HasLod(Renderer r) { var m = MeshOf(r); return (m != null && m.lodCount > 1) || r.GetComponentInParent<LODGroup>() != null; }

    static string Short(long n) => n >= 1000000 ? (n / 1e6).ToString("0.##") + " M" : n >= 1000 ? (n / 1e3).ToString("0.#") + " k" : n.ToString();

    Section SceneSection(Mesh[] modelMeshes, MeshRenderer[] instances)
    {
        var s = new Section { title = "Scene" };
        // Visible renderers, counting only the most detailed level of LOD Groups (the others are never drawn together).
        var renderers = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
            .Where(r => r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer) && MeshOf(r) != null)
            .Where(r => r.LODGroup == null || r.isLOD0).ToArray();
        var tris = renderers.ToDictionary(r => r, r => (long)Triangles(MeshOf(r)));
        long total = tris.Values.Sum();
        long verts = renderers.Sum(r => (long)MeshOf(r).vertexCount);
        int materials = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().Count();
        int meshesUsed = renderers.Select(MeshOf).Distinct().Count();

        s.Add(total > 2000000 ? Level.Warn : total > 1000000 ? Level.Info : Level.Good, "Triangles (full)", $"{Short(total)} in the scene (under 1–2 M)",
            "All visible objects at full detail. On screen it is usually less (only what the camera sees, lighter LOD levels far away). " +
            "To see the triangles actually drawn: press Play and click Stats in the Game view (Tris).");
        s.Add(Level.Info, "Objects", $"{renderers.Length} renderers · {meshesUsed} meshes · {materials} materials",
            "Each object and each material adds work for the CPU (draw calls). Sharing materials and combining small static objects helps.");

        AddPlayMeasure(s);

        if (instances.Length > 0 && total > 0)
        {
            long mine = instances.Where(r => tris.ContainsKey(r)).Sum(r => tris[r]);
            int copies = Copies(instances);
            m_ThisModel = new Row { level = Level.Info, label = "This model", value = $"{copies} {(copies == 1 ? "copy" : "copies")} · {Short(mine)} triangles ({100.0 * mine / total:0.#}% of the scene)",
                tip = "Select selects its copies in the scene.", targets = instances.Select(r => (Object)r.gameObject).Distinct().ToArray() };
        }

        var heaviest = tris.Where(kv => kv.Value >= 5000).OrderByDescending(kv => kv.Value).Take(3).ToArray();
        if (heaviest.Length > 0)
            s.Add(Level.Info, "Heaviest", string.Join(" · ", heaviest.Select(kv => $"{kv.Key.name} {Short(kv.Value)}")),
                "The heaviest objects, 5,000 triangles or more. Select selects them.", heaviest.Select(kv => (Object)kv.Key.gameObject).ToArray());

        var candidates = tris.Where(kv => kv.Value >= 5000 && !HasLod(kv.Key)).Select(kv => kv.Key).ToArray();
        if (candidates.Length > 0)
            s.Add(candidates.Any(r => tris[r] >= 20000) ? Level.Warn : Level.Info, "Without LOD", $"{Plural(candidates.Length, "object")} over 5 k triangles",
                "Objects with 5,000 triangles or more and no LOD: recommended from 5 k, critical from 20 k. Select them, then check their model here.",
                candidates.Select(r => (Object)r.gameObject).ToArray());
        else
            s.Add(Level.Good, "Without LOD", "No object over 5 k triangles without LOD");
        return s;
    }

    /// <summary>Lines measured in Play mode: what the camera actually draws (Game view statistics).</summary>
    static void AddPlayMeasure(Section s)
    {
        var m = LODCheckPlayMeasure.Last;
        var row = s.Add(Level.Info, m == null ? "In Play" : $"In Play ({m.time})", m == null ? "Not measured" : m.error ?? $"Game view {m.screen}",
            "Measure starts Play for about 3 seconds, reads the Game view statistics (what the camera really draws: visible objects, LOD levels, shadows), then stops Play. " +
            "The Game view must be visible. The values are for the Game view in the Editor; in the headset the scene is drawn for each eye.");
        row.button = "Measure";
        row.action = LODCheckPlayMeasure.Start;
        if (m == null || m.error != null) return;

        s.Add(m.triangles > 2000000 ? Level.Warn : m.triangles > 1000000 ? Level.Info : Level.Good, "Triangles (on screen)", $"{Short(m.triangles)} (under 1–2 M)",
            "Triangles actually drawn in one frame, including shadows. Far objects with LODs count less.");
        s.Add(m.drawCalls > 2000 ? Level.Warn : m.drawCalls > 1000 ? Level.Info : Level.Good, "Draw calls", $"{m.drawCalls} · {m.batches} batches · {m.setPass} SetPass (under 1,000)",
            "Each draw call is a request from the CPU to the GPU. Too many make the CPU the bottleneck. Fewer materials, shared materials, " +
            "static batching and the GPU Resident Drawer reduce them. SetPass calls (material/shader changes) are the most expensive. Standalone Quest: keep under about 100–200.");
        s.Add(m.shadowCasters > 1000 ? Level.Warn : m.shadowCasters > 300 ? Level.Info : Level.Good, "Shadow casters", m.shadowCasters + " (under 300)",
            "Objects drawn again into the realtime shadow maps, once per cascade for the sun and 6 times for a point light. " +
            "PCVR: under 300 is fine, 300–1,000 worth trimming, over 1,000 heavy. Standalone Quest: keep under about 50–100. " +
            "To reduce them: untick Cast Shadows on small or hidden objects, lower the shadow distance or the cascades in the URP asset, or bake lights that don't move.");
        double mb = m.textureBytes / (1024.0 * 1024.0);
        s.Add(mb > 2048 ? Level.Warn : mb > 1024 ? Level.Info : Level.Good, "Texture memory", $"{mb:0} MB · {m.textureCount} textures (under 1 GB)",
            "Memory used by all textures loaded in Play (in the Editor this also includes some editor textures). Lower Max Size or use compression on large textures; 2K is usually enough in VR.");
    }

    // 1. Is there an LOD?
    Section LodSection(string path, ModelImporter importer, Mesh[] meshes, LODGroup[] lodGroups)
    {
        var s = new Section { title = "Level of detail" };
        int tris = meshes.Sum(Triangles);
        s.Add(Level.Info, "File", System.IO.Path.GetFileName(path), path + "\nSelect: the file in the Project window (Model tab of the import settings).", m_Model);
        s.Add(Level.Info, "Meshes", $"{Plural(meshes.Length, "mesh")} · {tris:N0} triangles");

        var withLods = meshes.Where(m => m.lodCount > 1).ToArray();
        if (withLods.Length > 0)
        {
            // Levels of the biggest mesh, e.g. 13,000 → 4,000 → 2,000
            var main = withLods.OrderByDescending(Triangles).First();
            var levels = Enumerable.Range(0, main.lodCount).Select(i => TrianglesAtLod(main, i).ToString("N0"));
            s.Add(Level.Good, "Mesh LOD", $"{main.lodCount} levels · {string.Join(" → ", levels)}" + (withLods.Length > 1 ? $" ({main.name})" : ""),
                "Unity 6 Mesh LODs are stored inside the mesh: each level has about half the triangles of the one before. " +
                "Drag the model into the scene and look at the Mesh Filter preview to see every level.");
        }
        if (lodGroups.Length > 0)
            s.Add(Level.Good, "LOD Group", $"{lodGroups.Max(g => g.lodCount)} levels",
                "A classic LOD Group: separate meshes for each level (often named _LOD0, _LOD1… in the 3D software).",
                lodGroups.Select(g => (Object)g.gameObject).ToArray());

        if (withLods.Length == 0 && lodGroups.Length == 0)
        {
            var row = s.Add(Level.Warn, "LOD", "None",
                "This model has no levels of detail: it is always drawn with all its triangles, even far away. " +
                "Open shows the VRgarden wiki page LOD with the requirements and steps; the checklist below shows what is missing.");
            row.button = "Open";
            row.action = () => Application.OpenURL(k_WikiUrl);
        }
        return s;
    }

    // 2. Checklist for smooth transitions
    Section ChecklistSection(ModelImporter importer, Mesh[] meshes, MeshRenderer[] instances)
    {
        var s = new Section { title = "Checklist: smooth LOD transitions" };

        // 1. Enough triangles
        var tooSimple = meshes.Where(m => Triangles(m) < k_MinTriangles).ToArray();
        int tris = meshes.Sum(Triangles);
        if (meshes.Length == 0)
            s.Add(Level.Off, "1. Triangles", "No mesh");
        else if (tooSimple.Length == meshes.Length)
            s.Add(Level.Warn, "1. Triangles", $"{tris:N0} (at least {k_MinTriangles} per mesh)",
                $"Every mesh has fewer than {k_MinTriangles} triangles: Unity won't create LODs, and there is nothing to gain.", tooSimple.Cast<Object>().ToArray());
        else if (tooSimple.Length > 0)
            s.Add(Level.Info, "1. Triangles", $"{Plural(tooSimple.Length, "mesh")} under {k_MinTriangles}",
                $"Meshes under {k_MinTriangles} triangles don't get LODs; the others do. Unity stops simplifying at about 64 triangles.", tooSimple.Cast<Object>().ToArray());
        else
            s.Add(Level.Good, "1. Triangles", $"{tris:N0} (at least {k_MinTriangles} per mesh)", "Enough triangles for Mesh LODs. Unity stops simplifying at about 64 triangles.");

        // 2. Generate Mesh LODs
        var gen = s.Add(importer.generateMeshLods ? Level.Good : Level.Warn, "2. Generate Mesh LODs", importer.generateMeshLods ? "On" : "Off",
            "Model tab > Mesh LOD > Generate Mesh LODs, then Apply. Unity creates the levels on import, without duplicating the mesh. " +
            "Untick and Apply to remove them." + (importer.generateMeshLods ? "" : " Fix ticks it and re-imports the model."));
        if (!importer.generateMeshLods && tooSimple.Length < meshes.Length)
        {
            gen.button = "Fix";
            gen.action = () => { importer.generateMeshLods = true; importer.SaveAndReimport(); };
        }

        // 3. Does this model need an LOD? (triangles per copy, number of copies)
        bool hasLod = meshes.Any(m => m.lodCount > 1) || m_Model.GetComponentInChildren<LODGroup>(true) != null || instances.Any(r => r.GetComponentInParent<LODGroup>() != null);
        int copies = Copies(instances);
        string need; Level needLevel;
        if (tris < 1000) { need = "Not worth it"; needLevel = Level.Info; }
        else if (tris < 5000) { bool many = copies >= 10; need = many ? "Recommended (many copies)" : "Only if many copies"; needLevel = many && !hasLod ? Level.Warn : many ? Level.Good : Level.Info; }
        else if (tris < 20000) { need = "Recommended"; needLevel = hasLod ? Level.Good : Level.Warn; }
        else { need = "Critical"; needLevel = hasLod ? Level.Good : Level.Bad; }
        s.Add(needLevel, "3. LOD need", $"{need} · {tris:N0} triangles" + (copies > 0 ? $" × {copies} in the scene" : ""),
            "Under 1,000 triangles: not worth it. 1,000–5,000: only if there are many copies (10 or more) or it is seen from far away. " +
            "5,000–20,000: recommended. Over 20,000: critical (scans, sculptures, detailed furniture, vehicles). " +
            "Multiply by the copies: 40 chairs of 3,000 triangles make 120,000. Works best on organic or detailed models; simple boxes and walls gain little.");

        // 4. When the levels change (whole project)
        var q = s.Add(Level.Info, "4. Mesh LOD Threshold", QualitySettings.meshLodThreshold.ToString("0.##") + $" ({QualitySettings.names[QualitySettings.GetQualityLevel()]})",
            "Project Settings > Quality > Level of Detail. Higher: lighter levels appear sooner (faster, but models can look damaged). " +
            "Lower: the detailed version is kept longer. Find the value that looks right in the headset. Select opens the Quality settings.");
        q.button = "Select";
        q.action = () => SettingsService.OpenProjectSettings("Project/Quality");

        // 5-7. Cross-fade: GPU Resident Drawer, BRG variants, LOD Cross Fade
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            bool grd = urp.gpuResidentDrawerMode == GPUResidentDrawerMode.InstancedDrawing;
            s.Add(grd ? Level.Good : Level.Warn, "5. GPU Resident Drawer", grd ? "Instanced Drawing" : "Disabled (Instanced Drawing)",
                "Needed for the smooth fade between levels: in the URP asset, set GPU Resident Drawer to Instanced Drawing. " +
                "Unity then asks to set BatchRendererGroup Variants to Keep All (next line). Select selects the URP asset.", urp);

            var gsObj = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
            var brg = gsObj.FindProperty("m_BrgStripping");
            if (brg != null)
            {
                string brgName = brg.enumNames[brg.enumValueIndex];
                bool keepAll = brgName == "Keep All";
                var b = s.Add(keepAll ? Level.Good : Level.Warn, "6. BRG Variants", keepAll ? "Keep All" : (brgName.StartsWith("Strip All") ? "Strip All" : "Strip") + " (Keep All)",
                    "Project Settings > Graphics > BatchRendererGroup Variants must be Keep All for the GPU Resident Drawer. Select opens the Graphics settings.");
                b.button = "Select";
                b.action = () => SettingsService.OpenProjectSettings("Project/Graphics");
            }

            s.Add(urp.enableLODCrossFade ? Level.Good : Level.Warn, "7. LOD Cross Fade", urp.enableLODCrossFade ? "On" : "Off (On)",
                "In the URP asset, tick LOD Cross Fade: levels fade into each other instead of 'popping'. Select selects the URP asset.", urp);
        }

        // 8. One object only
        if (instances.Length > 0)
        {
            var biased = instances.Where(r => Mathf.Abs(r.meshLodSelectionBias) > 0.001f || r.forceMeshLod >= 0).ToArray();
            s.Add(Level.Info, "8. Per object", biased.Length == 0 ? "Default" : $"{Plural(biased.Length, "object")} adjusted",
                "Mesh Renderer > Mesh LOD > Selection Bias: left keeps the detailed version longer (e.g. an important sculpture), right switches sooner. " +
                "You can also force one level. Select selects the model's objects in the scene.",
                instances.Select(r => (Object)r.gameObject).Distinct().ToArray());
        }
        return s;
    }
}

/// <summary>
/// Starts Play mode, samples the Game view statistics (UnityStats) for a few seconds, keeps the highest values, then stops Play.
/// The result is kept for the editor session and shown by the LOD Check.
/// </summary>
[InitializeOnLoad]
static class LODCheckPlayMeasure
{
    const string k_Flag = "LODCheck.Measuring", k_Result = "LODCheck.PlayResult", k_Start = "LODCheck.PlayStart";

    public class Result
    {
        public string time, screen, error;
        public long triangles;
        public int drawCalls, batches, setPass, shadowCasters, textureCount;
        public long textureBytes;
    }

    static LODCheckPlayMeasure()
    {
        EditorApplication.update += Update;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(k_Flag, false))
                SessionState.SetFloat(k_Start, (float)EditorApplication.timeSinceStartup);
            if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(k_Flag, false))
            {
                SessionState.SetBool(k_Flag, false);
                foreach (var w in Resources.FindObjectsOfTypeAll<LODCheckWindow>()) w.Repaint();
            }
        };
    }

    public static void Start()
    {
        if (EditorApplication.isPlaying) return;
        SessionState.SetBool(k_Flag, true);
        SessionState.EraseString(k_Result);
        SessionState.SetFloat(k_Start, 0f);
        EditorApplication.EnterPlaymode();
    }

    static Result s_Max;

    static void Update()
    {
        if (!SessionState.GetBool(k_Flag, false) || !EditorApplication.isPlaying) return;
        float start = SessionState.GetFloat(k_Start, 0f);
        if (start <= 0f) { SessionState.SetFloat(k_Start, (float)EditorApplication.timeSinceStartup); return; }
        double t = EditorApplication.timeSinceStartup - start;
        if (t < 1.0) { s_Max = null; return; }   // let the scene settle

        if (s_Max == null) s_Max = new Result();
        s_Max.triangles = System.Math.Max(s_Max.triangles, UnityStats.triangles);
        s_Max.drawCalls = System.Math.Max(s_Max.drawCalls, UnityStats.drawCalls);
        s_Max.batches = System.Math.Max(s_Max.batches, UnityStats.batches);
        s_Max.setPass = System.Math.Max(s_Max.setPass, UnityStats.setPassCalls);
        s_Max.shadowCasters = System.Math.Max(s_Max.shadowCasters, UnityStats.shadowCasters);
        // Memory of all textures currently loaded (UnityStats' texture memory stays 0 in the Editor).
        s_Max.textureBytes = System.Math.Max(s_Max.textureBytes, (long)Texture.currentTextureMemory);
        s_Max.textureCount = System.Math.Max(s_Max.textureCount, (int)(Texture.nonStreamingTextureCount + Texture.streamingTextureCount));
        s_Max.screen = UnityStats.screenRes;

        if (t < 3.0) return;
        s_Max.time = System.DateTime.Now.ToString("HH:mm");
        if (s_Max.triangles == 0 && s_Max.drawCalls == 0) s_Max.error = "No data: the Game view must be visible while measuring";
        SessionState.SetString(k_Result, JsonUtility.ToJson(new Stored(s_Max)));
        s_Max = null;
        EditorApplication.ExitPlaymode();
    }

    [System.Serializable]
    class Stored
    {
        public string time, screen, error;
        public long triangles, textureBytes;
        public int drawCalls, batches, setPass, shadowCasters, textureCount;
        public Stored(Result r) { time = r.time; screen = r.screen; error = r.error; triangles = r.triangles; textureBytes = r.textureBytes; drawCalls = r.drawCalls; batches = r.batches; setPass = r.setPass; shadowCasters = r.shadowCasters; textureCount = r.textureCount; }
    }

    /// <summary>The last measurement of this editor session, or null.</summary>
    public static Result Last
    {
        get
        {
            string json = SessionState.GetString(k_Result, "");
            if (string.IsNullOrEmpty(json)) return null;
            var st = JsonUtility.FromJson<Stored>(json);
            return new Result { time = st.time, screen = st.screen, error = string.IsNullOrEmpty(st.error) ? null : st.error, triangles = st.triangles, textureBytes = st.textureBytes,
                drawCalls = st.drawCalls, batches = st.batches, setPass = st.setPass, shadowCasters = st.shadowCasters, textureCount = st.textureCount };
        }
    }
}
