// Import settings for the files of a GoDNA export copied into Assets/, read from its .gdna manifest.
// Textures: sRGB / normal map / size from the manifest, green channel flipped on DirectX normal maps.
// FBX: no materials (the builder makes them), up to 8 bone influences, animation only for the ARKit poses.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace GoDNA.UnityImport.Editor
{
    internal static class GdnaLookup
    {
        static readonly Dictionary<string, (DateTime stamp, GdnaManifest manifest)> Cache =
            new Dictionary<string, (DateTime, GdnaManifest)>();

        /// The manifest of the export folder an asset is in (the folder itself or up to two levels up), and the
        /// asset's path relative to that folder ("textures/T_Head_N_VT.png"), as the manifest writes it.
        public static GdnaManifest For(string assetPath, out string rel)
        {
            rel = null;
            string dir = Parent(assetPath);
            for (int i = 0; i < 3 && !string.IsNullOrEmpty(dir); i++, dir = Parent(dir))
            {
                if (!Directory.Exists(dir)) continue;
                var found = Directory.GetFiles(dir, "*.gdna");
                if (found.Length == 0) continue;
                rel = assetPath.Substring(dir.Length + 1);
                return Load(found[0].Replace('\\', '/'));
            }
            return null;
        }

        static string Parent(string path) => Path.GetDirectoryName(path)?.Replace('\\', '/');

        static GdnaManifest Load(string path)
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            if (Cache.TryGetValue(path, out var c) && c.stamp == stamp) return c.manifest;
            try
            {
                var m = GdnaManifest.Load(path);
                Cache[path] = (stamp, m);
                return m;
            }
            catch (Exception e)
            {
                Debug.LogError($"[GoDNA] Could not read {path}: {e.Message}");
                return null;
            }
        }
    }

    internal class GdnaAssetPostprocessor : AssetPostprocessor
    {
        // MetaHuman faces use up to 8 influences per vertex (Unity's default is 4).
        const int MaxBonesPerVertex = 8;

        void OnPreprocessTexture()
        {
            var m = GdnaLookup.For(assetPath, out var rel);
            if (m == null || !m.Textures.TryGetValue(rel, out var e)) return;
            var ti = (TextureImporter)assetImporter;
            if (e.IsNormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
            }
            else
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = e.Srgb ?? true;
            }
            ti.mipmapEnabled = true;
            ti.maxTextureSize = Mathf.Clamp(Mathf.NextPowerOfTwo(Math.Max(e.MaxDimension, 32)), 32, 8192);
        }

        void OnPostprocessTexture(Texture2D tex)
        {
            var m = GdnaLookup.For(assetPath, out var rel);
            if (m == null || !m.Textures.TryGetValue(rel, out var e) || !e.NeedsGreenFlip) return;
            // Unreal normal maps are DirectX (green down); Unity's are OpenGL (green up).
            for (int mip = 0; mip < tex.mipmapCount; mip++)
            {
                var px = tex.GetPixels(mip);
                for (int i = 0; i < px.Length; i++) px[i].g = 1f - px[i].g;
                tex.SetPixels(px, mip);
            }
        }

        void OnPreprocessModel()
        {
            var m = GdnaLookup.For(assetPath, out var rel);
            if (m == null) return;
            var mi = (ModelImporter)assetImporter;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;  // materials come from the manifest
            mi.importCameras = false;
            mi.importLights = false;
            mi.importVisibility = false;
            mi.useFileScale = true;           // Unreal writes centimetres; the file scale brings them to metres
            mi.isReadable = true;             // the builder copies meshes (and will bake blend shapes)
            mi.importBlendShapes = true;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.optimizeGameObjects = false;

            if (m.IsGroomFile(rel))
            {
                mi.animationType = ModelImporterAnimationType.None;
                mi.importAnimation = false;
                return;
            }
            bool arkit = m.IsArkitFile(rel);
            mi.animationType = ModelImporterAnimationType.Generic;
            mi.avatarSetup = ModelImporterAvatarSetup.NoAvatar;  // the builder makes one Humanoid avatar for the whole character
            mi.importAnimation = arkit;
            mi.skinWeights = ModelImporterSkinWeights.Custom;
            mi.maxBonesPerVertex = MaxBonesPerVertex;
            mi.minBoneWeight = 0.001f;
            if (arkit)
            {
                mi.animationCompression = ModelImporterAnimationCompression.Off;  // one key per pose: keep them exact
                mi.resampleCurves = false;
            }
        }
    }
}
