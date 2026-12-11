using UnityEngine;

/// <summary>
/// Shows the Lighting Check report in the Inspector: select the '* Lighting Check *' object in the Hierarchy.
/// It only reads the scene; it does nothing in Play mode or in builds.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("VR Helpers/Lighting Check")]
public class LightingCheck : MonoBehaviour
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
