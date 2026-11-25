using System;
using UnityEditor;
using UnityEngine;

namespace TexelDensity.Editor
{
    public enum TDCheckerMethod { Replace = 0, StoreAndReplace = 1 }
    public enum TDCheckerType { ColorGrid = 0, UVGrid = 1, Custom = 2 }
    public enum TDRescaleAnchor { Selection = 0, UVCenter = 1, UVLeftBottom = 2, UVLeftTop = 3, UVRightBottom = 4, UVRightTop = 5, Custom = 6 }
    public enum TDSelectMode { FacesByTD = 0, IslandsByTD = 1, IslandsByUVSpace = 2 }
    public enum TDSelectType { EqualTo = 0, LessThan = 1, GreaterThan = 2 }
    public enum TDBakeMode { TexelByFace = 0, TexelByIsland = 1, UVIslands = 2, UVSpace = 3, UVDistortion = 4 }
    public enum TDIslandMode { ByIsland = 0, ByOverlap = 1 }
    public enum TDScreenAnchor { LeftTop = 0, LeftBottom = 1, RightTop = 2, RightBottom = 3 }

    /// <summary>All tool settings. Persisted per user in EditorPrefs (like the add-on's preferences.json).</summary>
    [Serializable]
    public class TDSettings
    {
        const string PrefsKey = "TexelDensityChecker.Settings.v1";

        public static readonly int[] TextureSizes = { 64, 128, 256, 512, 1024, 2048, 4096, 0 };
        public static readonly string[] TextureSizeLabels = { "64px", "128px", "256px", "512px", "1024px", "2048px", "4096px", "Custom" };

        // General
        public TDUnits units = TDUnits.PxPerCm;
        public int textureSize = 512;          // 0 = custom
        public int customWidth = 1024;
        public int customHeight = 1024;
        public int uvChannel = 0;
        public bool includeChildren = true;

        // Checker
        public TDCheckerMethod checkerMethod = TDCheckerMethod.StoreAndReplace;
        public TDCheckerType checkerType = TDCheckerType.ColorGrid;
        public string customCheckerGuid = "";
        public float checkerUVScale = 1f;

        // Face selection
        public bool selectedFacesOnly = true;

        // Set
        public float densitySet = 1.28f;
        public TDSetMethod setMethod = TDSetMethod.Each;
        public TDRescaleAnchor rescaleAnchor = TDRescaleAnchor.Selection;
        public Vector2 customAnchor = new Vector2(0.5f, 0.5f);

        // Select
        public TDSelectMode selectMode = TDSelectMode.FacesByTD;
        public TDSelectType selectType = TDSelectType.EqualTo;
        public float selectValue = 1f;
        public float selectThreshold = 0.1f;

        // Bake / visualise
        public TDBakeMode bakeMode = TDBakeMode.TexelByFace;
        public bool autoMinMax = true;
        public float minTD = 0.64f;
        public float maxTD = 10.24f;
        public TDIslandMode islandMode = TDIslandMode.ByIsland;
        public float minSpace = 0.1f;
        public float maxSpace = 25f;
        public float distortionRange = 50f;
        public bool showGradient = true;
        public bool shadeOverlay = true;

        // Preferences
        public TDScreenAnchor gradientAnchor = TDScreenAnchor.LeftBottom;
        public int gradientOffsetX = 60;
        public int gradientOffsetY = 30;
        public bool automaticRecalc = false;
        public bool debug = false;

        // ------------------------------------------------------------------

        static TDSettings s_Instance;

        public static TDSettings Instance
        {
            get
            {
                if (s_Instance == null) Load();
                return s_Instance;
            }
        }

        public static void Load()
        {
            s_Instance = new TDSettings();
            string json = EditorPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json))
            {
                try { JsonUtility.FromJsonOverwrite(json, s_Instance); }
                catch (Exception e) { Debug.LogWarning("[Texel Density] Could not read settings, using defaults: " + e.Message); }
            }
            s_Instance.Sanitize();
        }

        public void Save()
        {
            Sanitize();
            EditorPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));
        }

        public static void ResetToDefaults()
        {
            s_Instance = new TDSettings();
            s_Instance.Save();
        }

        void Sanitize()
        {
            customWidth = Mathf.Max(1, customWidth);
            customHeight = Mathf.Max(1, customHeight);
            uvChannel = Mathf.Clamp(uvChannel, 0, 7);
            checkerUVScale = Mathf.Max(0.01f, checkerUVScale);
            densitySet = Mathf.Max(0.001f, densitySet);
            selectValue = Mathf.Max(0.00001f, selectValue);
            selectThreshold = Mathf.Max(0.00001f, selectThreshold);
            minTD = Mathf.Max(0.01f, minTD);
            maxTD = Mathf.Max(0.01f, maxTD);
            minSpace = Mathf.Max(0.00001f, minSpace);
            maxSpace = Mathf.Max(0.00001f, maxSpace);
            distortionRange = Mathf.Max(1f, distortionRange);
            gradientOffsetX = Mathf.Max(0, gradientOffsetX);
            gradientOffsetY = Mathf.Max(0, gradientOffsetY);
            if (Array.IndexOf(TextureSizes, textureSize) < 0) textureSize = 512;
        }

        public void GetTextureResolution(out int width, out int height)
        {
            if (textureSize > 0) { width = height = textureSize; return; }
            width = Mathf.Max(1, customWidth);
            height = Mathf.Max(1, customHeight);
        }

        public string UnitLabel => TDCore.UnitLabels[(int)units];

        public Texture2D CustomChecker
        {
            get
            {
                if (string.IsNullOrEmpty(customCheckerGuid)) return null;
                string path = AssetDatabase.GUIDToAssetPath(customCheckerGuid);
                return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            set
            {
                customCheckerGuid = value == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value));
            }
        }

        /// <summary>Fixed UV pivot for Set TD, or null for "Selection".</summary>
        public Vector2? AnchorPivot
        {
            get
            {
                switch (rescaleAnchor)
                {
                    case TDRescaleAnchor.UVCenter: return new Vector2(0.5f, 0.5f);
                    case TDRescaleAnchor.UVLeftBottom: return new Vector2(0f, 0f);
                    case TDRescaleAnchor.UVLeftTop: return new Vector2(0f, 1f);
                    case TDRescaleAnchor.UVRightBottom: return new Vector2(1f, 0f);
                    case TDRescaleAnchor.UVRightTop: return new Vector2(1f, 1f);
                    case TDRescaleAnchor.Custom: return customAnchor;
                    default: return null;
                }
            }
        }
    }

    /// <summary>Last results of "Calculate TD" (not persisted, like the add-on's read-only fields).</summary>
    public static class TDResults
    {
        public static string Density = "0";
        public static string UVSpace = "0";
        public static double DensityValue;
        public static double UVSpaceValue;
    }
}
