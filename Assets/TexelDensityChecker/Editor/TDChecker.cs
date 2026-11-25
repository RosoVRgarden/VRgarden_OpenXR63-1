using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TexelDensity.Editor
{
    /// <summary>Generates the checker texture + material (saved as assets so scenes keep working after save).</summary>
    public static class TDChecker
    {
        public const string TexturePath = TDMeshUtil.GeneratedFolder + "/TD_Checker.png";
        public const string MaterialPath = TDMeshUtil.GeneratedFolder + "/TD_Checker.mat";

        public static Material LoadMaterial() => AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);

        public static bool IsCheckerMaterial(Material m) => m != null && m == LoadMaterial();

        /// <summary>Creates/updates the checker material for the current settings and returns it.</summary>
        public static Material GetOrCreateMaterial(TDSettings s)
        {
            TDMeshUtil.EnsureGeneratedFolder();

            Texture tex;
            if (s.checkerType == TDCheckerType.Custom)
            {
                tex = s.CustomChecker;
                if (tex == null) return null;
            }
            else
            {
                s.GetTextureResolution(out int w, out int h);
                tex = GetOrCreateTexture(s.checkerType, w, h);
            }

            Material mat = LoadMaterial();
            Shader shader = FindLitShader();
            if (mat == null)
            {
                mat = new Material(shader) { name = "TD_Checker" };
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            mat.mainTexture = tex;
            mat.mainTextureScale = new Vector2(s.checkerUVScale, s.checkerUVScale);
            mat.mainTextureOffset = Vector2.zero;
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        /// <summary>Keeps the material's tiling in sync when the UV Scale field changes.</summary>
        public static void UpdateUVScale(float scale)
        {
            var mat = LoadMaterial();
            if (mat == null) return;
            mat.mainTextureScale = new Vector2(scale, scale);
            EditorUtility.SetDirty(mat);
        }

        static Shader FindLitShader()
        {
            var rp = GraphicsSettings.currentRenderPipeline;
            if (rp != null)
            {
                string t = rp.GetType().Name;
                Shader s = null;
                if (t.Contains("Universal")) s = Shader.Find("Universal Render Pipeline/Lit");
                else if (t.Contains("HDRender") || t.Contains("HighDefinition")) s = Shader.Find("HDRP/Lit");
                if (s == null) s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("HDRP/Lit");
                if (s != null) return s;
            }
            return Shader.Find("Standard");
        }

        static Texture2D GetOrCreateTexture(TDCheckerType type, int w, int h)
        {
            string key = $"{type}_{w}x{h}";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            var importer = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
            if (existing != null && importer != null && importer.userData == key) return existing;

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(type == TDCheckerType.UVGrid ? UVGrid(w, h) : ColorGrid(w, h));
            tex.Apply();
            File.WriteAllBytes(TexturePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceUpdate);
            importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
            importer.textureType = TextureImporterType.Default;
            importer.filterMode = FilterMode.Point;          // like Blender's "Closest"
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = true;
            importer.sRGBTexture = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(w, h)), 32, 16384);
            importer.userData = key;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
        }

        /// <summary>8×8 coloured cells (hue by column, brightness by row) with a finer checker inside and cell borders.</summary>
        static Color32[] ColorGrid(int w, int h)
        {
            var px = new Color32[w * h];
            int cellW = Mathf.Max(1, w / 8), cellH = Mathf.Max(1, h / 8);
            for (int y = 0; y < h; y++)
            {
                int cy = Mathf.Min(7, y * 8 / h);
                for (int x = 0; x < w; x++)
                {
                    int cx = Mathf.Min(7, x * 8 / w);
                    float hue = cx / 8f;
                    float val = 0.55f + 0.45f * (cy / 7f);
                    bool sub = (((x * 32 / w) + (y * 32 / h)) & 1) == 0;
                    Color c = Color.HSVToRGB(hue, sub ? 0.75f : 0.45f, sub ? val : Mathf.Min(1f, val + 0.15f));
                    if (x % cellW == 0 || y % cellH == 0) c = new Color(0.08f, 0.08f, 0.08f);
                    px[y * w + x] = c;
                }
            }
            return px;
        }

        /// <summary>16×16 grey checker tinted red along U and green along V, so orientation is readable.</summary>
        static Color32[] UVGrid(int w, int h)
        {
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    bool dark = (((x * 16 / w) + (y * 16 / h)) & 1) == 0;
                    float g = dark ? 0.22f : 0.62f;
                    var c = new Color(Mathf.Clamp01(g + u * 0.3f), Mathf.Clamp01(g + v * 0.3f), g, 1f);
                    bool major = (x * 4 % w) < 4 || (y * 4 % h) < 4;
                    if (major) c = Color.white;
                    px[y * w + x] = c;
                }
            }
            return px;
        }
    }
}
