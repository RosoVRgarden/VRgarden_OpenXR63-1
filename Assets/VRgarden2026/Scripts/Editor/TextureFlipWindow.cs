using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Flips textures, or all the textures of materials, horizontally (X), vertically (Y) or both (XY).
/// Select materials, textures or objects in the scene; the window previews the result before you apply it.
/// Normal maps get the matching channel inverted, so the bumps stay correct.
/// Save as copy (default): new files / a new material next to the originals. Otherwise: the material uses
/// flipped copies of its textures (Undo works), and selected texture files are overwritten (no Undo).
/// </summary>
public class TextureFlipWindow : EditorWindow
{
    const string k_PrefCopy = "VRgarden.TextureFlip.SaveCopy";
    static readonly string[] k_Modes = { "Flip X  ↔", "Flip Y  ↕", "Flip XY", "Rotate 90°" };

    int m_Mode;
    bool m_SaveCopy = true;
    string m_Report = "";
    Vector2 m_Scroll;

    bool FlipX => m_Mode == 0 || m_Mode == 2;
    bool FlipY => m_Mode == 1 || m_Mode == 2;
    bool Rotate => m_Mode == 3;
    string Suffix => m_Mode == 0 ? "_flipX" : m_Mode == 1 ? "_flipY" : m_Mode == 2 ? "_flipXY" : "_rot90";
    string ModeName => m_Mode == 0 ? "Flip X" : m_Mode == 1 ? "Flip Y" : m_Mode == 2 ? "Flip XY" : "Rotate 90°";

    [MenuItem("Tools/Material/Texture & Material Flip", false, -999993)]
    static void Open()
    {
        var w = GetWindow<TextureFlipWindow>("Flip");
        w.minSize = new Vector2(360, 320);
    }

    void OnEnable() => m_SaveCopy = EditorPrefs.GetBool(k_PrefCopy, true);
    void OnSelectionChange() => Repaint();

    // ------------------------------------------------------------------ selection

    static Material[] SelectedMaterials()
    {
        var mats = new List<Material>(Selection.GetFiltered<Material>(SelectionMode.Assets));
        foreach (var go in Selection.gameObjects.Where(g => !EditorUtility.IsPersistent(g)))
            foreach (var r in go.GetComponentsInChildren<Renderer>())
                mats.AddRange(r.sharedMaterials.Where(m => m != null));
        return mats.Distinct().ToArray();
    }

    static Texture2D[] SelectedTextures() =>
        Selection.GetFiltered<Texture2D>(SelectionMode.Assets)
            .Where(t => AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) is TextureImporter).ToArray();

    /// <summary>Every texture slot of the material that holds an imported texture (the same texture can be in several slots).</summary>
    static IEnumerable<(string prop, Texture2D tex)> MaterialSlots(Material m) =>
        m.GetTexturePropertyNames()
            .Select(p => (p, m.GetTexture(p) as Texture2D))
            .Where(x => x.Item2 != null && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(x.Item2)) is TextureImporter);

    /// <summary>One entry per texture (for the preview and the count), named after its main slot.</summary>
    static IEnumerable<(string prop, Texture2D tex)> MaterialTextures(Material m) =>
        MaterialSlots(m).GroupBy(x => x.tex).Select(g => g.OrderBy(x => x.prop == "_MainTex" ? 1 : 0).First());

    // ------------------------------------------------------------------ GUI

    void OnGUI()
    {
        VRgardenStyles.Banner("Texture & Material Flip", "Select materials, textures or objects in the scene; the preview shows the result.");

        var mats = SelectedMaterials();
        var texs = SelectedTextures();
        if (mats.Length == 0 && texs.Length == 0)
        {
            EditorGUILayout.HelpBox("Select materials, textures, or objects in the scene.", MessageType.Info);
            return;
        }

        VRgardenStyles.BeginSection("Mode");
        m_Mode = GUILayout.Toolbar(m_Mode, k_Modes, GUILayout.Height(24));

        EditorGUI.BeginChangeCheck();
        m_SaveCopy = EditorGUILayout.ToggleLeft(new GUIContent("Save as a copy",
            "On: new textures and a new material ('" + Suffix + "') next to the originals; objects selected in the scene get the new material.\n" +
            "Off: the material uses flipped copies of its textures (Undo works); selected texture files are overwritten (no Undo)."), m_SaveCopy);
        if (EditorGUI.EndChangeCheck()) EditorPrefs.SetBool(k_PrefCopy, m_SaveCopy);
        VRgardenStyles.EndSection();

        // Preview
        VRgardenStyles.BeginSection("Preview", null, GUILayout.ExpandHeight(true));
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(110);
            GUILayout.Label("Before", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(72));
            GUILayout.Space(16);
            GUILayout.Label("After", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(72));
        }
        foreach (var m in mats)
        {
            EditorGUILayout.Space(4);
            GUILayout.Label(m.name, EditorStyles.boldLabel);
            var list = MaterialTextures(m).ToArray();
            if (list.Length == 0) EditorGUILayout.LabelField("   No textures to flip.", EditorStyles.miniLabel);
            foreach (var (prop, tex) in list) PreviewRow(Nice(prop), tex);
        }
        if (texs.Length > 0)
        {
            EditorGUILayout.Space(4);
            GUILayout.Label("Textures", EditorStyles.boldLabel);
            foreach (var t in texs) PreviewRow(t.name, t);
        }
        EditorGUILayout.EndScrollView();
        VRgardenStyles.EndSection();

        // Confirm
        int count = mats.Sum(m => MaterialTextures(m).Count()) + texs.Length;
        if (GUILayout.Button(new GUIContent($"Apply {ModeName} to {Plural(count, "texture")}", Rotate ? "Rotates clockwise. Width and height swap, so with different Tiling X and Y the material may look stretched: swap the two Tiling values." : null), GUILayout.Height(28)))
        {
            if (!m_SaveCopy && texs.Length > 0 && !EditorUtility.DisplayDialog("Overwrite textures?",
                    $"{Plural(texs.Length, "selected texture file")} will be replaced by the flipped image. This cannot be undone.", "Overwrite", "Cancel"))
                GUIUtility.ExitGUI();
            m_Report = Apply(mats, texs);
            GUIUtility.ExitGUI();
        }

        if (!string.IsNullOrEmpty(m_Report))
            EditorGUILayout.LabelField(m_Report, EditorStyles.wordWrappedMiniLabel);
    }

    void PreviewRow(string label, Texture2D tex)
    {
        bool normal = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) is TextureImporter ti && ti.textureType == TextureImporterType.NormalMap;
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(new GUIContent(label, tex.name + (normal ? "\nNormal map: " + (Rotate ? "the red and green channels are swapped and adjusted to match the rotation." : "the " + (FlipX && FlipY ? "red and green channels are" : FlipX ? "red channel is" : "green channel is") + " also inverted.") : "")),
                EditorStyles.miniLabel, GUILayout.Width(106));
            Rect before = GUILayoutUtility.GetRect(72, 72, GUILayout.Width(72), GUILayout.Height(72));
            GUI.DrawTexture(before, tex, ScaleMode.StretchToFill);
            GUILayout.Label("→", GUILayout.Width(16), GUILayout.Height(72));
            Rect after = GUILayoutUtility.GetRect(72, 72, GUILayout.Width(72), GUILayout.Height(72));
            if (Rotate)
            {
                var saved = GUI.matrix;
                GUIUtility.RotateAroundPivot(90f, after.center);   // clockwise on screen
                GUI.DrawTexture(after, tex, ScaleMode.StretchToFill);
                GUI.matrix = saved;
            }
            else GUI.DrawTextureWithTexCoords(after, tex, new Rect(FlipX ? 1f : 0f, FlipY ? 1f : 0f, FlipX ? -1f : 1f, FlipY ? -1f : 1f));
        }
    }

    static string Nice(string prop) => ObjectNames.NicifyVariableName(prop.TrimStart('_'));
    static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    // ------------------------------------------------------------------ apply

    string Apply(Material[] mats, Texture2D[] texs)
    {
        var notes = new List<string>();
        var made = new List<Object>();
        var flipped = new Dictionary<string, string>();   // original texture path -> flipped copy path
        int textures = 0;

        // Materials: every texture gets a flipped copy; the material (or a copy of it) uses them.
        var sceneRenderers = Selection.gameObjects.Where(g => !EditorUtility.IsPersistent(g))
            .SelectMany(g => g.GetComponentsInChildren<Renderer>()).ToArray();
        foreach (var m in mats)
        {
            string matPath = AssetDatabase.GetAssetPath(m);
            bool editable = matPath.EndsWith(".mat");
            Material target = m;
            if (m_SaveCopy || !editable)
            {
                if (!editable && !m_SaveCopy) notes.Add($"{m.name} is inside a model file: saved as a new material instead.");
                string folder = editable ? Path.GetDirectoryName(matPath) : "Assets/Materials";
                if (!AssetDatabase.IsValidFolder(folder)) folder = "Assets";
                target = new Material(m);
                AssetDatabase.CreateAsset(target, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{m.name}{Suffix}.mat".Replace('\\', '/')));
                // Objects selected in the scene use the new material.
                foreach (var r in sceneRenderers)
                {
                    var list = r.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < list.Length; i++) if (list[i] == m) { list[i] = target; changed = true; }
                    if (changed) { Undo.RecordObject(r, "Flip material"); r.sharedMaterials = list; }
                }
            }
            else Undo.RecordObject(m, "Flip material");

            foreach (var (prop, tex) in MaterialSlots(m).ToArray())
            {
                string src = AssetDatabase.GetAssetPath(tex);
                try
                {
                    if (!flipped.TryGetValue(src, out string dst))
                    {
                        dst = FlipFile(src, FlipX, FlipY, Rotate, true, Suffix, notes);
                        flipped[src] = dst;
                        textures++;
                    }
                    target.SetTexture(prop, AssetDatabase.LoadAssetAtPath<Texture2D>(dst));
                }
                catch (System.Exception e) { notes.Add($"{Path.GetFileName(src)}: {e.Message}"); }
            }
            EditorUtility.SetDirty(target);
            made.Add(target);
        }

        // Textures selected on their own.
        foreach (var tex in texs)
        {
            string src = AssetDatabase.GetAssetPath(tex);
            if (flipped.ContainsKey(src)) continue;
            try
            {
                string dst = FlipFile(src, FlipX, FlipY, Rotate, m_SaveCopy, Suffix, notes);
                made.Add(AssetDatabase.LoadAssetAtPath<Texture2D>(dst));
                textures++;
            }
            catch (System.Exception e) { notes.Add($"{Path.GetFileName(src)}: {e.Message}"); }
        }

        AssetDatabase.SaveAssets();
        var sel = made.Where(o => o != null).ToArray();
        if (sel.Length > 0) { Selection.objects = sel; EditorGUIUtility.PingObject(sel[0]); }
        string text = $"{ModeName}: {Plural(textures, "texture")}" +
                      (mats.Length > 0 ? $", {Plural(mats.Length, "material")} {(m_SaveCopy ? "copied" : "updated")}" : "") + ".";
        if (notes.Count > 0) text += "\n" + string.Join("\n", notes.Distinct());
        return text;
    }

    // ------------------------------------------------------------------ file flipping

    /// <summary>Flips one texture file. Returns the path of the written file.</summary>
    static string FlipFile(string path, bool flipX, bool flipY, bool rotate, bool copy, string suffix, List<string> notes)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        bool isNormal = importer.textureType == TextureImporterType.NormalMap;

        Color[] px = ReadPixels(path, importer, ext, out int w, out int h, out bool hdr);
        var outPx = new Color[px.Length];
        int ow = w, oh = h;
        if (rotate)
        {
            // 90° clockwise: width and height swap. Output (x, y) comes from source (w-1-y, x).
            ow = h; oh = w;
            for (int y = 0; y < oh; y++)
                for (int x = 0; x < ow; x++)
                    outPx[y * ow + x] = px[x * w + (w - 1 - y)];
            // A rotated normal map: its slopes rotate too (new X = old Y, new Y = -old X).
            if (isNormal)
                for (int i = 0; i < outPx.Length; i++)
                {
                    var c = outPx[i];
                    float r = c.r;
                    c.r = c.g;
                    c.g = 1f - r;
                    outPx[i] = c;
                }
        }
        else
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    outPx[y * w + x] = px[(flipY ? h - 1 - y : y) * w + (flipX ? w - 1 - x : x)];

        // A mirrored normal map needs the matching slope inverted (red for X, green for Y).
        if (isNormal && !rotate)
            for (int i = 0; i < outPx.Length; i++)
            {
                var c = outPx[i];
                if (flipX) c.r = 1f - c.r;
                if (flipY) c.g = 1f - c.g;
                outPx[i] = c;
            }

        bool canWriteSame = ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".tga" || ext == ".exr";
        string outExt = canWriteSame ? ext : ".png";
        if (!canWriteSame && !copy) notes.Add($"{Path.GetFileName(path)}: {ext} can't be written, saved as a PNG copy instead.");
        string outPath = copy || !canWriteSame
            ? AssetDatabase.GenerateUniqueAssetPath($"{Path.GetDirectoryName(path)}/{Path.GetFileNameWithoutExtension(path)}{suffix}{outExt}".Replace('\\', '/'))
            : path;

        var t = new Texture2D(ow, oh, hdr ? TextureFormat.RGBAFloat : TextureFormat.RGBA32, false, true);
        t.SetPixels(outPx);
        t.Apply();
        byte[] bytes = outExt == ".png" ? t.EncodeToPNG()
            : outExt == ".tga" ? t.EncodeToTGA()
            : outExt == ".exr" ? t.EncodeToEXR(Texture2D.EXRFlags.CompressZIP)
            : t.EncodeToJPG(95);
        Object.DestroyImmediate(t);
        File.WriteAllBytes(outPath, bytes);

        AssetDatabase.ImportAsset(outPath);
        if (outPath != path) CopyImportSettings(importer, (TextureImporter)AssetImporter.GetAtPath(outPath));
        else AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        return outPath;
    }

    static void CopyImportSettings(TextureImporter src, TextureImporter dst)
    {
        var settings = new TextureImporterSettings();
        src.ReadTextureSettings(settings);
        dst.SetTextureSettings(settings);
        dst.maxTextureSize = src.maxTextureSize;
        dst.textureCompression = src.textureCompression;
        dst.crunchedCompression = src.crunchedCompression;
        dst.compressionQuality = src.compressionQuality;
        foreach (var platform in new[] { "Standalone", "Android", "iPhone", "WebGL" })
        {
            var ps = src.GetPlatformTextureSettings(platform);
            if (ps.overridden) dst.SetPlatformTextureSettings(ps);
        }
        dst.SaveAndReimport();
    }

    /// <summary>Reads the full-resolution pixels of a texture file, as stored in the file.</summary>
    static Color[] ReadPixels(string path, TextureImporter importer, string ext, out int w, out int h, out bool hdr)
    {
        hdr = ext == ".exr" || ext == ".hdr";

        if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            t.LoadImage(File.ReadAllBytes(path));
            w = t.width;
            h = t.height;
            var px = t.GetPixels();
            Object.DestroyImmediate(t);
            return px;
        }

        // Other formats (TGA, PSD, TIF, EXR...): temporary uncompressed, readable import, then restore.
        var saved = new TextureImporterSettings();
        importer.ReadTextureSettings(saved);
        int savedMax = importer.maxTextureSize;
        var savedComp = importer.textureCompression;
        try
        {
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.isReadable = true;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 16384;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            w = tex.width;
            h = tex.height;
            return tex.GetPixels();
        }
        finally
        {
            importer.SetTextureSettings(saved);
            importer.maxTextureSize = savedMax;
            importer.textureCompression = savedComp;
            importer.SaveAndReimport();
        }
    }
}
