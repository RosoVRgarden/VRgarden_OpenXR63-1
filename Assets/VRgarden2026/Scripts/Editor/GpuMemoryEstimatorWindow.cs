using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Estimates how much graphics card (GPU) memory the open scene will need in VR, part by part:
/// textures, lightmaps / probes / sky, meshes, shadow maps, the VR render targets, and Unity's own share,
/// against the memory of the graphics card it will run on. Lists the biggest textures and meshes, with Select.
/// An estimate: measure a Development Build with the Memory Profiler for exact numbers.
/// </summary>
public class GpuMemoryEstimatorWindow : EditorWindow
{
    class Part { public string name, tip; public long bytes; public Color color; }
    class TexItem { public Texture tex; public long bytes; public string kind; public string label; public int count = 1; public Object select; }   // label/count/select: several textures shown as one (the skybox)
    class MeshItem { public Mesh mesh; public long bytes; public long tris; public List<GameObject> users = new List<GameObject>(); public bool skinned; }

    // The school's VR PCs, smallest memory first.
    static readonly string[] k_Cards = { "GeForce RTX 2080 SUPER (8 GB)", "GeForce RTX 5070 (12 GB)", "GeForce RTX 5070 Ti (16 GB)", "GeForce RTX 3090 (24 GB)" };
    static readonly int[] k_CardGB = { 8, 12, 16, 24 };
    // The headset each PC uses by default (it can still be changed): 2080 SUPER and 5070 → Vive Pro 2, 5070 Ti → Quest 2, 3090 → Quest 3.
    static readonly int[] k_CardHeadset = { 2, 2, 0, 1 };
    // The size the PC draws each eye at (the headset's default render resolution), not memory in the headset.
    static readonly string[] k_Headsets = { "Quest 2 (Link)", "Quest 3 (Link)", "Vive Pro 2 (SteamVR 100%)" };
    static readonly Vector2Int[] k_EyeSize = { new Vector2Int(1832, 1920), new Vector2Int(2064, 2208), new Vector2Int(2868, 2868) };
    const long k_Overhead = 400L << 20;   // Unity, the headset runtime and Windows (about)
    const long MB = 1 << 20;

    [SerializeField] int m_Card, m_Headset = 2;   // first card (2080 SUPER) with its usual headset (Vive Pro 2)
    [SerializeField] int m_ViveRes = 2448;   // Vive Pro 2 resolution per eye (VIVE Console), 1900–2448
    readonly List<Part> m_Parts = new List<Part>();
    readonly List<TexItem> m_Textures = new List<TexItem>();
    readonly List<MeshItem> m_Meshes = new List<MeshItem>();
    string m_Scene;
    bool m_ShowTex = true, m_ShowMesh = true;
    string[] m_TargetLines = new string[0];
    UniversalRenderPipelineAsset m_Urp;
    long m_ShadowMain, m_ShadowAdd;   // main light shadow map / additional lights atlas (0 = not used)
    Vector2 m_Page;
    GUIStyle m_Help, m_Right, m_SelectLow;

    [MenuItem("Tools/Performance/GPU Memory Budget Estimator", false, -999986)]
    static void Open()
    {
        var w = GetWindow<GpuMemoryEstimatorWindow>("GPU Memory Budget Estimator");
        w.minSize = new Vector2(460, 600);
        w.Scan();
    }

    void OnEnable() => Scan();

    // ------------------------------------------------------------------ measuring

    static System.Reflection.MethodInfo s_Storage;
    /// <summary>Memory of a texture in its compressed format for the current build target, mipmaps included.</summary>
    static long TextureBytes(Texture t)
    {
        if (t is RenderTexture) return UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t);
        if (s_Storage == null) s_Storage = typeof(Editor).Assembly.GetType("UnityEditor.TextureUtil")?.GetMethod("GetStorageMemorySizeLong", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        try { if (s_Storage != null) return (long)s_Storage.Invoke(null, new object[] { t }); } catch { }
        return UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t);
    }

    static long MeshBytes(Mesh m, out long tris)
    {
        long vb = 0, ib = 0; tris = 0;
        for (int s = 0; s < m.vertexBufferCount; s++) vb += (long)m.GetVertexBufferStride(s) * m.vertexCount;
        for (int s = 0; s < m.subMeshCount; s++) { long n = m.GetIndexCount(s); ib += n * (m.indexFormat == IndexFormat.UInt32 ? 4 : 2); tris += n / 3; }
        return vb + ib;
    }

    void Scan()
    {
        // A choice removed from a menu (remembered by an open window) falls back to the first one.
        m_Card = Mathf.Clamp(m_Card, 0, k_Cards.Length - 1);
        m_Headset = Mathf.Clamp(m_Headset, 0, k_Headsets.Length - 1);
        m_Parts.Clear(); m_Textures.Clear(); m_Meshes.Clear();
        var scene = SceneManager.GetActiveScene();
        m_Scene = scene.name;
        var kinds = new Dictionary<Texture, string>();
        void AddTex(Texture t, string kind) { if (t != null && !kinds.ContainsKey(t)) kinds[t] = kind; }
        var meshes = new Dictionary<Mesh, MeshItem>();
        long skinBuffers = 0;

        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials)
                    if (m != null) foreach (var n in m.GetTexturePropertyNames()) AddTex(m.GetTexture(n), "Material");
                Mesh mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
                if (mesh == null) continue;
                if (!meshes.TryGetValue(mesh, out var item))
                {
                    item = new MeshItem { mesh = mesh, skinned = r is SkinnedMeshRenderer };
                    item.bytes = MeshBytes(mesh, out item.tris);
                    meshes[mesh] = item;
                }
                item.users.Add(r.gameObject);
                // Each animated character keeps its own copy of the moved vertices on the GPU (positions, normals, tangents).
                if (r is SkinnedMeshRenderer) skinBuffers += (long)mesh.vertexCount * 40;
            }
            foreach (var t in root.GetComponentsInChildren<Terrain>(true))
                if (t.terrainData != null)
                {
                    AddTex(t.terrainData.heightmapTexture, "Terrain");
                    foreach (var l in t.terrainData.terrainLayers) if (l != null) { AddTex(l.diffuseTexture, "Terrain"); AddTex(l.normalMapTexture, "Terrain"); AddTex(l.maskMapTexture, "Terrain"); }
                    foreach (var a in t.terrainData.alphamapTextures) AddTex(a, "Terrain");
                }
            foreach (var p in root.GetComponentsInChildren<ReflectionProbe>(true)) AddTex(p.bakedTexture, "Lighting");
        }
        foreach (var ld in LightmapSettings.lightmaps) { kinds.Remove(ld.lightmapColor); AddTex(ld.lightmapColor, "Lighting"); AddTex(ld.lightmapDir, "Lighting"); AddTex(ld.shadowMask, "Lighting"); }
        if (RenderSettings.skybox != null) foreach (var n in RenderSettings.skybox.GetTexturePropertyNames()) { var t = RenderSettings.skybox.GetTexture(n); if (t != null) { kinds.Remove(t); AddTex(t, "Lighting"); } }
        AddTex(RenderSettings.customReflectionTexture, "Lighting");

        foreach (var kv in kinds) m_Textures.Add(new TexItem { tex = kv.Key, kind = kv.Value, bytes = TextureBytes(kv.Key) });
        // A skybox made of several textures (6-sided) is one line: "Skybox  6 × 2048×2048".
        if (RenderSettings.skybox != null)
        {
            var sky = RenderSettings.skybox.GetTexturePropertyNames().Select(n => RenderSettings.skybox.GetTexture(n)).Where(t => t != null).Distinct().ToList();
            var items = m_Textures.Where(t => sky.Contains(t.tex)).ToList();
            if (items.Count > 1)
            {
                foreach (var it in items) m_Textures.Remove(it);
                var big = items.OrderByDescending(t => (long)t.tex.width * t.tex.height).First();
                m_Textures.Add(new TexItem { tex = big.tex, kind = "Lighting", bytes = items.Sum(t => t.bytes), label = "Skybox", count = items.Count, select = RenderSettings.skybox });
            }
        }
        m_Textures.Sort((a, b) => b.bytes.CompareTo(a.bytes));
        m_Meshes.AddRange(meshes.Values.OrderByDescending(m => m.bytes));

        long texMat = m_Textures.Where(t => t.kind != "Lighting").Sum(t => t.bytes);
        long texLight = m_Textures.Where(t => t.kind == "Lighting").Sum(t => t.bytes);
        long meshBytes = m_Meshes.Sum(m => m.bytes) + skinBuffers;

        // Shadow maps (URP): main light cascades in one map, other lights in an atlas; 16-bit depth.
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        var lights = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).Where(l => l.shadows != LightShadows.None && l.lightmapBakeType != LightmapBakeType.Baked).ToList();
        m_Urp = urp;
        m_ShadowMain = m_ShadowAdd = 0;
        if (urp != null && lights.Count > 0)
        {
            if (urp.supportsMainLightShadows && lights.Any(l => l.type == LightType.Directional)) m_ShadowMain = (long)urp.mainLightShadowmapResolution * urp.mainLightShadowmapResolution * 2;
            if (urp.supportsAdditionalLightShadows && lights.Any(l => l.type != LightType.Directional)) m_ShadowAdd = (long)urp.additionalLightsShadowmapResolution * urp.additionalLightsShadowmapResolution * 2;
        }
        long shadows = m_ShadowMain + m_ShadowAdd;

        // VR render targets: the headset's eye images, URP's colour and depth, optional copies.
        var eye = k_EyeSize[m_Headset];
        if (m_Headset == 2)   // Vive Pro 2: SteamVR draws about 1.17 × the panel resolution (lens distortion)
        {
            int render = Mathf.RoundToInt(m_ViveRes * 2868f / 2448f);
            eye = new Vector2Int(render, render);
        }
        bool vr = true;   // always a headset
        float scale = urp != null ? urp.renderScale : 1f;
        long px = (long)(eye.x * scale) * (long)(eye.y * scale) * (vr ? 2 : 1);
        int msaa = urp != null ? Mathf.Max(1, urp.msaaSampleCount) : 1;
        int colorBytes = urp != null && urp.supportsHDR ? 4 : 4;   // R11G11B10 for HDR, RGBA8 otherwise: both 4 bytes
        long swap = vr ? px * 4 * 3 : px * 4 * 2;                 // the headset's (or screen's) images, triple / double buffered
        long color = px * colorBytes * msaa + (msaa > 1 ? px * colorBytes : 0);
        long depth = px * 4 * msaa;
        long opaque = urp != null && urp.supportsCameraOpaqueTexture ? px * colorBytes / (urp.opaqueDownsampling == Downsampling.None ? 1 : urp.opaqueDownsampling == Downsampling._2xBilinear ? 4 : 16) : 0;
        long depthTex = urp != null && urp.supportsCameraDepthTexture ? px * 4 : 0;
        long post = px * colorBytes;                               // post-processing / final copy
        long mirror = vr ? 1920L * 1080 * 4 * 2 : 0;               // the desktop window showing the headset view
        long targets = swap + color + depth + opaque + depthTex + post + mirror;
        string M(long b) => (b / (double)MB).ToString("0") + " MB";
        m_TargetLines = new[]
        {
            (vr ? "Eye images (" + eye.x + " × " + eye.y + " per eye × 2, ×3 buffers)" : "Screen images (" + eye.x + " × " + eye.y + ", ×2 buffers)") + ": " + M(swap),
            "Colour" + (msaa > 1 ? " (MSAA " + msaa + "×, + resolve)" : "") + (urp != null && urp.supportsHDR ? ", HDR" : "") + ": " + M(color),
            "Depth" + (msaa > 1 ? " (MSAA " + msaa + "×)" : "") + ": " + M(depth),
            "Opaque Texture copy" + (opaque > 0 ? "" : " (off)") + ": " + M(opaque),
            "Depth Texture copy" + (depthTex > 0 ? "" : " (off)") + ": " + M(depthTex),
            "Post-processing / final copy: " + M(post),
            vr ? "Desktop window showing the headset view: " + M(mirror) : null,
            scale != 1f ? "Render Scale " + scale.ToString("0.##") + " is included." : null,
        }.Where(l => l != null).ToArray();

        m_Parts.Add(new Part { name = "Textures (material)", bytes = texMat, color = new Color(0.36f, 0.62f, 0.98f), tip = "Material and terrain textures, compressed, mipmaps included." });
        m_Parts.Add(new Part { name = "Textures (lightmaps, probes, sky)", bytes = texLight, color = new Color(0.98f, 0.78f, 0.25f), tip = "Baked lightmaps, reflection probes and the skybox." });
        m_Parts.Add(new Part { name = "Meshes", bytes = meshBytes, color = new Color(0.35f, 0.78f, 0.45f), tip = "Vertices and triangles of every mesh used, plus a copy per animated character." });
        m_Parts.Add(new Part { name = "Shadow maps", bytes = shadows, color = new Color(0.65f, 0.5f, 0.9f), tip = "Real-time shadows (URP shadow resolution). Fully baked lights need none." });
        m_Parts.Add(new Part { name = "Render Targets", bytes = targets, color = new Color(0.95f, 0.45f, 0.4f), tip = "The images the frame is drawn into, for the headset chosen above." });
        m_Parts.Add(new Part { name = "Unity, headset runtime, Windows", bytes = k_Overhead, color = new Color(0.55f, 0.55f, 0.55f), tip = "An average: Unity's own buffers, the headset software and the desktop." });
        Repaint();
    }

    // ------------------------------------------------------------------ GUI

    static string Size(long b) => b >= 1L << 30 ? (b / (double)(1L << 30)).ToString("0.00") + " GB" : (b / (double)MB).ToString(b < 10 * MB ? "0.0" : "0") + " MB";

    void OnGUI()
    {
        if (m_Help == null || m_SelectLow == null)   // also after a recompile with the window open
        {
            m_Help = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(6, 6, 8, 8), wordWrap = true, fontSize = 11 };   // padding
            m_Right = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight };
            m_SelectLow = new GUIStyle(EditorStyles.miniButton);   // the textures' Select, 1 pt lower
            m_SelectLow.margin = new RectOffset(m_SelectLow.margin.left, m_SelectLow.margin.right, m_SelectLow.margin.top + 1, Mathf.Max(0, m_SelectLow.margin.bottom - 1));
        }
        VRgardenStyles.Banner("GPU Memory Budget Estimator", "How much graphics card memory the open scene will need in VR, part by part.");
        m_Page = EditorGUILayout.BeginScrollView(m_Page);

        VRgardenStyles.BeginSection("1. Where it will run", "The graphics card memory (VRAM) of the PC, and the headset: it decides the size of the images drawn each frame.");
        EditorGUI.BeginChangeCheck();
        m_Card = Mathf.Clamp(m_Card, 0, k_Cards.Length - 1);
        m_Headset = Mathf.Clamp(m_Headset, 0, k_Headsets.Length - 1);
        int card = m_Card;
        m_Card = EditorGUILayout.Popup(new GUIContent("Graphics card memory", "The PC the scene will run on. Windows: Task Manager › Performance › GPU › Dedicated GPU memory."), m_Card, k_Cards);
        if (m_Card != card) m_Headset = k_CardHeadset[m_Card];   // another PC: its usual headset (can still be changed below)
        m_Headset = EditorGUILayout.Popup(new GUIContent("Headset", "The headset decides how big the images are that the PC's graphics card draws for each eye. They are stored in the PC's graphics memory, not in the headset (also with Link)."), m_Headset, k_Headsets);
        if (m_Headset == 2)
        {
            m_ViveRes = EditorGUILayout.IntSlider(new GUIContent("Resolution per eye", "VIVE Console › Display: 2448 × 2448 is the maximum. A lower resolution makes the images the PC draws smaller (and the frame rate higher)."), m_ViveRes, 1900, 2448);
            int render = Mathf.RoundToInt(m_ViveRes * 2868f / 2448f);
            GUILayout.Label("   " + m_ViveRes + " × " + m_ViveRes + " per eye: SteamVR draws about " + render + " × " + render + " (lens distortion).", EditorStyles.miniLabel);
        }
        if (EditorGUI.EndChangeCheck()) Scan();
        GUILayout.Space(4);
        if (GUILayout.Button(new GUIContent("Scan again", "Measure the open scene (" + m_Scene + ") again, after changes."), GUILayout.Width(90))) Scan();
        VRgardenStyles.EndSection();

        // ---- 2. Total
        long total = m_Parts.Sum(p => p.bytes);
        long budget = (long)k_CardGB[m_Card] << 30;
        long usable = (long)(budget * 0.9);   // Windows and Unity keep about 10 % back
        float share = total / (float)usable;
        VRgardenStyles.BeginSection("2. Total", "All the parts below, against about 90 % of the graphics card's memory (Windows and the driver keep the rest).");
        var col = share < 0.6f ? new Color(0.35f, 0.78f, 0.35f) : share < 0.85f ? new Color(0.98f, 0.62f, 0.15f) : new Color(0.92f, 0.3f, 0.3f);
        var old = GUI.contentColor; GUI.contentColor = col;
        GUILayout.Label("≈ " + Size(total) + "  of " + Size(usable) + " usable  (" + (share * 100).ToString("0") + " %)", new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 });
        GUI.contentColor = old;
        Bar(usable);
        GUILayout.Space(4);
        foreach (var p in m_Parts) PartRow(p, total);
        if (share >= 0.6f)   // a note only when it gets full
        {
        GUILayout.Space(2);
        GUILayout.Label(new GUIContent(share < 0.85f ? "Getting full: other apps and spikes can push it over. Reduce the biggest textures below." : "Too much for this graphics card: it may stutter or crash (as with the 2-million-triangle model). Reduce the biggest textures and meshes below.",
            EditorGUIUtility.IconContent(share < 0.85f ? "console.infoicon" : "console.warnicon").image), m_Help);
        }
        VRgardenStyles.EndSection();

        // ---- 3. Textures
        var bigTex = m_Textures.Where(t => (long)t.tex.width * t.tex.height >= 2048L * 2048).ToList();
        VRgardenStyles.BeginSection("3. Textures" + (bigTex.Count > 0 ? " (" + Size(bigTex.Sum(t => t.bytes)) + " out of " + Size(m_Textures.Sum(t => t.bytes)) + ")" : ""), "Only the textures of 2048 × 2048 and bigger, biggest first, in their compressed format for the current build target (" + EditorUserBuildSettings.activeBuildTarget + "). All textures are counted in the total above.");
        if (bigTex.Count == 0) GUILayout.Label("No texture of 2048 × 2048 or bigger.", EditorStyles.miniLabel);
        else
        {
            m_ShowTex = EditorGUILayout.Foldout(m_ShowTex, "Show the list", true);   // only when there is something to show
        }
        if (m_ShowTex && bigTex.Count > 0)
        {
            foreach (var t in bigTex.Take(25))
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(Size(t.bytes), m_Right, GUILayout.Width(62));
                    GUILayout.Label(new GUIContent(t.label ?? t.tex.name, t.label != null ? t.count + " textures of the skybox material (" + t.select.name + ")" : t.kind), GUILayout.MinWidth(60));
                    GUILayout.Label((t.count > 1 ? t.count + " × " : "") + t.tex.width + "×" + t.tex.height + (t.count == 1 && t.tex is Texture2D t2 ? " " + t2.format : ""), EditorStyles.miniLabel, GUILayout.Width(130));
                    var pick = t.select != null ? t.select : t.tex;
                    if (GUILayout.Button(new GUIContent("Select", t.select != null ? "Show the skybox material: lower Max Size of its textures to make it smaller." : "Show the texture: lower Max Size in its import settings to make it smaller."), m_SelectLow, GUILayout.Width(50))) { Selection.activeObject = pick; EditorGUIUtility.PingObject(pick); }
                }
            if (bigTex.Count > 25) GUILayout.Label("… and " + (bigTex.Count - 25) + " more.", EditorStyles.miniLabel);
        }
        VRgardenStyles.EndSection();

        // ---- 4. Meshes
        var bigMesh = m_Meshes.Where(m => m.tris > 500000).ToList();
        VRgardenStyles.BeginSection("4. Meshes" + (bigMesh.Count > 0 ? " (" + Size(bigMesh.Sum(m => m.bytes)) + " for " + bigMesh.Count + " mesh" + (bigMesh.Count == 1 ? "" : "es") + ")" : ""), "Only the meshes with more than 500,000 triangles, biggest first. A mesh used many times is stored once. All meshes are counted in the total above.");
        if (bigMesh.Count == 0) GUILayout.Label("No mesh over 500,000 triangles.", EditorStyles.miniLabel);
        else
        {
            m_ShowMesh = EditorGUILayout.Foldout(m_ShowMesh, "Show the list", true);
        }
        if (m_ShowMesh && bigMesh.Count > 0)
        {
            foreach (var m in bigMesh.Take(20))
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(Size(m.bytes), m_Right, GUILayout.Width(62));
                    GUILayout.Label(new GUIContent(m.mesh.name + (m.skinned ? " (animated)" : ""), m.users.Count + " object(s)"), GUILayout.MinWidth(60));
                    GUILayout.Label((m.tris / 1000f).ToString(m.tris < 10000 ? "0.0" : "0") + "k tris · ×" + m.users.Count, EditorStyles.miniLabel, GUILayout.Width(110));
                    if (GUILayout.Button(new GUIContent("Select", "Select the objects in the scene that use this mesh."), EditorStyles.miniButton, GUILayout.Width(50))) { Selection.objects = m.users.Where(u => u != null).ToArray(); if (m.users.Count > 0 && m.users[0] != null) EditorGUIUtility.PingObject(m.users[0]); }
                }
            if (bigMesh.Count > 20) GUILayout.Label("… and " + (bigMesh.Count - 20) + " more.", EditorStyles.miniLabel);
        }
        VRgardenStyles.EndSection();

        // ---- 5. Shadow maps
        VRgardenStyles.BeginSection("5. Shadow maps", "Real-time shadows are drawn into shadow maps, set in the Render Pipeline Asset › Lighting. Lights set to Baked need none.");
        if (m_Urp == null) GUILayout.Label("No URP Render Pipeline Asset in use.", EditorStyles.miniLabel);
        else
        {
            ShadowRow(m_Urp.name, "The Render Pipeline Asset in use: its Lighting section holds the shadow settings.", null);
            ShadowRow("Main light shadow resolution (" + m_Urp.mainLightShadowmapResolution + ")", "Render Pipeline Asset › Lighting › Main Light › Shadow Resolution: the sun's shadows.",
                m_Urp.supportsMainLightShadows ? (m_ShadowMain > 0 ? Size(m_ShadowMain) : "0 MB (no real-time sun casts shadows)") : "off");
            ShadowRow("Add. light shadow resolution (" + m_Urp.additionalLightsShadowmapResolution + ")", "Render Pipeline Asset › Lighting › Additional Lights › Shadow Atlas Resolution: shadows of spot and point lights.",
                m_Urp.supportsAdditionalLightShadows ? (m_ShadowAdd > 0 ? Size(m_ShadowAdd) : "0 MB (no real time light)") : "off");
        }
        VRgardenStyles.EndSection();

        // ---- 6. Render targets
        VRgardenStyles.BeginSection("6. Render targets", "The images the frame is drawn into: they depend on the headset and the Render Pipeline Asset (MSAA, HDR, Render Scale, Opaque/Depth Texture).");
        foreach (var l in m_TargetLines) GUILayout.Label("• " + l, EditorStyles.wordWrappedLabel);
        VRgardenStyles.EndSection();

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("GPU Resident Drawer Helper", "Open Tools › Performance › GPU Resident Drawer Helper: let the graphics card draw many copies of the same objects at once."), GUILayout.Width(185)))
                EditorApplication.ExecuteMenuItem("Tools/Performance/GPU Resident Drawer Helper");
            if (GUILayout.Button(new GUIContent("Instancing Check", "Open Tools › Optimise › Instancing Check: find objects with GPU Instancing that are marked Batching Static."), GUILayout.Width(130)))
                EditorApplication.ExecuteMenuItem("Tools/Optimise/Instancing Check");
        }
        GUILayout.Space(4);
        GUILayout.Label(new GUIContent("This is an estimate. For exact numbers, make a Development Build (Tools › Utils › Build VR App), run it on the PC and take a snapshot with Window › Analysis › Memory Profiler.", EditorGUIUtility.IconContent("console.infoicon").image), m_Help);
        EditorGUILayout.EndScrollView();
    }

    /// <summary>A line of the Shadow maps section: label, size, and Select (the Render Pipeline Asset).</summary>
    void ShadowRow(string label, string tip, string size)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(new GUIContent(label + (size != null ? ": " + size : ""), tip), size == null ? EditorStyles.boldLabel : EditorStyles.label, GUILayout.MinWidth(60));
            if (GUILayout.Button(new GUIContent("Select", "Select " + m_Urp.name + " (open its Lighting section in the Inspector)."), EditorStyles.miniButton, GUILayout.Width(50)))
            { Selection.activeObject = m_Urp; EditorGUIUtility.PingObject(m_Urp); }
        }
    }

    void Bar(long usable)
    {
        var r = GUILayoutUtility.GetRect(10, 18, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.25f));
        float x = r.x;
        foreach (var p in m_Parts)
        {
            float w = Mathf.Min(r.xMax - x, r.width * p.bytes / (float)usable);
            if (w <= 0) continue;
            EditorGUI.DrawRect(new Rect(x, r.y, w, r.height), p.color);
            x += w;
        }
    }

    void PartRow(Part p, long total)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            var sw = GUILayoutUtility.GetRect(12, 12, GUILayout.Width(12), GUILayout.Height(16));
            EditorGUI.DrawRect(new Rect(sw.x, sw.y + 5, 10, 10), p.color);   // colour square, level with the text
            GUILayout.Label(new GUIContent(p.name, p.tip), GUILayout.MinWidth(120));
            GUILayout.Label(Size(p.bytes), m_Right, GUILayout.Width(80));
            GUILayout.Label(total > 0 ? (p.bytes * 100f / total).ToString("0") + " %" : "", m_Right, GUILayout.Width(44));
        }
    }
}
