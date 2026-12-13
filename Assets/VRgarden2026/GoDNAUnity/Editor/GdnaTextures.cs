// Reading the export's PNGs as raw pixels and writing repacked textures (Unity wants metallic + smoothness, or
// colour + alpha, in one texture where Unreal spreads them over several channels and textures).
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GoDNA.UnityImport.Editor
{
    internal class Pixels
    {
        public int W, H;
        public Color[] C;

        public Pixels(int w, int h) { W = w; H = h; C = new Color[w * h]; }

        /// Nearest texel at UV (0..1, origin bottom-left as in Unity).
        public Color Sample(float u, float v)
        {
            int x = Mathf.Clamp((int)(u * W), 0, W - 1);
            int y = Mathf.Clamp((int)(v * H), 0, H - 1);
            return C[y * W + x];
        }

        public static float Channel(Color c, int ch) => ch == 0 ? c.r : ch == 1 ? c.g : ch == 2 ? c.b : c.a;

        public static int ChannelIndex(string ch)
        {
            switch ((ch ?? "").ToLowerInvariant())
            {
                case "g": return 1;
                case "b": return 2;
                case "a": return 3;
                default: return 0;   // "r" and "rgb"
            }
        }

        public Pixels Map(Func<Color, Color> f)
        {
            var o = new Pixels(W, H);
            for (int i = 0; i < C.Length; i++) o.C[i] = f(C[i]);
            return o;
        }
    }

    internal static class GdnaTextures
    {
        /// Size limit of the textures the builder writes (the export's own textures keep their size).
        public static int PackedMaxSize = 4096;

        /// The PNG's stored values (no sRGB conversion, no green flip), scaled down to fit maxSize.
        public static Pixels Read(string assetPath, int maxSize = -1)
        {
            if (maxSize <= 0) maxSize = PackedMaxSize;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!tex.LoadImage(File.ReadAllBytes(assetPath)))
            {
                Object.DestroyImmediate(tex);
                throw new IOException("Could not decode " + assetPath);
            }
            int big = Mathf.Max(tex.width, tex.height);
            if (big > maxSize)
            {
                float k = (float)maxSize / big;
                tex = Resize(tex, Mathf.Max(1, Mathf.RoundToInt(tex.width * k)), Mathf.Max(1, Mathf.RoundToInt(tex.height * k)));
            }
            var p = new Pixels(tex.width, tex.height) { C = tex.GetPixels() };
            // Grayscale PNGs can load as single-channel formats; spread the value so every channel holds it.
            if (tex.format == TextureFormat.Alpha8)
                for (int i = 0; i < p.C.Length; i++) { float a = p.C[i].a; p.C[i] = new Color(a, a, a, 1f); }
            else if (tex.format == TextureFormat.R8 || tex.format == TextureFormat.R16)
                for (int i = 0; i < p.C.Length; i++) { float r = p.C[i].r; p.C[i] = new Color(r, r, r, 1f); }
            Object.DestroyImmediate(tex);
            return p;
        }

        static Texture2D Resize(Texture2D src, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(src, rt);
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            dst.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            dst.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(src);
            return dst;
        }

        /// Writes pixels as a PNG in the build's Generated folder and imports it. The values are written as they
        /// are: pass gamma-space colours for an sRGB texture.
        public static Texture2D Write(GdnaBuildContext ctx, string name, Pixels p, bool srgb)
        {
            var tex = new Texture2D(p.W, p.H, TextureFormat.RGBA32, false, true);
            tex.SetPixels(p.C);
            tex.Apply();
            string path = ctx.Generated + "/" + GdnaBuildContext.Sanitize(name) + ".png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = srgb;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = true;
            ti.maxTextureSize = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(p.W, p.H)), 32, 8192);
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
