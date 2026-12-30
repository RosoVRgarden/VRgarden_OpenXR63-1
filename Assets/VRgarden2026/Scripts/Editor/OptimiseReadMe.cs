using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools › Optimise › Read Me: a short guide to the Optimise tools, shown like the project's Readme
/// (asset "Optimise Read Me" next to the Scripts folder, created the first time). Its links open the tools.
/// </summary>
public static class OptimiseReadMe
{
    const string k_IconGuid = "727a75301c3d24613a3ebcec4a24c2c8";   // the VRgarden icon of the main Readme

    // The guide's first text, used only when the guide is created. After that, edit it in the Inspector (it is not overwritten).
    static readonly string[][] k_Sections =
    {
        // heading, text, link text, link (menu: opens a tool)
        new[] { "Optimise your scene", "Use these tools when the scene is slow or crashes in the headset. Measure first, fix, then measure again.", "", "" },
        new[] { "", "", "VRgarden Wiki", "https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/Optimisation" },
        new[] { "Measure", "", "CPU Budget Estimator", "menu:Tools/Performance/CPU Budget Estimator" },
        new[] { "", "", "GPU Memory Budget Estimator", "menu:Tools/Performance/GPU Memory Budget Estimator" },
        new[] { "FBX Analyser", "Finds the heaviest models: triangles, LODs and batches.", "Open FBX Analyser", "menu:Tools/Optimise/FBX Analyser" },
        new[] { "Collider Cleanup", "Removes or replaces the Mesh Colliders of big models. They slow down physics and loading.", "Open Collider Cleanup", "menu:Tools/Optimise/Collider Cleanup" },
        new[] { "Instancing Check", "Finds objects such as plants that use GPU Instancing but are marked Batching Static, and fixes them.", "Open Instancing Check", "menu:Tools/Optimise/Instancing Check" },
        new[] { "GPU Resident Drawer Helper", "Lets the graphics card draw many copies of the same objects at once, to free the processor. Back up first, then measure again.", "Open GPU Resident Drawer Helper", "menu:Tools/Performance/GPU Resident Drawer Helper" },
        new[] { "Lightmap Model Check", "Checks models before baking: lightmap UVs, scale and materials.", "Open Lightmap Model Check", "menu:Tools/Optimise/Lightmap Model Check" },
        new[] { "Global Illumination Cleaner", "Sets models to receive lightmaps or light probes, and cleans up light probes.", "Open Global Illumination Cleaner", "menu:Tools/Optimise/Global Illumination Cleaner" },
        new[] { "Texel Density Checker", "Shows whether textures are too big or too small for the size of the objects.", "Open Texel Density Checker", "menu:Tools/Optimise/Texel Density Checker" },
        new[] { "Lightmap Troubleshooting", "", "VRgarden Wiki", "https://github.com/RosoVRgarden/VRgarden-tutorials/wiki/Troubleshooting" },
    };

    [MenuItem("Tools/Optimise/Read Me", false, -999991)]
    static void Show()
    {
        // Next to the Scripts folder: <VRgarden folder>/Optimise Read Me.asset
        string self = AssetDatabase.GUIDToAssetPath(AssetDatabase.FindAssets("OptimiseReadMe t:MonoScript")[0]);
        string root = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(self))).Replace('\\', '/');
        string path = root + "/Optimise Read Me.asset";
        var readme = AssetDatabase.LoadAssetAtPath<Readme>(path);
        if (readme == null)   // only the first time: later changes made in the Inspector are kept
        {
            readme = ScriptableObject.CreateInstance<Readme>();
            AssetDatabase.CreateAsset(readme, path);
            Fill(readme);
        }
        Selection.activeObject = readme;
        EditorGUIUtility.PingObject(readme);
    }

    /// <summary>Writes the guide's first text.</summary>
    static void Fill(Readme readme)
    {
        readme.icon = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(k_IconGuid));
        readme.title = "Optimise";
        readme.loadedLayout = true;
        readme.sections = new Readme.Section[k_Sections.Length];
        for (int i = 0; i < k_Sections.Length; i++)
            readme.sections[i] = new Readme.Section { heading = k_Sections[i][0], text = k_Sections[i][1], linkText = k_Sections[i][2], url = k_Sections[i][3] };
        EditorUtility.SetDirty(readme);
        AssetDatabase.SaveAssetIfDirty(readme);
    }
}
