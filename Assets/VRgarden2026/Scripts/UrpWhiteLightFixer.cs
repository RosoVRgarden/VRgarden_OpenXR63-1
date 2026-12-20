#if UNITY_EDITOR
// URP White Light Fixer
// Put this file in Assets/Editor/ and open it from the menu: Tools > URP White Light Fixer.
// It lists the documented causes of white blobs/glow that appear only from certain camera
// angles in URP, shows the current state of each relevant setting in the open scene, and
// gives one-click buttons to select the object, apply the fix, or open the source page.
// Every change goes through Undo (Ctrl+Z).

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class UrpWhiteLightFixer : EditorWindow
{
    const string UrlNaN = "https://issuetracker-mig.prd.it.unity3d.com/issues/bloom-in-the-scene-creates-blinking-light-artifacts-in-game-view-no-matter-the-state-of-play-mode";
    const string UrlPointLight = "https://issuetracker.unity3d.com/issues/white-lighting-artifact-when-a-point-light-with-a-small-emission-range-and-hard-shadows-touches-an-object-while-a-directional-light-with-soft-shadows-and-another-point-light-are-present";
    const string UrlShadowTriangles = "https://issuetracker.unity3d.com/issues/urp-light-artifact-in-show";
    const string UrlForwardBloom = "https://issuetracker-mig.prd.it.unity3d.com/issues/gameobject-shaders-emit-an-intense-bloom-when-forward-or-forward-plus-is-set-in-rendering-path";
    const string UrlCulling = "https://issuetracker.unity3d.com/issues/light-is-culled-incorrectly-when-deferred-plus-and-forward-plus-rendering-paths-are-used";
    const string UrlReddit = "https://www.reddit.com/r/Unity3D/comments/1hn9v3n/why_is_white_light_being_emitted_from_certain/";

    const int MaxRows = 25;

    Vector2 scroll;
    Light[] lights = new Light[0];
    Camera[] cameras = new Camera[0];
    Volume[] volumes = new Volume[0];
    GUIStyle titleStyle;
    GUIStyle wrapStyle;

    [MenuItem("Tools/Utils/URP White Light Fixer", false, -999990)]
    static void Open()
    {
        UrpWhiteLightFixer w = GetWindow<UrpWhiteLightFixer>("White Light Fixer");
        w.minSize = new Vector2(440f, 520f);
        w.Rescan();
    }

    void OnEnable() { Rescan(); }
    void OnHierarchyChange() { Rescan(); Repaint(); }
    void OnInspectorUpdate() { Repaint(); }

    static T[] FindAll<T>() where T : Object
    {
#if UNITY_2023_1_OR_NEWER
        return Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#else
        return Object.FindObjectsOfType<T>();
#endif
    }

    void Rescan()
    {
        lights = FindAll<Light>();
        cameras = FindAll<Camera>();
        volumes = FindAll<Volume>();
    }

    // ---------- small UI helpers ----------

    void EnsureStyles()
    {
        if (titleStyle == null)
        {
            titleStyle = new GUIStyle(EditorStyles.boldLabel);
            titleStyle.fontSize = 13;
            titleStyle.wordWrap = true;
        }
        if (wrapStyle == null)
        {
            wrapStyle = new GUIStyle(EditorStyles.label);
            wrapStyle.wordWrap = true;
        }
    }

    void BeginSection(string title, string body, string url)
    {
        GUILayout.Space(6f);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label(title, titleStyle);
        GUILayout.FlexibleSpace();
        if (!string.IsNullOrEmpty(url) && GUILayout.Button("Open source", GUILayout.Width(95f)))
            Application.OpenURL(url);
        EditorGUILayout.EndHorizontal();
        GUILayout.Label(body, wrapStyle);
        GUILayout.Space(3f);
    }

    void EndSection() { EditorGUILayout.EndVertical(); }

    static void SelectObject(Object o)
    {
        if (o == null) return;
        Selection.activeObject = o;
        EditorGUIUtility.PingObject(o);
    }

    static bool SmallButton(string label, float width)
    {
        return GUILayout.Button(label, EditorStyles.miniButton, GUILayout.Width(width));
    }

    static UniversalRenderPipelineAsset UrpAsset()
    {
        return GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
    }

    // ---------- window ----------

    void OnGUI()
    {
        EnsureStyles();
        UniversalRenderPipelineAsset urp = UrpAsset();

        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        GUILayout.Label("Unity " + Application.unityVersion + "   |   " + (urp != null ? "URP asset: " + urp.name : "No URP asset active"), EditorStyles.miniLabel);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Rescan scene", EditorStyles.toolbarButton)) Rescan();
        if (GUILayout.Button("Reddit thread", EditorStyles.toolbarButton)) Application.OpenURL(UrlReddit);
        EditorGUILayout.EndHorizontal();

        if (urp == null)
            EditorGUILayout.HelpBox("The active render pipeline is not URP. The asset-level checks below will be skipped.", MessageType.Warning);

        scroll = EditorGUILayout.BeginScrollView(scroll);

        DrawQuickTest();
        DrawStopNaN();
        DrawBloom();
        DrawPointLightBug();
        DrawShadowTriangles(urp);
        DrawRenderingPath(urp);
        DrawNearClip();

        GUILayout.Space(8f);
        EditorGUILayout.EndScrollView();
    }

    // 0 ---------------------------------------------------------------
    void DrawQuickTest()
    {
        BeginSection("Start here: is post-processing involved?",
            "Toggle post-processing in the Scene view and look from the angle where the white light shows. " +
            "If it disappears, bloom is amplifying something: go to steps 1 and 2. " +
            "If it stays, the cause is in lights or shadows: go to steps 3 to 6.", null);

        SceneView sv = SceneView.lastActiveSceneView;
        if (sv == null)
        {
            GUILayout.Label("No Scene view is open.", EditorStyles.miniLabel);
        }
        else
        {
            bool on = sv.sceneViewState.showImageEffects;
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("Scene view post-processing: " + (on ? "ON" : "OFF"));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(on ? "Turn off" : "Turn on", GUILayout.Width(95f)))
            {
                sv.sceneViewState.showImageEffects = !on;
                sv.Repaint();
            }
            EditorGUILayout.EndHorizontal();
        }
        EndSection();
    }

    // 1 ---------------------------------------------------------------
    void DrawStopNaN()
    {
        BeginSection("1. Invalid (NaN) pixels blown up by bloom",
            "A shader that outputs invalid pixel values makes bloom explode into white blobs. " +
            "Enable Stop NaNs on each camera. This setting belongs to Game cameras, so compare the result in the Game view.",
            UrlNaN);

        if (cameras.Length == 0) GUILayout.Label("No cameras in the open scene.", EditorStyles.miniLabel);
        int shown = 0;
        foreach (Camera cam in cameras)
        {
            if (cam == null) continue;
            if (shown++ >= MaxRows) break;
            UniversalAdditionalCameraData data = cam.GetComponent<UniversalAdditionalCameraData>();
            bool stop = data != null && data.stopNaN;
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(cam.name + "  -  Stop NaNs " + (stop ? "ON" : "OFF"));
            GUILayout.FlexibleSpace();
            if (SmallButton("Select", 55f)) SelectObject(cam.gameObject);
            if (SmallButton(stop ? "Disable" : "Enable", 60f))
            {
                if (data == null) data = cam.GetUniversalAdditionalCameraData();
                Undo.RecordObject(data, "Toggle Stop NaNs");
                data.stopNaN = !stop;
                EditorUtility.SetDirty(data);
            }
            EditorGUILayout.EndHorizontal();
        }
        EndSection();
    }

    // 2 ---------------------------------------------------------------
    void DrawBloom()
    {
        BeginSection("2. Bloom itself",
            "Disable Bloom to confirm it is what turns a small bright spot into a large white glow. " +
            "If it is, keep Bloom but raise its Threshold, lower its Intensity, or lower its Clamp value.",
            UrlNaN);

        int found = 0;
        foreach (Volume vol in volumes)
        {
            if (vol == null) continue;
            VolumeProfile profile = vol.sharedProfile;
            if (profile == null) continue;
            Bloom bloom;
            if (!profile.TryGet<Bloom>(out bloom) || bloom == null) continue;
            if (found++ >= MaxRows) break;

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(vol.name + "  -  Bloom " + (bloom.active ? "ON" : "OFF") +
                "  (intensity " + bloom.intensity.value.ToString("0.##") +
                ", threshold " + bloom.threshold.value.ToString("0.##") + ")");
            GUILayout.FlexibleSpace();
            if (SmallButton("Select", 55f)) SelectObject(vol.gameObject);
            if (SmallButton(bloom.active ? "Disable" : "Enable", 60f))
            {
                Undo.RecordObject(bloom, "Toggle Bloom");
                bloom.active = !bloom.active;
                EditorUtility.SetDirty(bloom);
                EditorUtility.SetDirty(profile);
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();
        }
        if (found == 0) GUILayout.Label("No Volume with a Bloom override found in the open scene.", EditorStyles.miniLabel);
        EndSection();
    }

    // 3 ---------------------------------------------------------------
    static bool VersionMayHavePointLightBug()
    {
        // Reported in 6000.0 to 6000.3; fixed in 6000.3.7f1 and 6000.4.0b6.
        string[] parts = Application.unityVersion.Split('.');
        int major, minor;
        if (parts.Length < 3 || !int.TryParse(parts[0], out major) || !int.TryParse(parts[1], out minor)) return false;
        if (major != 6000) return false;
        if (minor < 3) return true;
        if (minor > 3) return false;
        int patch = 0;
        foreach (char c in parts[2])
        {
            if (!char.IsDigit(c)) break;
            patch = patch * 10 + (c - '0');
        }
        return patch < 7;
    }

    void DrawPointLightBug()
    {
        BeginSection("3. Unity 6 bug: small-range point or spot light with Hard Shadows",
            "A white artifact appears at specific angles when a small-range point or spot light with Hard Shadows touches an object " +
            "while a directional light with Soft Shadows and another point light are nearby. " +
            "Fixed in Unity 6000.3.7f1 and 6000.4.0b6. Workaround: give the light a larger range.",
            UrlPointLight);

        EditorGUILayout.HelpBox(VersionMayHavePointLightBug()
            ? "This Unity version (" + Application.unityVersion + ") is in the range where the bug was reported."
            : "This Unity version (" + Application.unityVersion + ") is outside the range where the bug was reported, so this step is less likely.",
            VersionMayHavePointLightBug() ? MessageType.Warning : MessageType.Info);

        int softDirectional = 0;
        foreach (Light l in lights)
            if (l != null && l.type == LightType.Directional && l.shadows == LightShadows.Soft) softDirectional++;
        GUILayout.Label("Directional lights with Soft Shadows: " + softDirectional, EditorStyles.miniLabel);

        int found = 0;
        foreach (Light l in lights)
        {
            if (l == null) continue;
            if (l.type != LightType.Point && l.type != LightType.Spot) continue;
            if (l.shadows != LightShadows.Hard) continue;
            if (found++ >= MaxRows) break;

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(l.name + "  -  " + l.type + ", range " + l.range.ToString("0.##"));
            GUILayout.FlexibleSpace();
            if (SmallButton("Select", 55f)) SelectObject(l.gameObject);
            if (SmallButton("Range x2", 70f))
            {
                Undo.RecordObject(l, "Increase Light Range");
                l.range = l.range * 2f;
                EditorUtility.SetDirty(l);
            }
            if (SmallButton("Soft shadows", 90f))
            {
                Undo.RecordObject(l, "Set Soft Shadows");
                l.shadows = LightShadows.Soft;
                EditorUtility.SetDirty(l);
            }
            EditorGUILayout.EndHorizontal();
        }
        if (found == 0) GUILayout.Label("No point or spot lights with Hard Shadows in the open scene.", EditorStyles.miniLabel);
        EndSection();
    }

    // 4 ---------------------------------------------------------------
    void DrawShadowTriangles(UniversalRenderPipelineAsset urp)
    {
        BeginSection("4. Very large triangles in the shadow map",
            "Light artifacts from a certain camera angle can come from very large triangles drawn into the shadow map " +
            "(for example one huge ground or wall polygon). The real fix is to split that geometry. " +
            "Workarounds: enable Conservative Enclosing Sphere in the URP asset and raise the light's shadow Near Plane.",
            UrlShadowTriangles);

        if (urp != null)
        {
            SerializedObject so = new SerializedObject(urp);
            SerializedProperty prop = so.FindProperty("m_ConservativeEnclosingSphere");
            EditorGUILayout.BeginHorizontal();
            if (prop == null)
            {
                GUILayout.Label("Conservative Enclosing Sphere: not available in this URP version");
                GUILayout.FlexibleSpace();
            }
            else
            {
                GUILayout.Label("Conservative Enclosing Sphere: " + (prop.boolValue ? "ON" : "OFF"));
                GUILayout.FlexibleSpace();
                if (SmallButton(prop.boolValue ? "Disable" : "Enable", 60f))
                {
                    prop.boolValue = !prop.boolValue;
                    so.ApplyModifiedProperties();
                }
            }
            if (SmallButton("Select asset", 85f)) SelectObject(urp);
            EditorGUILayout.EndHorizontal();
        }

        int found = 0;
        foreach (Light l in lights)
        {
            if (l == null || l.shadows == LightShadows.None) continue;
            if (l.shadowNearPlane > 0.2f) continue;
            if (found++ >= MaxRows) break;

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(l.name + "  -  shadow Near Plane " + l.shadowNearPlane.ToString("0.##"));
            GUILayout.FlexibleSpace();
            if (SmallButton("Select", 55f)) SelectObject(l.gameObject);
            if (SmallButton("Set 0.5", 60f))
            {
                Undo.RecordObject(l, "Raise Shadow Near Plane");
                l.shadowNearPlane = 0.5f;
                EditorUtility.SetDirty(l);
            }
            EditorGUILayout.EndHorizontal();
        }
        if (found == 0) GUILayout.Label("No shadow-casting lights with a Near Plane of 0.2 or lower.", EditorStyles.miniLabel);
        EndSection();
    }

    // 5 ---------------------------------------------------------------
    void DrawRenderingPath(UniversalRenderPipelineAsset urp)
    {
        BeginSection("5. Rendering path (Forward or Forward+)",
            "An intense white bloom from a shader was reported with the Forward and Forward+ rendering paths and not with Deferred. " +
            "As a test, select the renderer asset below and switch its Rendering Path to Deferred.",
            UrlForwardBloom);

        if (urp == null)
        {
            GUILayout.Label("No URP asset active.", EditorStyles.miniLabel);
            EndSection();
            return;
        }

        SerializedObject so = new SerializedObject(urp);
        SerializedProperty list = so.FindProperty("m_RendererDataList");
        int found = 0;
        if (list != null && list.isArray)
        {
            for (int i = 0; i < list.arraySize; i++)
            {
                Object rendererData = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (rendererData == null) continue;
                found++;
                string mode = "unknown";
                SerializedObject rso = new SerializedObject(rendererData);
                SerializedProperty m = rso.FindProperty("m_RenderingMode");
                if (m != null && m.propertyType == SerializedPropertyType.Enum &&
                    m.enumValueIndex >= 0 && m.enumValueIndex < m.enumDisplayNames.Length)
                    mode = m.enumDisplayNames[m.enumValueIndex];

                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(rendererData.name + "  -  Rendering Path: " + mode);
                GUILayout.FlexibleSpace();
                if (SmallButton("Select asset", 85f)) SelectObject(rendererData);
                EditorGUILayout.EndHorizontal();
            }
        }
        if (found == 0) GUILayout.Label("Could not read the renderer list from the URP asset.", EditorStyles.miniLabel);
        EndSection();
    }

    // 6 ---------------------------------------------------------------
    void DrawNearClip()
    {
        BeginSection("6. Light culling with a very small camera near clip (Forward+ or Deferred+)",
            "With Forward+ or Deferred+, lights can be culled incorrectly at certain camera angles. " +
            "A commenter on the bug reports it happens when the camera near clip plane is at its lowest value, so try raising it.",
            UrlCulling);

        int shown = 0;
        foreach (Camera cam in cameras)
        {
            if (cam == null) continue;
            if (shown++ >= MaxRows) break;
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(cam.name + "  -  near clip " + cam.nearClipPlane.ToString("0.###"));
            GUILayout.FlexibleSpace();
            if (SmallButton("Select", 55f)) SelectObject(cam.gameObject);
            if (cam.nearClipPlane < 0.1f && SmallButton("Set 0.1", 60f))
            {
                Undo.RecordObject(cam, "Raise Near Clip");
                cam.nearClipPlane = 0.1f;
                EditorUtility.SetDirty(cam);
            }
            EditorGUILayout.EndHorizontal();
        }
        if (shown == 0) GUILayout.Label("No cameras in the open scene.", EditorStyles.miniLabel);
        EndSection();
    }
}
#endif
