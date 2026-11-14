using UnityEditor;
using UnityEngine;

/// <summary>
/// Adds the tags VRgarden needs (water, boat, surface, pad, door) when the project opens,
/// so an update package works even though tags live in the project settings.
/// </summary>
[InitializeOnLoad]
static class VRgardenProjectSetup
{
    static readonly string[] k_Tags = { "water", "boat", "surface", "pad", "door" };

    static VRgardenProjectSetup() => EditorApplication.delayCall += AddTags;

    static void AddTags()
    {
        var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (assets == null || assets.Length == 0) return;
        var so = new SerializedObject(assets[0]);
        var tags = so.FindProperty("tags");
        bool changed = false;
        foreach (var tag in k_Tags)
        {
            bool found = false;
            for (int i = 0; i < tags.arraySize; i++)
                if (tags.GetArrayElementAtIndex(i).stringValue == tag) { found = true; break; }
            if (found) continue;
            tags.InsertArrayElementAtIndex(tags.arraySize);
            tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
            changed = true;
            Debug.Log("[VRgarden] Added tag '" + tag + "'.");
        }
        if (changed) so.ApplyModifiedProperties();
    }
}
