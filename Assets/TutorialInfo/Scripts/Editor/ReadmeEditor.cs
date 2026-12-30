using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Reflection;

[CustomEditor(typeof(Readme))]
[InitializeOnLoad]
public class ReadmeEditor : Editor
{
    static string s_ShowedReadmeSessionStateName = "ReadmeEditor.showedReadme";
    
    const float k_Space = 16f;

    static ReadmeEditor()
    {
        EditorApplication.delayCall += SelectReadmeAutomatically;
    }

    static void SelectReadmeAutomatically()
    {
        if (!SessionState.GetBool(s_ShowedReadmeSessionStateName, false))
        {
            OpenMainSceneIfEmpty();
            var readme = SelectReadme();
            SessionState.SetBool(s_ShowedReadmeSessionStateName, true);

            if (readme && !readme.loadedLayout)
            {
                LoadLayout();
                readme.loadedLayout = true;
            }
        }
    }

    // On a fresh copy of the project (e.g. downloaded from GitHub) Unity starts with an empty
    // Untitled scene, because the last opened scene is remembered in the Library folder.
    // In that case open the main scene (the first scene in Build Settings).
    static void OpenMainSceneIfEmpty()
    {
        var active = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
        if (!string.IsNullOrEmpty(active.path) || active.isDirty || EditorApplication.isPlayingOrWillChangePlaymode) return;
        foreach (var scene in EditorBuildSettings.scenes)
        {
            if (scene.enabled && File.Exists(scene.path))
            {
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scene.path);
                return;
            }
        }
    }

    static void LoadLayout()
    {
        var assembly = typeof(EditorApplication).Assembly;
        var windowLayoutType = assembly.GetType("UnityEditor.WindowLayout", true);
        var method = windowLayoutType.GetMethod("LoadWindowLayout", BindingFlags.Public | BindingFlags.Static);
        method.Invoke(null, new object[] { Path.Combine(Application.dataPath, "TutorialInfo/Layout.wlt"), false });
    }

    static Readme SelectReadme()
    {
        var ids = AssetDatabase.FindAssets("Readme t:Readme");
        // Other guides (e.g. Optimise Read Me) are Readme assets too: the project's own is Assets/Readme.asset.
        if (ids.Length > 1) ids = ids.Where(id => AssetDatabase.GUIDToAssetPath(id) == "Assets/Readme.asset").DefaultIfEmpty(ids[0]).Take(1).ToArray();
        if (ids.Length == 1)
        {
            var readmeObject = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(ids[0]));

            Selection.objects = new UnityEngine.Object[] { readmeObject };

            return (Readme)readmeObject;
        }
        else
        {
            Debug.Log("Couldn't find a readme");
            return null;
        }
    }

    protected override void OnHeaderGUI()
    {
        var readme = (Readme)target;
        Init();

        var iconWidth = Mathf.Min(EditorGUIUtility.currentViewWidth / 3f - 20f, 128f);

        GUILayout.BeginHorizontal("In BigTitle");
        {
            if (readme.icon != null)
            {
                GUILayout.Space(k_Space);
                // As tall as the picture itself (not a square), so the title is centred on it.
                float iconHeight = readme.icon.width > 0 ? iconWidth * readme.icon.height / readme.icon.width : iconWidth;
                GUILayout.Label(readme.icon, GUILayout.Width(iconWidth), GUILayout.Height(iconHeight));
            }
            GUILayout.Space(k_Space);
            GUILayout.BeginVertical();
            {

                GUILayout.FlexibleSpace();
                GUILayout.Label(readme.title, TitleStyle);
                GUILayout.FlexibleSpace();
            }
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
        }
        GUILayout.EndHorizontal();
    }

    public override void OnInspectorGUI()
    {
        var readme = (Readme)target;
        Init();

        if (m_Editing)
        {
            DrawEditMode();
            return;
        }

        for (int i = 0; i < readme.sections.Length; i++)
        {
            var section = readme.sections[i];
            if (!string.IsNullOrEmpty(section.heading))
            {
                GUILayout.Label(section.heading, HeadingStyle);
            }

            if (!string.IsNullOrEmpty(section.text))
            {
                GUILayout.Label(section.text, BodyStyle);
            }

            if (!string.IsNullOrEmpty(section.linkText))
            {
                if (LinkLabel(new GUIContent(section.linkText)))
                {
                    OpenLink(section.url);
                }
            }

            // Links listed under the same heading (next section has a link but no heading) stay together.
            if (!ContinuesHeading(readme, i + 1))
                GUILayout.Space(k_Space);
        }

        if (GUILayout.Button("Edit", ButtonStyle))
            m_Editing = true;
    }

    static bool ContinuesHeading(Readme readme, int index)
    {
        if (index >= readme.sections.Length) return false;
        var next = readme.sections[index];
        return string.IsNullOrEmpty(next.heading) && string.IsNullOrEmpty(next.text) && !string.IsNullOrEmpty(next.linkText);
    }

    bool m_Editing;

    // Edit the Readme with normal fields, so the file is always written correctly.
    void DrawEditMode()
    {
        serializedObject.Update();
        EditorGUILayout.PropertyField(serializedObject.FindProperty("title"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("icon"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("sections"), true);
        serializedObject.ApplyModifiedProperties();

        GUILayout.Space(k_Space);
        if (GUILayout.Button("Done", ButtonStyle))
        {
            m_Editing = false;
            AssetDatabase.SaveAssetIfDirty(target);
        }
    }

    bool m_Initialized;

    GUIStyle LinkStyle
    {
        get { return m_LinkStyle; }
    }

    [SerializeField]
    GUIStyle m_LinkStyle;

    GUIStyle TitleStyle
    {
        get { return m_TitleStyle; }
    }

    [SerializeField]
    GUIStyle m_TitleStyle;

    GUIStyle HeadingStyle
    {
        get { return m_HeadingStyle; }
    }

    [SerializeField]
    GUIStyle m_HeadingStyle;

    GUIStyle BodyStyle
    {
        get { return m_BodyStyle; }
    }

    [SerializeField]
    GUIStyle m_BodyStyle;

    GUIStyle ButtonStyle
    {
        get { return m_ButtonStyle; }
    }

    [SerializeField]
    GUIStyle m_ButtonStyle;

    void Init()
    {
        if (m_Initialized)
            return;
        m_BodyStyle = new GUIStyle(EditorStyles.label);
        m_BodyStyle.wordWrap = true;
        m_BodyStyle.fontSize = 14;
        m_BodyStyle.richText = true;

        m_TitleStyle = new GUIStyle(m_BodyStyle);
        m_TitleStyle.fontSize = 22;

        m_HeadingStyle = new GUIStyle(m_BodyStyle);
        m_HeadingStyle.fontStyle = FontStyle.Bold;
        m_HeadingStyle.fontSize = 16;

        m_LinkStyle = new GUIStyle(m_BodyStyle);
        m_LinkStyle.wordWrap = false;

        // Match selection color which works nicely for both light and dark skins
        m_LinkStyle.normal.textColor = new Color(0x00 / 255f, 0x78 / 255f, 0xDA / 255f, 1f);
        m_LinkStyle.stretchWidth = false;

        m_ButtonStyle = new GUIStyle(EditorStyles.miniButton);
        m_ButtonStyle.fontStyle = FontStyle.Bold;

        m_Initialized = true;
    }

    // A link to a scene (a path ending in .unity) opens that scene; anything else opens in the browser.
    static void OpenLink(string url)
    {
        if (!string.IsNullOrEmpty(url) && url.StartsWith("menu:"))   // opens a tool, e.g. menu:Tools/Optimise/FBX Analyser
        {
            EditorApplication.ExecuteMenuItem(url.Substring(5));
            return;
        }
        if (!string.IsNullOrEmpty(url) && url.EndsWith(".unity"))
        {
            if (UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(url);
            return;
        }
        Application.OpenURL(url);
    }

    bool LinkLabel(GUIContent label, params GUILayoutOption[] options)
    {
        var position = GUILayoutUtility.GetRect(label, LinkStyle, options);

        Handles.BeginGUI();
        Handles.color = LinkStyle.normal.textColor;
        Handles.DrawLine(new Vector3(position.xMin, position.yMax), new Vector3(position.xMax, position.yMax));
        Handles.color = Color.white;
        Handles.EndGUI();

        EditorGUIUtility.AddCursorRect(position, MouseCursor.Link);

        return GUI.Button(position, label, LinkStyle);
    }
}
