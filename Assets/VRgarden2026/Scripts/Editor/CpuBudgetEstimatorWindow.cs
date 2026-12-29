using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Estimates how much of the processor's (CPU) time per frame the open scene will need in VR, part by part:
/// draw calls, real-time shadows, scripts, animation, physics, particles / UI / audio, extra cameras and probes,
/// against the time one frame lasts at the headset's refresh rate. Lists what costs the most, with Select.
/// A rough estimate for a recent desktop CPU: measure a Development Build with the Profiler for exact numbers.
/// </summary>
public class CpuBudgetEstimatorWindow : EditorWindow
{
    class Part { public string name, tip; public float ms; public Color color; }
    class Item { public string name, tip; public float ms; public List<Object> objects = new List<Object>(); }

    static readonly string[] k_Rates = { "72 Hz (Quest)", "80 Hz", "90 Hz (Quest, Vive Pro 2)", "120 Hz (Quest 3, Vive Pro 2)" };
    static readonly int[] k_Hz = { 72, 80, 90, 120 };
    const float k_Base = 2.0f;      // Unity's own work, the XR runtime and the compositor (about)
    const float k_Visible = 0.6f;   // share of the scene in view at a time (the rest is culled)

    [SerializeField] int m_Rate = 2;
    readonly List<Part> m_Parts = new List<Part>();
    readonly List<Item> m_ManyMats = new List<Item>(), m_Shadows = new List<Item>(), m_Scripts = new List<Item>(),
                        m_AlwaysAnim = new List<Item>(), m_BigMeshCols = new List<Item>(), m_Others = new List<Item>();
    string m_Scene;
    UniversalRenderPipelineAsset m_Urp;
    int m_Renderers, m_Slots, m_Draws, m_ScriptCount, m_Animators, m_Skinned, m_Bodies, m_Kinematic, m_Colliders, m_MeshCols;
    long m_SkinVerts;
    float m_Steps, m_SceneDrawMs;
    bool m_Srp, m_StaticBatch, m_Grd, m_GpuSkin;
    bool m_ShowMats = true, m_ShowScripts = true, m_ShowAnim = true, m_ShowCols = true;
    Vector2 m_Page;
    GUIStyle m_Help, m_Right, m_MsAfter;

    [MenuItem("Tools/Performance/CPU Budget Estimator", false, -999987)]
    static void Open()
    {
        var w = GetWindow<CpuBudgetEstimatorWindow>("CPU Budget Estimator");
        w.minSize = new Vector2(460, 600);
        w.Scan();
    }

    void OnEnable() => Scan();

    // ------------------------------------------------------------------ measuring

    /// <summary>All components of a type on active game objects of the open scenes.</summary>
    static List<T> All<T>() where T : Component
    {
        var list = new List<T>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (!s.isLoaded) continue;
            foreach (var root in s.GetRootGameObjects()) list.AddRange(root.GetComponentsInChildren<T>(false));
        }
        return list;
    }

    static readonly Dictionary<Type, Vector2Int> s_Calls = new Dictionary<Type, Vector2Int>();
    /// <summary>x = Update + LateUpdate methods, y = FixedUpdate, declared by the script or its base classes.</summary>
    static Vector2Int Calls(Type t)
    {
        if (s_Calls.TryGetValue(t, out var c)) return c;
        const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        bool u = false, l = false, fx = false;
        for (var b = t; b != null && b != typeof(MonoBehaviour); b = b.BaseType)
        {
            u |= b.GetMethod("Update", f, null, Type.EmptyTypes, null) != null;
            l |= b.GetMethod("LateUpdate", f, null, Type.EmptyTypes, null) != null;
            fx |= b.GetMethod("FixedUpdate", f, null, Type.EmptyTypes, null) != null;
        }
        c = new Vector2Int((u ? 1 : 0) + (l ? 1 : 0), fx ? 1 : 0);
        s_Calls[t] = c;
        return c;
    }

    static long Triangles(Mesh m)
    {
        long n = 0;
        for (int i = 0; i < m.subMeshCount; i++) if (m.GetTopology(i) == MeshTopology.Triangles) n += (long)m.GetIndexCount(i) / 3;
        return n;
    }

    static bool GpuSkinning()
    {
        var p = typeof(PlayerSettings).GetProperty("meshDeformation", BindingFlags.Static | BindingFlags.Public);
        if (p != null) { try { return Convert.ToInt32(p.GetValue(null)) != 0; } catch { } }   // 0 = CPU
        p = typeof(PlayerSettings).GetProperty("gpuSkinning", BindingFlags.Static | BindingFlags.Public);
        if (p != null) { try { return (bool)p.GetValue(null); } catch { } }
        return true;
    }

    static Item NewItem(string name, string tip, float ms, IEnumerable<Object> objs)
    {
        var it = new Item { name = name, tip = tip, ms = ms };
        it.objects.AddRange(objs);
        return it;
    }

    void Scan()
    {
        m_Scene = SceneManager.GetActiveScene().name;
        m_Rate = Mathf.Clamp(m_Rate, 0, k_Hz.Length - 1);
        int hz = k_Hz[m_Rate];
        m_Parts.Clear(); m_ManyMats.Clear(); m_Shadows.Clear(); m_Scripts.Clear(); m_AlwaysAnim.Clear(); m_BigMeshCols.Clear(); m_Others.Clear();

        m_Urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        m_Srp = m_Urp != null && m_Urp.useSRPBatcher;
        m_Grd = m_Urp != null && m_Urp.gpuResidentDrawerMode != GPUResidentDrawerMode.Disabled;
        m_StaticBatch = PlayerSettings.GetStaticBatchingForPlatform(EditorUserBuildSettings.activeBuildTarget);
        float perDraw = m_Srp ? 0.002f : 0.006f;   // ms per draw call (SRP Batcher makes each one cheaper)

        // ---- draw calls
        var rends = All<Renderer>().Where(r => r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer)).ToList();
        var slotsOf = new Dictionary<Renderer, int>();
        int dynamicSlots = 0;
        var staticMats = new HashSet<Material>();
        var grdPairs = new HashSet<(Mesh, Material)>();
        foreach (var r in rends)
        {
            Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
            var mats = r.sharedMaterials;
            int slots = mesh != null ? Mathf.Min(mats.Length, Mathf.Max(1, mesh.subMeshCount)) : mats.Length;
            slotsOf[r] = slots;
            bool isStatic = GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.BatchingStatic);
            if (m_Grd && r is MeshRenderer) { for (int i = 0; i < slots; i++) grdPairs.Add((mesh, mats[i])); }
            else if (m_StaticBatch && isStatic && r is MeshRenderer) { for (int i = 0; i < slots; i++) staticMats.Add(mats[i]); }
            else dynamicSlots += slots;
        }
        m_Renderers = rends.Count;
        m_Slots = slotsOf.Values.Sum();
        m_Draws = dynamicSlots + staticMats.Count + grdPairs.Count;
        m_SceneDrawMs = (dynamicSlots + staticMats.Count * 2 + grdPairs.Count) * perDraw * k_Visible + rends.Count * 0.0002f;
        foreach (var r in rends.Where(r => slotsOf[r] >= 4).OrderByDescending(r => slotsOf[r]))
            m_ManyMats.Add(NewItem(r.name, slotsOf[r] + " materials: one draw call each.", slotsOf[r] * perDraw * k_Visible, new Object[] { r.gameObject }));

        // ---- real-time shadows
        float shadowMs = 0;
        var casters = rends.Where(r => r.shadowCastingMode != ShadowCastingMode.Off).ToList();
        int casterSlots = casters.Sum(r => slotsOf[r]);
        var lights = All<Light>().Where(l => l.enabled && l.shadows != LightShadows.None && l.lightmapBakeType != LightmapBakeType.Baked).ToList();
        Light sun = RenderSettings.sun != null && lights.Contains(RenderSettings.sun) ? RenderSettings.sun : lights.Where(l => l.type == LightType.Directional).OrderByDescending(l => l.intensity).FirstOrDefault();
        if (m_Urp != null)
            foreach (var l in lights)
            {
                if (l.type == LightType.Directional)
                {
                    if (l != sun || !m_Urp.supportsMainLightShadows) continue;
                    int cascades = m_Urp.shadowCascadeCount;
                    float ms = casterSlots * cascades * perDraw * 0.5f;
                    shadowMs += ms;
                    m_Shadows.Add(NewItem(l.name + " (sun, " + cascades + " cascade" + (cascades == 1 ? "" : "s") + ")", "Every object casting shadows is drawn again for each cascade. Fewer cascades (Render Pipeline Asset › Shadows) or Mode: Baked make it lighter.", ms, new Object[] { l.gameObject }));
                }
                else if ((l.type == LightType.Spot || l.type == LightType.Point) && m_Urp.supportsAdditionalLightShadows)
                {
                    var sphere = new Bounds(l.transform.position, Vector3.one * l.range * 2);
                    int near = casters.Where(r => r.bounds.Intersects(sphere)).Sum(r => slotsOf[r]);
                    int faces = l.type == LightType.Point ? 6 : 1;
                    float ms = near * faces * perDraw;
                    shadowMs += ms;
                    m_Shadows.Add(NewItem(l.name + " (" + (faces == 6 ? "point, 6 sides" : "spot") + ", " + near + " draws)", faces == 6 ? "A point light draws the objects around it 6 times (one per side). Set it to Baked, or Shadow Type: No Shadows." : "A spot light draws the objects in its cone again. Set it to Baked, or Shadow Type: No Shadows.", ms, new Object[] { l.gameObject }));
                }
            }
        m_Shadows.Sort((a, b) => b.ms.CompareTo(a.ms));

        // ---- physics steps per frame
        m_Steps = (1f / hz) / Mathf.Max(0.001f, Time.fixedDeltaTime);

        // ---- scripts
        float scriptMs = 0;
        m_ScriptCount = 0;
        var byType = new Dictionary<Type, Item>();
        foreach (var mb in All<MonoBehaviour>())
        {
            if (mb == null || !mb.enabled) continue;
            var c = Calls(mb.GetType());
            if (c.x == 0 && c.y == 0) continue;
            float ms = c.x * 0.003f + c.y * 0.003f * m_Steps;
            scriptMs += ms;
            m_ScriptCount++;
            if (!byType.TryGetValue(mb.GetType(), out var it)) byType[mb.GetType()] = it = new Item { name = mb.GetType().Name, tip = "Runs code every frame" + (c.y > 0 ? " (FixedUpdate: every physics step)" : "") + "." };
            it.ms += ms;
            it.objects.Add(mb.gameObject);
        }
        m_Scripts.AddRange(byType.Values.OrderByDescending(i => i.ms));
        foreach (var it in m_Scripts) it.name += " ×" + it.objects.Count;

        // ---- animation and skinning
        float animMs = 0;
        var animators = All<Animator>().Where(a => a.enabled).ToList();
        m_Animators = animators.Count;
        var always = new List<Animator>();
        foreach (var a in animators)
        {
            bool alwaysOn = a.cullingMode == AnimatorCullingMode.AlwaysAnimate;
            animMs += (a.isHuman ? 0.03f : 0.012f) * (alwaysOn ? 1 : k_Visible);
            if (alwaysOn) always.Add(a);
        }
        foreach (var a in always) m_AlwaysAnim.Add(NewItem(a.name, "Culling Mode: Always Animate: it is updated even when nobody sees it.", (a.isHuman ? 0.03f : 0.012f) * (1 - k_Visible), new Object[] { a.gameObject }));
        var skinned = All<SkinnedMeshRenderer>().Where(s => s.enabled && s.sharedMesh != null).ToList();
        m_Skinned = skinned.Count;
        m_SkinVerts = skinned.Sum(s => (long)s.sharedMesh.vertexCount);
        long bones = skinned.Sum(s => (long)s.bones.Length);
        m_GpuSkin = GpuSkinning();
        animMs += m_GpuSkin ? m_Skinned * 0.005f + bones * 0.00005f : m_SkinVerts * 0.000004f + bones * 0.0001f;

        // ---- physics
        var bodies = All<Rigidbody>();
        m_Bodies = bodies.Count(b => !b.isKinematic);
        m_Kinematic = bodies.Count - m_Bodies;
        var cols = All<Collider>().Where(c => c.enabled).ToList();
        m_Colliders = cols.Count;
        var meshCols = cols.OfType<MeshCollider>().Where(m => m.sharedMesh != null).ToList();
        m_MeshCols = meshCols.Count;
        long colTris = 0;
        foreach (var mc in meshCols)
        {
            long t = Triangles(mc.sharedMesh);
            colTris += t;
            if (t > 100000) m_BigMeshCols.Add(NewItem(mc.name + " (" + (t / 1000) + "k tris)", "A Mesh Collider with many triangles: contacts and raycasts (VR hands, rays) get slower. A Box Collider or a simplified mesh is lighter.", t * 0.0000002f * Mathf.Max(1, m_Steps), new Object[] { mc.gameObject }));
        }
        m_BigMeshCols.Sort((a, b) => b.ms.CompareTo(a.ms));
        float physicsMs = (0.05f + m_Bodies * 0.01f + m_Kinematic * 0.003f + m_Colliders * 0.0005f + colTris * 0.0000002f) * Mathf.Max(1, m_Steps);

        // ---- particles, UI, audio
        float otherMs = 0;
        var ps = All<ParticleSystem>();
        if (ps.Count > 0)
        {
            float ms = ps.Sum(p => 0.02f + Mathf.Min(p.main.maxParticles, 2000) * 0.00002f);
            otherMs += ms;
            m_Others.Add(NewItem("Particle systems ×" + ps.Count, "Each one is simulated every frame. Lower Max Particles, or turn off the ones far away.", ms, ps.Select(p => (Object)p.gameObject)));
        }
        var canvases = All<Canvas>().Where(c => c.enabled && c.isRootCanvas).ToList();
        if (canvases.Count > 0)
        {
            int elems = canvases.Sum(c => c.GetComponentsInChildren<CanvasRenderer>(false).Length);
            float ms = canvases.Count * 0.02f + elems * 0.001f;
            otherMs += ms;
            m_Others.Add(NewItem("Canvases ×" + canvases.Count + " (" + elems + " UI elements)", "A canvas rebuilds when one of its elements changes. Put text that changes often on its own canvas.", ms, canvases.Select(c => (Object)c.gameObject)));
        }
        var audio = All<AudioSource>().Where(a => a.enabled).ToList();
        if (audio.Count > 0)
        {
            float ms = audio.Count * 0.005f;
            otherMs += ms;
            m_Others.Add(NewItem("Audio sources ×" + audio.Count, "Each playing sound is mixed every frame (3D sounds cost a bit more).", ms, audio.Select(a => (Object)a.gameObject)));
        }

        // ---- extra cameras and real-time reflection probes (they draw the scene again)
        float extraMs = 0;
        var cams = All<Camera>().Where(c => c.enabled).ToList();
        var main = cams.FirstOrDefault(c => c.CompareTag("MainCamera") && c.targetTexture == null) ?? cams.FirstOrDefault(c => c.targetTexture == null);
        var extra = cams.Where(c => c != main).ToList();
        if (extra.Count > 0)
        {
            float ms = extra.Count * m_SceneDrawMs * 0.8f;
            extraMs += ms;
            m_Others.Add(NewItem("Extra cameras ×" + extra.Count, "Each camera draws the scene again (mirrors, screens, minimaps). Turn off the ones not needed, or use a lower Culling Mask.", ms, extra.Select(c => (Object)c.gameObject)));
        }
        var probes = All<ReflectionProbe>().Where(p => p.enabled && p.mode == ReflectionProbeMode.Realtime && p.refreshMode == ReflectionProbeRefreshMode.EveryFrame).ToList();
        if (probes.Count > 0)
        {
            float ms = probes.Count * m_SceneDrawMs * 6 * 0.5f;
            extraMs += ms;
            m_Others.Add(NewItem("Real-time reflection probes ×" + probes.Count, "Refreshed every frame: the scene is drawn 6 more times for each. Set Type: Baked, or Refresh Mode: On Awake.", ms, probes.Select(p => (Object)p.gameObject)));
        }
        m_Others.Sort((a, b) => b.ms.CompareTo(a.ms));

        m_Parts.Add(new Part { name = "Draw calls", tip = "Preparing each object and material for the graphics card.", ms = m_SceneDrawMs, color = new Color(0.30f, 0.60f, 0.95f) });
        m_Parts.Add(new Part { name = "Real-time shadows", tip = "Objects drawn again into the shadow maps.", ms = shadowMs, color = new Color(0.62f, 0.45f, 0.90f) });
        m_Parts.Add(new Part { name = "Scripts (every frame)", tip = "Update, LateUpdate and FixedUpdate. Counted at a light cost each: heavy code can take much more.", ms = scriptMs, color = new Color(0.35f, 0.78f, 0.45f) });
        m_Parts.Add(new Part { name = "Animation and skinning", tip = "Animators and animated (skinned) meshes.", ms = animMs, color = new Color(0.98f, 0.62f, 0.15f) });
        m_Parts.Add(new Part { name = "Physics", tip = "Rigidbodies and colliders, " + m_Steps.ToString("0.#") + " physics step(s) per frame.", ms = physicsMs, color = new Color(0.92f, 0.35f, 0.35f) });
        m_Parts.Add(new Part { name = "Particles, UI, audio", tip = "Particle systems, canvases and audio sources.", ms = otherMs, color = new Color(0.95f, 0.85f, 0.30f) });
        m_Parts.Add(new Part { name = "Extra cameras and probes", tip = "Cameras and real-time reflection probes that draw the scene again.", ms = extraMs, color = new Color(0.95f, 0.50f, 0.75f) });
        m_Parts.Add(new Part { name = "Unity, VR runtime", tip = "Unity's own work, the headset runtime and the compositor (about).", ms = k_Base, color = new Color(0.55f, 0.55f, 0.55f) });
        Repaint();
    }

    // ------------------------------------------------------------------ GUI

    static string Ms(float ms) => ms.ToString(ms < 0.1f ? "0.00" : "0.0") + " ms";

    void OnGUI()
    {
        if (m_Help == null)
        {
            m_Help = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(6, 6, 8, 8), wordWrap = true, fontSize = 11 };   // padding
            m_Right = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight };
        }
        VRgardenStyles.Banner("CPU Budget Estimator", "How much processor time per frame the open scene will need in VR, part by part.");
        m_Page = EditorGUILayout.BeginScrollView(m_Page);

        // ---- 1
        VRgardenStyles.BeginSection("1. Where it will run", "The headset's refresh rate decides how long one frame can last.");
        m_Rate = Mathf.Clamp(m_Rate, 0, k_Hz.Length - 1);
        EditorGUI.BeginChangeCheck();
        m_Rate = EditorGUILayout.Popup(new GUIContent("Refresh rate", "Quest: Meta app › Devices › Graphics Preferences. Vive Pro 2: SteamVR › Settings › Video. 90 Hz leaves 11.1 ms per frame."), m_Rate, k_Rates);
        if (EditorGUI.EndChangeCheck()) Scan();
        GUILayout.Space(4);
        if (GUILayout.Button(new GUIContent("Scan again", "Measure the open scene (" + m_Scene + ") again, after changes."), GUILayout.Width(90))) Scan();
        VRgardenStyles.EndSection();

        // ---- 2. Total
        float frame = 1000f / k_Hz[m_Rate];
        float total = m_Parts.Sum(p => p.ms);
        float share = total / frame;
        VRgardenStyles.BeginSection("2. Total", "All the parts below, against the time of one frame. If it is over, the headset drops frames: the image stutters or lags.");
        var col = share < 0.6f ? new Color(0.35f, 0.78f, 0.35f) : share < 0.85f ? new Color(0.98f, 0.62f, 0.15f) : new Color(0.92f, 0.3f, 0.3f);
        var old = GUI.contentColor; GUI.contentColor = col;
        GUILayout.Label("≈ " + Ms(total) + "  of " + frame.ToString("0.0") + " ms per frame  (" + (share * 100).ToString("0") + " %)", new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 });
        GUI.contentColor = old;
        Bar(frame);
        GUILayout.Space(4);
        foreach (var p in m_Parts) PartRow(p, total);
        if (share >= 0.6f)
        {
            GUILayout.Space(2);
            GUILayout.Label(new GUIContent(share < 0.85f ? "Getting full: busy moments (many characters, physics) can push it over. Reduce the biggest parts." : "Too much for this refresh rate: the headset will drop frames. Reduce the biggest parts below, or choose a lower refresh rate.",
                EditorGUIUtility.IconContent(share < 0.85f ? "console.infoicon" : "console.warnicon").image), m_Help);
        }
        VRgardenStyles.EndSection();

        // ---- 3. Draw calls
        VRgardenStyles.BeginSection("3. Draw calls (" + m_Draws + ")", "One draw call per object and material, fewer with static batching or the GPU Resident Drawer. About " + (k_Visible * 100).ToString("0") + " % of the scene is counted as in view.");
        GUILayout.Label(m_Renderers + " objects drawn, " + m_Slots + " material slots.", EditorStyles.label);
        SettingRow("SRP Batcher: " + (m_Srp ? "on" : "off"), m_Srp ? "Good: each draw call is cheaper (Render Pipeline Asset › Rendering)." : "Bad: turn it on in the Render Pipeline Asset › Rendering, it makes each draw call cheaper.", () => Pick(m_Urp), m_Srp ? k_Green : k_Red);
        bool sbGood = m_Grd ? !m_StaticBatch : m_StaticBatch;   // static batching helps, except with the GPU Resident Drawer
        SettingRow("Static batching: " + (m_StaticBatch ? "on" : "off"), sbGood ? (m_Grd ? "Good: off, as the GPU Resident Drawer needs." : "Good: objects marked Static that share a material are grouped (Project Settings › Player).")
            : (m_Grd ? "Turn it off: the GPU Resident Drawer skips objects that are statically batched (Project Settings › Player)." : "Turn it on (Project Settings › Player) and mark the objects that never move as Static: fewer draw calls."), () => SettingsService.OpenProjectSettings("Project/Player"), sbGood ? k_Green : k_Orange);
        SettingRow("GPU Resident Drawer: " + (m_Grd ? "on" : "off"), m_Grd ? "Good: the graphics card draws many copies of the same mesh at once." : "Could be better: it helps scenes with many copies of the same mesh (trees, chairs). Turn it on with the GPU Resident Drawer Helper below.", null, m_Grd ? k_Green : k_Orange);
        GUILayout.Space(3);
        if (GUILayout.Button(new GUIContent("GPU Resident Drawer Helper", "Open Tools › Performance › GPU Resident Drawer Helper to turn it on or off safely (with a backup of the Render Pipeline Asset)."), GUILayout.Width(185)))
            EditorApplication.ExecuteMenuItem("Tools/Performance/GPU Resident Drawer Helper");
        if (m_ManyMats.Count > 0)
        {
            m_ShowMats = EditorGUILayout.Foldout(m_ShowMats, "Objects with 4 materials or more (" + m_ManyMats.Count + ")", true);
            if (m_ShowMats) List(m_ManyMats, 15, "Select the object: fewer materials (or one texture atlas) means fewer draw calls.");
        }
        VRgardenStyles.EndSection();

        // ---- 4. Real-time shadows
        VRgardenStyles.BeginSection("4. Real-time shadows", "Lights set to Realtime or Mixed that cast shadows: the objects around them are drawn again. Lights set to Baked cost nothing here.");
        if (m_Shadows.Count == 0) GUILayout.Label("No real-time light casts shadows.", EditorStyles.miniLabel);
        else List(m_Shadows, 15, "Select the light.");
        VRgardenStyles.EndSection();

        // ---- 5. Scripts
        VRgardenStyles.BeginSection("5. Scripts (" + m_ScriptCount + " running every frame)", "Scripts with Update, LateUpdate or FixedUpdate, by script, from 0.01 ms (all are counted in the total). Counted at a light cost each: a heavy script can take much more (see the Profiler).");
        var heavy = m_Scripts.Where(i => i.ms >= 0.01f).ToList();   // only from 0.01 ms (all are counted in the total)
        if (heavy.Count == 0) GUILayout.Label(m_Scripts.Count == 0 ? "No script runs every frame." : "No script over 0.01 ms.", EditorStyles.miniLabel);
        else
        {
            m_ShowScripts = EditorGUILayout.Foldout(m_ShowScripts, "Show the list", true);
            if (m_ShowScripts) List(heavy, 15, "Select the game objects with this script.");
        }
        VRgardenStyles.EndSection();

        // ---- 6. Animation
        VRgardenStyles.BeginSection("6. Animation (" + m_Animators + " Animator" + (m_Animators == 1 ? "" : "s") + ", " + m_Skinned + " skinned mesh" + (m_Skinned == 1 ? "" : "es") + ")", "Characters cost the most: their bones are computed every frame.");
        SettingRow("GPU skinning: " + (m_GpuSkin ? "on" : "off"), m_GpuSkin ? "Good: the graphics card moves the vertices of animated meshes (Project Settings › Player)." : "Bad: the processor moves " + m_SkinVerts.ToString("N0") + " vertices every frame. Turn GPU skinning on (Project Settings › Player).", () => SettingsService.OpenProjectSettings("Project/Player"), m_GpuSkin ? k_Green : k_Red);
        if (m_AlwaysAnim.Count > 0)
        {
            m_ShowAnim = EditorGUILayout.Foldout(m_ShowAnim, "Always Animate, even when not seen (" + m_AlwaysAnim.Count + ")", true);
            if (m_ShowAnim)
            {
                List(m_AlwaysAnim, 15, "Select the Animator.");
                if (GUILayout.Button(new GUIContent("Set all to Cull Update Transforms", "Animators not seen by the camera stop computing their bones (Undo works). Keep Always Animate for characters that must stay in sync off screen."), GUILayout.Width(220)))
                {
                    var anims = m_AlwaysAnim.SelectMany(i => i.objects).OfType<GameObject>().Select(g => g.GetComponent<Animator>()).Where(a => a != null).ToArray();
                    Undo.RecordObjects(anims, "Cull Update Transforms");
                    foreach (var a in anims) { a.cullingMode = AnimatorCullingMode.CullUpdateTransforms; PrefabUtility.RecordPrefabInstancePropertyModifications(a); }
                    Scan();
                    GUIUtility.ExitGUI();
                }
            }
        }
        VRgardenStyles.EndSection();

        // ---- 7. Physics
        VRgardenStyles.BeginSection("7. Physics", "Moving rigidbodies, colliders and Mesh Colliders, computed " + m_Steps.ToString("0.#") + " time(s) per frame (Project Settings › Time › Fixed Timestep).");
        GUILayout.Label(m_Bodies + " moving rigidbodies, " + m_Kinematic + " kinematic, " + m_Colliders + " colliders (" + m_MeshCols + " Mesh Colliders).", EditorStyles.wordWrappedLabel);
        if (m_BigMeshCols.Count > 0)
        {
            m_ShowCols = EditorGUILayout.Foldout(m_ShowCols, "Mesh Colliders over 100k triangles (" + m_BigMeshCols.Count + ")", true);
            if (m_ShowCols) List(m_BigMeshCols, 15, "Select the object.");
        }
        GUILayout.Space(3);
        if (GUILayout.Button(new GUIContent("Collider Cleanup", "Open Tools › Optimise › Collider Cleanup to remove or replace Mesh Colliders."), GUILayout.Width(130)))
            EditorApplication.ExecuteMenuItem("Tools/Optimise/Collider Cleanup");
        VRgardenStyles.EndSection();

        // ---- 8. Other
        VRgardenStyles.BeginSection("8. Particles, UI, audio, cameras", "Smaller costs that add up, and cameras or probes that draw the scene again.");
        if (m_Others.Count == 0) GUILayout.Label("Nothing to show.", EditorStyles.miniLabel);
        else List(m_Others, 10, "Select them.");
        VRgardenStyles.EndSection();

        GUILayout.Label(new GUIContent("This is an estimate for a recent desktop processor. In the Editor, Play mode costs more than a build. For exact numbers, make a Development Build (Tools › Utils › Build VR App), run it on the PC and open Window › Analysis › Profiler › CPU Usage.", EditorGUIUtility.IconContent("console.infoicon").image), m_Help);
        EditorGUILayout.EndScrollView();
    }

    static void Pick(Object o) { if (o == null) return; Selection.activeObject = o; EditorGUIUtility.PingObject(o); }

    static readonly Color k_Green = new Color(0.35f, 0.78f, 0.35f), k_Orange = new Color(0.98f, 0.62f, 0.15f), k_Red = new Color(0.92f, 0.3f, 0.3f);

    /// <summary>A setting line: traffic light (green good, orange could be better, red bad; null = none), label, Select.</summary>
    void SettingRow(string label, string tip, Action select, Color? light)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            if (light.HasValue)
            {
                var r = GUILayoutUtility.GetRect(14, 14, GUILayout.Width(14), GUILayout.Height(18));
                if (Event.current.type == EventType.Repaint)
                {
                    Handles.color = light.Value;
                    Handles.DrawSolidDisc(new Vector3(r.x + 6, r.y + 10, 0), Vector3.forward, 5);
                    Handles.color = Color.white;
                }
                GUI.Label(r, new GUIContent("", tip));
            }
            GUILayout.Label(new GUIContent(label, tip), GUILayout.MinWidth(60));
            if (select != null && GUILayout.Button(new GUIContent("Select", "Show this setting."), EditorStyles.miniButton, GUILayout.Width(50))) select();
        }
    }

    /// <summary>A list of items: the name first, then the time (1 px lower), then Select.</summary>
    void List(List<Item> items, int max, string selectTip)
    {
        if (m_MsAfter == null) m_MsAfter = new GUIStyle(EditorStyles.label) { contentOffset = new Vector2(0, 1) };
        foreach (var it in items.Take(max))
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent(it.name, it.tip), GUILayout.ExpandWidth(false));
                GUILayout.Label(Ms(it.ms), m_MsAfter, GUILayout.MinWidth(40));
                if (GUILayout.Button(new GUIContent("Select", selectTip), EditorStyles.miniButton, GUILayout.Width(50)))
                {
                    var objs = it.objects.Where(o => o != null).ToArray();
                    Selection.objects = objs;
                    if (objs.Length > 0) EditorGUIUtility.PingObject(objs[0]);
                }
            }
        if (items.Count > max) GUILayout.Label("… and " + (items.Count - max) + " more.", EditorStyles.miniLabel);
    }

    void Bar(float frame)
    {
        var r = GUILayoutUtility.GetRect(10, 18, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.25f));
        float x = r.x;
        foreach (var p in m_Parts)
        {
            float w = Mathf.Min(r.xMax - x, r.width * p.ms / frame);
            if (w <= 0) continue;
            EditorGUI.DrawRect(new Rect(x, r.y, w, r.height), p.color);
            x += w;
        }
    }

    void PartRow(Part p, float total)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            var sw = GUILayoutUtility.GetRect(12, 12, GUILayout.Width(12), GUILayout.Height(16));
            EditorGUI.DrawRect(new Rect(sw.x, sw.y + 5, 10, 10), p.color);   // colour square, level with the text
            GUILayout.Label(new GUIContent(p.name, p.tip), GUILayout.MinWidth(120));
            GUILayout.Label(Ms(p.ms), m_Right, GUILayout.Width(80));
            GUILayout.Label(total > 0 ? (p.ms * 100f / total).ToString("0") + " %" : "", m_Right, GUILayout.Width(44));
        }
    }
}
