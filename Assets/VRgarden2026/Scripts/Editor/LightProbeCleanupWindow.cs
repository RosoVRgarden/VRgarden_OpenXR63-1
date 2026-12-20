using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Finds the light probes on the objects of the scene (or of the selected object) and removes them:
/// Light Probe Group components (often left on models from asset packs), and the Light Probes setting of renderers.
/// </summary>
public class LightProbeCleanupWindow : EditorWindow
{
    const float k_Row = 20f;

    class GroupItem { public LightProbeGroup group; public bool tick = true; public int probes; public bool alone; }
    class RendererItem { public Renderer renderer; public bool tick; public bool lightmapped; }

    [SerializeField] int m_Scope;                // 0 whole scene, 1 selected object
    [SerializeField] GameObject m_Root;
    [SerializeField] bool m_DeleteEmpty = true;
    readonly List<GroupItem> m_Groups = new List<GroupItem>();
    readonly List<RendererItem> m_Renderers = new List<RendererItem>();
    Vector2 m_ScrollGroups, m_ScrollRenderers;
    GUIStyle m_Name, m_Info, m_Explain;

    [MenuItem("Tools/Performance/Light Probe Cleanup", false, -999990)]
    static void Open()
    {
        var w = GetWindow<LightProbeCleanupWindow>("Light Probe Cleanup");
        w.minSize = new Vector2(420, 480);
        w.Scan();
    }

    void OnEnable() { Scan(); }
    void OnFocus() { Scan(); }
    void OnHierarchyChange() { Scan(); Repaint(); }

    IEnumerable<GameObject> Roots()
    {
        if (m_Scope == 1) { if (m_Root != null) yield return m_Root; yield break; }
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (s.isLoaded) foreach (var g in s.GetRootGameObjects()) yield return g;
        }
    }

    void Scan()
    {
        var oldGroups = m_Groups.Where(g => g.group != null).ToDictionary(g => g.group, g => g.tick);
        var oldRenderers = m_Renderers.Where(r => r.renderer != null).ToDictionary(r => r.renderer, r => r.tick);
        m_Groups.Clear();
        m_Renderers.Clear();
        foreach (var root in Roots())
        {
            foreach (var g in root.GetComponentsInChildren<LightProbeGroup>(true))
            {
                bool t;
                var comps = g.GetComponents<Component>();
                m_Groups.Add(new GroupItem
                {
                    group = g,
                    probes = g.probePositions != null ? g.probePositions.Length : 0,
                    alone = g.transform.childCount == 0 && comps.Length == 2,   // only Transform + Light Probe Group
                    tick = oldGroups.TryGetValue(g, out t) ? t : true,
                });
            }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.lightProbeUsage == LightProbeUsage.Off || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                var mr = r as MeshRenderer;
                bool lightmapped = mr != null
                    && (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0
                    && mr.receiveGI == ReceiveGI.Lightmaps;
                bool t;
                m_Renderers.Add(new RendererItem { renderer = r, lightmapped = lightmapped, tick = oldRenderers.TryGetValue(r, out t) ? t : lightmapped });
            }
        }
    }

    // ------------------------------------------------------------------ GUI

    void OnGUI()
    {
        if (m_Name == null || m_Explain == null)   // styles are rebuilt after a recompile
        {
            m_Name = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            m_Info = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
            m_Explain = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { fontSize = 11 };
        }
        VRgardenStyles.Banner("Light Probe Cleanup", "Remove the light probes that objects carry with them.");

        VRgardenStyles.BeginSection("1. Where", "Look in the whole open scene, or only in one object and its children.");
        EditorGUI.BeginChangeCheck();
        m_Scope = GUILayout.Toolbar(m_Scope, new[] { new GUIContent("Whole scene", "Every object of the open scene(s)."), new GUIContent("One object", "Only the object below and its children.") });
        if (m_Scope == 1)
        {
            EditorGUILayout.BeginHorizontal();
            var root = (GameObject)EditorGUILayout.ObjectField(new GUIContent("", "The object to clean up, with its children."), m_Root, typeof(GameObject), true);
            if (root == null || !EditorUtility.IsPersistent(root)) m_Root = root;
            if (GUILayout.Button(new GUIContent("Use Selection", "Use the object selected in the Hierarchy."), GUILayout.Width(100)) && Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject))
                m_Root = Selection.activeGameObject;
            EditorGUILayout.EndHorizontal();
        }
        if (EditorGUI.EndChangeCheck()) Scan();
        VRgardenStyles.EndSection();

        // ---- Light Probe Groups
        VRgardenStyles.BeginSection("2. Light Probe Groups (" + m_Groups.Count + ")", "Light Probe Group components: the yellow probe spheres. A few placed by you in the scene are useful; ones brought in with models usually are not.");
        EditorGUILayout.HelpBox("A light probe stores light at a point in space. Each sphere records the light that arrives at that spot from every direction. Probes are useful for moving objects: if you have none, you can remove them.", MessageType.Info);
        GUILayout.Space(4);
        if (m_Groups.Count == 0) GUILayout.Label("None found.", EditorStyles.miniLabel);
        else
        {
            TickButtons(() => m_Groups.ForEach(g => g.tick = true), () => m_Groups.ForEach(g => g.tick = false));
            m_ScrollGroups = List(m_ScrollGroups, m_Groups.Count, Mathf.Min(m_Groups.Count, 8), (i, r) =>
            {
                var g = m_Groups[i];
                if (g.group == null) return;
                g.tick = GUI.Toggle(new Rect(r.x + 2, r.y + 2, 18, 16), g.tick, new GUIContent("", "Ticked: removed when you press the button below."));
                NameButton(new Rect(r.x + 24, r.y, r.width - 24 - 96, r.height), g.group.gameObject);
                GUI.Label(new Rect(r.xMax - 94, r.y, 92, r.height), g.probes + " probes", m_Info);
            });
            m_DeleteEmpty = EditorGUILayout.ToggleLeft(new GUIContent("Also delete objects that only hold the group", "When the Light Probe Group is alone on an empty object (no children, nothing else), delete the whole object."), m_DeleteEmpty);
            int n = m_Groups.Count(g => g.tick && g.group != null);
            GUI.enabled = n > 0;
            if (GUILayout.Button(new GUIContent("Remove " + n + " Light Probe Group" + (n == 1 ? "" : "s"), "Undo with Edit > Undo."), GUILayout.Height(24))) RemoveGroups();
            GUI.enabled = true;
        }
        VRgardenStyles.EndSection();

        // ---- Renderers
        VRgardenStyles.BeginSection("3. Renderers using light probes (" + m_Renderers.Count + ")", "The Light Probes setting of each renderer (Mesh Renderer > Probes). Static objects lit by the lightmap don't use probes, so they are ticked. Moving objects and characters need probes to be lit: leave them unticked.");
        if (m_Renderers.Count == 0) GUILayout.Label("None found.", EditorStyles.miniLabel);
        else
        {
            TickButtons(() => m_Renderers.ForEach(r => r.tick = true), () => m_Renderers.ForEach(r => r.tick = false));
            m_ScrollRenderers = List(m_ScrollRenderers, m_Renderers.Count, 0, (i, r) =>
            {
                var it = m_Renderers[i];
                if (it.renderer == null) return;
                it.tick = GUI.Toggle(new Rect(r.x + 2, r.y + 2, 18, 16), it.tick, new GUIContent("", "Ticked: its Light Probes setting is turned off when you press the button below."));
                NameButton(new Rect(r.x + 24, r.y, r.width - 24 - 150, r.height), it.renderer.gameObject);
                var old = GUI.contentColor;
                GUI.contentColor = it.lightmapped ? new Color(0.35f, 0.78f, 0.35f) : new Color(0.98f, 0.62f, 0.15f);
                GUI.Label(new Rect(r.xMax - 148, r.y, 146, r.height),
                    new GUIContent(it.lightmapped ? "lightmapped: not needed" : "moving / probe-lit",
                        it.lightmapped ? "Static and lit by the lightmap: the probes are not used." : "Not lit by the lightmap: without probes it will only get the ambient light."), m_Info);
                GUI.contentColor = old;
            });
            int n = m_Renderers.Count(r => r.tick && r.renderer != null);
            GUI.enabled = n > 0;
            if (GUILayout.Button(new GUIContent("Turn off light probes on " + n + " renderer" + (n == 1 ? "" : "s"), "Sets Light Probes to Off. Undo with Edit > Undo."), GUILayout.Height(24))) TurnOffRenderers();
            GUI.enabled = true;
        }
        VRgardenStyles.EndSection();
    }

    void TickButtons(System.Action all, System.Action none)
    {
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Tick all", "Tick every row of this list."))) all();
        if (GUILayout.Button(new GUIContent("Untick all", "Untick every row of this list."))) none();
        EditorGUILayout.EndHorizontal();
    }

    void NameButton(Rect r, GameObject go)
    {
        if (GUI.Button(r, new GUIContent(go.name, "Click to select it."), m_Name))
        {
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);
        }
    }

    /// <summary>A list that only draws the visible rows. rows = 0: takes the remaining height.</summary>
    Vector2 List(Vector2 scroll, int count, int rows, System.Action<int, Rect> row)
    {
        scroll = rows > 0
            ? EditorGUILayout.BeginScrollView(scroll, GUILayout.Height(rows * k_Row + 4))
            : EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(120), GUILayout.ExpandHeight(true));
        int first = Mathf.Max(0, (int)(scroll.y / k_Row) - 2);
        int last = Mathf.Min(count, first + (int)(position.height / k_Row) + 4);
        GUILayout.Space(first * k_Row);
        for (int i = first; i < last; i++) row(i, GUILayoutUtility.GetRect(10, k_Row, GUILayout.ExpandWidth(true), GUILayout.Height(k_Row)));
        GUILayout.Space(Mathf.Max(0, count - last) * k_Row);
        EditorGUILayout.EndScrollView();
        return scroll;
    }

    // ------------------------------------------------------------------ actions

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
        if (failed > 0) Debug.LogWarning("Light Probe Cleanup: " + failed + " group(s) could not be removed (open their prefab to remove them there).");
        Scan();
    }

    void TurnOffRenderers()
    {
        var list = m_Renderers.Where(x => x.tick && x.renderer != null).Select(x => x.renderer).ToArray();
        Undo.RecordObjects(list, "Turn off light probes");
        foreach (var r in list)
        {
            r.lightProbeUsage = LightProbeUsage.Off;
            PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
        }
        Scan();
    }
}
