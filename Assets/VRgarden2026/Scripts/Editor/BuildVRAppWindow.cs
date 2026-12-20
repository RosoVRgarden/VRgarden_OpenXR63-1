using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

/// <summary>
/// Builds the project as a Windows VR app (Quest with Link / Air Link, or a PC headset), as a Development build
/// (connects to the Profiler, to measure performance) or a Final build. Checks the settings a PC VR build needs
/// first (Direct3D11, OpenXR, Single Pass Instanced, x64...) and fixes them with one click.
/// </summary>
public class BuildVRAppWindow : EditorWindow
{
    enum Level { Good, Warn, Bad }

    class Check
    {
        public Level level;
        public string label, value, tip;
        public Action fix;            // null: nothing to fix (or fixed by the build itself)
        public Action select;         // opens the place where the setting is
    }

    const string k_PrefFolder = "VRgarden.BuildVRApp.Folder";
    const string k_PrefFinal = "VRgarden.BuildVRApp.Final";
    static readonly NamedBuildTarget k_Standalone = NamedBuildTarget.Standalone;
    const BuildTarget k_Target = BuildTarget.StandaloneWindows64;

    bool m_Final;
    bool m_IL2CPP;
    string m_Folder;
    string m_AppName, m_AutoName, m_Version;
    List<Check> m_Checks = new List<Check>();
    Vector2 m_Scroll;
    GUIStyle m_Dot, m_LegendText, m_Field, m_Help;
    string m_Message;

    static bool OnMac => Application.platform == RuntimePlatform.OSXEditor;

    [MenuItem("Tools/Utils/Build VR App", false, -999992)]
    static void Open()
    {
        var w = GetWindow<BuildVRAppWindow>("Build VR App");
        w.minSize = new Vector2(440, 560);
    }

    void OnEnable()
    {
        m_Final = EditorPrefs.GetBool(k_PrefFinal, false);
        // Default: the Desktop (Mac or Windows). Change… remembers another folder.
        m_Folder = EditorPrefs.GetString(k_PrefFolder, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        m_AppName = m_AutoName = SceneName();
        m_Version = PlayerSettings.bundleVersion;
        Analyse();
    }

    void OnFocus()
    {
        // The app name follows the scene, unless you typed your own.
        if (m_AppName == m_AutoName) m_AppName = m_AutoName = SceneName();
        Analyse();
        Repaint();
    }

    /// <summary>The name of the scene the app opens with (first scene in Build Profiles), else the open scene.</summary>
    static string SceneName()
    {
        var first = EditorBuildSettings.scenes.FirstOrDefault(s => s.enabled && File.Exists(s.path));
        string path = first != null ? first.path : UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
        string n = string.IsNullOrEmpty(path) ? PlayerSettings.productName : Path.GetFileNameWithoutExtension(path);
        return n.TrimStart('_');   // "_VRgarden2026" → "VRgarden2026"
    }

    // ------------------------------------------------------------------ checks

    void Analyse()
    {
        m_Checks = new List<Check>();

        bool support = BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, k_Target);
        Add(support ? Level.Good : Level.Bad, "Windows Build Support", support ? "installed" : "missing: add it in Unity Hub (Installs › ⚙ › Add modules)",
            "The Unity module that makes Windows apps.", null, null);

        var apis = PlayerSettings.GetGraphicsAPIs(k_Target);
        bool d3d11 = !PlayerSettings.GetUseDefaultGraphicsAPIs(k_Target) && apis.Length == 1 && apis[0] == GraphicsDeviceType.Direct3D11;
        Add(d3d11 ? Level.Good : Level.Bad, "Graphics API", d3d11 ? "Direct3D11" : "not only Direct3D11 (" + (PlayerSettings.GetUseDefaultGraphicsAPIs(k_Target) ? "Auto" : string.Join(", ", apis)) + ")",
            "Direct3D11 is the most reliable for PC VR with Quest Link and OpenXR.",
            () => { PlayerSettings.SetUseDefaultGraphicsAPIs(k_Target, false); PlayerSettings.SetGraphicsAPIs(k_Target, new[] { GraphicsDeviceType.Direct3D11 }); },
            () => SettingsService.OpenProjectSettings("Project/Player"));

        var xr = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
        bool openxr = xr != null && xr.Manager != null && xr.Manager.activeLoaders.Any(l => l is OpenXRLoader);
        Add(openxr ? Level.Good : Level.Bad, "OpenXR for PC", openxr ? "on" : "off",
            "XR Plug-in Management › PC tab › OpenXR must be ticked, or the app opens on the desktop only.",
            xr != null && xr.Manager != null ? () => { XRPackageMetadataStore.AssignLoader(xr.Manager, typeof(OpenXRLoader).FullName, BuildTargetGroup.Standalone); EditorUtility.SetDirty(xr.Manager); } : (Action)null,
            () => SettingsService.OpenProjectSettings("Project/XR Plug-in Management"));
        if (xr != null)
        {
            bool onStart = xr.InitManagerOnStart;
            Add(onStart ? Level.Good : Level.Bad, "Start XR on launch", onStart ? "on" : "off",
                "Initialize XR on Startup: the app starts straight in the headset.",
                () => { xr.InitManagerOnStart = true; EditorUtility.SetDirty(xr); },
                () => SettingsService.OpenProjectSettings("Project/XR Plug-in Management"));
        }

        var ox = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
        if (ox != null)
        {
            bool spi = ox.renderMode == OpenXRSettings.RenderMode.SinglePassInstanced;
            Add(spi ? Level.Good : Level.Warn, "Render Mode", spi ? "Single Pass Instanced" : "Multi-pass (slower)",
                "Single Pass Instanced draws both eyes at once: much lighter for the processor.",
                () => { ox.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced; EditorUtility.SetDirty(ox); },
                () => SettingsService.OpenProjectSettings("Project/XR Plug-in Management/OpenXR"));
            var profiles = ox.GetFeatures().Where(f => f is UnityEngine.XR.OpenXR.Features.OpenXRInteractionFeature && f.enabled)
                .Select(f => ObjectNames.NicifyVariableName(f.GetType().Name)).Distinct().ToArray();
            Add(profiles.Length > 0 ? Level.Good : Level.Bad, "Controller profile", profiles.Length > 0 ? string.Join(", ", profiles) : "none: the controllers won't work",
                "OpenXR › Enabled Interaction Profiles: add Oculus Touch Controller Profile for Quest.",
                profiles.Length > 0 ? (Action)null : () => { var t = ox.GetFeature<OculusTouchControllerProfile>(); if (t != null) { t.enabled = true; EditorUtility.SetDirty(ox); } },
                () => SettingsService.OpenProjectSettings("Project/XR Plug-in Management/OpenXR"));
        }

        Add(Level.Good, "Architecture", "x64 (Intel / AMD PCs)",
            "On an Apple Silicon Mac, Unity builds for ARM PCs by default ('This app can't run on your PC'). The build always uses x64.", null, null);

        var backend = PlayerSettings.GetScriptingBackend(k_Standalone);
        Add(Level.Good, "Scripting", OnMac ? "Mono (a Mac can only build Windows apps with Mono)" : (m_IL2CPP ? "IL2CPP (faster)" : "Mono"),
            "Set for the build only; the project setting stays " + backend + ".", null, null);

        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).ToArray();
        Add(scenes.Length > 0 ? Level.Good : Level.Bad, "Scenes", scenes.Length > 0 ? string.Join(", ", scenes.Select(s => Path.GetFileNameWithoutExtension(s.path))) : "none in Build Profiles",
            "The scenes in File › Build Profiles › Scene List. The first one opens when the app starts.",
            scenes.Length > 0 ? (Action)null : AddOpenScene,
            () => EditorApplication.ExecuteMenuItem("File/Build Profiles"));

        bool linear = PlayerSettings.colorSpace == ColorSpace.Linear;
        Add(linear ? Level.Good : Level.Warn, "Colour Space", linear ? "Linear" : "Gamma",
            "Linear gives the correct lighting (the same as in the editor).",
            () => PlayerSettings.colorSpace = ColorSpace.Linear, () => SettingsService.OpenProjectSettings("Project/Player"));

        bool bg = PlayerSettings.runInBackground;
        Add(bg ? Level.Good : Level.Warn, "Run In Background", bg ? "on" : "off",
            "Keeps the app running when the desktop window loses focus (it does when you put the headset on).",
            () => PlayerSettings.runInBackground = true, () => SettingsService.OpenProjectSettings("Project/Player"));

        Add(Level.Good, "Desktop screen", m_Final ? "full screen (Final)" : "1280 × 720 window (Development)",
            "Set by the build: Development opens in a window (lighter, easy to see the Console and Profiler next to it); Final fills the screen, so the teachers see what the student sees in the headset.", null, null);
    }

    void Add(Level level, string label, string value, string tip, Action fix, Action select)
    {
        m_Checks.Add(new Check { level = level, label = label, value = value, tip = tip, fix = level == Level.Good ? null : fix, select = select });
    }

    static void AddOpenScene()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (string.IsNullOrEmpty(scene.path)) return;
        var list = EditorBuildSettings.scenes.Where(s => s.path != scene.path).ToList();
        list.Insert(0, new EditorBuildSettingsScene(scene.path, true));
        EditorBuildSettings.scenes = list.ToArray();
    }

    // ------------------------------------------------------------------ GUI

    static Color ColorOf(Level l) => l == Level.Good ? new Color(0.35f, 0.78f, 0.35f) : l == Level.Warn ? new Color(0.98f, 0.62f, 0.15f) : new Color(0.92f, 0.3f, 0.3f);

    void OnGUI()
    {
        if (m_Dot == null || m_Field == null || m_Help == null)
        {
            m_Help = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(6, 6, 8, 8), wordWrap = true, fontSize = 11 };
            // Text boxes a little taller, with space above and below the text.
            m_Field = new GUIStyle(EditorStyles.textField) { fixedHeight = 0, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(4, 4, 4, 4) };
            m_Dot = new GUIStyle(EditorStyles.label) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
            m_LegendText = new GUIStyle(EditorStyles.label) { wordWrap = true };
        }
        VRgardenStyles.Banner("Build VR App", "Build the project as a Windows VR app, for a Quest with Link / Air Link or a PC headset.");
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);

        VRgardenStyles.BeginSection("1. App", "The name and version of the app (Project Settings › Player).");
        m_AppName = EditorGUILayout.TextField(new GUIContent("App name", "The name of the .exe and of its folder (Player › Product Name). Starts as the name of the scene the app opens with; you can type another."), m_AppName, m_Field, GUILayout.Height(22));
        GUILayout.Space(2);
        m_Version = EditorGUILayout.TextField(new GUIContent("Version", "Player › Version, e.g. 1.0."), m_Version, m_Field, GUILayout.Height(22));
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("2. Build type", "Development: to test and measure. Final: to show and hand in.");
        EditorGUI.BeginChangeCheck();
        int t = GUILayout.Toolbar(m_Final ? 1 : 0, new[] {
            new GUIContent("Development (test)", "Development Build + Autoconnect Profiler: the app connects to Window › Analysis › Profiler, to see what slows it down."),
            new GUIContent("Final", "Optimised, without the Development Build label or the Profiler.") }, GUILayout.Height(24));
        if (EditorGUI.EndChangeCheck()) { m_Final = t == 1; EditorPrefs.SetBool(k_PrefFinal, m_Final); Analyse(); }   // the checks follow the build type (window / full screen)
        GUILayout.Space(5);
        // Help box with more room above and below its text.
        GUILayout.Label(new GUIContent(m_Final
            ? "Final: the lightest and fastest version, full screen on the PC so the teachers see the headset view. For presenting and handing in."
            : "Development: opens in a window, shows 'Development Build' in its corner and connects to the Profiler (open Window › Analysis › Profiler before starting the app). A little slower than Final.",
            EditorGUIUtility.IconContent("console.infoicon").image), m_Help);
        GUILayout.Space(5);
        if (!OnMac)
            m_IL2CPP = EditorGUILayout.ToggleLeft(new GUIContent("IL2CPP (faster scripts, longer build)", "Turns the scripts into native code. Needs Visual Studio with 'Desktop development with C++'. Off: Mono."), m_IL2CPP);
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("3. VR checks", "What a PC VR build needs. Fix changes the project setting; Select opens it.");
        foreach (var c in m_Checks) DrawCheck(c);
        int toFix = m_Checks.Count(c => c.fix != null);
        if (toFix > 0)
        {
            GUILayout.Space(4);
            if (GUILayout.Button("Fix all (" + toFix + ")", GUILayout.Height(22))) { foreach (var c in m_Checks.ToList()) c.fix?.Invoke(); AssetDatabase.SaveAssets(); Analyse(); }
        }
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("4. Build", "Where the app goes: the Desktop, unless you change it. Copy the whole folder to the PC (the .exe needs the files next to it).");
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField(new GUIContent(m_Folder, m_Folder), EditorStyles.miniLabel);
            if (GUILayout.Button("Change", GUILayout.Width(60)))
            {
                string f = EditorUtility.OpenFolderPanel("Build folder", m_Folder, "");
                if (!string.IsNullOrEmpty(f)) { m_Folder = f; EditorPrefs.SetString(k_PrefFolder, f); }
            }
        }
        GUILayout.Space(4);
        bool blocked = m_Checks.Any(c => c.level == Level.Bad);
        using (new EditorGUI.DisabledScope(blocked || string.IsNullOrWhiteSpace(m_AppName)))
            if (GUILayout.Button(m_Final ? "Build Final App" : "Build Development App", GUILayout.Height(30))) Build();
        if (blocked) EditorGUILayout.HelpBox("Fix the red checks first.", MessageType.Warning);
        if (!string.IsNullOrEmpty(m_Message)) EditorGUILayout.HelpBox(m_Message, MessageType.Info);
        VRgardenStyles.EndSection();

        EditorGUILayout.EndScrollView();
    }

    void DrawCheck(Check c)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            var old = m_Dot.normal.textColor;
            m_Dot.normal.textColor = ColorOf(c.level);
            GUILayout.Label(new GUIContent("●", c.tip), m_Dot, GUILayout.Width(14));
            m_Dot.normal.textColor = old;
            GUILayout.Label(new GUIContent(c.label, c.tip), EditorStyles.boldLabel, GUILayout.Width(140));
            GUILayout.Label(new GUIContent(c.value, c.tip), m_LegendText);
            if (c.fix != null && GUILayout.Button(new GUIContent("Fix", c.tip), EditorStyles.miniButton, GUILayout.Width(40)))
            { c.fix(); AssetDatabase.SaveAssets(); Analyse(); GUIUtility.ExitGUI(); }
            if (c.select != null && GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(50))) c.select();
        }
    }

    // ------------------------------------------------------------------ build

    void Build()
    {
        PlayerSettings.productName = m_AppName.Trim();
        PlayerSettings.bundleVersion = m_Version.Trim();
        string kind = m_Final ? "Final" : "Development";
        string name = string.Join("_", PlayerSettings.productName.Split(Path.GetInvalidFileNameChars()));
        string dir = Path.Combine(m_Folder, name + " " + PlayerSettings.bundleVersion + " " + kind);
        string exe = Path.Combine(dir, name + ".exe");
        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).Select(s => s.path).ToArray();

        var options = BuildOptions.None;
        if (!m_Final) options |= BuildOptions.Development | BuildOptions.ConnectWithProfiler;

        var oldBackend = PlayerSettings.GetScriptingBackend(k_Standalone);
        var oldMode = PlayerSettings.fullScreenMode;
        int oldW = PlayerSettings.defaultScreenWidth, oldH = PlayerSettings.defaultScreenHeight;
        bool oldResizable = PlayerSettings.resizableWindow;
        object oldArch = SetWindowsArchitecture("x64");   // school PCs are Intel / AMD (x64), not ARM
        var start = DateTime.Now;
        BuildReport report = null;
        try
        {
            PlayerSettings.SetScriptingBackend(k_Standalone, OnMac || !m_IL2CPP ? ScriptingImplementation.Mono2x : ScriptingImplementation.IL2CPP);
            // Final: full screen (the teachers watch the screen while the student wears the headset). Development: a window.
            if (m_Final) PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            else { PlayerSettings.fullScreenMode = FullScreenMode.Windowed; PlayerSettings.defaultScreenWidth = 1280; PlayerSettings.defaultScreenHeight = 720; PlayerSettings.resizableWindow = true; }
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = scenes, locationPathName = exe, target = k_Target, options = options });
        }
        catch (Exception ex) { m_Message = "The build stopped: " + ex.Message; }
        finally
        {
            PlayerSettings.SetScriptingBackend(k_Standalone, oldBackend);
            PlayerSettings.fullScreenMode = oldMode; PlayerSettings.defaultScreenWidth = oldW; PlayerSettings.defaultScreenHeight = oldH; PlayerSettings.resizableWindow = oldResizable;
            if (oldArch != null) SetWindowsArchitecture(oldArch.ToString());
        }
        if (report == null) return;
        if (report.summary.result == BuildResult.Succeeded)
        {
            var time = DateTime.Now - start;
            m_Message = kind + " app built in " + (int)time.TotalMinutes + " min " + time.Seconds + " s (" + (report.summary.totalSize / (1024f * 1024f)).ToString("0") + " MB):\n" + dir +
                        "\nCopy the whole folder to the PC and open " + name + ".exe with the headset connected." +
                        (m_Final ? "" : "\nOpen Window › Analysis › Profiler in Unity: the app connects to it when it starts.");
            EditorUtility.RevealInFinder(exe);
        }
        else m_Message = "The build " + report.summary.result.ToString().ToLower() + " (" + report.summary.totalErrors + " error(s)): see the Console.";
        Repaint();
    }

    /// <summary>Sets the Windows build architecture (x64 / ARM64); returns the previous value, or null if the setting can't be found.</summary>
    static object SetWindowsArchitecture(string value)
    {
        Type t = null;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { t = a.GetType("UnityEditor.WindowsStandalone.UserBuildSettings"); if (t != null) break; }
        var p = t?.GetProperty("architecture", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (p == null) return null;
        var old = p.GetValue(null);
        p.SetValue(null, Enum.Parse(p.PropertyType, value));
        return old;
    }
}
