// Texel Density Checker for Unity - core math.
// Port of the Blender add-on "Texel Density Checker" by Ivan 'mrven' Vostrikov et al. (GPL-3.0-or-later).
// Everything in this file is pure math (no editor API), so it can be unit tested.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TexelDensity.Editor
{
    public enum TDUnits { PxPerCm = 0, PxPerM = 1, PxPerIn = 2, PxPerFt = 3 }
    public enum TDSetMethod { Each = 0, Average = 1 }

    /// <summary>Per-triangle result. Density is in the selected units, areas are UV (0..1 space) and world (m²).</summary>
    public struct TDFace
    {
        public float density;
        public float uvArea;
        public float geoArea;
    }

    /// <summary>UV-area weighted accumulation of texel density, exactly like the add-on's "Calculate TD".</summary>
    public struct TDAccumulator
    {
        public double uvArea;
        public double geoArea;
        public double weighted;
        public int faces;

        public void Add(TDFace f)
        {
            uvArea += f.uvArea;
            geoArea += f.geoArea;
            weighted += (double)f.density * f.uvArea;
            faces++;
        }

        public void Add(TDAccumulator o)
        {
            uvArea += o.uvArea;
            geoArea += o.geoArea;
            weighted += o.weighted;
            faces += o.faces;
        }

        public double Density => uvArea > 0 ? weighted / uvArea : 0.0;
        public double UVSpacePercent => uvArea * 100.0;
    }

    public static class TDCore
    {
        public static readonly string[] UnitLabels = { "px/cm", "px/m", "px/in", "px/ft" };

        // Preset buttons, identical to the add-on (TD_PRESET_VALUES).
        public static readonly float[][] Presets =
        {
            new[] { 20.48f, 10.24f, 5.12f, 2.56f, 1.28f, 0.64f },
            new[] { 2048f, 1024f, 512f, 256f, 128f, 64f },
            new[] { 52.019f, 26.01f, 13.005f, 6.502f, 3.251f, 1.626f },
            new[] { 624.23f, 312.115f, 156.058f, 78.029f, 39.014f, 19.507f },
        };

        public static double UnitMultiplier(TDUnits u)
        {
            switch (u)
            {
                case TDUnits.PxPerM: return 100.0;
                case TDUnits.PxPerIn: return 2.54;
                case TDUnits.PxPerFt: return 30.48;
                default: return 1.0;
            }
        }

        /// <summary>
        /// Pixels per centimetre for a 1:1 UV/world ratio. The add-on computes
        /// (largest / sqrt(aspect)) / 100, which equals sqrt(width * height) / 100,
        /// so non-square textures are handled through their geometric mean.
        /// Unity's world unit is assumed to be 1 metre.
        /// </summary>
        public static double TextureScale(int width, int height)
        {
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            return Math.Sqrt((double)width * height) / 100.0;
        }

        public static double TriangleArea(Vector3 a, Vector3 b, Vector3 c)
        {
            double ux = b.x - a.x, uy = b.y - a.y, uz = b.z - a.z;
            double vx = c.x - a.x, vy = c.y - a.y, vz = c.z - a.z;
            double cx = uy * vz - uz * vy;
            double cy = uz * vx - ux * vz;
            double cz = ux * vy - uy * vx;
            return 0.5 * Math.Sqrt(cx * cx + cy * cy + cz * cz);
        }

        public static double UVTriangleArea(Vector2 a, Vector2 b, Vector2 c)
        {
            double cross = ((double)b.x - a.x) * ((double)c.y - a.y) - ((double)b.y - a.y) * ((double)c.x - a.x);
            return 0.5 * Math.Abs(cross);
        }

        /// <summary>Texel density and areas for every triangle (CalculateTDAreaArray in the native lib).</summary>
        public static TDFace[] ComputeFaces(Vector3[] worldVerts, Vector2[] uvs, int[] tris, int texWidth, int texHeight, TDUnits units)
        {
            int n = tris.Length / 3;
            var result = new TDFace[n];
            double k = TextureScale(texWidth, texHeight) * UnitMultiplier(units);

            for (int t = 0; t < n; t++)
            {
                int i0 = tris[t * 3], i1 = tris[t * 3 + 1], i2 = tris[t * 3 + 2];
                double geo = TriangleArea(worldVerts[i0], worldVerts[i1], worldVerts[i2]);
                double uv = UVTriangleArea(uvs[i0], uvs[i1], uvs[i2]);
                double td = (geo > 0 && uv > 0) ? k * Math.Sqrt(uv / geo) : 0.0;
                result[t] = new TDFace { density = (float)td, uvArea = (float)uv, geoArea = (float)geo };
            }
            return result;
        }

        public static TDAccumulator Accumulate(TDFace[] faces, IEnumerable<int> subset)
        {
            var acc = new TDAccumulator();
            if (subset == null)
            {
                for (int i = 0; i < faces.Length; i++) acc.Add(faces[i]);
            }
            else
            {
                foreach (int i in subset) acc.Add(faces[i]);
            }
            return acc;
        }

        // ------------------------------------------------------------------ islands

        struct WeldKey : IEquatable<WeldKey>
        {
            public long x, y, z, u, v;
            public bool Equals(WeldKey o) => x == o.x && y == o.y && z == o.z && u == o.u && v == o.v;
            public override bool Equals(object obj) => obj is WeldKey k && Equals(k);
            public override int GetHashCode()
            {
                unchecked
                {
                    long h = x * 73856093L ^ y * 19349663L ^ z * 83492791L ^ u * 2654435761L ^ v * 40503L;
                    return (int)(h ^ (h >> 32));
                }
            }
        }

        static long Q(float f, double scale) => (long)Math.Round(f * scale);

        /// <summary>
        /// For every vertex, an id shared by all vertices with the same position AND the same UV.
        /// Unity splits vertices at hard edges as well as at UV seams, so vertex indices alone
        /// would cut islands at hard edges. Welding by position+UV gives Blender's notion of an island.
        /// </summary>
        public static int[] WeldIds(Vector3[] localVerts, Vector2[] uvs)
        {
            var ids = new int[localVerts.Length];
            var map = new Dictionary<WeldKey, int>(localVerts.Length);
            for (int i = 0; i < localVerts.Length; i++)
            {
                var p = localVerts[i];
                var t = uvs[i];
                var key = new WeldKey { x = Q(p.x, 1e5), y = Q(p.y, 1e5), z = Q(p.z, 1e5), u = Q(t.x, 1e5), v = Q(t.y, 1e5) };
                if (!map.TryGetValue(key, out int id))
                {
                    id = map.Count;
                    map.Add(key, id);
                }
                ids[i] = id;
            }
            return ids;
        }

        class UnionFind
        {
            readonly int[] parent;
            public UnionFind(int n) { parent = new int[n]; for (int i = 0; i < n; i++) parent[i] = i; }
            public int Find(int a)
            {
                while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; }
                return a;
            }
            public void Union(int a, int b)
            {
                a = Find(a); b = Find(b);
                if (a != b) parent[b] = a;
            }
        }

        /// <summary>UV islands (lists of triangle indices). If subset is given, only those triangles are considered.</summary>
        public static List<int[]> ComputeIslands(Vector3[] localVerts, Vector2[] uvs, int[] tris, IList<int> subset = null)
        {
            int triCount = tris.Length / 3;
            int[] weld = WeldIds(localVerts, uvs);
            var firstTri = new Dictionary<int, int>();
            var uf = new UnionFind(triCount);

            IEnumerable<int> faces = subset ?? (IEnumerable<int>)Range(triCount);
            var used = new List<int>();
            foreach (int t in faces)
            {
                used.Add(t);
                for (int c = 0; c < 3; c++)
                {
                    int w = weld[tris[t * 3 + c]];
                    if (firstTri.TryGetValue(w, out int other)) uf.Union(other, t);
                    else firstTri.Add(w, t);
                }
            }

            var groups = new Dictionary<int, List<int>>();
            var order = new List<int>();
            foreach (int t in used)
            {
                int r = uf.Find(t);
                if (!groups.TryGetValue(r, out var list))
                {
                    list = new List<int>();
                    groups.Add(r, list);
                    order.Add(r);
                }
                list.Add(t);
            }

            var islands = new List<int[]>(order.Count);
            foreach (int r in order) islands.Add(groups[r].ToArray());
            return islands;
        }

        static IEnumerable<int> Range(int n) { for (int i = 0; i < n; i++) yield return i; }

        /// <summary>"By Overlap" mode: islands whose UV triangles overlap are merged into one.</summary>
        public static List<int[]> MergeOverlappingIslands(List<int[]> islands, Vector2[] uvs, int[] tris)
        {
            int n = islands.Count;
            var bounds = new Rect[n];
            for (int i = 0; i < n; i++) bounds[i] = TrianglesUVBounds(islands[i], uvs, tris);

            var uf = new UnionFind(n);
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (uf.Find(i) == uf.Find(j)) continue;
                    if (!RectsOverlap(bounds[i], bounds[j])) continue;
                    if (IslandsOverlap(islands[i], islands[j], uvs, tris, bounds[i], bounds[j])) uf.Union(i, j);
                }
            }

            var groups = new Dictionary<int, List<int>>();
            var order = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int r = uf.Find(i);
                if (!groups.TryGetValue(r, out var list))
                {
                    list = new List<int>();
                    groups.Add(r, list);
                    order.Add(r);
                }
                list.AddRange(islands[i]);
            }
            var merged = new List<int[]>(order.Count);
            foreach (int r in order) merged.Add(groups[r].ToArray());
            return merged;
        }

        const float OverlapEps = 1e-6f;

        static bool RectsOverlap(Rect a, Rect b) =>
            a.xMin < b.xMax - OverlapEps && b.xMin < a.xMax - OverlapEps &&
            a.yMin < b.yMax - OverlapEps && b.yMin < a.yMax - OverlapEps;

        static Rect TriUVRect(int t, Vector2[] uvs, int[] tris)
        {
            Vector2 a = uvs[tris[t * 3]], b = uvs[tris[t * 3 + 1]], c = uvs[tris[t * 3 + 2]];
            float xmin = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), xmax = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
            float ymin = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), ymax = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
            return Rect.MinMaxRect(xmin, ymin, xmax, ymax);
        }

        static bool IslandsOverlap(int[] a, int[] b, Vector2[] uvs, int[] tris, Rect ra, Rect rb)
        {
            var candA = new List<int>();
            foreach (int t in a) if (RectsOverlap(TriUVRect(t, uvs, tris), rb)) candA.Add(t);
            if (candA.Count == 0) return false;
            var candB = new List<int>();
            foreach (int t in b) if (RectsOverlap(TriUVRect(t, uvs, tris), ra)) candB.Add(t);

            foreach (int ta in candA)
            {
                Rect rta = TriUVRect(ta, uvs, tris);
                foreach (int tb in candB)
                {
                    if (!RectsOverlap(rta, TriUVRect(tb, uvs, tris))) continue;
                    if (TrianglesOverlap2D(uvs[tris[ta * 3]], uvs[tris[ta * 3 + 1]], uvs[tris[ta * 3 + 2]],
                                           uvs[tris[tb * 3]], uvs[tris[tb * 3 + 1]], uvs[tris[tb * 3 + 2]]))
                        return true;
                }
            }
            return false;
        }

        /// <summary>Separating-axis test; triangles that only touch along an edge do not count as overlapping.</summary>
        public static bool TrianglesOverlap2D(Vector2 a0, Vector2 a1, Vector2 a2, Vector2 b0, Vector2 b1, Vector2 b2)
        {
            Vector2[] A = { a0, a1, a2 };
            Vector2[] B = { b0, b1, b2 };
            for (int pass = 0; pass < 2; pass++)
            {
                Vector2[] T = pass == 0 ? A : B;
                for (int e = 0; e < 3; e++)
                {
                    Vector2 p = T[e], q = T[(e + 1) % 3];
                    Vector2 axis = new Vector2(-(q.y - p.y), q.x - p.x);
                    if (axis.sqrMagnitude < 1e-20f) continue;
                    Project(A, axis, out float minA, out float maxA);
                    Project(B, axis, out float minB, out float maxB);
                    float eps = OverlapEps * axis.magnitude;
                    if (maxA <= minB + eps || maxB <= minA + eps) return false;
                }
            }
            return true;
        }

        static void Project(Vector2[] pts, Vector2 axis, out float min, out float max)
        {
            min = max = Vector2.Dot(pts[0], axis);
            for (int i = 1; i < pts.Length; i++)
            {
                float d = Vector2.Dot(pts[i], axis);
                if (d < min) min = d;
                if (d > max) max = d;
            }
        }

        // ------------------------------------------------------------------ UV editing helpers

        public static HashSet<int> VerticesOf(int[] tris, IEnumerable<int> triangles)
        {
            var set = new HashSet<int>();
            foreach (int t in triangles)
            {
                set.Add(tris[t * 3]);
                set.Add(tris[t * 3 + 1]);
                set.Add(tris[t * 3 + 2]);
            }
            return set;
        }

        public static Rect VerticesUVBounds(IEnumerable<int> verts, Vector2[] uvs)
        {
            float xmin = float.MaxValue, ymin = float.MaxValue, xmax = float.MinValue, ymax = float.MinValue;
            bool any = false;
            foreach (int v in verts)
            {
                any = true;
                Vector2 p = uvs[v];
                if (p.x < xmin) xmin = p.x;
                if (p.y < ymin) ymin = p.y;
                if (p.x > xmax) xmax = p.x;
                if (p.y > ymax) ymax = p.y;
            }
            return any ? Rect.MinMaxRect(xmin, ymin, xmax, ymax) : new Rect(0, 0, 0, 0);
        }

        public static Rect TrianglesUVBounds(IEnumerable<int> triangles, Vector2[] uvs, int[] tris) =>
            VerticesUVBounds(VerticesOf(tris, triangles), uvs);

        public static void ScaleUVs(Vector2[] uvs, IEnumerable<int> verts, Vector2 pivot, float factor)
        {
            foreach (int v in verts) uvs[v] = pivot + (uvs[v] - pivot) * factor;
        }

        /// <summary>
        /// Rescale the UVs of the given triangles so their texel density becomes <paramref name="target"/>.
        /// Mirrors the add-on's "Set TD":
        ///   Each    -> first equalise the islands (Blender's "Average Islands Scale": every island gets the same
        ///              UV/world ratio, total UV area preserved, each scaled about its own centre), then scale all.
        ///   Average -> one uniform scale for the whole selection (islands keep their relative densities).
        /// If <paramref name="directFactor"/> > 0 it is used instead of a target (Half / Double buttons).
        /// <paramref name="pivot"/> null means "Selection" (centre of the selection's UV bounds).
        /// Returns false if nothing could be scaled (no UV area).
        /// </summary>
        public static bool SetDensity(Vector3[] localVerts, Vector3[] worldVerts, Vector2[] uvs, int[] tris,
            IList<int> triangles, int texWidth, int texHeight, TDUnits units,
            float target, TDSetMethod method, Vector2? pivot, float directFactor = 0f)
        {
            if (triangles == null || triangles.Count == 0) return false;

            if (method == TDSetMethod.Each && directFactor <= 0f)
            {
                var faces = ComputeFaces(worldVerts, uvs, tris, texWidth, texHeight, units);
                var islands = ComputeIslands(localVerts, uvs, tris, triangles);
                double totalUV = 0, totalGeo = 0;
                var islandUV = new double[islands.Count];
                var islandGeo = new double[islands.Count];
                for (int i = 0; i < islands.Count; i++)
                {
                    foreach (int t in islands[i]) { islandUV[i] += faces[t].uvArea; islandGeo[i] += faces[t].geoArea; }
                    if (islandUV[i] > 0 && islandGeo[i] > 0) { totalUV += islandUV[i]; totalGeo += islandGeo[i]; }
                }
                if (totalUV > 0 && totalGeo > 0)
                {
                    double c = totalUV / totalGeo; // target UV area per m² after equalisation
                    for (int i = 0; i < islands.Count; i++)
                    {
                        if (islandUV[i] <= 0 || islandGeo[i] <= 0) continue;
                        float f = (float)Math.Sqrt(c * islandGeo[i] / islandUV[i]);
                        var verts = VerticesOf(tris, islands[i]);
                        Vector2 centre = VerticesUVBounds(verts, uvs).center;
                        ScaleUVs(uvs, verts, centre, f);
                    }
                }
            }

            float factor = directFactor;
            if (factor <= 0f)
            {
                var faces = ComputeFaces(worldVerts, uvs, tris, texWidth, texHeight, units);
                double current = Accumulate(faces, triangles).Density;
                if (current <= 0) return false;
                if (current < 0.0001) current = 0.0001;
                factor = (float)(target / current);
            }

            var selVerts = VerticesOf(tris, triangles);
            Vector2 p = pivot ?? VerticesUVBounds(selVerts, uvs).center;
            ScaleUVs(uvs, selVerts, p, factor);
            return true;
        }

        // ------------------------------------------------------------------ colours

        /// <summary>Same gradient as the add-on: blue (min) → cyan → green → yellow → red (max).</summary>
        public static Color ValueToColor(float value, float rangeMin, float rangeMax)
        {
            float r = 0.5f;
            if (Mathf.Abs(rangeMax - rangeMin) > 0.001f) r = Mathf.Clamp01((value - rangeMin) / (rangeMax - rangeMin));
            float hue = (1f - r) * 0.67f;
            Color c = Color.HSVToRGB(hue, 1f, 1f);
            c.a = 1f;
            return c;
        }

        /// <summary>Digits after the point for gradient labels (same rule as the add-on).</summary>
        public static int LabelPrecision(float min, float max)
        {
            float d = Mathf.Abs(max - min);
            if (d <= 3) return 5;
            if (d <= 12) return 4;
            if (d <= 25) return 3;
            if (d <= 50) return 2;
            return 1;
        }
    }
}
