// Unity materials (URP Lit, or Built-in Standard) from the manifest's material entries.
// Stage 1: plain lit approximations of MetaHuman's shaders. Subsurface scattering, wrinkle maps, eye refraction,
// anisotropic hair and the fabric detail layers come later with dedicated shaders.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace GoDNA.UnityImport.Editor
{
    /// Sets the properties of URP's Lit shader, or of Built-in's Standard when URP isn't installed.
    internal class LitBuilder
    {
        public readonly Material Material;
        readonly bool urp;

        public LitBuilder(string name)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            urp = shader != null;
            if (!urp) shader = Shader.Find("Standard");
            Material = new Material(shader) { name = name };
        }

        public void BaseColor(Texture tex, Color tint)
        {
            Material.SetTexture(urp ? "_BaseMap" : "_MainTex", tex);
            Material.SetColor(urp ? "_BaseColor" : "_Color", tint);
        }

        public void Normal(Texture tex, float scale = 1f)
        {
            if (tex == null) return;
            Material.SetTexture("_BumpMap", tex);
            Material.SetFloat("_BumpScale", scale);
            Material.EnableKeyword("_NORMALMAP");
        }

        /// metallic and smoothness constants (used where there is no metallic map).
        public void Surface(float metallic, float smoothness)
        {
            Material.SetFloat("_Metallic", metallic);
            Material.SetFloat(urp ? "_Smoothness" : "_Glossiness", smoothness);
        }

        /// A map with metallic in R and smoothness in A.
        public void MetallicSmoothnessMap(Texture tex)
        {
            if (tex == null) return;
            Material.SetTexture("_MetallicGlossMap", tex);
            if (urp)
            {
                Material.SetFloat("_Smoothness", 1f);
                Material.SetFloat("_SmoothnessTextureChannel", 0f);
                Material.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                Material.SetFloat("_GlossMapScale", 1f);
                Material.EnableKeyword("_METALLICGLOSSMAP");
            }
        }

        /// Occlusion is read from the texture's G channel.
        public void Occlusion(Texture tex, float strength = 1f)
        {
            if (tex == null) return;
            Material.SetTexture("_OcclusionMap", tex);
            Material.SetFloat("_OcclusionStrength", strength);
            if (urp) Material.EnableKeyword("_OCCLUSIONMAP");
        }

        public void Emission(Texture tex, Color colour)
        {
            Material.SetTexture("_EmissionMap", tex);
            Material.SetColor("_EmissionColor", colour);
            Material.EnableKeyword("_EMISSION");
            Material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        /// Cut out where the base colour's alpha is below `cutoff`.
        public void AlphaClip(float cutoff)
        {
            Material.SetFloat("_Cutoff", cutoff);
            if (urp) Material.SetFloat("_AlphaClip", 1f);
            else Material.SetFloat("_Mode", 1f);
            Material.EnableKeyword("_ALPHATEST_ON");
            Material.SetOverrideTag("RenderType", "TransparentCutout");
            Material.renderQueue = (int)RenderQueue.AlphaTest;
        }

        /// Alpha-blended by the base colour's alpha.
        public void Transparent()
        {
            if (urp)
            {
                Material.SetFloat("_Surface", 1f);
                Material.SetFloat("_Blend", 0f);
                Material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            else
            {
                Material.SetFloat("_Mode", 2f);
                Material.EnableKeyword("_ALPHABLEND_ON");
            }
            Material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            Material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            Material.SetFloat("_ZWrite", 0f);
            Material.SetOverrideTag("RenderType", "Transparent");
            Material.renderQueue = (int)RenderQueue.Transparent;
        }

        public void TwoSided()
        {
            if (urp) Material.SetFloat("_Cull", (float)CullMode.Off);   // Standard has no culling option
        }
    }

    public class GdnaMaterials
    {
        readonly GdnaBuildContext ctx;
        readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        Material placeholder;

        public GdnaMaterials(GdnaBuildContext context) { ctx = context; }

        /// Surfaces that draw nothing in this stage: M_Hide (saliva, cartilage) and the eye overlays, which need
        /// translucent shaders sorted over the eyes; drawn opaque they would cover them.
        public static bool IsHidden(MaterialEntry e) =>
            e.Kind == "hidden" || e.Kind == "eye_occlusion" || e.Kind == "eye_lacrimal";

        /// Any material, for submeshes whose triangles were removed.
        public Material Placeholder =>
            placeholder != null ? placeholder : (placeholder = ctx.SaveAsset(new LitBuilder("GoDNA_Hidden").Material, "M_GoDNA_Hidden.mat"));

        public Material Get(string key)
        {
            if (key != null && cache.TryGetValue(key, out var cached)) return cached;
            var e = ctx.Manifest.Material(key);
            var b = new LitBuilder(e?.Name ?? "GoDNA_Unknown");
            if (e == null)
            {
                Debug.LogWarning($"[GoDNA] Material {key} isn't in the manifest; using plain grey.");
                b.BaseColor(null, Color.grey);
            }
            else
            {
                switch (e.Kind)
                {
                    case "skin": Skin(e, b); break;
                    case "teeth": Teeth(e, b); break;
                    case "eye": Eye(e, b); break;
                    case "eyelashes": Eyelashes(e, b); break;
                    case "hair": HairColourOnly(e, b); break;
                    case "cloth": Cloth(e, b); break;
                    case "standard": Standard(e, b); break;
                    default:
                        Debug.LogWarning($"[GoDNA] Material {e.Name} is of kind '{e.Kind}', which has no Unity version yet; using plain grey.");
                        b.BaseColor(null, Color.grey);
                        break;
                }
            }
            var mat = ctx.SaveAsset(b.Material, "M_" + b.Material.name + ".mat");
            if (key != null) cache[key] = mat;
            return mat;
        }

        // --- MetaHuman kinds -------------------------------------------------------------------------------------

        /// The texture a parameter really uses. MetaHuman skin has each map twice ("Normal Baked" and
        /// "Normal Baked VT"); the switch "Use Virtual Texture" picks one and the other holds a T_Flat_ placeholder.
        static string Pick(MaterialEntry e, string name)
        {
            var order = e.Switch("Use Virtual Texture", false) ? new[] { name + " VT", name } : new[] { name, name + " VT" };
            var found = order.Select(e.Tex).Where(f => f != null).ToList();
            return found.FirstOrDefault(f => !IsPlaceholder(f)) ?? found.FirstOrDefault();
        }

        static bool IsPlaceholder(string file) => file.Contains("/T_Flat_");

        /// Unreal stores linear colours; Material.SetColor takes gamma-space ones.
        static Color Gamma(Color linear) => linear.gamma;

        Texture2D Smoothness(MaterialEntry e, string file, int roughnessChannel, float roughnessScale, string suffix)
        {
            if (file == null) return null;
            var px = GdnaTextures.Read(ctx.FullPath(file));
            var packed = px.Map(c => new Color(0f, 0f, 0f, 1f - Mathf.Clamp01(Pixels.Channel(c, roughnessChannel) * roughnessScale)));
            return GdnaTextures.Write(ctx, "T_" + e.Name + suffix, packed, false);
        }

        void Skin(MaterialEntry e, LitBuilder b)
        {
            b.BaseColor(ctx.Texture(Pick(e, "Basecolor Baked")), Gamma(e.Vector("Basecolor Global Multiply Post-Bake", Color.white)));
            b.Normal(ctx.Texture(Pick(e, "Normal Baked")), e.Scalar("Normal Global Strength Post-Bake", 1f));
            // SRMF: Specular, Roughness, ?, ? -- roughness assumed in G. Check the texture's channels before relying on it.
            float scale = e.Scalar("Roughness Adjust", 1f) * e.Scalar("Roughness Global Multiply Post-Bake", 1f);
            var map = Smoothness(e, Pick(e, "SRMF Baked"), 1, scale, "_MetallicSmoothness");
            if (map != null) b.MetallicSmoothnessMap(map);
            else b.Surface(0f, 0.45f);
        }

        void Teeth(MaterialEntry e, LitBuilder b)
        {
            bool baked = e.Switch("Use Baked Material", true);
            b.BaseColor(ctx.Texture(e.Tex(baked ? "Basecolor Baked" : "BaseColor") ?? e.Tex("BaseColor")), Color.white);
            b.Normal(ctx.Texture(e.Tex(baked ? "Normal Baked" : "Normal") ?? e.Tex("Normal")));
            var map = baked ? Smoothness(e, e.Tex("SRM Baked"), 1, 1f, "_MetallicSmoothness") : null;   // SRM: roughness in G
            if (map != null) b.MetallicSmoothnessMap(map);
            else b.Surface(0f, 1f - e.Scalar("Teeth Roughness", 0.2f));
        }

        /// Provisional. Unreal's eye shader draws the iris inside a circle around the UV centre and refracts it
        /// through the cornea; here the baked iris is laid over the baked sclera in one flat texture. Compare with
        /// Unreal and tune IrisRadiusScale.
        public static float IrisRadiusScale = 1f;

        void Eye(MaterialEntry e, LitBuilder b)
        {
            string sclera = e.Tex("Sclera Basecolor Baked") ?? e.Tex("Sclera Basecolor");
            string iris = e.Tex("Iris Basecolor Baked") ?? e.Tex("Iris");
            if (sclera != null && iris != null)
            {
                var s = GdnaTextures.Read(ctx.FullPath(sclera));
                var i = GdnaTextures.Read(ctx.FullPath(iris));
                float radius = e.Scalar("Cornea Size", 0.17f) * e.Scalar("Iris Scale", 1f) * IrisRadiusScale;
                float soft = Mathf.Max(0.005f, e.Scalar("Iris Mask Softness", 0.06f));
                var o = new Pixels(s.W, s.H);
                for (int y = 0; y < s.H; y++)
                for (int x = 0; x < s.W; x++)
                {
                    float u = (x + 0.5f) / s.W, v = (y + 0.5f) / s.H;
                    float d = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f));
                    float t = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius - soft * 0.5f, radius + soft * 0.5f, d));
                    o.C[y * s.W + x] = Color.Lerp(s.C[y * s.W + x], i.Sample(u, v), t);
                }
                b.BaseColor(GdnaTextures.Write(ctx, "T_" + e.Name + "_Eye", o, true), Color.white);
            }
            else
            {
                b.BaseColor(ctx.Texture(sclera ?? iris), Color.white);
            }
            b.Normal(ctx.Texture(e.Tex("Sclera Normal Baked") ?? e.Tex("Sclera Normal")));
            b.Surface(0f, 1f - e.Scalar("Cornea Roughness", 0.075f));
        }

        void Eyelashes(MaterialEntry e, LitBuilder b)
        {
            // The LOD0 eyelash material of a Cinematic MetaHuman has Opacity 0 (Unreal shows strand eyelashes
            // there instead, which aren't exported); these cards are the only eyelashes, so they are always shown.
            var colour = HairColour(e.Scalar("HairMelanin", 0.3f), e.Scalar("HairRedness", 0.2f), e.Vector("DyeColor", Color.white));
            CoverageMaterial(b, e.Name, colour, e.Tex("Texture"), -1);
            b.Surface(0f, 1f - e.Scalar("Roughness", 0.25f));
        }

        void HairColourOnly(MaterialEntry e, LitBuilder b)
        {
            b.BaseColor(null, Gamma(HairColour(e.Scalar("hairMelanin", 0.5f), e.Scalar("hairRedness", 0.2f), e.Vector("hairDye", Color.white))));
            b.Surface(0f, 0.4f);
        }

        /// Hair cards: MetaHuman's hair material has no colour texture (the colour comes from melanin, redness and
        /// dye); the shape comes from the coverage in the groom's card atlas.
        public Material Hair(GroomPart g)
        {
            string key = g.Surfaces.FirstOrDefault()?.Material;
            string cacheKey = "groom:" + g.Component + ":" + key;
            if (cache.TryGetValue(cacheKey, out var cached)) return cached;
            var e = ctx.Manifest.Material(key);
            var b = new LitBuilder(g.Component + "_Cards");
            var colour = e == null ? new Color(0.1f, 0.07f, 0.05f)
                : HairColour(e.Scalar("hairMelanin", 0.5f), e.Scalar("hairRedness", 0.2f), e.Vector("hairDye", Color.white));
            var (file, channel) = CoverageTexture(g.Textures);
            if (file == null) Debug.LogWarning($"[GoDNA] {g.Component}: no coverage texture among {string.Join(", ", g.Textures.Keys)}; the cards draw solid.");
            CoverageMaterial(b, g.Component, colour, file, channel);
            b.Surface(0f, 1f - (e?.Scalar("HairRoughness", 0.4f) ?? 0.4f));
            var mat = ctx.SaveAsset(b.Material, "M_" + b.Material.name + ".mat");
            cache[cacheKey] = mat;
            return mat;
        }

        /// The groom texture holding the card coverage, and its channel (-1: work it out from the pixels).
        static (string file, int channel) CoverageTexture(Dictionary<string, string> textures)
        {
            foreach (var kv in textures)
                if (kv.Key.EndsWith("RootUVSeedCoverage")) return (kv.Value, 3);   // Root U, Root V, Seed, Coverage
            foreach (var kv in textures)
                if (kv.Key.Contains("Coverage")) return (kv.Value, 0);
            foreach (var kv in textures)
                if (kv.Key.EndsWith("CardsAtlas_Attribute")) return (kv.Value, -1);
            return (null, 0);
        }

        /// Coverage is mostly empty with solid strands: the channel with the most texels near 0 that also reaches 1.
        static int GuessCoverageChannel(Pixels p, string what)
        {
            int best = 0;
            float bestScore = -1f;
            for (int ch = 0; ch < 4; ch++)
            {
                int zeros = 0;
                float max = 0f;
                foreach (var c in p.C)
                {
                    float v = Pixels.Channel(c, ch);
                    if (v < 0.02f) zeros++;
                    if (v > max) max = v;
                }
                float score = max > 0.9f ? (float)zeros / p.C.Length : -1f;
                if (score > bestScore) { bestScore = score; best = ch; }
            }
            Debug.Log($"[GoDNA] {what}: coverage taken from channel {"RGBA"[best]} of the card atlas (guessed from its pixels; check it).");
            return best;
        }

        void CoverageMaterial(LitBuilder b, string name, Color linearColour, string file, int channel)
        {
            var c = Gamma(linearColour);
            if (file != null)
            {
                var px = GdnaTextures.Read(ctx.FullPath(file));
                if (channel < 0) channel = GuessCoverageChannel(px, name);
                var packed = px.Map(t => new Color(c.r, c.g, c.b, Pixels.Channel(t, channel)));
                b.BaseColor(GdnaTextures.Write(ctx, "T_" + name + "_ColourCoverage", packed, true), Color.white);
                b.AlphaClip(0.33f);
            }
            else
            {
                b.BaseColor(null, c);
            }
            b.TwoSided();
        }

        /// Unreal's GetHairColorFromMelanin (HairShadingCommon.ush): melanin and redness give an absorption,
        /// the dye adds its own (weighted by its alpha), and the absorption gives a linear colour.
        public static Color HairColour(float melanin, float redness, Color dye)
        {
            melanin = Mathf.Clamp01(melanin);
            redness = Mathf.Clamp01(redness);
            float m = -Mathf.Log(Mathf.Max(1f - melanin, 0.0001f));
            float eu = m * (1f - redness), pheo = m * redness;
            var a = eu * new Vector3(0.506f, 0.841f, 1.653f) + pheo * new Vector3(0.343f, 0.733f, 1.924f);
            float d = AbsorptionScale(0.3f);
            if (dye.a > 0f)
            {
                Vector3 dyeA = new Vector3(DyeAbsorption(dye.r, d), DyeAbsorption(dye.g, d), DyeAbsorption(dye.b, d));
                a += dyeA * dye.a;
            }
            return new Color(Mathf.Exp(-Mathf.Sqrt(a.x) * d), Mathf.Exp(-Mathf.Sqrt(a.y) * d), Mathf.Exp(-Mathf.Sqrt(a.z) * d), 1f);
        }

        static float AbsorptionScale(float b)
        {
            float b2 = b * b, b3 = b2 * b, b4 = b2 * b2, b5 = b4 * b;
            return 5.969f - 0.215f * b + 2.532f * b2 - 10.73f * b3 + 5.574f * b4 + 0.245f * b5;
        }

        static float DyeAbsorption(float c, float d)
        {
            float l = Mathf.Log(Mathf.Clamp(c, 0.0001f, 1f)) / d;
            return l * l;
        }

        void Cloth(MaterialEntry e, LitBuilder b)
        {
            // M_fabric_simpler blends two fabrics (A, B) through its mask texture and layers tiled detail, pilling,
            // fuzz and prints on top. Stage 1 keeps fabric A's colour, the garment's normal map and its AO.
            b.BaseColor(null, Gamma(e.Vector("diffuse_color_1", Color.grey)));
            b.Normal(ctx.Texture(e.Tex("normalmap")), e.Scalar("normal_strength", 1f));
            b.Occlusion(ctx.Texture(e.Tex("AO")));
            b.Surface(e.Scalar("Metallic", 0f), 0.2f);
        }

        // --- Non-MetaHuman materials (the manifest's "graph" block) ---------------------------------------------

        void Standard(MaterialEntry e, LitBuilder b)
        {
            var g = e.Graph;
            if (g == null) { b.BaseColor(null, Color.grey); return; }
            foreach (var note in g.Unsupported) Debug.Log($"[GoDNA] Material {e.Name}: {note}.");

            var bc = g.Input("BaseColor");
            b.BaseColor(ctx.Texture(bc?.Texture), Gamma(bc?.ColorConstant(Color.white) ?? Color.white));
            var n = g.Input("Normal");
            if (n?.Texture != null) b.Normal(ctx.Texture(n.Texture));

            var met = g.Input("Metallic");
            var rough = g.Input("Roughness");
            var source = new[] { met, rough }.FirstOrDefault(i => i?.Texture != null);
            if (source != null)
            {
                var pm = met?.Texture != null ? GdnaTextures.Read(ctx.FullPath(met.Texture)) : null;
                var pr = rough?.Texture != null ? GdnaTextures.Read(ctx.FullPath(rough.Texture)) : null;
                var size = pm ?? pr;
                var o = new Pixels(size.W, size.H);
                for (int y = 0; y < o.H; y++)
                for (int x = 0; x < o.W; x++)
                {
                    float u = (x + 0.5f) / o.W, v = (y + 0.5f) / o.H;
                    float mv = Value(met, pm, u, v, 0f), rv = Value(rough, pr, u, v, 0.5f);
                    o.C[y * o.W + x] = new Color(mv, 0f, 0f, 1f - Mathf.Clamp01(rv));
                }
                b.MetallicSmoothnessMap(GdnaTextures.Write(ctx, "T_" + e.Name + "_MetallicSmoothness", o, false));
            }
            else
            {
                b.Surface(met?.FloatConstant(0f) ?? 0f, 1f - (rough?.FloatConstant(0.5f) ?? 0.5f));
            }

            var ao = g.Input("AmbientOcclusion");
            if (ao?.Texture != null)
            {
                int ch = Pixels.ChannelIndex(ao.Channel);
                if (ch == 1 || ao.Channel == "rgb") b.Occlusion(ctx.Texture(ao.Texture));   // Unity reads occlusion from G
                else
                {
                    var p = GdnaTextures.Read(ctx.FullPath(ao.Texture)).Map(c => { float v = Pixels.Channel(c, ch); return new Color(v, v, v, 1f); });
                    b.Occlusion(GdnaTextures.Write(ctx, "T_" + e.Name + "_Occlusion", p, false));
                }
            }

            var em = g.Input("Emissive");
            if (em != null) b.Emission(ctx.Texture(em.Texture), em.ColorConstant(Color.white));

            if (g.Blend == "masked") b.AlphaClip(g.OpacityMaskClip);
            else if (g.Blend == "translucent") b.Transparent();
            if (g.TwoSided) b.TwoSided();
            var mask = g.Input(g.Blend == "masked" ? "OpacityMask" : "Opacity");
            if (mask != null && mask.Texture != bc?.Texture)
                Debug.LogWarning($"[GoDNA] Material {e.Name}: its opacity doesn't come from the base colour's alpha, which is the only place Unity's Lit shader reads it.");
        }

        static float Value(GraphInput input, Pixels px, float u, float v, float fallback)
        {
            if (input == null) return fallback;
            if (px == null) return input.FloatConstant(fallback);
            return Pixels.Channel(px.Sample(u, v), Pixels.ChannelIndex(input.Channel)) * input.FloatConstant(1f);
        }
    }
}
