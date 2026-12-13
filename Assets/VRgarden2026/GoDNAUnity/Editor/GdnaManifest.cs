// Data model of a GoDNA manifest (.gdna), format_version 1, as written by GoDNA Human Exporter 0.10.
// Needs the Newtonsoft JSON package (com.unity.nuget.newtonsoft-json).
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace GoDNA.UnityImport
{
    public class GdnaManifest
    {
        [JsonProperty("format_version")] public int FormatVersion;
        [JsonProperty("exporter")] public ExporterInfo Exporter;
        [JsonProperty("engine_version")] public string EngineVersion;
        [JsonProperty("metahuman_version")] public string MetahumanVersion;
        [JsonProperty("export_quality")] public string ExportQuality;
        [JsonProperty("compatibility")] public CompatibilityInfo Compatibility;
        [JsonProperty("name")] public string Name;
        [JsonProperty("source_blueprint")] public string SourceBlueprint;
        [JsonProperty("source_meshes")] public List<string> SourceMeshes;
        [JsonProperty("body")] public MeshPart Body;
        [JsonProperty("head")] public MeshPart Head;                 // null: no face rig, the head is part of the body
        [JsonProperty("arkit_poses")] public ArkitPoses ArkitPoses;   // null: no facial animation
        [JsonProperty("clothes")] public List<MeshPart> Clothes = new List<MeshPart>();
        [JsonProperty("grooms")] public List<GroomPart> Grooms = new List<GroomPart>();
        [JsonProperty("materials")] public Dictionary<string, MaterialEntry> Materials = new Dictionary<string, MaterialEntry>();
        [JsonProperty("textures")] public Dictionary<string, TextureEntry> Textures = new Dictionary<string, TextureEntry>();
        [JsonProperty("skipped")] public List<SkippedPart> Skipped = new List<SkippedPart>();
        [JsonProperty("skipped_textures")] public List<SkippedTexture> SkippedTextures = new List<SkippedTexture>();
        [JsonProperty("options")] public ExportOptions Options;

        public static GdnaManifest Load(string path)
        {
            var m = JsonConvert.DeserializeObject<GdnaManifest>(File.ReadAllText(path));
            if (m == null) throw new InvalidDataException(path + " is not a GoDNA manifest.");
            if (m.FormatVersion != 1)
                Debug.LogWarning($"[GoDNA] {path} has format_version {m.FormatVersion}; this importer was written for 1.");
            return m;
        }

        public bool IsGroomFile(string rel) =>
            Grooms.Any(g => g.File == rel || (g.CardLods != null && g.CardLods.Values.Any(c => c.File == rel)));

        public bool IsArkitFile(string rel) => ArkitPoses != null && ArkitPoses.File == rel;

        public MaterialEntry Material(string key) =>
            key != null && Materials.TryGetValue(key, out var e) ? e : null;
    }

    public class ExporterInfo
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("version")] public string Version;
    }

    public class CompatibilityInfo
    {
        [JsonProperty("verdict")] public string Verdict;
        [JsonProperty("limitations")] public List<Limitation> Limitations = new List<Limitation>();
    }

    public class Limitation
    {
        [JsonProperty("area")] public string Area;
        [JsonProperty("message")] public string Message;
        [JsonProperty("fix")] public string Fix;
    }

    /// Unreal space: centimetres, Z up, quaternion x y z w.
    public class UnrealTransform
    {
        [JsonProperty("t")] public float[] T;
        [JsonProperty("r")] public float[] R;
        [JsonProperty("s")] public float[] S;
    }

    public class MeshPart
    {
        [JsonProperty("file")] public string File;
        [JsonProperty("source")] public string Source;
        [JsonProperty("component")] public string Component;
        [JsonProperty("attach_parent")] public string AttachParent;
        [JsonProperty("world_transform")] public UnrealTransform WorldTransform;
        [JsonProperty("surfaces")] public List<Surface> Surfaces = new List<Surface>();
        /// Material slot of each LOD0 section. FBX polygons carry the section index, so section s draws surfaces[slot s].
        [JsonProperty("section_slots")] public List<int> SectionSlots;

        public Surface SurfaceAt(int slot) => Surfaces.FirstOrDefault(s => s.Index == slot);
    }

    public class Surface
    {
        [JsonProperty("index")] public int Index;
        [JsonProperty("slot")] public string Slot;
        [JsonProperty("material")] public string Material;   // key into GdnaManifest.Materials
    }

    public class GroomPart : MeshPart
    {
        [JsonProperty("kind")] public string Kind;            // hair, eyebrows, beard, mustache...
        [JsonProperty("groom")] public string Groom;
        [JsonProperty("lod_index")] public int LodIndex;
        [JsonProperty("group_index")] public int GroupIndex;
        [JsonProperty("binding_target")] public string BindingTarget;
        [JsonProperty("textures")] public Dictionary<string, string> Textures = new Dictionary<string, string>();
        [JsonProperty("card_lods")] public Dictionary<string, CardLod> CardLods = new Dictionary<string, CardLod>();
    }

    public class CardLod
    {
        [JsonProperty("file")] public string File;
        [JsonProperty("textures")] public Dictionary<string, string> Textures = new Dictionary<string, string>();
    }

    public class ArkitPoses
    {
        [JsonProperty("file")] public string File;
        [JsonProperty("component")] public string Component;
        [JsonProperty("pose_asset")] public string PoseAsset;
        [JsonProperty("source_animation")] public string SourceAnimation;
        [JsonProperty("fps")] public double Fps;
        [JsonProperty("frames")] public int Frames;
        [JsonProperty("neutral_frame")] public int NeutralFrame;
        [JsonProperty("poses")] public List<ArkitPose> Poses = new List<ArkitPose>();
    }

    public class ArkitPose
    {
        [JsonProperty("pose")] public string Pose;
        [JsonProperty("frame")] public int Frame;
        [JsonProperty("arkit")] public string Arkit;   // ARKit's spelling (eyeBlinkLeft); null for Default and Pose_N
    }

    public class MaterialEntry
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("parent")] public string Parent;
        [JsonProperty("base_material")] public string BaseMaterial;
        /// skin, teeth, eye, eye_occlusion, eye_lacrimal, eyelashes, hidden, hair, cloth, standard, unknown
        [JsonProperty("kind")] public string Kind;
        [JsonProperty("dynamic")] public bool Dynamic;
        [JsonProperty("textures")] public Dictionary<string, string> Textures = new Dictionary<string, string>();
        [JsonProperty("scalars")] public Dictionary<string, float> Scalars = new Dictionary<string, float>();
        [JsonProperty("vectors")] public Dictionary<string, float[]> Vectors = new Dictionary<string, float[]>();
        [JsonProperty("switches")] public Dictionary<string, bool> Switches = new Dictionary<string, bool>();
        [JsonProperty("graph")] public MaterialGraph Graph;   // only for kind "standard"

        public string Tex(string name) => Textures.TryGetValue(name, out var f) ? f : null;
        public float Scalar(string name, float fallback) => Scalars.TryGetValue(name, out var v) ? v : fallback;
        public bool Switch(string name, bool fallback) => Switches.TryGetValue(name, out var v) ? v : fallback;

        /// Unreal's linear colour, as stored.
        public Color Vector(string name, Color fallback) =>
            Vectors.TryGetValue(name, out var v) && v != null && v.Length >= 3
                ? new Color(v[0], v[1], v[2], v.Length > 3 ? v[3] : 1f) : fallback;
    }

    public class MaterialGraph
    {
        [JsonProperty("blend")] public string Blend;              // opaque, masked, translucent
        [JsonProperty("two_sided")] public bool TwoSided;
        [JsonProperty("opacity_mask_clip")] public float OpacityMaskClip = 0.3333f;
        [JsonProperty("shading_model")] public string ShadingModel;
        [JsonProperty("inputs")] public Dictionary<string, GraphInput> Inputs = new Dictionary<string, GraphInput>();
        [JsonProperty("unsupported")] public List<string> Unsupported = new List<string>();

        public GraphInput Input(string name) => Inputs.TryGetValue(name, out var i) ? i : null;
    }

    /// Either {texture, channel, factor?} or {value}. factor and value are a number or [r, g, b, a].
    public class GraphInput
    {
        [JsonProperty("texture")] public string Texture;
        [JsonProperty("channel")] public string Channel;          // rgb, r, g, b, a
        [JsonProperty("factor")] public JToken Factor;
        [JsonProperty("value")] public JToken Value;

        public static Color AsColor(JToken t, Color fallback)
        {
            if (t == null || t.Type == JTokenType.Null) return fallback;
            if (t.Type == JTokenType.Array)
            {
                var a = t.ToObject<float[]>();
                return new Color(a[0], a.Length > 1 ? a[1] : a[0], a.Length > 2 ? a[2] : a[0], a.Length > 3 ? a[3] : 1f);
            }
            float f = t.ToObject<float>();
            return new Color(f, f, f, 1f);
        }

        public static float AsFloat(JToken t, float fallback)
        {
            if (t == null || t.Type == JTokenType.Null) return fallback;
            return t.Type == JTokenType.Array ? t.ToObject<float[]>()[0] : t.ToObject<float>();
        }

        /// The constant part: the factor when there is a texture, else the value.
        public Color ColorConstant(Color fallback) => AsColor(Texture != null ? Factor : Value, fallback);
        public float FloatConstant(float fallback) => AsFloat(Texture != null ? Factor : Value, fallback);
    }

    public class TextureEntry
    {
        [JsonProperty("source")] public string Source;
        [JsonProperty("size")] public int[] Size;
        [JsonProperty("bit_depth")] public int? BitDepth;
        [JsonProperty("channels")] public int? Channels;
        [JsonProperty("srgb")] public bool? Srgb;
        [JsonProperty("compression")] public string Compression;  // e.g. "<TextureCompressionSettings.TC_NORMALMAP: 1>"
        [JsonProperty("virtual_texture")] public bool? VirtualTexture;
        [JsonProperty("flip_green")] public bool? FlipGreen;

        public bool IsNormalMap => Compression != null && Compression.Contains("NORMALMAP");

        /// The PNG keeps the source's convention: flip_green true means it is already OpenGL (green up), which is
        /// what Unity expects; otherwise it is DirectX (green down) and the green channel must be inverted.
        public bool NeedsGreenFlip => IsNormalMap && FlipGreen != true;

        public int MaxDimension => Size == null || Size.Length == 0 ? 0 : Size.Max();
    }

    public class SkippedPart
    {
        [JsonProperty("part")] public string Part;
        [JsonProperty("reason")] public string Reason;
    }

    public class SkippedTexture
    {
        [JsonProperty("source")] public string Source;
        [JsonProperty("reason")] public string Reason;
    }

    public class ExportOptions
    {
        [JsonProperty("keep_jaw_bone")] public bool KeepJawBone = true;
        [JsonProperty("lod")] public int Lod;
    }
}
