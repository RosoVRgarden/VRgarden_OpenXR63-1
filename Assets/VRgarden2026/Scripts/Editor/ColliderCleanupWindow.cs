using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Lists every mesh of a model made of many objects, and lets you keep only the Mesh Colliders you need
/// (usually a few floors for walking) and remove the rest. Each mesh is labelled Floor, Wall, Ceiling or Mixed
/// from the direction its faces point to, and the meshes you select are shown in red in the Scene view.
/// </summary>
public class ColliderCleanupWindow : EditorWindow
{
    enum Kind { Floor, Wall, Ceiling, Mixed }

    static readonly GUIContent[] k_Filters =
    {
        new GUIContent("All", "Every mesh of the model."),
        new GUIContent("Floor", "Meshes whose faces mostly point up: floors, slabs, stairs, ground."),
        new GUIContent("Wall", "Meshes whose faces mostly point sideways: walls, columns, windows."),
        new GUIContent("Ceiling", "Meshes whose faces mostly point down."),
        new GUIContent("Mixed", "Meshes with faces in every direction: furniture, roofs, details."),
    };

    static readonly Color k_Selected = new Color(0.95f, 0.18f, 0.18f);
    const float k_Row = 20f;
    const int k_MaxSampled = 60000;   // triangles read per mesh to find its direction: enough, and quick on huge meshes

    class Item
    {
        public GameObject go;
        public Mesh mesh;
        public MeshCollider[] colliders;
        public bool keep;
        public Kind kind;
        public int triangles;
        public string path;
        public bool HasCollider { get { return colliders.Length > 0; } }
    }

    [SerializeField] GameObject m_Root;
    readonly List<Item> m_Items = new List<Item>();
    readonly List<string> m_GeneratedBy = new List<string>();   // models whose colliders come from "Generate Colliders"
    int m_Filter;
    string m_Search = "";
    bool m_OnlyColliders, m_ColourAll;
    Vector2 m_Scroll;
    Item m_LastClicked;
    Material m_Mat;
    GUIStyle m_Name, m_Kind, m_Tris, m_Legend;

    [MenuItem("Tools/Performance/Collider Cleanup", false, -999991)]
    static void Open()
    {
        var w = GetWindow<ColliderCleanupWindow>("Collider Cleanup");
        w.minSize = new Vector2(430, 480);
        if (w.m_Root == null) w.UseSelection();
    }

    void OnEnable()
    {
        SceneView.duringSceneGui += OnScene;
        if (m_Root != null) Scan();
    }

    void OnDisable()
    {
        SceneView.duringSceneGui -= OnScene;
        if (m_Mat != null) DestroyImmediate(m_Mat);
        SceneView.RepaintAll();
    }

    void OnSelectionChange() { Repaint(); SceneView.RepaintAll(); }

    void OnHierarchyChange()
    {
        if (m_Root == null) { m_Items.Clear(); Repaint(); return; }
        if (m_Items.Any(i => i.go == null)) { Scan(); Repaint(); }
    }

    void UseSelection()
    {
        var go = Selection.activeGameObject;
        if (go == null || EditorUtility.IsPersistent(go)) return;   // a scene object, not an asset
        m_Root = go;
        Scan();
    }

    // ------------------------------------------------------------------ scan

    void Scan()
    {
        var kept = m_Items.Where(i => i.go != null).ToDictionary(i => i.go, i => i.keep);
        m_Items.Clear();
        m_GeneratedBy.Clear();
        m_LastClicked = null;
        if (m_Root == null) return;
        var all = m_Root.GetComponentsInChildren<Transform>(true);
        try
        {
            for (int n = 0; n < all.Length; n++)
            {
                var t = all[n];
                if (all.Length > 300 && n % 50 == 0)
                    EditorUtility.DisplayProgressBar("Collider Cleanup", "Reading " + t.name, n / (float)all.Length);
                var mf = t.GetComponent<MeshFilter>();
                var cols = t.GetComponents<MeshCollider>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null && cols.Length > 0) mesh = cols[0].sharedMesh;
                if (mesh == null) continue;
                var it = new Item { go = t.gameObject, mesh = mesh, colliders = cols, triangles = Triangles(mesh), path = PathOf(t) };
                bool k;
                it.keep = kept.TryGetValue(t.gameObject, out k) ? k : cols.Length > 0;
                it.kind = KindOf(mesh, t);
                m_Items.Add(it);

                if (cols.Length > 0)
                {
                    string asset = AssetDatabase.GetAssetPath(mesh);
                    var mi = AssetImporter.GetAtPath(asset) as ModelImporter;
                    if (mi != null && mi.addCollider && !m_GeneratedBy.Contains(asset)) m_GeneratedBy.Add(asset);
                }
            }
        }
        finally { EditorUtility.ClearProgressBar(); }
        SceneView.RepaintAll();
    }

    static int Triangles(Mesh m)
    {
        long n = 0;
        for (int s = 0; s < m.subMeshCount; s++)
            if (m.GetTopology(s) == MeshTopology.Triangles) n += m.GetIndexCount(s) / 3;
        return (int)n;
    }

    string PathOf(Transform t)
    {
        var names = new List<string>();
        for (var p = t; p != null && p != m_Root.transform.parent; p = p.parent) names.Insert(0, p.name);
        return string.Join(" / ", names.ToArray());
    }

    /// <summary>Floor, Wall, Ceiling or Mixed, from the area of its faces pointing up, sideways or down (in the scene, after rotation).</summary>
    static Kind KindOf(Mesh mesh, Transform t)
    {
        Vector3[] v = null;
        int[] tri = null;
        try { v = mesh.vertices; tri = mesh.triangles; } catch { v = null; }   // the editor reads meshes even with Read/Write off
        if (v == null || v.Length == 0 || tri == null || tri.Length < 3) return KindFromBounds(mesh, t);

        var m = t.localToWorldMatrix;
        float flip = m.determinant < 0 ? -1f : 1f;   // mirrored objects turn their faces round
        int count = tri.Length / 3, step = Mathf.Max(1, count / k_MaxSampled);
        double up = 0, down = 0, side = 0, total = 0;
        for (int i = 0; i < count; i += step)
        {
            Vector3 a = m.MultiplyPoint3x4(v[tri[i * 3]]), b = m.MultiplyPoint3x4(v[tri[i * 3 + 1]]), c = m.MultiplyPoint3x4(v[tri[i * 3 + 2]]);
            Vector3 n = Vector3.Cross(b - a, c - a) * flip;
            float area = n.magnitude;
            if (area <= 0f) continue;
            float y = n.y / area;
            if (y > 0.7f) up += area;
            else if (y < -0.7f) down += area;
            else if (Mathf.Abs(y) < 0.3f) side += area;
            total += area;
        }
        if (total <= 0) return Kind.Mixed;
        if (side / total >= 0.6) return Kind.Wall;
        if ((up + down) / total >= 0.6) return up * 2 >= down ? Kind.Floor : Kind.Ceiling;   // a slab (top and bottom) is a floor
        return Kind.Mixed;
    }

    /// <summary>When the mesh can't be read: flat and wide is a floor, thin and tall is a wall.</summary>
    static Kind KindFromBounds(Mesh mesh, Transform t)
    {
        var r = t.GetComponent<Renderer>();
        Vector3 s = r != null ? r.bounds.size : Vector3.Scale(mesh.bounds.size, t.lossyScale);
        float wide = Mathf.Max(s.x, s.z), thin = Mathf.Min(s.x, s.z);
        if (s.y < 0.15f * wide) return Kind.Floor;
        if (thin < 0.15f * Mathf.Max(s.y, wide)) return Kind.Wall;
        return Kind.Mixed;
    }

    static Color ColourOf(Kind k)
    {
        switch (k)
        {
            case Kind.Floor: return new Color(0.3f, 0.8f, 0.35f);
            case Kind.Wall: return new Color(0.98f, 0.62f, 0.15f);
            case Kind.Ceiling: return new Color(0.35f, 0.6f, 1f);
            default: return new Color(0.62f, 0.62f, 0.62f);
        }
    }

    // ------------------------------------------------------------------ GUI

    void InitStyles()
    {
        if (m_Name != null) return;
        m_Name = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
        m_Kind = new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
        m_Tris = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
        m_Legend = new GUIStyle(EditorStyles.miniLabel) { fontStyle = FontStyle.Bold };
    }

    List<Item> Shown()
    {
        string s = m_Search.Trim().ToLowerInvariant();
        return m_Items.Where(i => i.go != null
            && (m_Filter == 0 || (int)i.kind == m_Filter - 1)
            && (!m_OnlyColliders || i.HasCollider)
            && (s.Length == 0 || i.go.name.ToLowerInvariant().Contains(s))).ToList();
    }

    void OnGUI()
    {
        InitStyles();
        VRgardenStyles.Banner("Collider Cleanup", "Keep the colliders you need (usually floors, for walking) and remove the rest.");

        VRgardenStyles.BeginSection("1. Model", "The object to clean up. Drag it from the Hierarchy, or select it and press Use Selection.");
        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        var root = (GameObject)EditorGUILayout.ObjectField(new GUIContent("", "The object whose meshes are listed below."), m_Root, typeof(GameObject), true);
        if (EditorGUI.EndChangeCheck() && (root == null || !EditorUtility.IsPersistent(root))) { m_Root = root; Scan(); }
        if (GUILayout.Button(new GUIContent("Use Selection", "Use the object selected in the Hierarchy."), GUILayout.Width(100))) UseSelection();
        if (GUILayout.Button(new GUIContent("Rescan", "Read the model again, after you changed it."), GUILayout.Width(64))) Scan();
        EditorGUILayout.EndHorizontal();
        if (m_Root != null)
            GUILayout.Label(m_Items.Count + " meshes · " + m_Items.Count(i => i.HasCollider) + " with a Mesh Collider", EditorStyles.miniLabel);
        VRgardenStyles.EndSection();

        if (m_Root == null)
        {
            EditorGUILayout.HelpBox("Select the model in the Hierarchy and press Use Selection.", MessageType.Info);
            return;
        }

        VRgardenStyles.BeginSection("2. Choose the colliders to keep", "Ticked: keeps (or adds) a Mesh Collider. Unticked: removes it. Click a name to select the mesh: it turns red in the Scene view.");
        m_Filter = GUILayout.Toolbar(m_Filter, k_Filters);
        GUILayout.Space(2);
        EditorGUILayout.BeginHorizontal();
        m_Search = EditorGUILayout.TextField(m_Search, EditorStyles.toolbarSearchField);
        m_OnlyColliders = GUILayout.Toggle(m_OnlyColliders, new GUIContent("Only with collider", "Hide the meshes that have no Mesh Collider."), GUILayout.Width(128));
        EditorGUI.BeginChangeCheck();
        m_ColourAll = GUILayout.Toggle(m_ColourAll, new GUIContent("Colour by direction", "Colour every mesh in the Scene view: green floors, orange walls, blue ceilings, grey mixed. Selected meshes stay red."), GUILayout.Width(136));
        if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
        EditorGUILayout.EndHorizontal();
        Legend();

        var shown = Shown();
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Tick shown", "Keep a collider on every mesh in the list below (with the current filter and search).")))
            foreach (var i in shown) i.keep = true;
        if (GUILayout.Button(new GUIContent("Untick shown", "Remove the collider from every mesh in the list below.")))
            foreach (var i in shown) i.keep = false;
        if (GUILayout.Button(new GUIContent("Untick all", "Remove every collider of the model. Then tick the few you need.")))
            foreach (var i in m_Items) i.keep = false;
        EditorGUILayout.EndHorizontal();

        List(shown);

        var sel = new HashSet<GameObject>(Selection.gameObjects);
        var selected = m_Items.Where(i => i.go != null && sel.Contains(i.go)).ToList();
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("Selected: " + selected.Count, GUILayout.Width(80));
        GUI.enabled = selected.Count > 0;
        if (GUILayout.Button(new GUIContent("Tick", "Keep a collider on the selected meshes (selected here or in the Scene view)."))) foreach (var i in selected) i.keep = true;
        if (GUILayout.Button(new GUIContent("Untick", "Remove the collider from the selected meshes."))) foreach (var i in selected) i.keep = false;
        if (GUILayout.Button(new GUIContent("Frame", "Show the selected meshes in the Scene view.")) && SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("3. Apply", "Removes the unticked Mesh Colliders and adds one to ticked meshes that have none. Edit > Undo puts them back.");
        int remove = m_Items.Count(i => i.go != null && i.HasCollider && !i.keep);
        int add = m_Items.Count(i => i.go != null && !i.HasCollider && i.keep);
        int keep = m_Items.Count(i => i.go != null && i.keep);
        GUILayout.Label("Keep " + keep + " · remove " + remove + (add > 0 ? " · add " + add : ""), EditorStyles.boldLabel);
        GUI.enabled = remove + add > 0;
        if (GUILayout.Button(new GUIContent("Apply", "Remove the unticked colliders (and add the new ones). Undo with Edit > Undo."), GUILayout.Height(26))
            && EditorUtility.DisplayDialog("Collider Cleanup", "Remove " + remove + " Mesh Collider" + (remove == 1 ? "" : "s") + (add > 0 ? " and add " + add : "") + "?\n\nYou can undo this with Edit > Undo.", "Apply", "Cancel"))
            Apply();
        GUI.enabled = true;
        if (m_GeneratedBy.Count > 0)
        {
            EditorGUILayout.HelpBox("Some colliders come from the model's import setting Generate Colliders. They are removed in this scene only: the model keeps the setting, so a new copy of it will have them again.", MessageType.None);
            if (GUILayout.Button(new GUIContent("Select model", "Select the model file, to see its Generate Colliders setting (Model tab)."), GUILayout.Width(100)))
                Selection.activeObject = AssetDatabase.LoadMainAssetAtPath(m_GeneratedBy[0]);
        }
        VRgardenStyles.EndSection();
    }

    void Legend()
    {
        EditorGUILayout.BeginHorizontal();
        LegendItem("Selected", k_Selected);
        foreach (Kind k in System.Enum.GetValues(typeof(Kind))) LegendItem(k.ToString(), ColourOf(k));
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();
    }

    void LegendItem(string text, Color c)
    {
        var r = GUILayoutUtility.GetRect(10, 10, GUILayout.Width(10), GUILayout.Height(16));
        EditorGUI.DrawRect(new Rect(r.x, r.y + 4, 10, 10), c);
        var old = GUI.contentColor;
        GUI.contentColor = c;
        GUILayout.Label(text, m_Legend, GUILayout.ExpandWidth(false));
        GUI.contentColor = old;
        GUILayout.Space(6);
    }

    void List(List<Item> shown)
    {
        var sel = new HashSet<GameObject>(Selection.gameObjects);
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll, GUILayout.MinHeight(160), GUILayout.ExpandHeight(true));
        int first = Mathf.Max(0, (int)(m_Scroll.y / k_Row) - 2);
        int last = Mathf.Min(shown.Count, first + (int)(position.height / k_Row) + 4);
        GUILayout.Space(first * k_Row);
        for (int n = first; n < last; n++)
        {
            var it = shown[n];
            var r = GUILayoutUtility.GetRect(10, k_Row, GUILayout.ExpandWidth(true), GUILayout.Height(k_Row));
            if (sel.Contains(it.go)) EditorGUI.DrawRect(r, new Color(k_Selected.r, k_Selected.g, k_Selected.b, 0.28f));

            it.keep = GUI.Toggle(new Rect(r.x + 2, r.y + 2, 18, 16), it.keep, new GUIContent("", it.keep ? "Keeps a collider. Untick to remove it." : "No collider after Apply. Tick to keep (or add) one."));

            var old = GUI.contentColor;
            GUI.contentColor = ColourOf(it.kind);
            GUI.Label(new Rect(r.x + 24, r.y, 58, r.height), new GUIContent(it.kind.ToString(), "From the direction its faces point to."), m_Kind);
            GUI.contentColor = old;

            var nameRect = new Rect(r.x + 84, r.y, r.width - 84 - 92, r.height);
            string label = it.go.name + (it.HasCollider ? "" : "   (no collider)");
            if (GUI.Button(nameRect, new GUIContent(label, it.path + "\nClick: select · Ctrl/Cmd: add · Shift: range"), m_Name)) Click(it, shown);
            GUI.Label(new Rect(r.xMax - 90, r.y, 88, r.height), it.triangles.ToString("N0") + " tris", m_Tris);
        }
        GUILayout.Space(Mathf.Max(0, shown.Count - last) * k_Row);
        EditorGUILayout.EndScrollView();
    }

    void Click(Item it, List<Item> shown)
    {
        var e = Event.current;
        if ((e.control || e.command) && !e.shift)
        {
            var list = Selection.objects.ToList();
            if (list.Contains(it.go)) list.Remove(it.go); else list.Add(it.go);
            Selection.objects = list.ToArray();
        }
        else if (e.shift && m_LastClicked != null && shown.Contains(m_LastClicked))
        {
            int a = shown.IndexOf(m_LastClicked), b = shown.IndexOf(it);
            Selection.objects = shown.GetRange(Mathf.Min(a, b), Mathf.Abs(a - b) + 1).Select(i => (Object)i.go).ToArray();
            return;   // keep the start of the range
        }
        else
        {
            Selection.activeGameObject = it.go;
            EditorGUIUtility.PingObject(it.go);
        }
        m_LastClicked = it;
    }

    // ------------------------------------------------------------------ apply

    void Apply()
    {
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Collider Cleanup");
        int failed = 0;
        foreach (var it in m_Items)
        {
            if (it.go == null) continue;
            if (!it.keep)
            {
                foreach (var c in it.colliders)
                {
                    if (c == null) continue;
                    try { Undo.DestroyObjectImmediate(c); } catch { failed++; }
                }
            }
            else if (!it.HasCollider)
            {
                var mc = Undo.AddComponent<MeshCollider>(it.go);
                if (mc.sharedMesh == null) mc.sharedMesh = it.mesh;
            }
        }
        Undo.CollapseUndoOperations(group);
        if (m_Root != null) EditorSceneManager.MarkSceneDirty(m_Root.scene);
        Scan();
        if (failed > 0) Debug.LogWarning("Collider Cleanup: " + failed + " collider(s) could not be removed (open the prefab to remove them there).");
    }

    // ------------------------------------------------------------------ scene view

    void OnScene(SceneView sv)
    {
        if (Event.current.type != EventType.Repaint || m_Items.Count == 0) return;
        var sel = new HashSet<GameObject>(Selection.gameObjects);
        if (!m_ColourAll && !m_Items.Any(i => i.go != null && sel.Contains(i.go))) return;
        if (m_Mat == null)
        {
            m_Mat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            m_Mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m_Mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m_Mat.SetInt("_Cull", (int)CullMode.Off);
            m_Mat.SetInt("_ZWrite", 0);
        }
        if (m_ColourAll)
            foreach (var it in m_Items)
                if (it.go != null && !sel.Contains(it.go)) Draw(it, ColourOf(it.kind), 0.35f, CompareFunction.LessEqual);
        foreach (var it in m_Items)
        {
            if (it.go == null || !sel.Contains(it.go)) continue;
            Draw(it, k_Selected, 0.15f, CompareFunction.Always);      // faint where it is hidden behind other things
            Draw(it, k_Selected, 0.55f, CompareFunction.LessEqual);   // strong where you can see it
        }
    }

    void Draw(Item it, Color c, float alpha, CompareFunction zTest)
    {
        if (it.mesh == null || !it.go.activeInHierarchy) return;
        c.a = alpha;
        m_Mat.SetColor("_Color", c);
        m_Mat.SetInt("_ZTest", (int)zTest);
        m_Mat.SetPass(0);
        var m = it.go.transform.localToWorldMatrix;
        for (int s = 0; s < it.mesh.subMeshCount; s++) Graphics.DrawMeshNow(it.mesh, m, s);
    }
}
