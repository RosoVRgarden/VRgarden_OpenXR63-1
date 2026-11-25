// Same reference values as the add-on's own tests (test_check_operator.py / test_set_operator.py):
// Blender's default 2 m cube scaled (1, 2, 1), each face mapped to a 0.25 × 0.25 UV square, 512 px texture.

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace TexelDensity.Editor.Tests
{
    public class TDCoreTests
    {
        Vector3[] m_Local, m_World;
        Vector2[] m_UV;
        int[] m_Tris;

        static readonly Vector3 Scale = new Vector3(1, 2, 1);

        [SetUp]
        public void BuildCube()
        {
            // 6 faces × 4 verts, half-extent 1 (2 m cube), UV squares (0.25) laid out in a 3×2 grid with gaps.
            var faces = new[]
            {
                new[] { new Vector3(-1,-1, 1), new Vector3( 1,-1, 1), new Vector3( 1, 1, 1), new Vector3(-1, 1, 1) }, // +Z (2×4)
                new[] { new Vector3( 1,-1,-1), new Vector3(-1,-1,-1), new Vector3(-1, 1,-1), new Vector3( 1, 1,-1) }, // -Z (2×4)
                new[] { new Vector3( 1,-1, 1), new Vector3( 1,-1,-1), new Vector3( 1, 1,-1), new Vector3( 1, 1, 1) }, // +X (2×4)
                new[] { new Vector3(-1,-1,-1), new Vector3(-1,-1, 1), new Vector3(-1, 1, 1), new Vector3(-1, 1,-1) }, // -X (2×4)
                new[] { new Vector3(-1, 1, 1), new Vector3( 1, 1, 1), new Vector3( 1, 1,-1), new Vector3(-1, 1,-1) }, // +Y (2×2)
                new[] { new Vector3(-1,-1,-1), new Vector3( 1,-1,-1), new Vector3( 1,-1, 1), new Vector3(-1,-1, 1) }, // -Y (2×2)
            };
            var local = new List<Vector3>();
            var uv = new List<Vector2>();
            var tris = new List<int>();
            for (int f = 0; f < 6; f++)
            {
                Vector2 o = new Vector2((f % 3) * 0.33f, (f / 3) * 0.33f); // separate cells
                int b = local.Count;
                local.AddRange(faces[f]);
                uv.Add(o); uv.Add(o + new Vector2(0.25f, 0)); uv.Add(o + new Vector2(0.25f, 0.25f)); uv.Add(o + new Vector2(0, 0.25f));
                tris.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
            }
            m_Local = local.ToArray();
            m_World = new Vector3[m_Local.Length];
            for (int i = 0; i < m_Local.Length; i++) m_World[i] = Vector3.Scale(m_Local[i], Scale);
            m_UV = uv.ToArray();
            m_Tris = tris.ToArray();
        }

        TDAccumulator Measure(IList<int> subset = null) =>
            TDCore.Accumulate(TDCore.ComputeFaces(m_World, m_UV, m_Tris, 512, 512, TDUnits.PxPerCm), subset);

        static string F3(double v) => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        static string F4(double v) => v.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture);

        [Test]
        public void Check_WholeObject()
        {
            var acc = Measure();
            Assert.AreEqual("0.515", F3(acc.Density));
            Assert.AreEqual("37.5000", F4(acc.UVSpacePercent));
        }

        [Test]
        public void Check_PerFace()
        {
            string[] expected = { "0.453", "0.453", "0.453", "0.453", "0.640", "0.640" };
            for (int f = 0; f < 6; f++)
            {
                var acc = Measure(new[] { f * 2, f * 2 + 1 });
                Assert.AreEqual(expected[f], F3(acc.Density), $"face {f}");
                Assert.AreEqual("6.2500", F4(acc.UVSpacePercent), $"face {f}");
            }
        }

        [Test]
        public void Check_Units()
        {
            var faces = TDCore.ComputeFaces(m_World, m_UV, m_Tris, 512, 512, TDUnits.PxPerM);
            Assert.AreEqual(51.5, TDCore.Accumulate(faces, null).Density, 0.05);
        }

        [Test]
        public void Check_NonSquareTexture()
        {
            // 1024×256 has the same pixel count as 512×512 → same density.
            var faces = TDCore.ComputeFaces(m_World, m_UV, m_Tris, 1024, 256, TDUnits.PxPerCm);
            Assert.AreEqual("0.515", F3(TDCore.Accumulate(faces, null).Density));
        }

        [Test]
        public void Islands_SixFaces()
        {
            Assert.AreEqual(6, TDCore.ComputeIslands(m_Local, m_UV, m_Tris).Count);
        }

        [TestCase(1.28f, 250f)]
        [TestCase(5.12f, 4000f)]
        public void Set_WholeObject_Each(float target, float expectedUVSpace)
        {
            var all = new List<int>(); for (int i = 0; i < m_Tris.Length / 3; i++) all.Add(i);
            Assert.IsTrue(TDCore.SetDensity(m_Local, m_World, m_UV, m_Tris, all, 512, 512, TDUnits.PxPerCm, target, TDSetMethod.Each, null));
            var acc = Measure();
            Assert.AreEqual(target, acc.Density, target * 0.05);
            Assert.AreEqual(expectedUVSpace, acc.UVSpacePercent, expectedUVSpace * 0.10);
        }

        [Test]
        public void Set_Average_KeepsRatios()
        {
            var all = new List<int>(); for (int i = 0; i < m_Tris.Length / 3; i++) all.Add(i);
            TDCore.SetDensity(m_Local, m_World, m_UV, m_Tris, all, 512, 512, TDUnits.PxPerCm, 1.03f, TDSetMethod.Average, null);
            var faces = TDCore.ComputeFaces(m_World, m_UV, m_Tris, 512, 512, TDUnits.PxPerCm);
            // 1.03 is twice the current 0.515 → every face doubles, ratios between faces are kept.
            Assert.AreEqual(0.4525 * 2, faces[0].density, 0.005);
            Assert.AreEqual(0.640 * 2, faces[8].density, 0.005);
        }

        [Test]
        public void Set_SingleFace()
        {
            Assert.IsTrue(TDCore.SetDensity(m_Local, m_World, m_UV, m_Tris, new[] { 6, 7 }, 512, 512, TDUnits.PxPerCm, 5.12f, TDSetMethod.Each, null));
            Assert.AreEqual(5.12, Measure(new[] { 6, 7 }).Density, 0.05);
            Assert.AreEqual(0.453, Measure(new[] { 0, 1 }).Density, 0.001); // other faces untouched
        }

        [Test]
        public void Set_Each_EqualisesIslands()
        {
            // Make one island twice as dense, then "Each" must bring every island to the target.
            TDCore.ScaleUVs(m_UV, TDCore.VerticesOf(m_Tris, new[] { 0, 1 }), m_UV[0], 2f);
            var all = new List<int>(); for (int i = 0; i < m_Tris.Length / 3; i++) all.Add(i);
            TDCore.SetDensity(m_Local, m_World, m_UV, m_Tris, all, 512, 512, TDUnits.PxPerCm, 1.28f, TDSetMethod.Each, null);
            for (int f = 0; f < 6; f++) Assert.AreEqual(1.28, Measure(new[] { f * 2, f * 2 + 1 }).Density, 0.001, $"face {f}");
        }

        [Test]
        public void OverlapMode_MergesStackedIslands()
        {
            // Stack face 1's UVs exactly on face 0's.
            Vector2 d = m_UV[0] - m_UV[4];
            for (int v = 4; v < 8; v++) m_UV[v] += d;
            var islands = TDCore.ComputeIslands(m_Local, m_UV, m_Tris);
            Assert.AreEqual(6, islands.Count);
            Assert.AreEqual(5, TDCore.MergeOverlappingIslands(islands, m_UV, m_Tris).Count);
        }

        [Test]
        public void Double_And_Half()
        {
            var all = new List<int>(); for (int i = 0; i < m_Tris.Length / 3; i++) all.Add(i);
            TDCore.SetDensity(m_Local, m_World, m_UV, m_Tris, all, 512, 512, TDUnits.PxPerCm, 0, TDSetMethod.Each, null, 2f);
            Assert.AreEqual(1.03, Measure().Density, 0.005);
            TDCore.SetDensity(m_Local, m_World, m_UV, m_Tris, all, 512, 512, TDUnits.PxPerCm, 0, TDSetMethod.Each, null, 0.5f);
            Assert.AreEqual(0.515, Measure().Density, 0.005);
        }

        [Test]
        public void ValueToColor_Endpoints()
        {
            Color lo = TDCore.ValueToColor(0, 0, 1), hi = TDCore.ValueToColor(1, 0, 1);
            Assert.Greater(lo.b, 0.9f); Assert.Less(lo.r, 0.1f);   // blue at min
            Assert.Greater(hi.r, 0.9f); Assert.Less(hi.b, 0.1f);   // red at max
        }
    }
}
