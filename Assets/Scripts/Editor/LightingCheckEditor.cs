using UnityEditor;

/// <summary>Draws the Lighting Check report (lighting, VR safe values, objects, probes) in the Inspector.</summary>
[CustomEditor(typeof(LightingCheck))]
public class LightingCheckEditor : Editor
{
    LightingCheckReport m_Report;

    void OnEnable()
    {
        m_Report = new LightingCheckReport(Repaint);
        m_Report.Enable();
    }

    void OnDisable() => m_Report?.Disable();

    public override void OnInspectorGUI() => m_Report.OnGUI();
}
