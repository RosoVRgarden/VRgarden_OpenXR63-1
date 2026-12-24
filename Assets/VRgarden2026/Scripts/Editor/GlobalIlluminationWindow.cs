using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Global Illumination in one place (merges the Global Illumination Switcher and the Light Probe Cleanup):
/// 1–2. switch prefabs between receiving their light from the lightmaps or from light probes;
/// 3. remove the Light Probe Groups that came with imported models;
/// 4. turn off the Light Probes setting on lightmapped objects, which don't use it.
/// </summary>
public class GlobalIlluminationWindow : EditorWindow
{
    class PrefabItem { public GameObject root; public int meshes; public bool tick; }
    class GroupItem { public LightProbeGroup group; public bool tick = true; public int probes; public bool alone; }
    class RendererItem { public Renderer renderer; public bool tick; public bool lightmapped; }

    static readonly GUIContent[] k_Modes =
    {
        new GUIContent("Lightmaps", "Lit by the baked lightmap texture: the most detailed, needs lightmap UVs and a bake."),
        new GUIContent("Light Probes", "Lit by the nearby light probes: lighter, good for small or detailed objects (plants, chairs, railings)."),
    };
    const float k_Row = 20f;

    // 1–2. Receive GI
    int m_Search, m_SetTo = 1;
    string m_Filter = "";
    readonly List<PrefabItem> m_Prefabs = new List<PrefabItem>();
    bool m_Scanned;
    string m_Message;
    // 3–4. Probes
    [SerializeField] bool m_DeleteEmpty = true;
    readonly List<GroupItem> m_Groups = new List<GroupItem>();
    readonly List<RendererItem> m_Renderers = new List<RendererItem>();

    Vector2 m_Page, m_ScrollPrefabs, m_ScrollGroups, m_ScrollRenderers;
    GUIStyle m_Name, m_Info, m_Help;

    static ReceiveGI ModeOf(int i) => i == 0 ? ReceiveGI.Lightmaps : ReceiveGI.LightProbes;

    [MenuItem("Tools/Performance/Global Illumination Cleaner", false, -999990)]
    static void Open()
    {
        var w = GetWindow<GlobalIlluminationWindow>("Global Illumination Cleaner");
        w.minSize = new Vector2(440, 600);
    }

    void OnEnable() => ScanProbes();
    void OnFocus() { ScanProbes(); Repaint(); }
    void OnHierarchyChange()
    {
        m_Prefabs.RemoveAll(i => i.root == null);
        ScanProbes();
        Repaint();
    }

    // ------------------------------------------------------------------ scene

    static IEnumerable<GameObject> SceneRoots()
    {
        for (int s = 0; s < SceneManager.sceneCount; s++)
        {
            var scene = SceneManager.GetSceneAt(s);
            if (scene.isLoaded) foreach (var g in scene.GetRootGameObjects()) yield return g;
        }
    }

    static bool UsesGI(Renderer r) => GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI);

    void FindPrefabs()
    {
        var keep = m_Prefabs.Where(i => i.root != null).ToDictionary(i => i.root, i => i.tick);
        m_Prefabs.Clear();
        var want = ModeOf(m_Search);
        var byRoot = new Dictionary<GameObject, int>();
        foreach (var r in SceneRoots().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)))
        {
            if (!UsesGI(r) || r.receiveGI != want) continue;
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(r.gameObject);   // one row per prefab, not per part
            if (root == null) continue;
            byRoot.TryGetValue(root, out int n);
            byRoot[root] = n + 1;
        }
        foreach (var kv in byRoot.OrderBy(k => k.Key.name))
            m_Prefabs.Add(new PrefabItem { root = kv.Key, meshes = kv.Value, tick = keep.TryGetValue(kv.Key, out bool t) && t });
        m_Scanned = true;
    }

    void ScanProbes()
    {
        var oldGroups = m_Groups.Where(g => g.group != null).ToDictionary(g => g.group, g => g.tick);
        var oldRenderers = m_Renderers.Where(r => r.renderer != null).ToDictionary(r => r.renderer, r => r.tick);
        m_Groups.Clear();
        m_Renderers.Clear();
        foreach (var root in SceneRoots())
        {
            foreach (var g in root.GetComponentsInChildren<LightProbeGroup>(true))
                m_Groups.Add(new GroupItem
                {
                    group = g,
                    probes = g.probePositions != null ? g.probePositions.Length : 0,
                    alone = g.transform.childCount == 0 && g.GetComponents<Component>().Length == 2,   // only Transform + Light Probe Group
                    tick = !oldGroups.TryGetValue(g, out bool t) || t,
                });
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.lightProbeUsage == LightProbeUsage.Off || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                bool lightmapped = r is MeshRenderer mr && UsesGI(r) && mr.receiveGI == ReceiveGI.Lightmaps;
                m_Renderers.Add(new RendererItem { renderer = r, lightmapped = lightmapped, tick = oldRenderers.TryGetValue(r, out bool t) ? t : lightmapped });
            }
        }
    }

    // ------------------------------------------------------------------ GUI

    void OnGUI()
    {
        if (m_Name == null || m_Help == null)
        {
            m_Name = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            m_Info = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
            m_Help = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(6, 6, 8, 8), wordWrap = true, fontSize = 11 };   // padding
        }
        VRgardenStyles.Banner("Global Illumination Cleaner",
            "When you import assets with different Global Illumination settings, use this tool to make them receive their light from the lightmaps or from light probes.");
        m_Page = EditorGUILayout.BeginScrollView(m_Page);

        // ---- 1. Search Prefabs
        VRgardenStyles.BeginSection("1. Search Prefabs", "Prefabs in the open scene whose meshes (marked Contribute GI) receive their light from the lightmaps, or from light probes.");
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(new GUIContent("Receiving", "What the prefabs use now."), GUILayout.Width(70));
            EditorGUI.BeginChangeCheck();
            m_Search = GUILayout.Toolbar(m_Search, k_Modes);
            if (EditorGUI.EndChangeCheck()) { m_SetTo = 1 - m_Search; if (m_Scanned) FindPrefabs(); }
        }
        GUILayout.Space(4);
        if (GUILayout.Button(new GUIContent("Find Prefabs in Scene", "List the prefabs that receive their light from " + k_Modes[m_Search].text + "."), GUILayout.Height(24))) { FindPrefabs(); m_Message = null; }
        if (m_Scanned)
        {
            GUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                m_Filter = EditorGUILayout.TextField(m_Filter, EditorStyles.toolbarSearchField);
                if (GUILayout.Button(new GUIContent("Search & Select", "Tick the prefabs whose name contains these letters, untick the others."), GUILayout.Width(110)))
                {
                    string f = m_Filter.Trim().ToLowerInvariant();
                    foreach (var i in m_Prefabs) i.tick = f.Length > 0 && i.root != null && i.root.name.ToLowerInvariant().Contains(f);
                }
            }
            GUILayout.Label(m_Prefabs.Count + " prefab" + (m_Prefabs.Count == 1 ? "" : "s") + " receiving " + k_Modes[m_Search].text.ToLower() + " · " + m_Prefabs.Count(i => i.tick) + " ticked", EditorStyles.miniLabel);
            PrefabItem remove = null;
            m_ScrollPrefabs = EditorGUILayout.BeginScrollView(m_ScrollPrefabs, GUILayout.Height(Mathf.Clamp(m_Prefabs.Count, 2, 8) * k_Row + 6));
            foreach (var it in m_Prefabs)
            {
                if (it.root == null) continue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    it.tick = GUILayout.Toggle(it.tick, GUIContent.none, GUILayout.Width(18));
                    if (GUILayout.Button(new GUIContent(it.root.name, "Click to select it in the scene."), m_Name, GUILayout.MinWidth(80)))
                    { Selection.activeGameObject = it.root; EditorGUIUtility.PingObject(it.root); }
                    GUILayout.Label(it.meshes + (it.meshes == 1 ? " mesh" : " meshes"), EditorStyles.miniLabel, GUILayout.Width(60));
                    if (GUILayout.Button(new GUIContent("X", "Take it off the list (nothing changes in the scene)."), EditorStyles.miniButton, GUILayout.Width(22))) remove = it;
                }
            }
            if (m_Prefabs.Count == 0) GUILayout.Label("No prefab in the scene receives its light from " + k_Modes[m_Search].text.ToLower() + ".", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndScrollView();
            if (remove != null) m_Prefabs.Remove(remove);
            using (new EditorGUI.DisabledScope(m_Prefabs.Count == 0))
            {
                bool all = m_Prefabs.Count > 0 && m_Prefabs.All(i => i.tick);
                if (GUILayout.Button(new GUIContent(all ? "Unselect all" : "Select all", "Tick (or untick) every prefab in the list."), GUILayout.Width(100)))
                    foreach (var i in m_Prefabs) i.tick = !all;
            }
        }
        VRgardenStyles.EndSection();

        // ---- 2. Set Receive GI to
        VRgardenStyles.BeginSection("2. Set Receive GI to", "Mesh Renderer › Lighting › Receive Global Illumination, on every mesh of the ticked prefabs that is marked Contribute GI.");
        m_SetTo = GUILayout.Toolbar(m_SetTo, new[] { "Lightmaps", "Light Probes" });
        GUILayout.Space(2);
        GUILayout.Label(new GUIContent(m_SetTo == 0
            ? "Lightmaps: lit by the baked lightmap texture, the most detailed. The meshes need lightmap UVs (check them with Tools › Material › Lightmap Model Check), then bake the lighting again."
            : "Light Probes: lit by the nearby light probes, lighter and good for small or detailed objects (plants, chairs, railings). The scene needs a Light Probe Group around these objects; their Light Probes setting is switched on if it was off. Bake the lighting again.",
            EditorGUIUtility.IconContent("console.infoicon").image), m_Help);
        int ticked = m_Prefabs.Count(i => i.tick && i.root != null);
        GUILayout.Space(4);
        using (new EditorGUI.DisabledScope(ticked == 0 || m_SetTo == m_Search))
            if (GUILayout.Button(ticked == 0 ? "Apply GI to Prefabs" : "Apply GI to " + ticked + " Prefab" + (ticked == 1 ? "" : "s") + " (" + k_Modes[m_SetTo].text + ")", GUILayout.Height(28))) ApplyGI();
        if (m_SetTo == m_Search && m_Scanned) EditorGUILayout.LabelField("They already receive " + k_Modes[m_Search].text.ToLower() + ": choose the other one above.", EditorStyles.miniLabel);
        if (!string.IsNullOrEmpty(m_Message)) EditorGUILayout.HelpBox(m_Message, MessageType.None);
        VRgardenStyles.EndSection();

        // ---- 3. Light Probe Groups
        VRgardenStyles.BeginSection("3. Light Probe Groups (" + m_Groups.Count + ")", "Light Probe Group components: the yellow probe spheres. A few placed by you are useful; ones brought in with models usually are not.");
        GUILayout.Label(new GUIContent("A light probe stores light at a point in space. Each sphere records the light that arrives at that spot from every direction. Probes are useful for moving objects: if you have none, you can remove them.",
            EditorGUIUtility.IconContent("console.infoicon").image), m_Help);
        GUILayout.Space(2);
        if (m_Groups.Count == 0) GUILayout.Label("None in the open scene.", EditorStyles.miniLabel);
        else
        {
            TickButtons(() => m_Groups.ForEach(g => g.tick = true), () => m_Groups.ForEach(g => g.tick = false));
            m_ScrollGroups = List(m_ScrollGroups, m_Groups.Count, (i, r) =>
            {
                var g = m_Groups[i];
                if (g.group == null) return;
                g.tick = GUI.Toggle(new Rect(r.x + 2, r.y + 2, 18, 16), g.tick, new GUIContent("", "Ticked: removed when you press the button below."));
                NameButton(new Rect(r.x + 24, r.y, r.width - 24 - 96, r.height), g.group.gameObject);
                GUI.Label(new Rect(r.xMax - 94, r.y, 92, r.height), g.probes + " probes", m_Info);
            });
            m_DeleteEmpty = EditorGUILayout.ToggleLeft(new GUIContent("Also delete objects that only hold the group", "When the Light Probe Group is alone on an empty object (no children, nothing else), delete the whole object."), m_DeleteEmpty);
            int n = m_Groups.Count(g => g.tick && g.group != null);
            using (new EditorGUI.DisabledScope(n == 0))
                if (GUILayout.Button(new GUIContent("Remove " + n + " Light Probe Group" + (n == 1 ? "" : "s"), "Undo with Edit › Undo."), GUILayout.Height(24))) RemoveGroups();
        }
        VRgardenStyles.EndSection();

        // ---- 4. Unused probe settings
        VRgardenStyles.BeginSection("4. Renderers using light probes (" + m_Renderers.Count + ")", "The Light Probes setting of each renderer (Mesh Renderer › Probes). Static objects lit by the lightmap don't use probes, so they are ticked. Moving objects, characters and objects set to Light Probes in 2 need them: leave them unticked.");
        if (m_Renderers.Count == 0) GUILayout.Label("None in the open scene.", EditorStyles.miniLabel);
        else
        {
            TickButtons(() => m_Renderers.ForEach(r => r.tick = true), () => m_Renderers.ForEach(r => r.tick = false));
            m_ScrollRenderers = List(m_ScrollRenderers, m_Renderers.Count, (i, r) =>
            {
                var it = m_Renderers[i];
                if (it.renderer == null) return;
                it.tick = GUI.Toggle(new Rect(r.x + 2, r.y + 2, 18, 16), it.tick, new GUIContent("", "Ticked: its Light Probes setting is turned off when you press the button below."));
                NameButton(new Rect(r.x + 24, r.y, r.width - 24 - 150, r.height), it.renderer.gameObject);
                var old = GUI.contentColor;
                GUI.contentColor = it.lightmapped ? new Color(0.35f, 0.78f, 0.35f) : new Color(0.98f, 0.62f, 0.15f);
                GUI.Label(new Rect(r.xMax - 148, r.y, 146, r.height),
                    new GUIContent(it.lightmapped ? "lightmapped: not needed" : "moving / probe-lit",
                        it.lightmapped ? "Static and lit by the lightmap: the probes are not used." : "Not lit by the lightmap: without probes it only gets the ambient light."), m_Info);
                GUI.contentColor = old;
            });
            int n = m_Renderers.Count(r => r.tick && r.renderer != null);
            using (new EditorGUI.DisabledScope(n == 0))
                if (GUILayout.Button(new GUIContent("Turn off light probes on " + n + " renderer" + (n == 1 ? "" : "s"), "Sets Light Probes to Off. Undo with Edit › Undo."), GUILayout.Height(24))) TurnOffProbes();
        }
        VRgardenStyles.EndSection();

        EditorGUILayout.EndScrollView();
    }

    void TickButtons(System.Action all, System.Action none)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("Tick all", "Tick every row of this list."))) all();
            if (GUILayout.Button(new GUIContent("Untick all", "Untick every row of this list."))) none();
        }
    }

    void NameButton(Rect r, GameObject go)
    {
        if (GUI.Button(r, new GUIContent(go.name, "Click to select it."), m_Name)) { Selection.activeGameObject = go; EditorGUIUtility.PingObject(go); }
    }

    /// <summary>A list of up to 8 rows that only draws the visible ones.</summary>
    Vector2 List(Vector2 scroll, int count, System.Action<int, Rect> row)
    {
        scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.Height(Mathf.Min(count, 8) * k_Row + 4));
        int first = Mathf.Max(0, (int)(scroll.y / k_Row) - 2);
        int last = Mathf.Min(count, first + 12);
        GUILayout.Space(first * k_Row);
        for (int i = first; i < last; i++) row(i, GUILayoutUtility.GetRect(10, k_Row, GUILayout.ExpandWidth(true), GUILayout.Height(k_Row)));
        GUILayout.Space(Mathf.Max(0, count - last) * k_Row);
        EditorGUILayout.EndScrollView();
        return scroll;
    }

    // ------------------------------------------------------------------ actions

    void ApplyGI()
    {
        var target = ModeOf(m_SetTo);
        var renderers = m_Prefabs.Where(i => i.tick && i.root != null)
            .SelectMany(i => i.root.GetComponentsInChildren<MeshRenderer>(true)).Where(UsesGI).Distinct().ToArray();
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.RecordObjects(renderers, "Global Illumination");
        int probesOn = 0;
        foreach (var r in renderers)
        {
            r.receiveGI = target;
            if (target == ReceiveGI.LightProbes && r.lightProbeUsage == LightProbeUsage.Off) { r.lightProbeUsage = LightProbeUsage.BlendProbes; probesOn++; }
            PrefabUtility.RecordPrefabInstancePropertyModifications(r);   // kept as a change on the prefab in this scene
            EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
        }
        Undo.CollapseUndoOperations(group);
        int n = m_Prefabs.Count(i => i.tick && i.root != null);
        FindPrefabs();
        ScanProbes();
        m_Message = n + " prefab" + (n == 1 ? "" : "s") + " (" + renderers.Length + " meshes) now receive " + k_Modes[m_SetTo].text.ToLower() + "." +
                    (probesOn > 0 ? " Light Probes switched on for " + probesOn + " of them." : "") + " Bake the lighting again. Undo with Edit › Undo.";
    }

    void RemoveGroups()
    {
        Undo.IncrementCurrentGroup();
        int undo = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Remove Light Probe Groups");
        int failed = 0;
        foreach (var g in m_Groups.Where(x => x.tick && x.group != null).ToList())
        {
            var scene = g.group.gameObject.scene;
            try
            {
                if (m_DeleteEmpty && g.alone && !PrefabUtility.IsPartOfPrefabInstance(g.group.gameObject)) Undo.DestroyObjectImmediate(g.group.gameObject);
                else Undo.DestroyObjectImmediate(g.group);
            }
            catch { failed++; }
            EditorSceneManager.MarkSceneDirty(scene);
        }
        Undo.CollapseUndoOperations(undo);
        if (failed > 0) Debug.LogWarning("Global Illumination: " + failed + " Light Probe Group(s) could not be removed (open their prefab to remove them there).");
        ScanProbes();
    }

    void TurnOffProbes()
    {
        var list = m_Renderers.Where(x => x.tick && x.renderer != null).Select(x => x.renderer).ToArray();
        Undo.RecordObjects(list, "Turn off light probes");
        foreach (var r in list)
        {
            r.lightProbeUsage = LightProbeUsage.Off;
            PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
        }
        ScanProbes();
    }
}
