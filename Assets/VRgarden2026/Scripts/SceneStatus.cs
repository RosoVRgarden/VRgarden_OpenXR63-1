using UnityEngine;

/// <summary>
/// Beginner helper: select this object in the Hierarchy to see a colour-coded
/// summary of the scene's VR settings in the Inspector (camera, audio, locomotion,
/// lights, post-processing, hands and interactables), with tips for anything
/// worth checking. It does nothing at runtime.
/// The report itself is drawn by Assets/Scripts/Editor/SceneStatusEditor.cs.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("VR Helpers/Scene Status")]
public class SceneStatus : MonoBehaviour
{
#if UNITY_EDITOR
    // The Transform does nothing here, so it is hidden in the Inspector (it cannot be removed).
    void OnValidate() => HideTransform();
    void Reset() => HideTransform();

    void HideTransform()
    {
        if ((transform.hideFlags & HideFlags.HideInInspector) == 0)
            transform.hideFlags |= HideFlags.HideInInspector;
    }
#endif
}
