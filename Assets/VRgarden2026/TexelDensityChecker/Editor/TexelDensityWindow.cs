using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace TexelDensity.Editor
{
    /// <summary>Tools ▸ Texel Density Checker — the Unity version of the add-on's N-panel.</summary>
    public class TexelDensityWindow : EditorWindow
    {
        const string DocUrl = "https://github.com/mrven/Blender-Texel-Density-Checker/blob/master/README.md#documentation";

        [SerializeField] Vector2 m_Scroll;
        [SerializeField] bool m_FoldChecker = true, m_FoldFaces = true, m_FoldCalc = true, m_FoldSet = true,
                              m_FoldSelect = true, m_FoldViz = true, m_FoldPrefs;

        string m_Message;
        bool m_ResetRequested;
        MessageType m_MessageType = MessageType.Info;
        GUIStyle m_Section, m_Big;

        [MenuItem("Tools/Material/Texel Density Checker", false, -999994)]
        public static void Open()
        {
            var w = GetWindow<TexelDensityWindow>("Texel Density");
            w.minSize = new Vector2(300, 300);
        }

        void OnEnable()
        {
            TDFaceSelection.Changed += Repaint;
            Undo.undoRedoPerformed += Repaint;
        }

        void OnDisable()
        {
            TDFaceSelection.Changed -= Repaint;
            Undo.undoRedoPerformed -= Repaint;
        }

        void OnSelectionChange() => Repaint();

        // ------------------------------------------------------------------ helpers

        static TDSettings S => TDSettings.Instance;
        static List<GameObject> Targets => TDMeshUtil.GetTargets(S.includeChildren);

        void Report(string msg, MessageType type = MessageType.Info)
        {
            m_Message = msg;
            m_MessageType = type;
        }

        void Run(Func<string> op)
        {
            try { Report(op()); }
            catch (Exception e)
            {
                Report(e.Message, MessageType.Error);
                Debug.LogException(e);
            }
            SceneView.RepaintAll();
        }

        bool BeginSection(ref bool fold, string title)
        {
            EditorGUILayout.BeginVertical(m_Section);
            fold = EditorGUILayout.Foldout(fold, title, true, EditorStyles.foldoutHeader);
            if (!fold) EditorGUILayout.EndVertical();
            return fold;
        }

        static void EndSection()
        {
            EditorGUILayout.EndVertical();
            GUILayout.Space(2);
        }

        static float FloatField(string label, float value, string suffix = null)
        {
            EditorGUILayout.BeginHorizontal();
            value = EditorGUILayout.FloatField(label, value);
            if (suffix != null) GUILayout.Label(suffix, GUILayout.Width(42));
            EditorGUILayout.EndHorizontal();
            return value;
        }

        // ------------------------------------------------------------------ GUI

        void OnGUI()
        {
            if (m_Section == null)
            {
                m_Section = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(8, 8, 6, 8) };
                m_Big = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
            }

            var s = S;
            var targets = Targets;
            EditorGUI.BeginChangeCheck();

            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);

            // Header
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent(" Prefs", EditorGUIUtility.IconContent("_Popup").image))) m_FoldPrefs = true;
            if (GUILayout.Button(new GUIContent(" Docs", EditorGUIUtility.IconContent("_Help").image))) Application.OpenURL(DocUrl);
            EditorGUILayout.EndHorizontal();

            if (targets.Count == 0)
            {
                EditorGUILayout.HelpBox("Select one or more objects with a MeshFilter or SkinnedMeshRenderer.", MessageType.Info);
                EditorGUILayout.EndScrollView();
                EditorGUI.EndChangeCheck();
                return;
            }

            bool anyUV = false;
            foreach (var go in targets)
            {
                var m = TDMeshUtil.GetSharedMesh(go);
                var tmp = new List<Vector2>();
                m.GetUVs(s.uvChannel, tmp);
                if (tmp.Count > 0) { anyUV = true; break; }
            }

            // General
            EditorGUILayout.BeginVertical(m_Section);
            EditorGUILayout.LabelField($"{targets.Count} mesh object{(targets.Count == 1 ? "" : "s")} — active: {(Selection.activeGameObject ? Selection.activeGameObject.name : "-")}", EditorStyles.miniLabel);
            var oldUnits = s.units;
            int oldSize = s.textureSize, oldW = s.customWidth, oldH = s.customHeight, oldCh = s.uvChannel;

            s.units = (TDUnits)EditorGUILayout.Popup("Units", (int)s.units, TDCore.UnitLabels);
            s.textureSize = EditorGUILayout.IntPopup("Texture Size", s.textureSize, TDSettings.TextureSizeLabels, TDSettings.TextureSizes);
            if (s.textureSize == 0)
            {
                EditorGUI.indentLevel++;
                s.customWidth = EditorGUILayout.IntField("Width (px)", s.customWidth);
                s.customHeight = EditorGUILayout.IntField("Height (px)", s.customHeight);
                EditorGUI.indentLevel--;
            }
            s.uvChannel = EditorGUILayout.IntSlider("UV Channel", s.uvChannel, 0, 7);
            s.includeChildren = EditorGUILayout.Toggle(new GUIContent("Include Children", "Also process meshes in the children of selected objects"), s.includeChildren);
            EditorGUILayout.EndVertical();

            bool resolutionChanged = oldUnits != s.units || oldSize != s.textureSize || oldW != s.customWidth || oldH != s.customHeight || oldCh != s.uvChannel;

            if (!anyUV)
            {
                EditorGUILayout.HelpBox($"The selected mesh has no UVs in channel {s.uvChannel}.", MessageType.Warning);
            }
            else
            {
                DrawChecker(s, targets);
                DrawFaceSelection(s, targets);
                DrawCalculate(s, targets);
                DrawSet(s, targets);
                DrawSelect(s, targets);
                DrawVisualize(s, targets);
            }
            DrawPrefs(s);

            if (!string.IsNullOrEmpty(m_Message))
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.HelpBox(m_Message, m_MessageType);
                if (GUILayout.Button("×", GUILayout.Width(20))) m_Message = null;
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndScrollView();

            bool changed = EditorGUI.EndChangeCheck();
            if (m_ResetRequested)
            {
                m_ResetRequested = false;
                TDSettings.ResetToDefaults();
                GUIUtility.keyboardControl = 0;
                Repaint();
            }
            else if (changed)
            {
                s.Save();
                // Like the add-on: changing texture size / units recalculates immediately.
                if (resolutionChanged && anyUV)
                {
                    Run(() => TDOperations.Check(s, targets));
                    if (TDVisualizer.HasOverlays) Run(() => TDOperations.Bake(s, targets));
                }
            }
        }

        void DrawChecker(TDSettings s, List<GameObject> targets)
        {
            if (!BeginSection(ref m_FoldChecker, "Checker")) return;
            s.checkerMethod = (TDCheckerMethod)EditorGUILayout.Popup("Checker Method", (int)s.checkerMethod, new[] { "Replace", "Store and Replace" });
            s.checkerType = (TDCheckerType)EditorGUILayout.Popup("Checker Type", (int)s.checkerType, new[] { "Color Grid", "UV Grid", "Custom" });
            if (s.checkerType == TDCheckerType.Custom)
                s.CustomChecker = (Texture2D)EditorGUILayout.ObjectField("Image", s.CustomChecker, typeof(Texture2D), false);

            float oldScale = s.checkerUVScale;
            s.checkerUVScale = Mathf.Max(0.01f, EditorGUILayout.FloatField("UV Scale", s.checkerUVScale));
            if (!Mathf.Approximately(oldScale, s.checkerUVScale)) TDChecker.UpdateUVScale(s.checkerUVScale);

            using (new EditorGUI.DisabledScope(s.checkerType == TDCheckerType.Custom && s.CustomChecker == null))
                if (GUILayout.Button("Assign Checker Material", GUILayout.Height(24))) Run(() => TDOperations.AssignChecker(s, targets));

            if (s.checkerMethod == TDCheckerMethod.StoreAndReplace)
            {
                if (GUILayout.Button("Restore Materials")) Run(() => TDOperations.RestoreMaterials(targets));
                if (GUILayout.Button("Clear Stored Materials")) Run(() => TDOperations.ClearStoredMaterials(targets));
            }
            EndSection();
        }

        void DrawFaceSelection(TDSettings s, List<GameObject> targets)
        {
            if (!BeginSection(ref m_FoldFaces, "Face Selection (Edit Mode)")) return;
            bool mode = GUILayout.Toggle(TDFaceSelection.FaceMode, TDFaceSelection.FaceMode ? "Face Select Mode: ON  (Esc to exit)" : "Face Select Mode: OFF", "Button", GUILayout.Height(24));
            if (mode != TDFaceSelection.FaceMode) TDFaceSelection.FaceMode = mode;

            if (TDFaceSelection.FaceMode)
            {
                int count = 0;
                foreach (var go in targets) count += TDFaceSelection.Count(go);
                EditorGUILayout.LabelField($"Selected triangles: {count}", EditorStyles.miniLabel);
                s.selectedFacesOnly = EditorGUILayout.Toggle(new GUIContent("Selected Faces", "Calculate/Set operate only on selected faces"), s.selectedFacesOnly);

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("All")) TDFaceSelection.SelectAll(targets, s.uvChannel);
                if (GUILayout.Button("None")) foreach (var go in targets) TDFaceSelection.Clear(go);
                if (GUILayout.Button("Invert")) TDFaceSelection.Invert(targets, s.uvChannel);
                if (GUILayout.Button("Grow to Islands")) TDFaceSelection.GrowToIslands(targets, s.uvChannel);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.HelpBox("Scene view: click = select, Shift = add, Ctrl/Cmd = remove, drag = box select, double-click = UV island. Alt+drag still orbits.", MessageType.None);
            }
            else
            {
                EditorGUILayout.LabelField("Off = whole objects (Blender's Object Mode).", EditorStyles.miniLabel);
            }
            EndSection();
        }

        void DrawCalculate(TDSettings s, List<GameObject> targets)
        {
            if (!BeginSection(ref m_FoldCalc, "Calculate")) return;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("UV Space:", GUILayout.Width(80));
            EditorGUILayout.SelectableLabel($"{TDResults.UVSpace} %", m_Big, GUILayout.Height(18));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Density:", GUILayout.Width(80));
            EditorGUILayout.SelectableLabel($"{TDResults.Density} {s.UnitLabel}", m_Big, GUILayout.Height(18));
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("Calculate TD", GUILayout.Height(26))) Run(() => TDOperations.Check(s, targets));
            if (GUILayout.Button("Calc → Set Value"))
                s.densitySet = Mathf.Max(0.001f, float.Parse(TDResults.Density, CultureInfo.InvariantCulture));
            if (TDFaceSelection.FaceMode && GUILayout.Button("Calc → Select Value"))
                s.selectValue = Mathf.Max(0.00001f, float.Parse(s.selectMode == TDSelectMode.IslandsByUVSpace ? TDResults.UVSpace : TDResults.Density, CultureInfo.InvariantCulture));
            EndSection();
        }

        void DrawSet(TDSettings s, List<GameObject> targets)
        {
            if (!BeginSection(ref m_FoldSet, "Set Texel Density")) return;
            s.densitySet = Mathf.Max(0.001f, FloatField("Set TD", s.densitySet, s.UnitLabel));
            s.setMethod = (TDSetMethod)EditorGUILayout.Popup(new GUIContent("Set Method", "Each: every UV island gets the target TD.\nAverage: one scale for the whole selection."), (int)s.setMethod, new[] { new GUIContent("Each"), new GUIContent("Average") });
            s.rescaleAnchor = (TDRescaleAnchor)EditorGUILayout.Popup("Scale Anchor", (int)s.rescaleAnchor,
                new[] { "Selection", "UV Center", "UV Left Bottom", "UV Left Top", "UV Right Bottom", "UV Right Top", "Custom Point" });
            if (s.rescaleAnchor == TDRescaleAnchor.Custom)
            {
                EditorGUI.indentLevel++;
                s.customAnchor = EditorGUILayout.Vector2Field("UV Point", s.customAnchor);
                EditorGUI.indentLevel--;
            }

            if (GUILayout.Button("Set TD", GUILayout.Height(26))) Run(() => TDOperations.SetTD(s, targets, s.densitySet));

            float[] presets = TDCore.Presets[(int)s.units];
            for (int row = 0; row < 2; row++)
            {
                EditorGUILayout.BeginHorizontal();
                for (int c = 0; c < 3; c++)
                {
                    float v = presets[row * 3 + c];
                    if (GUILayout.Button(v.ToString(CultureInfo.InvariantCulture)))
                    {
                        s.densitySet = v;
                        Run(() => TDOperations.SetTD(s, targets, v));
                    }
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Half TD")) Run(() => TDOperations.SetTD(s, targets, 0f, 0.5f));
            if (GUILayout.Button("Double TD")) Run(() => TDOperations.SetTD(s, targets, 0f, 2f));
            EditorGUILayout.EndHorizontal();

            if (!TDFaceSelection.FaceMode)
            {
                GUILayout.Space(4);
                using (new EditorGUI.DisabledScope(targets.Count < 2))
                    if (GUILayout.Button(new GUIContent("TD from Active to Others", "Measures the active object and sets the same TD on the other selected objects")))
                        Run(() => TDOperations.CopyFromActive(s, targets));
            }
            EndSection();
        }

        void DrawSelect(TDSettings s, List<GameObject> targets)
        {
            if (!BeginSection(ref m_FoldSelect, "Select Faces")) return;
            var oldMode = s.selectMode; var oldType = s.selectType; float oldV = s.selectValue, oldT = s.selectThreshold;

            s.selectMode = (TDSelectMode)EditorGUILayout.Popup("Select", (int)s.selectMode, new[] { "Faces (by Texel)", "Islands (by Texel)", "Islands (by UV Space)" });
            s.selectType = (TDSelectType)EditorGUILayout.Popup("Select Type", (int)s.selectType, new[] { "Equal To", "Less Than", "Greater Than" });
            string unit = s.selectMode == TDSelectMode.IslandsByUVSpace ? "%" : s.UnitLabel;
            s.selectValue = Mathf.Max(0.00001f, FloatField(s.selectMode == TDSelectMode.IslandsByUVSpace ? "UV Space" : "Texel", s.selectValue, unit));
            if (s.selectType == TDSelectType.EqualTo)
                s.selectThreshold = Mathf.Max(0.00001f, FloatField("Select Threshold", s.selectThreshold, unit));

            string label = s.selectMode == TDSelectMode.FacesByTD ? "Select Faces By TD"
                         : s.selectMode == TDSelectMode.IslandsByTD ? "Select Islands By TD" : "Select Islands By UV Space";
            bool auto = S.automaticRecalc && TDFaceSelection.FaceMode &&
                        (oldMode != s.selectMode || oldType != s.selectType || oldV != s.selectValue || oldT != s.selectThreshold);
            if (GUILayout.Button(label, GUILayout.Height(24)) || auto) Run(() => TDOperations.SelectByValue(s, targets));
            EndSection();
        }

        void DrawVisualize(TDSettings s, List<GameObject> targets)
        {
            if (!BeginSection(ref m_FoldViz, "Visualize (Vertex Color)")) return;
            var oldMode = s.bakeMode; var oldIsl = s.islandMode;
            float o1 = s.minTD, o2 = s.maxTD, o3 = s.minSpace, o4 = s.maxSpace, o5 = s.distortionRange;

            s.bakeMode = (TDBakeMode)EditorGUILayout.Popup("Bake VC Mode", (int)s.bakeMode, new[] { "Texel (by Face)", "Texel (by Island)", "UV Islands", "UV Space (%)", "UV Distortion" });

            switch (s.bakeMode)
            {
                case TDBakeMode.TexelByFace:
                case TDBakeMode.TexelByIsland:
                    s.autoMinMax = EditorGUILayout.Toggle("Auto Min/Max Value", s.autoMinMax);
                    using (new EditorGUI.DisabledScope(s.autoMinMax))
                    {
                        s.minTD = Mathf.Max(0.01f, FloatField("Min TD Value", s.minTD, s.UnitLabel));
                        s.maxTD = Mathf.Max(0.01f, FloatField("Max TD Value", s.maxTD, s.UnitLabel));
                    }
                    break;
                case TDBakeMode.UVSpace:
                    s.minSpace = Mathf.Max(0.00001f, FloatField("Min UV Space", s.minSpace, "%"));
                    s.maxSpace = Mathf.Max(0.00001f, FloatField("Max UV Space", s.maxSpace, "%"));
                    break;
                case TDBakeMode.UVIslands:
                    s.islandMode = (TDIslandMode)EditorGUILayout.Popup("Island Detect Mode", (int)s.islandMode, new[] { "By Island", "By Overlap" });
                    break;
                case TDBakeMode.UVDistortion:
                    s.distortionRange = Mathf.Max(1f, FloatField("Range", s.distortionRange, "%"));
                    break;
            }
            if (s.bakeMode != TDBakeMode.UVIslands)
            {
                bool g = EditorGUILayout.Toggle("Show Gradient", s.showGradient);
                if (g != s.showGradient) { s.showGradient = g; TDVisualizer.LegendVisible = g && TDVisualizer.HasOverlays; SceneView.RepaintAll(); }
            }
            s.shadeOverlay = EditorGUILayout.Toggle(new GUIContent("Shade Overlay", "Light shading so the shape stays readable"), s.shadeOverlay);

            string[] labels = { "Texel Density to VC", "Texel Density to VC", "UV Islands to VC", "UV Space to VC", "UV Distortion to VC" };
            bool auto = S.automaticRecalc && TDVisualizer.HasOverlays &&
                        (oldMode != s.bakeMode || oldIsl != s.islandMode || o1 != s.minTD || o2 != s.maxTD || o3 != s.minSpace || o4 != s.maxSpace || o5 != s.distortionRange);
            if (GUILayout.Button(labels[(int)s.bakeMode], GUILayout.Height(24)) || auto) Run(() => TDOperations.Bake(s, targets));
            if (GUILayout.Button("Clear TD Vertex Colors")) { TDOperations.ClearBake(targets); Report(null); }
            EditorGUILayout.LabelField("Shown in the Scene view only; meshes are not modified.", EditorStyles.miniLabel);
            EndSection();
        }

        void DrawPrefs(TDSettings s)
        {
            if (!BeginSection(ref m_FoldPrefs, "Preferences")) return;
            EditorGUILayout.LabelField("Gradient Position", EditorStyles.boldLabel);
            s.gradientAnchor = (TDScreenAnchor)EditorGUILayout.Popup("Position Anchor", (int)s.gradientAnchor, new[] { "Left Top", "Left Bottom", "Right Top", "Right Bottom" });
            s.gradientOffsetX = Mathf.Max(0, EditorGUILayout.IntField("Offset X", s.gradientOffsetX));
            s.gradientOffsetY = Mathf.Max(0, EditorGUILayout.IntField("Offset Y", s.gradientOffsetY));
            GUILayout.Space(4);
            s.automaticRecalc = EditorGUILayout.ToggleLeft("Re-run Select / Bake after changing Mode / Value", s.automaticRecalc);
            s.debug = EditorGUILayout.ToggleLeft("Debug (log execution times)", s.debug);
            GUILayout.Space(4);
            if (GUILayout.Button("Reset Preferences"))
            {
                if (EditorUtility.DisplayDialog("Reset Texel Density settings", "Reset all settings to their defaults?", "Reset", "Cancel"))
                    m_ResetRequested = true;
            }
            EndSection();
        }
    }
}
