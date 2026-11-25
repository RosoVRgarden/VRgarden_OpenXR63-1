using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TexelDensity.Editor
{
    /// <summary>Scene-view materials that work in every render pipeline (immediate-mode drawing).</summary>
    static class TDDrawMaterials
    {
        static Material s_Transparent, s_Opaque;

        static Material Make(bool transparent)
        {
            var m = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            m.SetInt("_SrcBlend", (int)(transparent ? BlendMode.SrcAlpha : BlendMode.One));
            m.SetInt("_DstBlend", (int)(transparent ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            m.SetInt("_Cull", (int)CullMode.Off);
            m.SetInt("_ZWrite", transparent ? 0 : 1);
            m.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            return m;
        }

        public static Material Transparent { get { if (s_Transparent == null) s_Transparent = Make(true); return s_Transparent; } }
        public static Material Opaque { get { if (s_Opaque == null) s_Opaque = Make(false); return s_Opaque; } }

        /// <summary>Small push along the normal so overlays don't z-fight with the real mesh.</summary>
        public static float SurfaceOffset(Mesh mesh) => Mathf.Max(1e-5f, mesh.bounds.extents.magnitude * 0.0005f);
    }

    /// <summary>
    /// Face (triangle) selection, the Unity stand-in for Blender's Edit Mode selection.
    /// While Face Select Mode is on: click = select, Shift+click = add, Ctrl/Cmd+click = remove,
    /// drag = box select, double-click = select the whole UV island.
    /// </summary>
    [InitializeOnLoad]
    public static class TDFaceSelection
    {
        static readonly Dictionary<GameObject, HashSet<int>> s_Selection = new Dictionary<GameObject, HashSet<int>>();
        static readonly Dictionary<GameObject, Mesh> s_Highlight = new Dictionary<GameObject, Mesh>();
        static readonly int s_ControlHint = "TexelDensityFaceSelect".GetHashCode();

        static bool s_FaceMode;
        static bool s_PrevToolsHidden;
        static Vector2 s_DragStart, s_DragEnd;
        static bool s_Dragging;
        static int s_ClickCount;

        public static event Action Changed;

        public static Color HighlightColor = new Color(1f, 0.55f, 0.05f, 0.45f);

        static TDFaceSelection()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            Undo.undoRedoPerformed += InvalidateHighlights;
            AssemblyReloadEvents.beforeAssemblyReload += () => { FaceMode = false; InvalidateHighlights(); };
        }

        public static bool FaceMode
        {
            get => s_FaceMode;
            set
            {
                if (s_FaceMode == value) return;
                s_FaceMode = value;
                if (value) { s_PrevToolsHidden = Tools.hidden; Tools.hidden = true; }
                else Tools.hidden = s_PrevToolsHidden;
                SceneView.RepaintAll();
                Changed?.Invoke();
            }
        }

        public static HashSet<int> Get(GameObject go)
        {
            if (go == null) return null;
            return s_Selection.TryGetValue(go, out var set) ? set : null;
        }

        public static int Count(GameObject go) => Get(go)?.Count ?? 0;

        public static void Set(GameObject go, IEnumerable<int> triangles)
        {
            if (go == null) return;
            var set = new HashSet<int>(triangles);
            if (set.Count == 0) s_Selection.Remove(go); else s_Selection[go] = set;
            Invalidate(go);
        }

        public static void Add(GameObject go, IEnumerable<int> triangles)
        {
            if (go == null) return;
            if (!s_Selection.TryGetValue(go, out var set)) { set = new HashSet<int>(); s_Selection[go] = set; }
            set.UnionWith(triangles);
            if (set.Count == 0) s_Selection.Remove(go);
            Invalidate(go);
        }

        public static void Remove(GameObject go, IEnumerable<int> triangles)
        {
            if (go == null || !s_Selection.TryGetValue(go, out var set)) return;
            set.ExceptWith(triangles);
            if (set.Count == 0) s_Selection.Remove(go);
            Invalidate(go);
        }

        public static void Clear(GameObject go)
        {
            if (go == null) return;
            s_Selection.Remove(go);
            Invalidate(go);
        }

        public static void ClearAll()
        {
            s_Selection.Clear();
            InvalidateHighlights();
        }

        static void Invalidate(GameObject go)
        {
            if (s_Highlight.TryGetValue(go, out var m)) { if (m != null) UnityEngine.Object.DestroyImmediate(m); s_Highlight.Remove(go); }
            SceneView.RepaintAll();
            Changed?.Invoke();
        }

        public static void InvalidateHighlights()
        {
            foreach (var m in s_Highlight.Values) if (m != null) UnityEngine.Object.DestroyImmediate(m);
            s_Highlight.Clear();
            SceneView.RepaintAll();
        }

        // ------------------------------------------------------------------ batch commands

        static IEnumerable<int> All(int n) { for (int i = 0; i < n; i++) yield return i; }

        public static void SelectAll(List<GameObject> targets, int uvChannel)
        {
            foreach (var go in targets)
            {
                var t = TDMeshTarget.Create(go, uvChannel, out _);
                if (t != null) Set(go, All(t.TriangleCount));
            }
        }

        public static void Invert(List<GameObject> targets, int uvChannel)
        {
            foreach (var go in targets)
            {
                var t = TDMeshTarget.Create(go, uvChannel, out _);
                if (t == null) continue;
                var cur = Get(go) ?? new HashSet<int>();
                var inv = new List<int>();
                for (int i = 0; i < t.TriangleCount; i++) if (!cur.Contains(i)) inv.Add(i);
                Set(go, inv);
            }
        }

        public static void GrowToIslands(List<GameObject> targets, int uvChannel)
        {
            foreach (var go in targets)
            {
                var cur = Get(go);
                if (cur == null || cur.Count == 0) continue;
                var t = TDMeshTarget.Create(go, uvChannel, out _);
                if (t == null) continue;
                var result = new List<int>();
                foreach (var island in TDCore.ComputeIslands(t.localVerts, t.uvs, t.tris))
                {
                    foreach (int f in island)
                    {
                        if (!cur.Contains(f)) continue;
                        result.AddRange(island);
                        break;
                    }
                }
                Set(go, result);
            }
        }

        /// <summary>Drops indices that no longer exist (mesh was changed elsewhere).</summary>
        public static HashSet<int> GetValidated(GameObject go, int triangleCount)
        {
            var set = Get(go);
            if (set == null) return null;
            if (set.RemoveWhere(i => i >= triangleCount) > 0) Invalidate(go);
            return set;
        }

        // ------------------------------------------------------------------ scene GUI

        static void OnSceneGUI(SceneView sv)
        {
            if (!s_FaceMode) return;
            Event e = Event.current;
            int id = GUIUtility.GetControlID(s_ControlHint, FocusType.Passive);

            switch (e.GetTypeForControl(id))
            {
                case EventType.Layout:
                    HandleUtility.AddDefaultControl(id);
                    break;

                case EventType.MouseDown:
                    if (e.button == 0 && !e.alt && HandleUtility.nearestControl == id)
                    {
                        GUIUtility.hotControl = id;
                        s_DragStart = s_DragEnd = e.mousePosition;
                        s_Dragging = false;
                        s_ClickCount = e.clickCount;
                        e.Use();
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id)
                    {
                        s_DragEnd = e.mousePosition;
                        if ((s_DragEnd - s_DragStart).magnitude > 4f) s_Dragging = true;
                        e.Use();
                        sv.Repaint();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id && e.button == 0)
                    {
                        GUIUtility.hotControl = 0;
                        int mode = e.shift ? 1 : (EditorGUI.actionKey ? 2 : 0); // 0 replace, 1 add, 2 remove
                        var s = TDSettings.Instance;
                        var targets = TDMeshUtil.GetTargets(s.includeChildren);
                        if (s_Dragging) BoxSelect(targets, s.uvChannel, RectFrom(s_DragStart, s_DragEnd), mode);
                        else Pick(targets, s.uvChannel, e.mousePosition, mode, s_ClickCount >= 2);
                        s_Dragging = false;
                        e.Use();
                    }
                    break;

                case EventType.KeyDown:
                    if (e.keyCode == KeyCode.Escape) { FaceMode = false; e.Use(); }
                    break;

                case EventType.Repaint:
                    DrawHighlights(TDMeshUtil.GetTargets(TDSettings.Instance.includeChildren));
                    if (s_Dragging && GUIUtility.hotControl == id) DrawDragRect();
                    break;
            }
        }

        static Rect RectFrom(Vector2 a, Vector2 b) => Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        static void DrawDragRect()
        {
            Rect r = RectFrom(s_DragStart, s_DragEnd);
            Handles.BeginGUI();
            EditorGUI.DrawRect(r, new Color(1f, 0.6f, 0.1f, 0.12f));
            var c = new Color(1f, 0.6f, 0.1f, 0.9f);
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), c);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), c);
            EditorGUI.DrawRect(new Rect(r.x, r.y, 1, r.height), c);
            EditorGUI.DrawRect(new Rect(r.xMax - 1, r.y, 1, r.height), c);
            Handles.EndGUI();
        }

        static void Apply(GameObject go, List<int> tris, int mode)
        {
            if (mode == 1) Add(go, tris);
            else if (mode == 2) Remove(go, tris);
            else Set(go, tris);
        }

        static void Pick(List<GameObject> targets, int uvChannel, Vector2 guiPoint, int mode, bool island)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(guiPoint);
            float best = float.MaxValue;
            TDMeshTarget bestTarget = null;
            int bestTri = -1;

            foreach (var go in targets)
            {
                var t = TDMeshTarget.Create(go, uvChannel, out _);
                if (t == null) continue;
                for (int i = 0; i < t.TriangleCount; i++)
                {
                    if (RayTriangle(ray, t.worldVerts[t.tris[i * 3]], t.worldVerts[t.tris[i * 3 + 1]], t.worldVerts[t.tris[i * 3 + 2]], out float d) && d < best)
                    {
                        best = d;
                        bestTarget = t;
                        bestTri = i;
                    }
                }
            }

            if (mode == 0)
                foreach (var go in targets) if (bestTarget == null || go != bestTarget.gameObject) Clear(go);

            if (bestTarget == null) { if (mode == 0) ClearAll(); return; }

            var picked = new List<int> { bestTri };
            if (island)
            {
                foreach (var isl in TDCore.ComputeIslands(bestTarget.localVerts, bestTarget.uvs, bestTarget.tris))
                    if (Array.IndexOf(isl, bestTri) >= 0) { picked = new List<int>(isl); break; }
                if (mode == 0) mode = 1; // double click extends the click that came just before
            }
            Apply(bestTarget.gameObject, picked, mode);
        }

        static void BoxSelect(List<GameObject> targets, int uvChannel, Rect rect, int mode)
        {
            Camera cam = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.camera : null;
            foreach (var go in targets)
            {
                var t = TDMeshTarget.Create(go, uvChannel, out _);
                if (t == null) continue;
                var inside = new List<int>();
                for (int i = 0; i < t.TriangleCount; i++)
                {
                    Vector3 c = (t.worldVerts[t.tris[i * 3]] + t.worldVerts[t.tris[i * 3 + 1]] + t.worldVerts[t.tris[i * 3 + 2]]) / 3f;
                    if (cam != null && cam.WorldToViewportPoint(c).z <= 0) continue;
                    if (rect.Contains(HandleUtility.WorldToGUIPoint(c))) inside.Add(i);
                }
                Apply(go, inside, mode);
            }
        }

        // Möller–Trumbore, double sided
        static bool RayTriangle(Ray r, Vector3 a, Vector3 b, Vector3 c, out float dist)
        {
            dist = 0;
            Vector3 e1 = b - a, e2 = c - a;
            Vector3 p = Vector3.Cross(r.direction, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-12f) return false;
            float inv = 1f / det;
            Vector3 s = r.origin - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0 || u > 1) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(r.direction, q) * inv;
            if (v < 0 || u + v > 1) return false;
            dist = Vector3.Dot(e2, q) * inv;
            return dist > 0;
        }

        static void DrawHighlights(List<GameObject> targets)
        {
            var mat = TDDrawMaterials.Transparent;
            mat.SetColor("_Color", HighlightColor);
            bool passSet = false;
            foreach (var go in targets)
            {
                var set = Get(go);
                if (set == null || set.Count == 0) continue;
                if (!s_Highlight.TryGetValue(go, out var mesh) || mesh == null)
                {
                    mesh = BuildHighlight(go, set);
                    if (mesh == null) continue;
                    s_Highlight[go] = mesh;
                }
                if (!passSet) { mat.SetPass(0); passSet = true; }
                Graphics.DrawMeshNow(mesh, go.transform.localToWorldMatrix);
            }
        }

        static Mesh BuildHighlight(GameObject go, HashSet<int> set)
        {
            var t = TDMeshTarget.Create(go, TDSettings.Instance.uvChannel, out _);
            if (t == null) return null;
            float off = TDDrawMaterials.SurfaceOffset(t.mesh) * 2f;
            var verts = new List<Vector3>(set.Count * 3);
            var idx = new List<int>(set.Count * 3);
            foreach (int f in set)
            {
                if (f >= t.TriangleCount) continue;
                Vector3 a = t.localVerts[t.tris[f * 3]], b = t.localVerts[t.tris[f * 3 + 1]], c = t.localVerts[t.tris[f * 3 + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a).normalized * off;
                idx.Add(verts.Count); verts.Add(a + n);
                idx.Add(verts.Count); verts.Add(b + n);
                idx.Add(verts.Count); verts.Add(c + n);
            }
            var m = new Mesh { hideFlags = HideFlags.HideAndDontSave, name = "TD Face Selection" };
            if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(verts);
            var cols = new List<Color>(verts.Count);
            for (int i = 0; i < verts.Count; i++) cols.Add(Color.white);
            m.SetColors(cols);
            m.SetTriangles(idx, 0);
            return m;
        }
    }
}
