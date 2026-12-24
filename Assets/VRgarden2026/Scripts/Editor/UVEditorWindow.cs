using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// A simple UV editor: shows the selected object's texture with its UVs drawn on top. Click a UV island
/// (e.g. the blade of a sword) to select it: it is highlighted here and on the object. Then move it (drag),
/// scale, rotate, flip it, or crop: fit it into a rectangle you draw over the texture, so it shows only that
/// piece of the image. The texture is never changed. Save writes an edited copy of the mesh next to the
/// model and puts it on the object (the model file stays untouched).
/// </summary>
public class UVEditorWindow : EditorWindow
{

    // ---- target
    Renderer m_Renderer;
    Mesh m_Original;          // the mesh the object had when it was picked
    Mesh m_Work;              // the edited copy (null until the first edit, unless the object already uses a saved copy)
    bool m_Dirty;             // edits not saved yet
    int m_Sub;                // submesh = material slot shown
    string[] m_TexNames = new string[0];
    int m_Tex;

    // ---- UV data of the shown submesh
    Vector2[] m_UV;
    int[] m_Tris;
    int[] m_TriIsland;        // island of each triangle
    List<int>[] m_IslandVerts;
    readonly HashSet<int> m_Selected = new HashSet<int>();   // selected islands
    readonly List<Vector2[]> m_History = new List<Vector2[]>();

    // ---- view
    Vector2 m_Origin;         // UV at the canvas' bottom-left
    float m_Scale = 400;      // pixels per UV unit
    bool m_ViewSet;
    float m_ScaleField = 100, m_RotateField = 90;
    bool m_KeepAspect = true;
    bool m_Dragging, m_Panning, m_Cropping;
    bool m_ShowFrame;       // the frame with its four corners, shown with the Frame button
    int m_Corner = -1;        // corner of the frame being dragged (0 bottom-left, 1 bottom-right, 2 top-right, 3 top-left)
    Vector2 m_Anchor, m_CornerStart;
    Vector2[] m_Snapshot;     // UVs when the corner drag started
    Vector2 m_DragStart, m_DragLast;
    Rect m_CropRect;          // in UV
    Rect m_LastCrop;          // last crop, for the PNG export
    Vector2 m_Side;
    Material m_Mat;
    Mesh m_Highlight;
    string m_Message;
    GUIStyle m_Help;

    [MenuItem("Tools/Material/UV Editor", false, -999992)]
    static void Open()
    {
        var w = GetWindow<UVEditorWindow>("UV Editor");
        w.minSize = new Vector2(760, 540);
        w.Pick();
    }

    void OnEnable()
    {
        SceneView.duringSceneGui += OnScene;
        // After a recompile Unity restores only part of the window's data: read the mesh again.
        if (m_Renderer != null && Current != null) LoadSubmesh();
        else { m_UV = null; m_Tris = null; m_IslandVerts = null; }
    }
    void OnDisable()
    {
        SceneView.duringSceneGui -= OnScene;
        if (m_Mat != null) DestroyImmediate(m_Mat);
        if (m_Highlight != null) DestroyImmediate(m_Highlight);
        if (m_Dirty && m_Renderer != null && m_Work != null && !AssetDatabase.Contains(m_Work)
            && EditorUtility.DisplayDialog("UV Editor", "Save the UV changes on '" + m_Renderer.name + "'?", "Save", "Revert")) Save();
        else if (m_Dirty) Revert();
    }

    void OnSelectionChange()
    {
        var r = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponent<Renderer>() : null;
        if (r == null || r == m_Renderer || EditorUtility.IsPersistent(r)) return;
        if (m_Dirty)
        {
            int c = EditorUtility.DisplayDialogComplex("UV Editor", "Save the UV changes on '" + m_Renderer.name + "' before editing '" + r.name + "'?", "Save", "Keep editing " + m_Renderer.name, "Revert");
            if (c == 1) return;
            if (c == 0) Save(); else Revert();
        }
        Pick();
        Repaint();
    }

    // ------------------------------------------------------------------ target

    static Mesh MeshOf(Renderer r) => r is SkinnedMeshRenderer s ? s.sharedMesh : r != null && r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;

    static void SetMesh(Renderer r, Mesh m)
    {
        if (r is SkinnedMeshRenderer s) { Undo.RecordObject(s, "UV Editor"); s.sharedMesh = m; PrefabUtility.RecordPrefabInstancePropertyModifications(s); }
        else { var f = r.GetComponent<MeshFilter>(); Undo.RecordObject(f, "UV Editor"); f.sharedMesh = m; PrefabUtility.RecordPrefabInstancePropertyModifications(f); }
        EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
    }

    static bool IsSavedCopy(Mesh m) => m != null && AssetDatabase.GetAssetPath(m).Contains("/Edited UVs/");

    void Pick()
    {
        var go = Selection.activeGameObject;
        var r = go != null && !EditorUtility.IsPersistent(go) ? go.GetComponent<Renderer>() : null;
        m_Renderer = MeshOf(r) != null ? r : null;
        m_Original = MeshOf(m_Renderer);
        m_Work = IsSavedCopy(m_Original) ? m_Original : null;   // a copy saved earlier is edited in place
        m_Dirty = false;
        m_Sub = 0;
        m_History.Clear();
        m_Message = null;
        LoadSubmesh();
        m_ViewSet = false;
    }

    Mesh Current => m_Work != null ? m_Work : m_Original;

    void LoadSubmesh()
    {
        m_Selected.Clear();
        m_UV = null; m_Tris = null;
        var mesh = Current;
        if (mesh == null) return;
        m_Sub = Mathf.Clamp(m_Sub, 0, mesh.subMeshCount - 1);
        m_UV = mesh.uv;
        if (m_UV == null || m_UV.Length == 0) { m_Message = "This mesh has no UVs."; m_UV = null; return; }
        m_Tris = mesh.GetTriangles(m_Sub);
        BuildIslands(mesh.vertices);
        // Textures of the material in this slot (Base Map first).
        var mats = m_Renderer.sharedMaterials;
        var mat = m_Sub < mats.Length ? mats[m_Sub] : null;
        var names = mat == null ? new List<string>() : mat.GetTexturePropertyNames().Where(n => mat.GetTexture(n) is Texture2D).ToList();
        foreach (var main in new[] { "_BaseColorMap", "_MainTex", "_BaseMap" })
            if (names.Remove(main)) names.Insert(0, main);
        m_TexNames = names.ToArray();
        m_Tex = 0;
        UpdateHighlight();
    }

    Texture2D ShownTexture()
    {
        var mats = m_Renderer != null ? m_Renderer.sharedMaterials : null;
        var mat = mats != null && m_Sub < mats.Length ? mats[m_Sub] : null;
        return mat != null && m_Tex < m_TexNames.Length ? mat.GetTexture(m_TexNames[m_Tex]) as Texture2D : null;
    }

    /// <summary>Islands: triangles joined by shared vertices, or by vertices at the same place with the same UV (hard edges split vertices).</summary>
    void BuildIslands(Vector3[] pos)
    {
        int n = m_UV.Length;
        var parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;
        int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
        var used = new HashSet<int>(m_Tris);
        var weld = new Dictionary<(long, long, long, long, long), int>();
        foreach (int v in used)
        {
            var key = ((long)Mathf.Round(m_UV[v].x * 100000), (long)Mathf.Round(m_UV[v].y * 100000),
                       (long)Mathf.Round(pos[v].x * 10000), (long)Mathf.Round(pos[v].y * 10000), (long)Mathf.Round(pos[v].z * 10000));
            if (weld.TryGetValue(key, out int other)) Union(v, other); else weld[key] = v;
        }
        for (int t = 0; t < m_Tris.Length; t += 3) { Union(m_Tris[t], m_Tris[t + 1]); Union(m_Tris[t], m_Tris[t + 2]); }
        var ids = new Dictionary<int, int>();
        m_TriIsland = new int[m_Tris.Length / 3];
        for (int t = 0; t < m_TriIsland.Length; t++)
        {
            int root = Find(m_Tris[t * 3]);
            if (!ids.TryGetValue(root, out int id)) ids[root] = id = ids.Count;
            m_TriIsland[t] = id;
        }
        m_IslandVerts = new List<int>[ids.Count];
        for (int i = 0; i < ids.Count; i++) m_IslandVerts[i] = new List<int>();
        var seen = new HashSet<int>();
        for (int t = 0; t < m_TriIsland.Length; t++)
            for (int k = 0; k < 3; k++) { int v = m_Tris[t * 3 + k]; if (seen.Add(v)) m_IslandVerts[m_TriIsland[t]].Add(v); }
    }

    // ------------------------------------------------------------------ edits

    IEnumerable<int> SelectedVerts => m_Selected.SelectMany(i => m_IslandVerts[i]).Distinct();

    Rect SelectionBounds()
    {
        var vs = SelectedVerts.ToList();
        if (vs.Count == 0) return new Rect();
        float x0 = vs.Min(v => m_UV[v].x), x1 = vs.Max(v => m_UV[v].x), y0 = vs.Min(v => m_UV[v].y), y1 = vs.Max(v => m_UV[v].y);
        return Rect.MinMaxRect(x0, y0, x1, y1);
    }

    /// <summary>Before an edit: remember the UVs (for Undo) and make sure the object shows an editable copy.</summary>
    void BeginEdit()
    {
        m_History.Add((Vector2[])m_UV.Clone());
        if (m_History.Count > 50) m_History.RemoveAt(0);
        if (m_Work == null)
        {
            m_Work = Instantiate(m_Original);
            m_Work.name = m_Original.name + " (UV edited)";
            SetMesh(m_Renderer, m_Work);
        }
    }

    void EndEdit()
    {
        m_Work.uv = m_UV;
        m_Dirty = true;
        if (AssetDatabase.Contains(m_Work)) EditorUtility.SetDirty(m_Work);
        UpdateHighlight();
        SceneView.RepaintAll();
    }

    void Transform(System.Func<Vector2, Vector2> f)
    {
        if (m_Selected.Count == 0) return;
        BeginEdit();
        foreach (int v in SelectedVerts) m_UV[v] = f(m_UV[v]);
        EndEdit();
    }

    void ScaleBy(float s) { var c = SelectionBounds().center; Transform(uv => c + (uv - c) * s); }
    void Rotate(float degrees)
    {
        var c = SelectionBounds().center;
        float a = degrees * Mathf.Deg2Rad, cos = Mathf.Cos(a), sin = Mathf.Sin(a);
        Transform(uv => { var d = uv - c; return c + new Vector2(d.x * cos - d.y * sin, d.x * sin + d.y * cos); });
    }
    void Flip(bool horizontal) { var c = SelectionBounds().center; Transform(uv => horizontal ? new Vector2(2 * c.x - uv.x, uv.y) : new Vector2(uv.x, 2 * c.y - uv.y)); }

    /// <summary>Crop: fit the selection into the rectangle (the part then shows only that piece of the texture).</summary>
    void FitInto(Rect target) => FitInto(target, m_KeepAspect);

    void FitInto(Rect target, bool keepAspect)
    {
        var b = SelectionBounds();
        if (b.width <= 0 && b.height <= 0) return;
        float sx = b.width > 0 ? target.width / b.width : 1, sy = b.height > 0 ? target.height / b.height : 1;
        if (keepAspect) sx = sy = Mathf.Min(b.width > 0 ? sx : sy, b.height > 0 ? sy : sx);
        var from = b.center; var to = target.center;
        Transform(uv => to + new Vector2((uv.x - from.x) * sx, (uv.y - from.y) * sy));
        m_LastCrop = target;
    }

    void UndoEdit()
    {
        if (m_History.Count == 0) return;
        m_UV = m_History[m_History.Count - 1];
        m_History.RemoveAt(m_History.Count - 1);
        if (m_Work != null) { m_Work.uv = m_UV; m_Dirty = true; }
        UpdateHighlight();
        SceneView.RepaintAll();
    }

    void Save()
    {
        if (m_Work == null || m_Renderer == null) return;
        if (!AssetDatabase.Contains(m_Work))
        {
            string src = AssetDatabase.GetAssetPath(m_Original);
            string folder = (string.IsNullOrEmpty(src) || !src.StartsWith("Assets") ? "Assets" : Path.GetDirectoryName(src).Replace('\\', '/')) + "/Edited UVs";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Path.GetDirectoryName(folder).Replace('\\', '/'), "Edited UVs");
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + string.Join("_", m_Original.name.Split(Path.GetInvalidFileNameChars())) + " (UV edited).asset");
            AssetDatabase.CreateAsset(m_Work, path);
            SetMesh(m_Renderer, m_Work);
            m_Message = "Saved as " + path + " and put on " + m_Renderer.name + ". The model file is unchanged.";
        }
        else m_Message = "Saved " + AssetDatabase.GetAssetPath(m_Work) + ".";
        EditorUtility.SetDirty(m_Work);
        AssetDatabase.SaveAssets();
        m_Dirty = false;
    }

    void Revert()
    {
        if (m_Renderer == null) return;
        if (m_Work != null && !AssetDatabase.Contains(m_Work)) { SetMesh(m_Renderer, m_Original); DestroyImmediate(m_Work); m_Work = null; }
        else if (m_Work != null && m_History.Count > 0) { m_Work.uv = m_History[0]; EditorUtility.SetDirty(m_Work); }
        m_History.Clear();
        m_Dirty = false;
        LoadSubmesh();
        SceneView.RepaintAll();
    }

    /// <summary>Saves the last crop rectangle of the texture as a PNG next to the texture.</summary>
    void ExportCrop()
    {
        var tex = ShownTexture();
        if (tex == null || m_LastCrop.width <= 0) return;
        var r = Rect.MinMaxRect(Mathf.Clamp01(m_LastCrop.xMin), Mathf.Clamp01(m_LastCrop.yMin), Mathf.Clamp01(m_LastCrop.xMax), Mathf.Clamp01(m_LastCrop.yMax));
        int x = Mathf.RoundToInt(r.xMin * tex.width), y = Mathf.RoundToInt(r.yMin * tex.height);
        int w = Mathf.Max(1, Mathf.RoundToInt(r.width * tex.width)), h = Mathf.Max(1, Mathf.RoundToInt(r.height * tex.height));
        var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(tex, rt);   // works even when the texture isn't readable
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var piece = new Texture2D(w, h, TextureFormat.RGBA32, false);
        piece.ReadPixels(new Rect(x, y, w, h), 0, 0);
        piece.Apply();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        string src = AssetDatabase.GetAssetPath(tex);
        string path = AssetDatabase.GenerateUniqueAssetPath(Path.GetDirectoryName(src).Replace('\\', '/') + "/" + Path.GetFileNameWithoutExtension(src) + "_crop.png");
        File.WriteAllBytes(path, piece.EncodeToPNG());
        DestroyImmediate(piece);
        AssetDatabase.ImportAsset(path);
        EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Texture2D>(path));
        m_Message = "Saved the cropped piece of the texture as " + path + " (" + w + " × " + h + " px).";
    }

    // ------------------------------------------------------------------ GUI

    void OnGUI()
    {
        if (m_Help == null) m_Help = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(6, 6, 8, 8), wordWrap = true, fontSize = 11 };
        VRgardenStyles.Banner("UV Editor", "Select an object, click a part of its UVs, then move, scale, rotate or crop it over the texture.");
        if (m_Renderer == null || Current == null)
        {
            GUILayout.Label(new GUIContent("Select an object with a mesh (Mesh Renderer or Skinned Mesh Renderer) in the Hierarchy.", EditorGUIUtility.IconContent("console.infoicon").image), m_Help);
            if (GUILayout.Button("Use Selection", GUILayout.Width(110))) Pick();
            return;
        }
        using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))   // the UV view takes all the room left
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(250), GUILayout.ExpandHeight(true))) Side();
            var canvas = GUILayoutUtility.GetRect(100, 100, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            Canvas(canvas);
        }
    }

    void Side()
    {
        m_Side = EditorGUILayout.BeginScrollView(m_Side, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);   // no sideways scrolling
        VRgardenStyles.BeginSection("1. Object", "The object selected in the Hierarchy and the texture shown behind its UVs.");
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(m_Renderer.name + (m_Dirty ? "  (not saved)" : ""), EditorStyles.boldLabel, GUILayout.MinWidth(20), GUILayout.ExpandWidth(true));
            if (GUILayout.Button(new GUIContent("Select", "Show the model file (FBX or prefab) this object comes from in the Project window."), EditorStyles.miniButton, GUILayout.Width(50))) SelectSource();
        }
        var mats = m_Renderer.sharedMaterials;
        using (new EditorGUILayout.HorizontalScope())
        {
            if (Current.subMeshCount > 1)
            {
                EditorGUI.BeginChangeCheck();
                m_Sub = EditorGUILayout.Popup(m_Sub, // the material's name (each material has its own part of the mesh)
                    Enumerable.Range(0, Current.subMeshCount).Select(i => i < mats.Length && mats[i] != null ? mats[i].name : "Slot " + i + " (no material)").ToArray(), GUILayout.MinWidth(20));
                if (EditorGUI.EndChangeCheck()) LoadSubmesh();
            }
            else GUILayout.Label(new GUIContent(mats.Length > 0 && mats[0] != null ? mats[0].name : "No material", "The object's material."), GUILayout.MinWidth(20), GUILayout.ExpandWidth(true));
            var mat = m_Sub < mats.Length ? mats[m_Sub] : null;
            using (new EditorGUI.DisabledScope(mat == null))
                if (GUILayout.Button(new GUIContent("Select", "Show this material in the Project window."), EditorStyles.miniButton, GUILayout.Width(50)))
                { Selection.activeObject = mat; EditorGUIUtility.PingObject(mat); }
        }
        if (m_TexNames.Length == 0) GUILayout.Label("No texture: a checker is shown.", EditorStyles.miniLabel);
        if (m_UV != null) GUILayout.Label(m_IslandVerts.Length + " UV islands · " + m_Tris.Length / 3 + " triangles", EditorStyles.miniLabel);
        VRgardenStyles.EndSection();

        if (m_UV == null || m_IslandVerts == null) { EditorGUILayout.EndScrollView(); return; }

        VRgardenStyles.BeginSection("2. Select", "Click a UV island in the view: it turns orange here and on the object. Drag it to move it. Frame shows its frame: drag a corner to resize it. Shift: add · Ctrl/Cmd: remove · click an empty place: select nothing.");
        GUILayout.Label(m_Selected.Count == 0 ? "Nothing selected" : m_Selected.Count + " island" + (m_Selected.Count == 1 ? "" : "s") + " selected", EditorStyles.miniLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("Select all", "Select every island (the whole UV layout), e.g. to move or scale everything at once.")))
            {
                for (int i = 0; i < m_IslandVerts.Length; i++) m_Selected.Add(i);
                UpdateHighlight(); Repaint();
            }
            m_ShowFrame = GUILayout.Toggle(m_ShowFrame, new GUIContent("Frame", "Show the frame around the selection, with its four corners to drag."), "Button");
        }
        VRgardenStyles.EndSection();

        using (new EditorGUI.DisabledScope(m_Selected.Count == 0))
        {
            VRgardenStyles.BeginSection("3. Transform", "Changes the UVs of the selection only: the texture stays as it is.");
            FrameFields();
            GUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Scale", GUILayout.Width(50));
                m_ScaleField = EditorGUILayout.FloatField(m_ScaleField, GUILayout.Width(55));
                GUILayout.Label("%", GUILayout.Width(16));
                if (GUILayout.Button("Apply")) ScaleBy(Mathf.Max(0.01f, m_ScaleField / 100f));
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Rotate", GUILayout.Width(50));
                m_RotateField = EditorGUILayout.FloatField(m_RotateField, GUILayout.Width(55));
                GUILayout.Label("°", GUILayout.Width(16));
                if (GUILayout.Button("Apply")) Rotate(m_RotateField);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("⟲ 90°", "Rotate a quarter turn to the left."))) Rotate(90);
                if (GUILayout.Button(new GUIContent("⟳ 90°", "Rotate a quarter turn to the right."))) Rotate(-90);
                if (GUILayout.Button(new GUIContent("Flip ↔", "Mirror left / right."))) Flip(true);
                if (GUILayout.Button(new GUIContent("Flip ↕", "Mirror up / down."))) Flip(false);
            }
            VRgardenStyles.EndSection();
        }

        VRgardenStyles.BeginSection("4. Save", "Save writes an edited copy of the mesh in an 'Edited UVs' folder next to the model and puts it on the object. The model file stays untouched.");
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(m_History.Count == 0)) if (GUILayout.Button(new GUIContent("Undo", "Undo the last UV change."))) UndoEdit();
            using (new EditorGUI.DisabledScope(!m_Dirty)) if (GUILayout.Button(new GUIContent("Revert", "Go back to the UVs as they were when you picked the object."))) Revert();
        }
        using (new EditorGUI.DisabledScope(!m_Dirty)) if (GUILayout.Button("Save mesh copy", GUILayout.Height(26))) Save();
        using (new EditorGUI.DisabledScope(m_Selected.Count == 0 || ShownTexture() == null))
            if (GUILayout.Button(new GUIContent("Save image in frame as PNG", "Saves the piece of the texture inside the selection's frame as a new PNG next to the texture."))) { m_LastCrop = SelectionBounds(); ExportCrop(); }
        VRgardenStyles.EndSection();
        if (!string.IsNullOrEmpty(m_Message)) GUILayout.Label(new GUIContent(m_Message, EditorGUIUtility.IconContent("console.infoicon").image), m_Help);
        GUILayout.Label("View: scroll to zoom, middle-drag (or Alt + drag) to pan.", EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.EndScrollView();
    }

    /// <summary>The selection's frame in texture pixels (or UV when there is no texture): type a value and press Enter to place it exactly.</summary>
    void FrameFields()
    {
        var tex = ShownTexture();
        var b = m_Selected.Count > 0 ? SelectionBounds() : new Rect();
        float w = tex != null ? tex.width : 1, h = tex != null ? tex.height : 1;
        string unit = tex != null ? "px" : "UV";
        GUILayout.Label(new GUIContent("Frame (" + unit + ")", "The frame around the selection, measured on the texture. Drag its corners in the view (Shift keeps the proportions), or type exact values here and press Enter."), EditorStyles.miniBoldLabel);
        EditorGUI.BeginChangeCheck();
        float left, right, bottom, top;
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("Left", GUILayout.Width(38)); left = EditorGUILayout.DelayedFloatField((float)System.Math.Round(b.xMin * w, 2));
            GUILayout.Label("Right", GUILayout.Width(38)); right = EditorGUILayout.DelayedFloatField((float)System.Math.Round(b.xMax * w, 2));
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("Bottom", GUILayout.Width(38)); bottom = EditorGUILayout.DelayedFloatField((float)System.Math.Round(b.yMin * h, 2));
            GUILayout.Label("Top", GUILayout.Width(38)); top = EditorGUILayout.DelayedFloatField((float)System.Math.Round(b.yMax * h, 2));
        }
        if (EditorGUI.EndChangeCheck() && m_Selected.Count > 0)
            FitInto(Rect.MinMaxRect(Mathf.Min(left, right) / w, Mathf.Min(bottom, top) / h, Mathf.Max(left, right) / w, Mathf.Max(bottom, top) / h), false);
    }

    /// <summary>The model file (FBX) or prefab the object comes from, else its mesh's file, else the object itself.</summary>
    void SelectSource()
    {
        Object src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(m_Renderer.gameObject);
        string path = src != null ? AssetDatabase.GetAssetPath(src) : AssetDatabase.GetAssetPath(m_Original);
        Object target = !string.IsNullOrEmpty(path) && path.StartsWith("Assets") ? AssetDatabase.LoadMainAssetAtPath(path) : m_Renderer.gameObject;
        Selection.activeObject = target;
        EditorGUIUtility.PingObject(target);
    }

    string ShownTextureName(string prop)
    {
        var mats = m_Renderer.sharedMaterials;
        var t = m_Sub < mats.Length && mats[m_Sub] != null ? mats[m_Sub].GetTexture(prop) : null;
        return t != null ? t.name : "-";
    }

    // ---- canvas (UV space ↔ pixels inside the canvas group)
    Rect m_Canvas;
    Vector2 ToScreen(Vector2 uv) => new Vector2((uv.x - m_Origin.x) * m_Scale, m_Canvas.height - (uv.y - m_Origin.y) * m_Scale);
    Vector2 ToUV(Vector2 p) => new Vector2(p.x / m_Scale + m_Origin.x, (m_Canvas.height - p.y) / m_Scale + m_Origin.y);

    void FrameView()
    {
        var b = m_Selected.Count > 0 ? SelectionBounds() : new Rect(0, 0, 1, 1);
        float size = Mathf.Max(b.width, b.height, 0.01f) * 1.15f;
        m_Scale = Mathf.Min(m_Canvas.width, m_Canvas.height) / size;
        m_Origin = b.center - new Vector2(m_Canvas.width, m_Canvas.height) / m_Scale * 0.5f;
        Repaint();
    }

    void Canvas(Rect rect)
    {
        if (Event.current.type == EventType.Layout) return;   // the real size is only known after layout
        // The window was resized: grow or shrink the view with it, keeping the same middle.
        if (m_ViewSet && rect.size != m_Canvas.size && m_Canvas.width > 10 && rect.width > 10)
        {
            var middle = m_Origin + m_Canvas.size / m_Scale * 0.5f;
            m_Scale *= Mathf.Min(rect.width, rect.height) / Mathf.Min(m_Canvas.width, m_Canvas.height);
            m_Origin = middle - rect.size / m_Scale * 0.5f;
        }
        m_Canvas = rect;
        if (!m_ViewSet && rect.width > 10) { m_ViewSet = true; FrameView(); }
        EditorGUI.DrawRect(rect, new Color(0.16f, 0.16f, 0.16f));
        if (m_UV == null || m_IslandVerts == null || m_TriIsland == null) return;
        GUI.BeginGroup(rect);
        var e = Event.current;
        if (e.type == EventType.Repaint) DrawCanvas();
        HandleMouse(e);
        GUI.EndGroup();
    }

    void DrawCanvas()
    {
        var p0 = ToScreen(Vector2.zero); var p1 = ToScreen(Vector2.one);
        var square = Rect.MinMaxRect(p0.x, p1.y, p1.x, p0.y);
        var tex = ShownTexture();
        if (tex != null) GUI.DrawTexture(square, tex, ScaleMode.StretchToFill, false);
        else
        {
            for (int i = 0; i < 8; i++) for (int j = 0; j < 8; j++)
                EditorGUI.DrawRect(new Rect(square.x + i * square.width / 8, square.y + j * square.height / 8, square.width / 8, square.height / 8), (i + j) % 2 == 0 ? new Color(0.45f, 0.45f, 0.45f) : new Color(0.3f, 0.3f, 0.3f));
        }
        Handles.color = new Color(1, 1, 1, 0.35f);
        Handles.DrawSolidRectangleWithOutline(square, Color.clear, new Color(1, 1, 1, 0.5f));   // the 0–1 square

        // Selected islands: orange fill.
        if (m_Selected.Count > 0)
        {
            Handles.color = new Color(1f, 0.55f, 0.1f, 0.45f);
            for (int t = 0; t < m_TriIsland.Length; t++)
                if (m_Selected.Contains(m_TriIsland[t]))
                    Handles.DrawAAConvexPolygon(ToScreen(m_UV[m_Tris[t * 3]]), ToScreen(m_UV[m_Tris[t * 3 + 1]]), ToScreen(m_UV[m_Tris[t * 3 + 2]]));
        }
        // All UV edges.
        var segs = new List<Vector3>(m_Tris.Length * 2);
        var segsSel = new List<Vector3>();
        for (int t = 0; t < m_TriIsland.Length; t++)
        {
            var list = m_Selected.Contains(m_TriIsland[t]) ? segsSel : segs;
            Vector3 a = ToScreen(m_UV[m_Tris[t * 3]]), b = ToScreen(m_UV[m_Tris[t * 3 + 1]]), c = ToScreen(m_UV[m_Tris[t * 3 + 2]]);
            list.Add(a); list.Add(b); list.Add(b); list.Add(c); list.Add(c); list.Add(a);
        }
        Handles.color = new Color(0.6f, 0.9f, 1f, 0.55f);
        if (segs.Count > 0) Handles.DrawLines(segs.ToArray());
        Handles.color = new Color(1f, 0.75f, 0.3f, 1f);
        if (segsSel.Count > 0) Handles.DrawLines(segsSel.ToArray());

        // The frame around the selection, with its four corners to drag.
        if (m_Selected.Count > 0 && m_ShowFrame)
        {
            var b = SelectionBounds();
            Vector2 f0 = ToScreen(new Vector2(b.xMin, b.yMin)), f1 = ToScreen(new Vector2(b.xMax, b.yMax));
            Handles.DrawSolidRectangleWithOutline(Rect.MinMaxRect(f0.x, f1.y, f1.x, f0.y), Color.clear, new Color(1, 1, 1, 0.9f));
            for (int i = 0; i < 4; i++)
            {
                var c = ToScreen(Corner(b, i));
                var size = i == m_Corner ? 6f : 4.5f;
                Handles.DrawSolidRectangleWithOutline(new Rect(c.x - size, c.y - size, size * 2, size * 2), i == m_Corner ? new Color(1f, 0.75f, 0.3f) : Color.white, new Color(0, 0, 0, 0.8f));
            }
        }

        if (m_Cropping)
        {
            var c0 = ToScreen(new Vector2(m_CropRect.xMin, m_CropRect.yMin)); var c1 = ToScreen(new Vector2(m_CropRect.xMax, m_CropRect.yMax));
            Handles.DrawSolidRectangleWithOutline(Rect.MinMaxRect(c0.x, c1.y, c1.x, c0.y), new Color(1, 1, 1, 0.08f), Color.white);
        }
    }

    static Vector2 Corner(Rect b, int i) => i == 0 ? new Vector2(b.xMin, b.yMin) : i == 1 ? new Vector2(b.xMax, b.yMin) : i == 2 ? new Vector2(b.xMax, b.yMax) : new Vector2(b.xMin, b.yMax);

    int CornerAt(Vector2 mouse)
    {
        if (m_Selected.Count == 0 || !m_ShowFrame) return -1;
        var b = SelectionBounds();
        for (int i = 0; i < 4; i++) if ((ToScreen(Corner(b, i)) - mouse).sqrMagnitude < 8 * 8) return i;
        return -1;
    }

    int IslandAt(Vector2 uv)
    {
        for (int t = 0; t < m_TriIsland.Length; t++)
            if (InTriangle(uv, m_UV[m_Tris[t * 3]], m_UV[m_Tris[t * 3 + 1]], m_UV[m_Tris[t * 3 + 2]])) return m_TriIsland[t];
        return -1;
    }

    static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
        float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
        float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }

    void HandleMouse(Event e)
    {
        var local = new Rect(0, 0, m_Canvas.width, m_Canvas.height);
        switch (e.type)
        {
            case EventType.ScrollWheel when local.Contains(e.mousePosition):
            {
                var before = ToUV(e.mousePosition);
                m_Scale = Mathf.Clamp(m_Scale * (e.delta.y > 0 ? 0.9f : 1.1f), 20, 50000);
                m_Origin += before - ToUV(e.mousePosition);   // zoom around the mouse
                e.Use(); Repaint();
                break;
            }
            case EventType.MouseDown when local.Contains(e.mousePosition):
                m_DragStart = m_DragLast = e.mousePosition;
                if (e.button == 2 || (e.button == 0 && e.alt)) { m_Panning = true; e.Use(); break; }
                if (e.button != 0) break;
                {
                    int corner = CornerAt(e.mousePosition);
                    if (corner >= 0)
                    {
                        var b = SelectionBounds();
                        m_Corner = corner;
                        m_CornerStart = Corner(b, corner);
                        m_Anchor = Corner(b, (corner + 2) % 4);   // the opposite corner stays where it is
                        BeginEdit();
                        m_Snapshot = (Vector2[])m_UV.Clone();
                        e.Use(); Repaint();
                        break;
                    }
                }
                {
                    int island = IslandAt(ToUV(e.mousePosition));
                    if (e.shift && island >= 0) m_Selected.Add(island);
                    else if ((e.control || e.command) && island >= 0) m_Selected.Remove(island);
                    else if (island < 0) m_Selected.Clear();
                    else if (!m_Selected.Contains(island)) { m_Selected.Clear(); m_Selected.Add(island); }
                    UpdateHighlight();
                    m_Dragging = island >= 0 && m_Selected.Contains(island) && !e.shift && !(e.control || e.command);
                    if (m_Dragging) BeginEdit();   // one Undo step per drag
                    e.Use(); Repaint();
                }
                break;
            case EventType.MouseDrag:
                if (m_Corner >= 0)
                {
                    var now = ToUV(e.mousePosition);
                    var from = m_CornerStart - m_Anchor;
                    float sx = Mathf.Abs(from.x) > 1e-6f ? (now.x - m_Anchor.x) / from.x : 1f;
                    float sy = Mathf.Abs(from.y) > 1e-6f ? (now.y - m_Anchor.y) / from.y : 1f;
                    if (e.shift) { float k = Mathf.Abs(sx) > Mathf.Abs(sy) ? sx : sy; sx = sy = k; }   // Shift: keep the proportions
                    foreach (int v in SelectedVerts) m_UV[v] = m_Anchor + Vector2.Scale(m_Snapshot[v] - m_Anchor, new Vector2(sx, sy));
                    m_Work.uv = m_UV; m_Dirty = true;
                    e.Use(); Repaint(); SceneView.RepaintAll();
                }
                else if (m_Panning) { var d = e.mousePosition - m_DragLast; m_Origin -= new Vector2(d.x, -d.y) / m_Scale; m_DragLast = e.mousePosition; e.Use(); Repaint(); }
                else if (m_Cropping) { var a = ToUV(m_DragStart); var b = ToUV(e.mousePosition); m_CropRect = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y)); e.Use(); Repaint(); }
                else if (m_Dragging)
                {
                    var delta = ToUV(e.mousePosition) - ToUV(m_DragLast);
                    foreach (int v in SelectedVerts) m_UV[v] += delta;
                    m_Work.uv = m_UV; m_Dirty = true;
                    m_DragLast = e.mousePosition;
                    e.Use(); Repaint(); SceneView.RepaintAll();
                }
                break;
            case EventType.MouseUp:
                if (m_Corner >= 0) { m_Corner = -1; m_Snapshot = null; EndEdit(); e.Use(); Repaint(); }
                if (m_Cropping) { m_Cropping = false; if (m_CropRect.width > 0.0005f && m_CropRect.height > 0.0005f) FitInto(m_CropRect); e.Use(); Repaint(); }
                if (m_Dragging) { m_Dragging = false; if ((e.mousePosition - m_DragStart).sqrMagnitude < 4 && m_History.Count > 0) m_History.RemoveAt(m_History.Count - 1); else EndEdit(); }
                m_Panning = false;
                break;
        }
    }

    // ------------------------------------------------------------------ scene highlight

    void UpdateHighlight()
    {
        if (m_Highlight == null) m_Highlight = new Mesh { hideFlags = HideFlags.HideAndDontSave };
        m_Highlight.Clear();
        if (m_Selected.Count == 0 || m_Renderer == null || m_Tris == null) { SceneView.RepaintAll(); return; }
        Mesh src = Current;
        Vector3[] verts;
        if (m_Renderer is SkinnedMeshRenderer s) { var baked = new Mesh(); s.BakeMesh(baked, true); verts = baked.vertices; DestroyImmediate(baked); }   // the pose it has now
        else verts = src.vertices;
        var tris = new List<int>();
        for (int t = 0; t < m_TriIsland.Length; t++)
            if (m_Selected.Contains(m_TriIsland[t])) { tris.Add(m_Tris[t * 3]); tris.Add(m_Tris[t * 3 + 1]); tris.Add(m_Tris[t * 3 + 2]); }
        m_Highlight.indexFormat = verts.Length > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        m_Highlight.vertices = verts;
        m_Highlight.SetTriangles(tris, 0);
        SceneView.RepaintAll();
    }

    void OnScene(SceneView sv)
    {
        if (Event.current.type != EventType.Repaint || m_Renderer == null || m_Highlight == null || m_Highlight.vertexCount == 0 || m_Selected.Count == 0) return;
        if (m_Mat == null)
        {
            m_Mat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            m_Mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m_Mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m_Mat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            m_Mat.SetInt("_ZWrite", 0);
        }
        var m = m_Renderer is SkinnedMeshRenderer ? Matrix4x4.TRS(m_Renderer.transform.position, m_Renderer.transform.rotation, Vector3.one) : m_Renderer.transform.localToWorldMatrix;
        foreach (var pass in new[] { (0.15f, UnityEngine.Rendering.CompareFunction.Always), (0.55f, UnityEngine.Rendering.CompareFunction.LessEqual) })
        {
            m_Mat.SetColor("_Color", new Color(1f, 0.55f, 0.1f, pass.Item1));
            m_Mat.SetInt("_ZTest", (int)pass.Item2);
            m_Mat.SetPass(0);
            Graphics.DrawMeshNow(m_Highlight, m);
        }
    }
}
