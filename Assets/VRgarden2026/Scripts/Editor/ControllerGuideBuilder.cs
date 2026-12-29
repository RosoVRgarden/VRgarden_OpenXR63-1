using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Tools › Utils › Add Controller Guide.
/// Builds a sign on a stand that reminds students what each button of the XR controllers does
/// (prefab: Assets/VRgarden2026/Prefab/Controller Guide.prefab) and places it in the open scene,
/// a couple of metres in front of the XR Origin, facing it. The text is TextMeshPro: edit it on the prefab.
/// </summary>
public static class ControllerGuideBuilder
{
    const string k_Prefab = "Assets/VRgarden2026/Prefab/Controller Guide.prefab";
    const string k_Material = "Assets/VRgarden2026/Prefab/M_ControllerGuideStand.mat";

    // Label, left hand, right hand. Two-line rows are taller.
    static readonly string[][] k_Rows =
    {
        new[] { "Joystick <size=80%><color=#9FB3C8>(Vive: trackpad)</color></size>", "Continuous turn (75°/s)", "Move (2.5 m/s)" },
        new[] { "Trigger", "Use the object you're holding", "Use the object you're holding" },
        new[] { "Grip", "Grab · climb", "Grab · climb" },
        new[] { "X button", "Start / pause the sun animation", "–" },
        new[] { "Y button\n<size=80%><color=#9FB3C8>(Vive: trackpad click)</color></size>", "Jump · Exit", "–" },
        new[] { "B button\n<size=80%><color=#9FB3C8>(Vive: trackpad click)</color></size>", "–", "Exit" },
        new[] { "Index fingertip", "Poke (lift button)", "Poke (lift button)" },
        new[] { "In the water", "Grips + sweep the arms: swim · grips held still: dive · trigger: go up", "Same as left" },
        new[] { "In the boat", "Trigger: left oar forwards · grip: left oar backwards", "Trigger: right oar forwards · grip: right oar backwards" },
    };

    static readonly Color k_Back = new Color(0.12f, 0.14f, 0.18f);
    static readonly Color k_Header = new Color(0.20f, 0.38f, 0.62f);
    static readonly Color k_RowA = new Color(0.17f, 0.19f, 0.24f);
    static readonly Color k_RowB = new Color(0.14f, 0.16f, 0.20f);
    static readonly float[] k_ColWidth = { 290, 450, 450 };

    [MenuItem("Tools/Utils/Add Controller Guide", false, -999970)]
    static void AddToScene()
    {
        // TextMeshPro needs its Essential Resources (font) once per project: import them, then run the menu again.
        if (AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset") == null)
        {
            TMP_PackageResourceImporter.ImportResources(true, false, false);
            EditorUtility.DisplayDialog("Controller Guide", "TextMeshPro's Essential Resources are being imported (needed once for the text). When the import is done, choose Tools › Utils › Add Controller Guide again.", "OK");
            return;
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(k_Prefab) ?? Build();
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        Undo.RegisterCreatedObjectUndo(go, "Add Controller Guide");

        // Two metres in front of the XR Origin, a little to the right, turned towards it.
        var origin = Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(t => t.name.StartsWith("XR Origin"));
        Vector3 o = origin != null ? origin.position : Vector3.zero;
        Vector3 fwd = origin != null ? Vector3.ProjectOnPlane(origin.forward, Vector3.up).normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3 pos = o + fwd * 1.6f + right * 1.5f;
        if (Physics.Raycast(pos + Vector3.up * 3f, Vector3.down, out var hit, 10f)) pos.y = hit.point.y;
        go.transform.position = pos;
        var look = Vector3.ProjectOnPlane(pos - o, Vector3.up);
        go.transform.rotation = Quaternion.LookRotation(look.sqrMagnitude > 0.01f ? look : fwd, Vector3.up);
        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
    }

    /// <summary>Creates (or recreates) the prefab and returns it.</summary>
    public static GameObject Build()
    {
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
        var mat = AssetDatabase.LoadAssetAtPath<Material>(k_Material);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "M_ControllerGuideStand", color = new Color(0.18f, 0.19f, 0.21f) };
            mat.SetFloat("_Metallic", 0.6f);
            mat.SetFloat("_Smoothness", 0.45f);
            AssetDatabase.CreateAsset(mat, k_Material);
        }

        var root = new GameObject("Controller Guide");

        // Stand: a round base and a post.
        var baseDisc = Part(PrimitiveType.Cylinder, "Base", root.transform, new Vector3(0, 0.015f, 0.05f), new Vector3(0.45f, 0.015f, 0.45f), mat);
        Object.DestroyImmediate(baseDisc.GetComponent<Collider>());
        Part(PrimitiveType.Cylinder, "Post", root.transform, new Vector3(0, 0.55f, 0.05f), new Vector3(0.05f, 0.55f, 0.05f), mat);

        // The sign, tilted back a little so it is easy to read from standing height.
        var sign = new GameObject("Sign").transform;
        sign.SetParent(root.transform, false);
        sign.localPosition = new Vector3(0, 1.45f, 0);
        sign.localRotation = Quaternion.Euler(10f, 0, 0);
        Part(PrimitiveType.Cube, "Board", sign, Vector3.zero, new Vector3(1.34f, 0.80f, 0.03f), mat);

        // World-space canvas: 1 pixel = 1 mm.
        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasGo.transform.SetParent(sign, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvasGo.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 10;
        var crt = (RectTransform)canvasGo.transform;
        crt.sizeDelta = new Vector2(1300, 760);
        crt.localScale = Vector3.one * 0.001f;
        crt.localPosition = new Vector3(0, 0, -0.0165f);

        var panel = UI("Panel", crt, k_Back);
        Stretch((RectTransform)panel.transform);
        var v = panel.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(30, 30, 20, 24);
        v.childControlWidth = v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;

        var title = Text("Title", panel.transform, "XR controllers", font, 44, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        title.gameObject.AddComponent<LayoutElement>().preferredHeight = 72;

        Row(panel.transform, new[] { "", "Left hand (interaction)", "Right hand (locomotion)" }, font, k_Header, 52, true);
        for (int i = 0; i < k_Rows.Length; i++)
            Row(panel.transform, k_Rows[i], font, i % 2 == 0 ? k_RowA : k_RowB, k_Rows[i][1].Length > 40 || k_Rows[i][2].Length > 40 || k_Rows[i][0].Contains("\n") ? 76 : 50, false);

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, k_Prefab);
        Object.DestroyImmediate(root);
        return prefab;
    }

    static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    static GameObject UI(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = color;
        return go;
    }

    static void Stretch(RectTransform rt) { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; }

    static TextMeshProUGUI Text(string name, Transform parent, string text, TMP_FontAsset font, float size, FontStyles style, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = style;
        t.alignment = align;
        t.color = Color.white;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.raycastTarget = false;
        return t;
    }

    static void Row(Transform parent, string[] cells, TMP_FontAsset font, Color color, float height, bool header)
    {
        var row = UI(header ? "Header" : "Row " + StripTags(cells[0]), parent, color);
        row.GetComponent<Image>().raycastTarget = false;
        row.AddComponent<LayoutElement>().preferredHeight = height;
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.padding = new RectOffset(14, 14, 4, 4);
        h.spacing = 12;
        h.childControlWidth = h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        for (int c = 0; c < 3; c++)
        {
            var t = Text("Cell " + c, row.transform, cells[c], font, header ? 26 : 24, header || c == 0 ? FontStyles.Bold : FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            t.gameObject.AddComponent<LayoutElement>().preferredWidth = k_ColWidth[c];
        }
    }

    static string StripTags(string s) => System.Text.RegularExpressions.Regex.Replace(s, "<.*?>", "").Trim();
}
