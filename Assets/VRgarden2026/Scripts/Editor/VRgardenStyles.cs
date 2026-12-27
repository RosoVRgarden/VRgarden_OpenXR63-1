using UnityEditor;
using UnityEngine;

/// <summary>Shared look of the VRgarden tool windows: the title and the line under it.</summary>
public static class VRgardenStyles
{
    static GUIStyle s_Title, s_Subtitle;

    /// <summary>Window title: 15 pt bold, 2 px in from the left so it lines up with the fields below.</summary>
    public static GUIStyle Title
    {
        get
        {
            if (s_Title == null)
            {
                var m = EditorStyles.boldLabel.margin;
                s_Title = new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, margin = new RectOffset(m.left + 2, m.right, m.top, 0) };
            }
            return s_Title;
        }
    }

    /// <summary>The short line right under the title.</summary>
    public static GUIStyle Subtitle
    {
        get
        {
            if (s_Subtitle == null)
            {
                var m = EditorStyles.wordWrappedLabel.margin;
                s_Subtitle = new GUIStyle(EditorStyles.wordWrappedLabel) { margin = new RectOffset(m.left, m.right, 0, m.bottom) };
            }
            return s_Subtitle;
        }
    }

    // ------------------------------------------------------------------ frames (title banner and sections)

    static GUIStyle s_LightFrame;
    static Texture2D s_LightFrameTex;
    static GUIStyle s_Frame, s_Banner, s_BannerText, s_SectionTitle, s_BannerNote, s_FoldTitle;
    static Texture2D s_FrameTex, s_BannerTex;
    static bool s_ProSkin;

    static void MakeFrames()
    {
        if (s_FrameTex != null && s_LightFrameTex != null && s_ProSkin == EditorGUIUtility.isProSkin && s_LightFrame != null) return;
        s_ProSkin = EditorGUIUtility.isProSkin;
        // A 3 × 3 texture: 1 px border, filled centre (stretched by the style).
        var fill = s_ProSkin ? new Color(0.255f, 0.255f, 0.255f) : new Color(0.83f, 0.83f, 0.83f);
        var edge = s_ProSkin ? new Color(0.13f, 0.13f, 0.13f) : new Color(0.6f, 0.6f, 0.6f);
        if (s_FrameTex != null) Object.DestroyImmediate(s_FrameTex);
        s_FrameTex = new Texture2D(3, 3) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
        for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++) s_FrameTex.SetPixel(x, y, x == 1 && y == 1 ? fill : edge);
        s_FrameTex.Apply();

        s_Frame = new GUIStyle { border = new RectOffset(1, 1, 1, 1), padding = new RectOffset(8, 8, 6, 8), margin = new RectOffset(4, 4, 2, 4) };
        s_Frame.normal.background = s_FrameTex;
        // Light grey frame: sets a group of sections apart (e.g. the zone settings under the actions).
        var lightFill = s_ProSkin ? new Color(0.33f, 0.33f, 0.33f) : new Color(0.91f, 0.91f, 0.91f);
        if (s_LightFrameTex != null) Object.DestroyImmediate(s_LightFrameTex);
        s_LightFrameTex = new Texture2D(3, 3) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
        for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++) s_LightFrameTex.SetPixel(x, y, x == 1 && y == 1 ? lightFill : edge);
        s_LightFrameTex.Apply();
        s_LightFrame = new GUIStyle(s_Frame);
        s_LightFrame.normal.background = s_LightFrameTex;
        s_Banner = new GUIStyle(s_Frame) { padding = new RectOffset(4, 4, 4, 4) };
        // Title box: black with a thin grey edge and white text (the same in the light and dark editor themes).
        if (s_BannerTex != null) Object.DestroyImmediate(s_BannerTex);
        s_BannerTex = new Texture2D(3, 3) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
        for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++)
            s_BannerTex.SetPixel(x, y, x == 1 && y == 1 ? new Color(0.06f, 0.06f, 0.06f) : new Color(0.32f, 0.32f, 0.32f));
        s_BannerTex.Apply();
        s_BannerText = new GUIStyle(EditorStyles.label) { fontSize = 17, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, fixedHeight = 36,
                                                          margin = new RectOffset(0, 0, 0, 0), border = new RectOffset(1, 1, 1, 1) };
        s_BannerText.normal.background = s_BannerTex;
        s_BannerText.normal.textColor = new Color(0.95f, 0.95f, 0.95f);
        s_BannerNote = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { fontSize = 11, alignment = TextAnchor.MiddleCenter, margin = new RectOffset(4, 4, 4, 0) };   // the line under every tool title: 11 pt
        s_SectionTitle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13, fontStyle = FontStyle.BoldAndItalic, margin = new RectOffset(0, 0, 0, 2) };
        s_FoldTitle = new GUIStyle(EditorStyles.foldout) { fontSize = 13, fontStyle = FontStyle.BoldAndItalic };
#if UNITY_6000_7_OR_NEWER
        // Unity 6.7 draws "Bold and Italic" as italic only: use the bold editor font, in italic.
        s_SectionTitle.font = s_FoldTitle.font = EditorStyles.boldFont;
        s_SectionTitle.fontStyle = s_FoldTitle.fontStyle = FontStyle.Italic;
#endif
    }

    /// <summary>The tool's name in a framed banner at the top of the window, with an optional line under it.</summary>
    public static void Banner(string title, string note = null)
    {
        MakeFrames();
        using (new EditorGUILayout.VerticalScope(s_Banner))
        {
            GUILayout.Label(title, s_BannerText);
            if (!string.IsNullOrEmpty(note)) { GUILayout.Label(note, s_BannerNote); GUILayout.Space(4); }   // a small empty line after the text
        }
        GUILayout.Space(4);
    }

    /// <summary>Banner() with a larger line under the title (noteSize in points, e.g. 12).</summary>
    public static void Banner(string title, int noteSize, string note)
    {
        MakeFrames();
        using (new EditorGUILayout.VerticalScope(s_Banner))
        {
            GUILayout.Label(title, s_BannerText);
            if (!string.IsNullOrEmpty(note)) { GUILayout.Label(note, new GUIStyle(s_BannerNote) { fontSize = noteSize, margin = new RectOffset(4, 4, 2, 0) }); GUILayout.Space(4); }   // 2 px closer to the title
        }
        GUILayout.Space(4);
    }

    /// <summary>A framed area with a bold italic heading: using (VRgardenStyles.Section("Import Folder")) { … }</summary>
    public static GUI.Scope Section(string title, string tooltip = null, params GUILayoutOption[] options) => new SectionScope(new GUIContent(title, tooltip), options);

    /// <summary>Same as Section(), without a using block: BeginSection(...) … EndSection().</summary>
    public static void BeginSection(string title, string tooltip = null, params GUILayoutOption[] options)
    {
        MakeFrames();
        EditorGUILayout.BeginVertical(s_Frame, options);
        GUILayout.Label(new GUIContent(title, tooltip), s_SectionTitle);
        GUILayout.Space(6);   // space under the heading
    }

    /// <summary>Same as BeginSection(), on a light grey background, to contrast with the sections above. Close with EndSection().</summary>
    public static void BeginLightSection(string title, string tooltip = null, params GUILayoutOption[] options)
    {
        MakeFrames();
        EditorGUILayout.BeginVertical(s_LightFrame, options);
        GUILayout.Label(new GUIContent(title, tooltip), s_SectionTitle);
        GUILayout.Space(6);
    }

    /// <summary>A framed area whose heading folds it open/closed (remembered for the session). Always call EndSection() after.</summary>
    public static bool BeginFoldSection(string key, string title, string tooltip = null)
    {
        MakeFrames();
        EditorGUILayout.BeginVertical(s_Frame);
        bool open = SessionState.GetBool(key, true);
        bool now = EditorGUILayout.Foldout(open, new GUIContent(title, tooltip), true, s_FoldTitle);
        if (now != open) SessionState.SetBool(key, now);
        if (now) GUILayout.Space(6);
        return now;
    }

    public static void EndSection()
    {
        EditorGUILayout.EndVertical();
        GUILayout.Space(2);
    }

    class SectionScope : GUI.Scope
    {
        public SectionScope(GUIContent title, GUILayoutOption[] options)
        {
            MakeFrames();
            EditorGUILayout.BeginVertical(s_Frame, options);
            GUILayout.Label(title, s_SectionTitle);
            GUILayout.Space(6);   // space under the heading
        }
        protected override void CloseScope()
        {
            EditorGUILayout.EndVertical();
            GUILayout.Space(2);
        }
    }
}
