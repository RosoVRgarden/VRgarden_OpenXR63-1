using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Tools › Optimise › Instancing Check.
/// Objects whose material has GPU Instancing ticked are usually plants (grass, ferns, bushes, trees) repeated many times.
/// If they are also marked Batching Static, Unity turns their instancing off at run time
/// ("This Renderer uses static batching and instanced Shaders..."). This lists them and removes Batching Static,
/// keeping the other Static flags (occlusion culling, lightmaps).
/// </summary>
public class PlantCheckWindow : EditorWindow
{
    class Group { public string name; public List<Renderer> renderers = new List<Renderer>(); public int conflicts; }

    readonly List<Group> m_Groups = new List<Group>();
    int m_Total, m_Conflicts;
    string m_Scene;
    Vector2 m_Page;
    GUIStyle m_Help, m_Dot, m_Name, m_Select;

    [MenuItem("Tools/Optimise/Instancing Check", false, -999988)]
    static void Open()
    {
        var w = GetWindow<PlantCheckWindow>("Instancing Check");
        w.minSize = new Vector2(420, 360);
        w.Scan();
    }

    void OnEnable() => Scan();
    void OnHierarchyChange() { Scan(); Repaint(); }

    static bool Instanced(Renderer r) => r.sharedMaterials.Any(m => m != null && m.enableInstancing);
    static bool Batched(Renderer r) => GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.BatchingStatic);

    void Scan()
    {
        m_Groups.Clear();
        m_Scene = SceneManager.GetActiveScene().name;
        var byName = new Dictionary<string, Group>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (!s.isLoaded) continue;
            foreach (var root in s.GetRootGameObjects())
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!Instanced(r)) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    string name = mf != null && mf.sharedMesh != null ? mf.sharedMesh.name : r.name;
                    if (!byName.TryGetValue(name, out var g)) byName[name] = g = new Group { name = name };
                    g.renderers.Add(r);
                    if (Batched(r)) g.conflicts++;
                }
        }
        m_Groups.AddRange(byName.Values.OrderByDescending(g => g.conflicts > 0).ThenByDescending(g => g.renderers.Count).ThenBy(g => g.name));
        m_Total = m_Groups.Sum(g => g.renderers.Count);
        m_Conflicts = m_Groups.Sum(g => g.conflicts);
    }

    void RemoveBatchingStatic(IEnumerable<Renderer> renderers)
    {
        var gos = renderers.Where(r => r != null && Batched(r)).Select(r => r.gameObject).Distinct().ToArray();
        Undo.RecordObjects(gos, "Remove Batching Static");
        foreach (var go in gos) GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(go) & ~StaticEditorFlags.BatchingStatic);
        UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
        Scan();
    }

    void OnGUI()
    {
        if (m_Help == null || m_Dot == null || m_Name == null || m_Select == null)   // also after a recompile with the window open
        {
            m_Help = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(6, 6, 8, 8), wordWrap = true, fontSize = 11 };   // padding
            m_Dot = new GUIStyle(EditorStyles.label) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
            m_Name = new GUIStyle(EditorStyles.label) { contentOffset = new Vector2(0, -1) };   // the names 1 pt higher
            m_Select = new GUIStyle(EditorStyles.miniButton);   // Select 1 pt higher than a normal mini button
            m_Select.margin = new RectOffset(m_Select.margin.left, m_Select.margin.right, Mathf.Max(0, m_Select.margin.top - 1), m_Select.margin.bottom + 1);
        }
        VRgardenStyles.Banner("Instancing Check", "Objects such as plants use GPU Instancing.");
        m_Page = EditorGUILayout.BeginScrollView(m_Page);

        // ---- 1. Plants
        var issues = m_Groups.Where(g => g.conflicts > 0).ToList();   // only the plants with a problem
        VRgardenStyles.BeginSection("1. Objects" + (issues.Count > 0 ? " (" + m_Conflicts + " to fix)" : ""), "Objects whose material has GPU Instancing ticked (usually plants: grass, ferns, bushes, trees) and that are also marked Batching Static. " + m_Total + " objects with GPU Instancing in the scene.");
        if (issues.Count == 0) GUILayout.Label(m_Total == 0 ? "No object uses GPU Instancing in " + m_Scene + "." : "Scanned " + m_Total + " objects, no problem.", EditorStyles.miniLabel);
        List<Renderer> toFix = null;   // fixed after the list is drawn (fixing rebuilds the list)
        foreach (var g in issues.Take(40))
            using (new EditorGUILayout.HorizontalScope())
            {
                var old = GUI.contentColor;
                GUI.contentColor = g.conflicts > 0 ? new Color(0.92f, 0.3f, 0.3f) : new Color(0.35f, 0.78f, 0.35f);
                GUILayout.Label(new GUIContent("●", g.conflicts > 0 ? "Batching Static: instancing is turned off when the scene runs." : "Fine: instancing works."), m_Dot, GUILayout.Width(14));
                GUI.contentColor = old;
                GUILayout.Label(new GUIContent(g.name + " ×" + g.renderers.Count, string.Join(", ", g.renderers.Take(10).Select(r => r.name)) + (g.renderers.Count > 10 ? "…" : "")), m_Name, GUILayout.MinWidth(60));
                if (GUILayout.Button(new GUIContent("Fix", "Remove Batching Static from these " + g.conflicts + " objects (the other Static flags stay). Undo works."), m_Select, GUILayout.Width(40)))
                    toFix = g.renderers;
                if (GUILayout.Button(new GUIContent("Select", "Select these objects in the scene."), m_Select, GUILayout.Width(50)))
                {
                    var objs = g.renderers.Where(r => r != null).Select(r => (Object)r.gameObject).ToArray();
                    Selection.objects = objs;
                    if (objs.Length > 0) EditorGUIUtility.PingObject(objs[0]);
                }
            }
        if (issues.Count > 40) GUILayout.Label("… and " + (issues.Count - 40) + " more.", EditorStyles.miniLabel);
        GUILayout.Space(4);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("Scan again", "Check the open scene (" + m_Scene + ") again."), GUILayout.Width(90))) Scan();
            if (m_Conflicts > 0 && GUILayout.Button(new GUIContent("Remove Batching Static (" + m_Conflicts + ")", "Remove Batching Static from all the plants above (the other Static flags stay: occlusion culling, lightmaps). Undo works. Save the scene to keep the change."), GUILayout.Width(220)))
                toFix = m_Groups.SelectMany(g => g.renderers).ToList();
        }
        if (toFix != null) RemoveBatchingStatic(toFix);
        VRgardenStyles.EndSection();

        GUILayout.Label(new GUIContent("Why: GPU Instancing draws many copies of the same object at once. Batching Static merges objects into big meshes when the scene runs, which turns instancing off. " +
            "For objects repeated many times, instancing is the better choice. " +
            "Keep Batching Static for walls, floors and furniture that never move.", EditorGUIUtility.IconContent("console.infoicon").image), m_Help);
        EditorGUILayout.EndScrollView();
    }
}
