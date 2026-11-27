using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TexelDensity.Editor
{
    /// <summary>The add-on's operators: Calculate, Set, Copy, Select, Checker, Bake/Clear visualisation.</summary>
    public static class TDOperations
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Triangles to operate on, or null for "all".</summary>
        static IList<int> Subset(GameObject go, TDMeshTarget t, TDSettings s, bool useFaceSelection)
        {
            if (!useFaceSelection || !TDFaceSelection.FaceMode || !s.selectedFacesOnly) return null;
            var sel = TDFaceSelection.GetValidated(go, t.TriangleCount);
            var list = sel == null ? new List<int>() : new List<int>(sel);
            list.Sort();
            return list;
        }

        static List<int> AllFaces(int n) { var l = new List<int>(n); for (int i = 0; i < n; i++) l.Add(i); return l; }

        static void LogTime(TDSettings s, string op, Stopwatch sw)
        {
            if (s.debug) Debug.Log($"[Texel Density] {op} finished in {sw.Elapsed.TotalMilliseconds:0.0} ms");
        }

        // ------------------------------------------------------------------ Calculate TD

        /// <returns>A message to show, or null when everything went fine.</returns>
        public static string Check(TDSettings s, List<GameObject> objs, bool useFaceSelection = true)
        {
            var sw = Stopwatch.StartNew();
            s.GetTextureResolution(out int w, out int h);
            var total = new TDAccumulator();
            var problems = new List<string>();

            foreach (var go in objs)
            {
                var t = TDMeshTarget.Create(go, s.uvChannel, out string err);
                if (t == null) { problems.Add(err); continue; }
                var subset = Subset(go, t, s, useFaceSelection);
                if (subset != null && subset.Count == 0) continue;
                var faces = TDCore.ComputeFaces(t.worldVerts, t.uvs, t.tris, w, h, s.units);
                total.Add(TDCore.Accumulate(faces, subset));
            }

            string msg = null;
            if (total.uvArea > 0)
            {
                TDResults.DensityValue = total.Density;
                TDResults.UVSpaceValue = total.UVSpacePercent;
                TDResults.Density = total.Density.ToString("0.000", Inv);
                TDResults.UVSpace = total.UVSpacePercent.ToString("0.0000", Inv);
            }
            else
            {
                TDResults.DensityValue = TDResults.UVSpaceValue = 0;
                TDResults.Density = TDResults.UVSpace = "0";
                msg = "No faces selected or UV area is very small.";
            }
            if (problems.Count > 0) msg = (msg == null ? "" : msg + "\n") + string.Join("\n", problems);
            LogTime(s, "Calculate TD", sw);
            return msg;
        }

        // ------------------------------------------------------------------ Set TD

        /// <param name="directFactor">0 = use <paramref name="target"/>; 2 = Double, 0.5 = Half.</param>
        public static string SetTD(TDSettings s, List<GameObject> objs, float target, float directFactor = 0f, bool useFaceSelection = true)
        {
            var sw = Stopwatch.StartNew();
            s.GetTextureResolution(out int w, out int h);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(directFactor > 0 ? (directFactor > 1 ? "Double Texel Density" : "Half Texel Density") : "Set Texel Density");

            var copies = new Dictionary<Mesh, Mesh>();
            var done = new HashSet<Mesh>();
            var problems = new List<string>();
            int changed = 0;

            foreach (var go in objs)
            {
                var t = TDMeshTarget.Create(go, s.uvChannel, out string err);
                if (t == null) { problems.Add(err); continue; }
                var subset = Subset(go, t, s, useFaceSelection) ?? AllFaces(t.TriangleCount);
                if (subset.Count == 0) continue;

                Mesh mesh = TDMeshUtil.PrepareWritableMesh(go, copies);
                if (mesh == null) continue;
                if (directFactor > 0 && !done.Add(mesh))
                {
                    problems.Add($"{go.name}: shares its mesh with an object already scaled, skipped so it isn't scaled twice.");
                    continue;
                }

                Undo.RecordObject(mesh, "Set Texel Density");
                bool ok = TDCore.SetDensity(t.localVerts, t.worldVerts, t.uvs, t.tris, subset, w, h, s.units,
                                            target, s.setMethod, s.AnchorPivot, directFactor);
                if (!ok) { problems.Add($"{go.name}: UV area is zero, nothing to scale."); continue; }

                mesh.SetUVs(s.uvChannel, new List<Vector2>(t.uvs));
                EditorUtility.SetDirty(mesh);
                changed++;
            }

            Undo.CollapseUndoOperations(group);
            if (copies.Count > 0) AssetDatabase.SaveAssets();
            TDFaceSelection.InvalidateHighlights();

            string msg = Check(s, objs, useFaceSelection);
            if (changed > 0 && TDVisualizer.HasOverlays) Bake(s, objs);
            LogTime(s, "Set TD", sw);
            if (problems.Count > 0) msg = (msg == null ? "" : msg + "\n") + string.Join("\n", problems);
            return msg;
        }

        // ------------------------------------------------------------------ Copy TD

        public static string CopyFromActive(TDSettings s, List<GameObject> objs)
        {
            GameObject active = Selection.activeGameObject;
            if (active == null || TDMeshUtil.GetSharedMesh(active) == null) return "The active object must be a mesh.";
            var others = objs.FindAll(o => o != active);
            if (others.Count == 0) return "Select at least 2 meshes (the active one is the source).";

            string msg = Check(s, new List<GameObject> { active }, useFaceSelection: false);
            if (TDResults.DensityValue <= 0) return msg ?? "Active object has no UV area.";
            s.densitySet = (float)System.Math.Round(TDResults.DensityValue, 3);
            s.Save();
            return SetTD(s, others, s.densitySet, 0f, useFaceSelection: false);
        }

        // ------------------------------------------------------------------ Select by TD / UV space

        public static string SelectByValue(TDSettings s, List<GameObject> objs)
        {
            var sw = Stopwatch.StartNew();
            s.GetTextureResolution(out int w, out int h);
            TDFaceSelection.FaceMode = true;
            int total = 0;

            bool InRange(double value)
            {
                switch (s.selectType)
                {
                    case TDSelectType.LessThan: return value <= s.selectValue;
                    case TDSelectType.GreaterThan: return value >= s.selectValue;
                    default: return value >= s.selectValue - s.selectThreshold && value <= s.selectValue + s.selectThreshold;
                }
            }

            foreach (var go in objs)
            {
                var t = TDMeshTarget.Create(go, s.uvChannel, out _);
                if (t == null) continue;
                var faces = TDCore.ComputeFaces(t.worldVerts, t.uvs, t.tris, w, h, s.units);
                var found = new List<int>();

                if (s.selectMode == TDSelectMode.FacesByTD)
                {
                    for (int i = 0; i < faces.Length; i++) if (InRange(faces[i].density)) found.Add(i);
                }
                else
                {
                    foreach (var island in TDCore.ComputeIslands(t.localVerts, t.uvs, t.tris))
                    {
                        var acc = TDCore.Accumulate(faces, island);
                        double value = s.selectMode == TDSelectMode.IslandsByTD ? acc.Density : acc.UVSpacePercent;
                        if (InRange(value)) found.AddRange(island);
                    }
                }
                TDFaceSelection.Set(go, found);
                total += found.Count;
            }
            LogTime(s, "Select by TD/UV space", sw);
            return total == 0 ? "No faces match." : null;
        }

        // ------------------------------------------------------------------ Checker material

        public static string AssignChecker(TDSettings s, List<GameObject> objs)
        {
            Material mat = TDChecker.GetOrCreateMaterial(s);
            if (mat == null) return "Select a custom checker texture first.";

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Assign Checker Material");

            foreach (var go in objs)
            {
                var r = TDMeshUtil.GetRenderer(go);
                if (r == null) continue;
                var current = r.sharedMaterials;

                if (s.checkerMethod == TDCheckerMethod.StoreAndReplace && go.GetComponent<TDStoredMaterials>() == null)
                {
                    bool alreadyChecker = current.Length > 0 && System.Array.TrueForAll(current, TDChecker.IsCheckerMaterial);
                    if (!alreadyChecker)
                    {
                        var store = Undo.AddComponent<TDStoredMaterials>(go);
                        store.hideFlags = HideFlags.DontSaveInBuild;
                        store.materials = (Material[])current.Clone();
                    }
                }

                int slots = Mathf.Max(1, current.Length);
                var mats = new Material[slots];
                for (int i = 0; i < slots; i++) mats[i] = mat;
                Undo.RecordObject(r, "Assign Checker Material");
                r.sharedMaterials = mats;
            }
            Undo.CollapseUndoOperations(group);
            return null;
        }

        public static string RestoreMaterials(List<GameObject> objs)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Restore Materials");
            int restored = 0;
            foreach (var go in objs)
            {
                var store = go.GetComponent<TDStoredMaterials>();
                var r = TDMeshUtil.GetRenderer(go);
                if (store == null || r == null) continue;
                Undo.RecordObject(r, "Restore Materials");
                r.sharedMaterials = store.materials;
                Undo.DestroyObjectImmediate(store);
                restored++;
            }
            Undo.CollapseUndoOperations(group);
            return restored == 0 ? "No stored materials on the selected objects." : null;
        }

        public static string ClearStoredMaterials(List<GameObject> objs)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            foreach (var go in objs)
            {
                var store = go.GetComponent<TDStoredMaterials>();
                if (store != null) Undo.DestroyObjectImmediate(store);
            }
            Undo.CollapseUndoOperations(group);
            return null;
        }

        // ------------------------------------------------------------------ Bake visualisation

        public static string Bake(TDSettings s, List<GameObject> objs)
        {
            var sw = Stopwatch.StartNew();
            s.GetTextureResolution(out int w, out int h);

            var targets = new List<TDMeshTarget>();
            var faceData = new List<TDFace[]>();
            foreach (var go in objs)
            {
                var t = TDMeshTarget.Create(go, s.uvChannel, out _);
                if (t == null) continue;
                targets.Add(t);
                faceData.Add(TDCore.ComputeFaces(t.worldVerts, t.uvs, t.tris, w, h, s.units));
            }
            if (targets.Count == 0) return "No meshes with UVs selected.";

            bool tdMode = s.bakeMode == TDBakeMode.TexelByFace || s.bakeMode == TDBakeMode.TexelByIsland;
            if (tdMode && s.autoMinMax)
            {
                float mn = float.MaxValue, mx = float.MinValue;
                foreach (var faces in faceData)
                    foreach (var f in faces) { if (f.density < mn) mn = f.density; if (f.density > mx) mx = f.density; }
                if (mn <= mx)
                {
                    s.minTD = (float)System.Math.Round(mn, 3);
                    s.maxTD = (float)System.Math.Round(mx, 3);
                }
            }

            float distMin = Mathf.Max(0f, 1f - s.distortionRange / 100f);
            float distMax = 1f + s.distortionRange / 100f;

            for (int o = 0; o < targets.Count; o++)
            {
                var t = targets[o];
                var faces = faceData[o];
                var colors = new Color[faces.Length];

                switch (s.bakeMode)
                {
                    case TDBakeMode.TexelByFace:
                        for (int i = 0; i < faces.Length; i++) colors[i] = TDCore.ValueToColor(faces[i].density, s.minTD, s.maxTD);
                        break;

                    case TDBakeMode.TexelByIsland:
                        foreach (var island in TDCore.ComputeIslands(t.localVerts, t.uvs, t.tris))
                        {
                            var acc = TDCore.Accumulate(faces, island);
                            double td = acc.weighted / System.Math.Max(acc.uvArea, 0.0001);
                            var c = TDCore.ValueToColor((float)td, s.minTD, s.maxTD);
                            foreach (int f in island) colors[f] = c;
                        }
                        break;

                    case TDBakeMode.UVIslands:
                    {
                        var islands = TDCore.ComputeIslands(t.localVerts, t.uvs, t.tris);
                        if (s.islandMode == TDIslandMode.ByOverlap) islands = TDCore.MergeOverlappingIslands(islands, t.uvs, t.tris);
                        var rnd = new System.Random(1234 + o);
                        foreach (var island in islands)
                        {
                            var c = Color.HSVToRGB(rnd.Next(0, 10) / 10f, rnd.Next(7, 10) / 10f, rnd.Next(2, 10) / 10f);
                            foreach (int f in island) colors[f] = c;
                        }
                        break;
                    }

                    case TDBakeMode.UVSpace:
                        foreach (var island in TDCore.ComputeIslands(t.localVerts, t.uvs, t.tris))
                        {
                            var c = TDCore.ValueToColor((float)TDCore.Accumulate(faces, island).UVSpacePercent, s.minSpace, s.maxSpace);
                            foreach (int f in island) colors[f] = c;
                        }
                        break;

                    case TDBakeMode.UVDistortion:
                    {
                        var acc = TDCore.Accumulate(faces, null);
                        double uvTotal = System.Math.Max(acc.uvArea, 0.0001), geoTotal = System.Math.Max(acc.geoArea, 0.0001);
                        for (int i = 0; i < faces.Length; i++)
                        {
                            double geoPct = faces[i].geoArea / geoTotal;
                            double ratio = geoPct > 0 ? (faces[i].uvArea / uvTotal) / geoPct : 0;
                            colors[i] = TDCore.ValueToColor((float)ratio, distMin, distMax);
                        }
                        break;
                    }
                }

                TDVisualizer.SetOverlay(t.gameObject, TDVisualizer.BuildOverlay(t, colors, s.shadeOverlay));
            }

            // Reference gradient
            TDVisualizer.LegendVisible = s.showGradient && s.bakeMode != TDBakeMode.UVIslands;
            switch (s.bakeMode)
            {
                case TDBakeMode.TexelByFace:
                case TDBakeMode.TexelByIsland:
                    TDVisualizer.LegendMin = s.minTD; TDVisualizer.LegendMax = s.maxTD;
                    TDVisualizer.LegendTitle = "Texel Density, " + s.UnitLabel;
                    break;
                case TDBakeMode.UVSpace:
                    TDVisualizer.LegendMin = s.minSpace; TDVisualizer.LegendMax = s.maxSpace;
                    TDVisualizer.LegendTitle = "UV Space, %";
                    break;
                case TDBakeMode.UVDistortion:
                    TDVisualizer.LegendMin = Mathf.Max(0f, 100f - s.distortionRange); TDVisualizer.LegendMax = 100f + s.distortionRange;
                    TDVisualizer.LegendTitle = "UV Distortion, %";
                    break;
            }
            s.Save();
            LogTime(s, "Bake visualisation", sw);
            return null;
        }

        public static void ClearBake(List<GameObject> objs) => TDVisualizer.Clear(objs);
    }
}
