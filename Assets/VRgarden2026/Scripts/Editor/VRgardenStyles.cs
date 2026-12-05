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
}
