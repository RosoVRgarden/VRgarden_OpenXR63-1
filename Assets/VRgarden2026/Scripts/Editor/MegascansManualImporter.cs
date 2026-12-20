using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Quixel
{
    /// <summary>
    /// Manual replacement for the Quixel Bridge importer.
    /// Megascans surfaces downloaded from Fab come as separate texture files. Bridge used to pack
    /// them for Unity (e.g. a "masks" texture with Metalness in R, AO in G and Gloss in A) before
    /// MegascansImporter assigned them to a material. This window does that packing itself:
    ///   1. Load a downloaded folder (or drag textures into the slots).
    ///   2. Check / correct which file goes in which slot.
    ///   3. Create Material: textures are copied into Quixel/Megascans/Surfaces/[Name]/Textures,
    ///      given the right import settings, packed where needed, and a URP/Lit material is created
    ///      in .../Materials (same layout as the old Bridge importer).
    /// </summary>

    public class MegascansManualImporter : EditorWindow
    {
        enum PackedLayout { ORM_AoRoughMetal, ORDp_AoRoughDisplacement, MRAO_MetalRoughAo }

        // ------------------------------------------------------------- slots
        string m_AssetName = "";
        Texture2D m_BaseColor, m_Normal, m_Roughness, m_Gloss, m_Metalness, m_AO, m_Height, m_Opacity, m_Packed;
        PackedLayout m_PackedLayout = PackedLayout.ORM_AoRoughMetal;

        // ----------------------------------------------------------- options
        bool m_NormalIsDirectX;
        bool m_UseHeight;
        float m_HeightStrength = 0.01f;
        bool m_DoubleSidedCutout = true;
        bool m_UseBaseAlpha;            // the base colour's own alpha is the cutout (e.g. Poliigon ALPHAMASKED)
        Texture2D m_AlphaCheckedFor;     // base colour whose alpha was last checked
        bool m_BaseHasCutout;
        int m_MaxSizeIndex = 2;
        static readonly string[] k_MaxSizes = { "512", "1024", "2048", "4096", "8192" };
        Vector2 m_Tiling = Vector2.one;
        float m_TilingRight, m_MenuLeft;   // right edge of the Tiling Y box / left edge of the Max Texture Size menu (last repaint)
        bool m_ApplyToSelection;

        Vector2 m_Scroll;
        string m_Log = "";

        [MenuItem("Tools/Material/Material Importer", false, -999996)]
        public static void Open()
        {
            var w = GetWindow<MegascansManualImporter>("Material Importer");
            w.minSize = new Vector2(420, 560);
        }

        // ================================================================== GUI

        void OnGUI()
        {
            VRgardenStyles.Banner("Material Importer", "Load the folder you downloaded from Fab (unzipped), check the slots, then press Create Material. " +
                                  "You can also drag textures from the Project window into any slot.");
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);

            VRgardenStyles.BeginSection("Source");
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Load textures from a folder…", GUILayout.Height(26)))
                    LoadFromFolder();
                if (GUILayout.Button("Clear", GUILayout.Width(60), GUILayout.Height(26)))
                    ClearSlots();
            }

            EditorGUILayout.Space(6);
            m_AssetName = EditorGUILayout.TextField(new GUIContent("Asset Name", "Used for the folder and file names."), m_AssetName);
            VRgardenStyles.EndSection();

            VRgardenStyles.BeginSection("Textures", "Drag textures from the Project window into any slot.");
            m_BaseColor = Slot("Base Color (Albedo)", m_BaseColor, "The colour map: BaseColor, Albedo or Diffuse.");
            m_Normal = Slot("Normal", m_Normal, "Normal map (gives surface detail).");
            if (m_Normal != null)
            {
                EditorGUI.indentLevel++;
                m_NormalIsDirectX = EditorGUILayout.ToggleLeft(new GUIContent("Normal map is DirectX (flip green channel)",
                    "Megascans normal maps are usually OpenGL (leave off). Files made for Unreal (e.g. T_..._N) are DirectX. If bumps look pushed in instead of out, toggle this."),
                    m_NormalIsDirectX);
                EditorGUI.indentLevel--;
            }
            m_Roughness = Slot("Roughness", m_Roughness, "Black = shiny, white = matte. Converted to Unity smoothness.");
            m_Gloss = Slot("Gloss (alt Roughness)", m_Gloss, "Only if there is no Roughness map. Gloss is the inverse of roughness.");
            m_Metalness = Slot("Metalness", m_Metalness, "Optional: most Megascans surfaces are not metal.");
            m_AO = Slot("Ambient Occlusion (AO)", m_AO, "Darkens cracks and crevices.");
            m_Height = Slot("Displacement / Height", m_Height, "Optional: used for a parallax (fake depth) effect.");
            m_Opacity = Slot("Opacity", m_Opacity, "Optional: for leaves, fences, decals... White = visible, black = cut out.");
            m_Packed = Slot("Packed ORM / ORDp", m_Packed, "Optional: one texture holding several greyscale maps (Unreal-style downloads).");
            if (m_Packed != null)
            {
                EditorGUI.indentLevel++;
                m_PackedLayout = (PackedLayout)EditorGUILayout.Popup(new GUIContent("Channels"), (int)m_PackedLayout,
                    new[] { "ORM: R = AO, G = Roughness, B = Metalness", "ORDp: R = AO, G = Roughness, B = Displacement", "MRAO: R = Metalness, G = Roughness, B = AO" });
                EditorGUILayout.LabelField("Separate maps above take priority over the packed one.", EditorStyles.wordWrappedMiniLabel);
                EditorGUI.indentLevel--;
            }
            VRgardenStyles.EndSection();

            VRgardenStyles.BeginSection("Options");
            float oldLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Max(oldLabelWidth, 175);   // room for "Apply To Selected Objects"
            using (new EditorGUILayout.HorizontalScope())   // the menu ends under the right edge of the Tiling Y box
            {
                EditorGUILayout.PrefixLabel(new GUIContent("Max Texture Size", "Same option as the old Bridge importer. 2048 is a good balance for VR."));
                float w = m_TilingRight > 0 && m_MenuLeft > 0 ? Mathf.Max(60, m_TilingRight - m_MenuLeft) : 170;
                m_MaxSizeIndex = EditorGUILayout.Popup(m_MaxSizeIndex, k_MaxSizes, GUILayout.Width(w));
                if (Event.current.type == EventType.Repaint)
                {
                    float left = GUILayoutUtility.GetLastRect().x;
                    if (!Mathf.Approximately(left, m_MenuLeft)) { m_MenuLeft = left; Repaint(); }
                }
                GUILayout.FlexibleSpace();
            }
            GUILayout.Space(3);   // a little space above Tiling
            using (new EditorGUILayout.HorizontalScope())   // Tiling   X [ ]   Y [ ] on one line, small boxes (room for 100.000)
            {
                EditorGUILayout.PrefixLabel(new GUIContent("Tiling", "How many times the texture repeats on a surface."));
                GUILayout.Label("X", GUILayout.Width(12));
                m_Tiling.x = EditorGUILayout.FloatField(m_Tiling.x, GUILayout.Width(64));
                GUILayout.Space(8);
                GUILayout.Label("Y", GUILayout.Width(12));
                m_Tiling.y = EditorGUILayout.FloatField(m_Tiling.y, GUILayout.Width(64));
                if (Event.current.type == EventType.Repaint)
                {
                    float right = GUILayoutUtility.GetLastRect().xMax;
                    if (!Mathf.Approximately(right, m_TilingRight)) { m_TilingRight = right; Repaint(); }
                }
                GUILayout.FlexibleSpace();
            }
            GUILayout.Space(3);   // a little space under the X / Y line
            bool hasHeight = m_Height != null || (m_Packed != null && m_PackedLayout == PackedLayout.ORDp_AoRoughDisplacement);
            using (new EditorGUI.DisabledScope(!hasHeight))
            {
                m_UseHeight = Tick(new GUIContent("Use Height (parallax)", "Fakes depth using the height map. Small values look best (0.005-0.02)."), m_UseHeight && hasHeight);
                if (m_UseHeight)
                {
                    EditorGUI.indentLevel++;
                    m_HeightStrength = EditorGUILayout.Slider("Height Strength", m_HeightStrength, 0.005f, 0.08f);
                    EditorGUI.indentLevel--;
                }
            }
            if (m_BaseColor != m_AlphaCheckedFor)
            {
                m_AlphaCheckedFor = m_BaseColor;
                m_BaseHasCutout = m_BaseColor != null && HasCutoutAlpha(m_BaseColor);
                if (m_BaseHasCutout && m_Opacity == null) m_UseBaseAlpha = true;   // found by itself: on
            }
            using (new EditorGUI.DisabledScope(m_BaseColor == null || m_Opacity != null))
                m_UseBaseAlpha = Tick(new GUIContent("Cutout: Base Color Alpha" + (m_BaseHasCutout ? " (found)" : ""),
                    "The base colour has its own transparency (e.g. Poliigon ALPHAMASKED grates, fences, leaves): transparent parts are cut out. Ticked by itself when the alpha has holes. An Opacity map, if there is one, is used instead."), m_UseBaseAlpha && m_Opacity == null);
            using (new EditorGUI.DisabledScope(m_Opacity == null && !m_UseBaseAlpha))
                m_DoubleSidedCutout = Tick(new GUIContent("Cutout: Double Sided", "With an opacity map or base colour alpha the material uses Alpha Clipping; leaves, grates and fences usually need both sides visible."), m_DoubleSidedCutout);
            m_ApplyToSelection = Tick(new GUIContent("Apply To Selected Objects", "Put the new material on the objects selected in the Hierarchy (like Bridge's 'Apply to Selection')."), m_ApplyToSelection);
            GUILayout.Space(2);   // a little space after the last tick box
            EditorGUIUtility.labelWidth = oldLabelWidth;
            VRgardenStyles.EndSection();

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Output folder: " + OutputFolder(), EditorStyles.wordWrappedMiniLabel);
            if (!(GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset))
                EditorGUILayout.HelpBox("This project is not using URP: a Built-in 'Standard' material will be created instead.", MessageType.Info);

            EditorGUILayout.Space(4);
            using (new EditorGUI.DisabledScope(m_BaseColor == null || string.IsNullOrWhiteSpace(m_AssetName)))
            {
                if (GUILayout.Button("Create Material", GUILayout.Height(32)))
                    CreateMaterial();
            }
            if (m_BaseColor == null)
                EditorGUILayout.HelpBox("At least a Base Color texture is needed.", MessageType.None);

            if (!string.IsNullOrEmpty(m_Log))
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.HelpBox(m_Log, MessageType.Info);
            }
            EditorGUILayout.EndScrollView();
        }

        /// <summary>A tick box lined up on the left with the Max Texture Size menu and the Tiling "X".</summary>
        static bool Tick(GUIContent label, bool value)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                value = GUILayout.Toggle(value, GUIContent.none, GUILayout.Width(18));
                GUILayout.FlexibleSpace();
            }
            return value;
        }

        static Texture2D Slot(string label, Texture2D tex, string tip) =>
            (Texture2D)EditorGUILayout.ObjectField(new GUIContent(label, tip), tex, typeof(Texture2D), false, GUILayout.Height(18));

        void ClearSlots()
        {
            m_BaseColor = m_Normal = m_Roughness = m_Gloss = m_Metalness = m_AO = m_Height = m_Opacity = m_Packed = null;
            m_UseBaseAlpha = false; m_AlphaCheckedFor = null; m_BaseHasCutout = false;
            m_AssetName = "";
            m_Log = "";
        }

        // ======================================================= folder import

        static readonly string[] k_ImageExt = { ".png", ".jpg", ".jpeg", ".tga", ".tif", ".tiff", ".exr", ".psd", ".bmp" };

        void LoadFromFolder()
        {
            string folder = EditorUtility.OpenFolderPanel("Choose the unzipped Fab / Megascans folder", "", "");
            if (string.IsNullOrEmpty(folder)) return;
            LoadFolder(folder);
        }

        /// <summary>Fill the slots from all images in a folder (copied into the project if needed).</summary>
        public void LoadFolder(string folder)
        {

            var files = Directory.GetFiles(folder).Where(f => k_ImageExt.Contains(Path.GetExtension(f).ToLowerInvariant())).ToArray();
            if (files.Length == 0)
            {
                EditorUtility.DisplayDialog("No textures", "No image files were found in this folder.", "OK");
                return;
            }

            ClearSlots();
            m_AssetName = CleanName(Path.GetFileName(folder.TrimEnd('/', '\\')));

            // Copy into the project when the folder is outside Assets.
            string texFolder = EnsureFolder(Path.Combine(OutputFolder(), "Textures"));
            var detected = new List<string>();
            var ignored = new List<string>();
            string dataPath = Path.GetFullPath(Application.dataPath).Replace('\\', '/');

            try
            {
                for (int i = 0; i < files.Length; i++)
                {
                    string src = files[i];
                    string kind = DetectKind(Path.GetFileNameWithoutExtension(src), out bool directX);
                    if (kind == null) { ignored.Add(Path.GetFileName(src)); continue; }
                    EditorUtility.DisplayProgressBar("Megascans importer", "Copying " + Path.GetFileName(src), (float)i / files.Length);

                    string full = Path.GetFullPath(src).Replace('\\', '/');
                    string assetPath;
                    if (full.StartsWith(dataPath + "/"))
                        assetPath = "Assets" + full.Substring(dataPath.Length);
                    else
                    {
                        assetPath = texFolder + "/" + Path.GetFileName(src);
                        File.Copy(src, assetPath, true);
                        AssetDatabase.ImportAsset(assetPath);
                    }

                    var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                    if (tex == null) { ignored.Add(Path.GetFileName(src)); continue; }
                    Assign(kind, tex);
                    if (kind == "normal") m_NormalIsDirectX = directX;
                    detected.Add($"{Path.GetFileName(src)} → {kind}");
                }
            }
            finally { EditorUtility.ClearProgressBar(); }

            m_UseHeight = false;
            m_Log = "Detected:\n" + string.Join("\n", detected) +
                    (ignored.Count > 0 ? "\n\nNot used: " + string.Join(", ", ignored) : "") +
                    "\n\nCheck the slots, then press Create Material.";
        }

        void Assign(string kind, Texture2D tex)
        {
            switch (kind)
            {
                case "albedo": if (m_BaseColor == null) m_BaseColor = tex; break;
                case "albedoalpha": m_BaseColor = tex; m_UseBaseAlpha = true; break;   // colour + cutout in one file: preferred
                case "normal": if (m_Normal == null) m_Normal = tex; break;
                case "roughness": m_Roughness = tex; break;
                case "gloss": m_Gloss = tex; break;
                case "metal": m_Metalness = tex; break;
                case "ao": m_AO = tex; break;
                case "height": m_Height = tex; break;
                case "opacity": m_Opacity = tex; break;
                case "orm": m_Packed = tex; m_PackedLayout = PackedLayout.ORM_AoRoughMetal; break;
                case "ordp": m_Packed = tex; m_PackedLayout = PackedLayout.ORDp_AoRoughDisplacement; break;
                case "mrao": m_Packed = tex; m_PackedLayout = PackedLayout.MRAO_MetalRoughAo; break;
            }
        }

        /// <summary>Guess the map type from a file name such as "rock_xbmsd_4K_Roughness" or "T_Rock_N".</summary>
        static string DetectKind(string fileName, out bool directX)
        {
            string lower = fileName.ToLowerInvariant();
            var tokens = lower.Split(new[] { '_', '-', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries);
            // Older Poliigon downloads end with the workflow, not the map type: "Wood_AO_3K_METALNESS", "Wood_COL_3K_SPECULAR".
            if (tokens.Length > 2 && (tokens[tokens.Length - 1] == "metalness" || tokens[tokens.Length - 1] == "specular"))
                tokens = tokens.Take(tokens.Length - 1).ToArray();
            bool unreal = lower.StartsWith("t_");
            directX = tokens.Contains("dx") || tokens.Contains("normaldx") || tokens.Contains("directx") || (unreal && !tokens.Contains("gl") && !tokens.Contains("normalgl"));

            bool Has(params string[] keys) => tokens.Any(t => keys.Contains(t));
            bool HasShort(params string[] keys) => unreal && tokens.Length > 1 && keys.Contains(tokens[tokens.Length - 1]);

            if (Has("preview", "thumb", "thumbnail", "cavity", "curvature", "fuzz", "specular", "translucency", "transmission", "bump", "normalbump", "nrm16", "disp16", "normal16", "displacement16")) return null;   // 16-bit duplicates: the 8-bit map is used
            // Poliigon alpha-masked downloads: the colour map carries the cutout in its alpha ("Grate_ALPHAMASKED_2K_METALNESS").
            if (Has("alphamasked", "alphamask", "colalpha", "basecoloralpha", "albedoalpha")) return "albedoalpha";
            if (Has("ordp", "ord")) return "ordp";
            if (Has("orm", "arm", "rma")) return "orm";
            if (Has("mrao")) return "mrao";
            if (Has("basecolor", "basecolour", "albedo", "diffuse", "color", "colour", "col") || HasShort("d", "bc")) return "albedo";
            if (Has("normal", "normalgl", "normaldx", "nrm", "nor", "nrml") || HasShort("n")) return "normal";
            if (Has("roughness", "rough") || HasShort("r")) return "roughness";
            if (Has("gloss", "glossiness")) return "gloss";
            if (Has("metalness", "metallic", "metal") || HasShort("m")) return "metal";
            if (Has("ao", "ambientocclusion", "occlusion")) return "ao";
            if (Has("displacement", "height", "disp") || HasShort("h")) return "height";
            if (Has("opacity", "alpha", "transparency") || HasShort("o")) return "opacity";
            return null;
        }

        static string CleanName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Trim();
        }

        string OutputFolder()
        {
            string root = EditorPrefs.GetString("QuixelDefaultPath", "Quixel/Megascans/").Replace('\\', '/').Trim('/');
            if (root.StartsWith("Assets/")) root = root.Substring(7);
            string name = string.IsNullOrWhiteSpace(m_AssetName) ? "NewSurface" : CleanName(m_AssetName);
            return "Assets/" + root + "/Surfaces/" + name;
        }

        static string EnsureFolder(string path)
        {
            path = path.Replace('\\', '/');
            if (AssetDatabase.IsValidFolder(path)) return path;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
            return path;
        }

        // ===================================================== material build

        void CreateMaterial()
        {
            string name = CleanName(m_AssetName);
            string baseFolder = OutputFolder();
            string texFolder = EnsureFolder(baseFolder + "/Textures");
            string matFolder = EnsureFolder(baseFolder + "/Materials");
            int maxSize = int.Parse(k_MaxSizes[m_MaxSizeIndex]);
            var report = new List<string>();

            try
            {
                // --- textures that are used as they are
                EditorUtility.DisplayProgressBar("Megascans importer", "Setting up textures…", 0.1f);
                Texture2D baseColor = Prepare(m_BaseColor, texFolder, true, false, maxSize);
                Texture2D normal = m_Normal != null ? Prepare(m_Normal, texFolder, false, true, maxSize, m_NormalIsDirectX) : null;
                Texture2D ao = m_AO != null ? Prepare(m_AO, texFolder, false, false, maxSize) : null;
                Texture2D height = m_UseHeight && m_Height != null ? Prepare(m_Height, texFolder, false, false, maxSize) : null;
                Texture2D packed = m_Packed != null ? Prepare(m_Packed, texFolder, false, false, maxSize) : null;

                // AO / height can also come from a packed texture: extract that channel.
                if (ao == null && packed != null)
                {
                    int ch = m_PackedLayout == PackedLayout.MRAO_MetalRoughAo ? 2 : 0;
                    ao = WriteGreyscale(packed, ch, texFolder + "/" + name + "_AO.png", maxSize);
                    report.Add("AO extracted from the packed texture");
                }
                if (m_UseHeight && height == null && packed != null && m_PackedLayout == PackedLayout.ORDp_AoRoughDisplacement)
                {
                    height = WriteGreyscale(packed, 2, texFolder + "/" + name + "_Height.png", maxSize);
                    report.Add("Height extracted from the packed texture");
                }

                // --- Metallic (R) + Smoothness (A): what Bridge's "masks" texture used to provide.
                EditorUtility.DisplayProgressBar("Megascans importer", "Packing metallic / smoothness…", 0.4f);
                Texture2D metalSmooth = BuildMetallicSmoothness(name, texFolder, maxSize, report);

                // --- Opacity goes into the alpha channel of the base colour.
                if (m_Opacity != null)
                {
                    EditorUtility.DisplayProgressBar("Megascans importer", "Adding opacity to base colour…", 0.7f);
                    baseColor = BuildBaseColorWithAlpha(baseColor, m_Opacity, texFolder + "/" + name + "_BaseColorAlpha.png", maxSize);
                    report.Add("Opacity packed into the Base Color alpha (alpha clipping on)");
                }

                // --- or the base colour's own alpha is the cutout
                else if (m_UseBaseAlpha)
                {
                    var imp = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(baseColor));
                    imp.alphaSource = TextureImporterAlphaSource.FromInput;
                    imp.alphaIsTransparency = true;          // no white or black fringe round the holes
                    imp.mipMapsPreserveCoverage = true;      // thin bars don't vanish in the distance
                    imp.alphaTestReferenceValue = 0.5f;
                    imp.SaveAndReimport();
                    report.Add("Base Color alpha used as cutout (alpha clipping on)");
                }

                // --- material
                EditorUtility.DisplayProgressBar("Megascans importer", "Creating material…", 0.9f);
                string matPath = matFolder + "/" + name + ".mat";
                bool urp = GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
                var shader = Shader.Find(urp ? "Universal Render Pipeline/Lit" : "Standard");
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(shader);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                else mat.shader = shader;

                SetupMaterial(mat, urp, baseColor, normal, metalSmooth, ao, height);
                EditorUtility.SetDirty(mat);
                AssetDatabase.SaveAssets();

                if (m_ApplyToSelection)
                {
                    int n = 0;
                    foreach (var go in Selection.gameObjects)
                        foreach (var r in go.GetComponentsInChildren<Renderer>())
                        {
                            Undo.RecordObject(r, "Apply Megascans material");
                            r.sharedMaterial = mat;
                            n++;
                        }
                    report.Add($"Applied to {n} selected renderer(s)");
                }

                m_Log = $"Created {matPath}\n• " + string.Join("\n• ", report.DefaultIfEmpty("Textures assigned"));
                EditorGUIUtility.PingObject(mat);
                Selection.activeObject = mat;
            }
            catch (Exception ex)
            {
                m_Log = "Something went wrong: " + ex.Message;
                Debug.LogException(ex);
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        void SetupMaterial(Material mat, bool urp, Texture2D baseColor, Texture2D normal, Texture2D metalSmooth, Texture2D ao, Texture2D height)
        {
            string baseProp = urp ? "_BaseMap" : "_MainTex";
            mat.SetTexture(baseProp, baseColor);
            mat.SetTextureScale(baseProp, m_Tiling);
            if (urp) { mat.SetTexture("_MainTex", baseColor); mat.SetColor("_BaseColor", Color.white); }
            else mat.SetColor("_Color", Color.white);

            mat.SetTexture("_BumpMap", normal);
            mat.SetFloat("_BumpScale", 1f);
            SetKeyword(mat, "_NORMALMAP", normal != null);

            mat.SetTexture("_MetallicGlossMap", metalSmooth);
            SetKeyword(mat, urp ? "_METALLICSPECGLOSSMAP" : "_METALLICGLOSSMAP", metalSmooth != null);
            if (metalSmooth != null)
            {
                mat.SetFloat("_Metallic", 1f);         // the map decides
                mat.SetFloat(urp ? "_Smoothness" : "_GlossMapScale", 1f);
                mat.SetFloat("_SmoothnessTextureChannel", 0f); // smoothness from the metallic map's alpha
            }

            mat.SetTexture("_OcclusionMap", ao);
            mat.SetFloat("_OcclusionStrength", 1f);
            SetKeyword(mat, "_OCCLUSIONMAP", ao != null);

            mat.SetTexture("_ParallaxMap", height);
            mat.SetFloat("_Parallax", m_HeightStrength);
            SetKeyword(mat, "_PARALLAXMAP", height != null);

            bool cutout = m_Opacity != null || m_UseBaseAlpha;
            float cutoff = m_Opacity != null ? 0.33f : 0.5f;   // an alpha-masked colour is sharp black/white
            if (urp)
            {
                mat.SetFloat("_AlphaClip", cutout ? 1f : 0f);
                mat.SetFloat("_Cutoff", cutoff);
                mat.SetFloat("_Cull", cutout && m_DoubleSidedCutout ? 0f : 2f);
                SetKeyword(mat, "_ALPHATEST_ON", cutout);
                mat.renderQueue = cutout ? (int)RenderQueue.AlphaTest : -1;
                mat.SetOverrideTag("RenderType", cutout ? "TransparentCutout" : "Opaque");
            }
            else
            {
                mat.SetFloat("_Mode", cutout ? 1f : 0f);
                mat.SetFloat("_Cutoff", cutoff);
                SetKeyword(mat, "_ALPHATEST_ON", cutout);
                mat.renderQueue = cutout ? (int)RenderQueue.AlphaTest : -1;
            }
        }

        static void SetKeyword(Material m, string k, bool on)
        {
            if (on) m.EnableKeyword(k); else m.DisableKeyword(k);
        }

        // ------------------------------------------------- texture preparation

        /// <summary>Copy the texture into the asset's Textures folder (if it lives elsewhere) and set import settings like the Bridge importer did.</summary>
        static Texture2D Prepare(Texture2D tex, string texFolder, bool sRGB, bool normalMap, int maxSize, bool flipGreen = false)
        {
            string path = AssetDatabase.GetAssetPath(tex);
            if (!path.Replace('\\', '/').StartsWith(texFolder + "/"))
            {
                string dest = AssetDatabase.GenerateUniqueAssetPath(texFolder + "/" + Path.GetFileName(path));
                if (!AssetDatabase.CopyAsset(path, dest)) throw new Exception("Could not copy " + path);
                path = dest;
            }
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            imp.sRGBTexture = sRGB;
            imp.maxTextureSize = maxSize;
            if (normalMap) imp.flipGreenChannel = flipGreen;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        Texture2D BuildMetallicSmoothness(string name, string texFolder, int maxSize, List<string> report)
        {
            // Sources: separate maps first, then the packed texture.
            Texture2D roughSrc = m_Roughness, glossSrc = m_Gloss, metalSrc = m_Metalness;
            int roughCh = 0, metalCh = 0;
            if (roughSrc == null && glossSrc == null && m_Packed != null) { roughSrc = m_Packed; roughCh = 1; }
            if (metalSrc == null && m_Packed != null)
            {
                if (m_PackedLayout == PackedLayout.ORM_AoRoughMetal) { metalSrc = m_Packed; metalCh = 2; }
                else if (m_PackedLayout == PackedLayout.MRAO_MetalRoughAo) { metalSrc = m_Packed; metalCh = 0; }
            }
            if (roughSrc == null && glossSrc == null && metalSrc == null) return null;

            Texture2D sizeRef = roughSrc ?? glossSrc ?? metalSrc;
            var refPixels = ReadPixels(sizeRef, out int w, out int h, maxSize);

            Color32[] rough = roughSrc != null ? (roughSrc == sizeRef ? refPixels : ReadPixelsResized(roughSrc, w, h)) : null;
            Color32[] gloss = rough == null && glossSrc != null ? (glossSrc == sizeRef ? refPixels : ReadPixelsResized(glossSrc, w, h)) : null;
            Color32[] metal = metalSrc != null ? (metalSrc == sizeRef ? refPixels : ReadPixelsResized(metalSrc, w, h)) : null;

            var outPx = new Color32[w * h];
            for (int i = 0; i < outPx.Length; i++)
            {
                byte m = metal != null ? Channel(metal[i], metalCh) : (byte)0;
                byte s = rough != null ? (byte)(255 - Channel(rough[i], roughCh)) : gloss != null ? gloss[i].r : (byte)128;
                outPx[i] = new Color32(m, m, m, s);
            }
            string path = texFolder + "/" + name + "_MetallicSmoothness.png";
            var result = WritePng(outPx, w, h, path, false, maxSize);
            report.Add("Metallic + Smoothness packed (R = metal, A = " + (rough != null ? "1 - roughness" : gloss != null ? "gloss" : "0.5") + ")" + (metal == null ? ", not metallic" : ""));
            return result;
        }

        static Texture2D BuildBaseColorWithAlpha(Texture2D baseColor, Texture2D opacity, string path, int maxSize)
        {
            var color = ReadPixels(baseColor, out int w, out int h, maxSize);
            var alpha = ReadPixelsResized(opacity, w, h);
            for (int i = 0; i < color.Length; i++) color[i].a = alpha[i].r;
            var tex = WritePng(color, w, h, path, true, maxSize);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.alphaIsTransparency = true;
            imp.mipMapsPreserveCoverage = true; // like Bridge: keeps leaves from disappearing in the distance
            imp.alphaTestReferenceValue = 0.33f;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Texture2D WriteGreyscale(Texture2D src, int channel, string path, int maxSize)
        {
            var px = ReadPixels(src, out int w, out int h, maxSize);
            for (int i = 0; i < px.Length; i++) { byte v = Channel(px[i], channel); px[i] = new Color32(v, v, v, 255); }
            return WritePng(px, w, h, path, false, maxSize);
        }

        /// <summary>True if the texture's alpha has real holes (not just an opaque or near-opaque alpha channel).</summary>
        static bool HasCutoutAlpha(Texture2D tex)
        {
            var imp = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) as TextureImporter;
            if (imp == null || !imp.DoesSourceTextureHaveAlpha()) return false;
            var px = ReadPixels(tex, out int w, out int h, 256);
            int holes = 0;
            for (int i = 0; i < px.Length; i++) if (px[i].a < 128) holes++;
            return holes > px.Length / 100;   // more than 1 % transparent
        }

        static byte Channel(Color32 c, int ch) => ch == 0 ? c.r : ch == 1 ? c.g : ch == 2 ? c.b : c.a;

        static Texture2D WritePng(Color32[] px, int w, int h, string path, bool sRGB, int maxSize)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            t.SetPixels32(px);
            t.Apply();
            File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.sRGBTexture = sRGB;
            imp.maxTextureSize = maxSize;
            imp.alphaSource = TextureImporterAlphaSource.FromInput;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        /// Read the original pixels of a texture asset (full source resolution, limited to maxSize).
        /// PNG/JPG files are decoded directly; other formats are read through a temporary readable import.
        /// </summary>
        static Color32[] ReadPixels(Texture2D asset, out int w, out int h, int maxSize)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            Texture2D tmp = null;
            try
            {
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
                {
                    tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    tmp.LoadImage(File.ReadAllBytes(path), false);
                }
                else
                {
                    var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                    bool readable = imp.isReadable; var comp = imp.textureCompression; int size = imp.maxTextureSize;
                    imp.isReadable = true; imp.textureCompression = TextureImporterCompression.Uncompressed; imp.maxTextureSize = 8192;
                    imp.SaveAndReimport();
                    var src = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    tmp = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, true);
                    tmp.SetPixels32(src.GetPixels32());
                    tmp.Apply();
                    imp.isReadable = readable; imp.textureCompression = comp; imp.maxTextureSize = size;
                    imp.SaveAndReimport();
                }

                w = tmp.width; h = tmp.height;
                if (Mathf.Max(w, h) > maxSize)
                {
                    float k = (float)maxSize / Mathf.Max(w, h);
                    int nw = Mathf.Max(1, Mathf.RoundToInt(w * k)), nh = Mathf.Max(1, Mathf.RoundToInt(h * k));
                    var scaled = Resample(tmp, nw, nh);
                    w = nw; h = nh;
                    return scaled;
                }
                return tmp.GetPixels32();
            }
            finally { if (tmp != null) Object.DestroyImmediate(tmp); }
        }

        static Color32[] ReadPixelsResized(Texture2D asset, int w, int h)
        {
            var px = ReadPixels(asset, out int sw, out int sh, 8192);
            if (sw == w && sh == h) return px;
            var t = new Texture2D(sw, sh, TextureFormat.RGBA32, false, true);
            t.SetPixels32(px); t.Apply();
            try { return Resample(t, w, h); }
            finally { Object.DestroyImmediate(t); }
        }

        static Color32[] Resample(Texture2D src, int w, int h)
        {
            var outPx = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    outPx[y * w + x] = src.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h);
            return outPx;
        }
    }
}
