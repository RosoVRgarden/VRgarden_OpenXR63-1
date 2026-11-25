using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TexelDensity.Editor
{
    /// <summary>
    /// Draws the baked "vertex colour" visualisation as a non-destructive overlay in the Scene view,
    /// plus the reference gradient bar. Your meshes and materials are never modified by baking.
    /// </summary>
    [InitializeOnLoad]
    public static class TDVisualizer
    {
        static readonly Dictionary<GameObject, Mesh> s_Overlays = new Dictionary<GameObject, Mesh>();
        static Texture2D s_Gradient;
        static GUIStyle s_LabelStyle, s_ShadowStyle;

        public static bool LegendVisible;
        public static float LegendMin, LegendMax;
        public static string LegendTitle = "";

        public static bool HasOverlays => s_Overlays.Count > 0;

        static TDVisualizer()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
        }

        public static void SetOverlay(GameObject go, Mesh coloured)
        {
            if (s_Overlays.TryGetValue(go, out var old) && old != null) Object.DestroyImmediate(old);
            s_Overlays[go] = coloured;
            SceneView.RepaintAll();
        }

        public static void Clear(IEnumerable<GameObject> objs)
        {
            foreach (var go in objs)
            {
                if (go != null && s_Overlays.TryGetValue(go, out var m))
                {
                    if (m != null) Object.DestroyImmediate(m);
                    s_Overlays.Remove(go);
                }
            }
            if (s_Overlays.Count == 0) LegendVisible = false;
            SceneView.RepaintAll();
        }

        public static void ClearAll()
        {
            foreach (var m in s_Overlays.Values) if (m != null) Object.DestroyImmediate(m);
            s_Overlays.Clear();
            LegendVisible = false;
            SceneView.RepaintAll();
        }

        /// <summary>Builds an un-indexed copy of the mesh with one flat colour per triangle.</summary>
        public static Mesh BuildOverlay(TDMeshTarget t, Color[] triColors, bool shade)
        {
            int n = t.TriangleCount;
            var verts = new Vector3[n * 3];
            var cols = new Color[n * 3];
            var idx = new int[n * 3];
            float off = TDDrawMaterials.SurfaceOffset(t.mesh);
            Vector3 light = new Vector3(0.35f, 0.85f, 0.4f).normalized;

            for (int f = 0; f < n; f++)
            {
                Vector3 a = t.localVerts[t.tris[f * 3]], b = t.localVerts[t.tris[f * 3 + 1]], c = t.localVerts[t.tris[f * 3 + 2]];
                Vector3 nrm = Vector3.Cross(b - a, c - a).normalized;
                Color col = triColors[f];
                if (shade)
                {
                    Vector3 wn = t.localToWorld.MultiplyVector(nrm).normalized;
                    float shadeK = 0.72f + 0.28f * Mathf.Abs(Vector3.Dot(wn, light));
                    col = new Color(col.r * shadeK, col.g * shadeK, col.b * shadeK, 1f);
                }
                Vector3 o = nrm * off;
                for (int k = 0; k < 3; k++)
                {
                    int v = f * 3 + k;
                    verts[v] = (k == 0 ? a : k == 1 ? b : c) + o;
                    cols[v] = col;
                    idx[v] = v;
                }
            }

            var m = new Mesh { hideFlags = HideFlags.HideAndDontSave, name = "TD Visualisation" };
            if (verts.Length > 65000) m.indexFormat = IndexFormat.UInt32;
            m.vertices = verts;
            m.colors = cols;
            m.triangles = idx;
            return m;
        }

        static void OnSceneGUI(SceneView sv)
        {
            if (Event.current.type != EventType.Repaint || s_Overlays.Count == 0) return;

            var dead = new List<GameObject>();
            var mat = TDDrawMaterials.Opaque;
            mat.SetColor("_Color", Color.white);
            mat.SetPass(0);
            foreach (var kv in s_Overlays)
            {
                if (kv.Key == null || kv.Value == null) { dead.Add(kv.Key); continue; }
                if (!kv.Key.activeInHierarchy) continue;
                Graphics.DrawMeshNow(kv.Value, kv.Key.transform.localToWorldMatrix);
            }
            foreach (var d in dead) s_Overlays.Remove(d);

            if (LegendVisible) DrawLegend(sv);
        }

        static Texture2D Gradient
        {
            get
            {
                if (s_Gradient != null) return s_Gradient;
                s_Gradient = new Texture2D(256, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                for (int x = 0; x < 256; x++) s_Gradient.SetPixel(x, 0, TDCore.ValueToColor(x / 255f, 0f, 1f));
                s_Gradient.Apply();
                return s_Gradient;
            }
        }

        static void DrawLegend(SceneView sv)
        {
            var s = TDSettings.Instance;
            if (s_LabelStyle == null)
            {
                s_LabelStyle = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter };
                s_LabelStyle.normal.textColor = Color.white;
                s_ShadowStyle = new GUIStyle(s_LabelStyle);
                s_ShadowStyle.normal.textColor = new Color(0, 0, 0, 0.85f);
            }

            float ppp = EditorGUIUtility.pixelsPerPoint;
            float viewW = sv.camera.pixelWidth / ppp;
            float viewH = sv.camera.pixelHeight / ppp;
            const float w = 250f, h = 15f;
            bool left = s.gradientAnchor == TDScreenAnchor.LeftBottom || s.gradientAnchor == TDScreenAnchor.LeftTop;
            bool bottom = s.gradientAnchor == TDScreenAnchor.LeftBottom || s.gradientAnchor == TDScreenAnchor.RightBottom;
            float x = left ? s.gradientOffsetX : viewW - s.gradientOffsetX - w;
            float y = bottom ? viewH - s.gradientOffsetY - h : s.gradientOffsetY + 18f;
            var bar = new Rect(x, y, w, h);

            int prec = TDCore.LabelPrecision(LegendMin, LegendMax);
            string F(float frac) => System.Math.Round(LegendMin + (LegendMax - LegendMin) * frac, prec).ToString(CultureInfo.InvariantCulture);

            Handles.BeginGUI();
            EditorGUI.DrawRect(new Rect(bar.x - 1, bar.y - 1, bar.width + 2, bar.height + 2), new Color(0, 0, 0, 0.6f));
            GUI.DrawTexture(bar, Gradient, ScaleMode.StretchToFill);
            Label(new Rect(bar.x - 30, bar.y - 18, 60, 16), F(0f));
            Label(new Rect(bar.center.x - 30, bar.y - 18, 60, 16), F(0.5f));
            Label(new Rect(bar.xMax - 30, bar.y - 18, 60, 16), F(1f));
            Label(new Rect(bar.x + w * 0.25f - 30, bar.yMax + 2, 60, 16), F(0.25f));
            Label(new Rect(bar.x + w * 0.75f - 30, bar.yMax + 2, 60, 16), F(0.75f));
            if (!string.IsNullOrEmpty(LegendTitle)) Label(new Rect(bar.x, bar.y - 34, w, 16), LegendTitle);
            Handles.EndGUI();
        }

        static void Label(Rect r, string text)
        {
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, s_ShadowStyle);
            GUI.Label(r, text, s_LabelStyle);
        }
    }
}
