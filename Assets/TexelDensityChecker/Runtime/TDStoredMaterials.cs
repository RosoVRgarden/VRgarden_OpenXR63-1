using UnityEngine;

namespace TexelDensity
{
    /// <summary>
    /// Remembers an object's original materials while the Texel Density checker material is applied
    /// ("Store and Replace"). Removed again by "Restore Materials". Not included in builds.
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public class TDStoredMaterials : MonoBehaviour
    {
        public Material[] materials = new Material[0];

        void Reset() { hideFlags = HideFlags.DontSaveInBuild; }
        void OnValidate() { hideFlags = HideFlags.DontSaveInBuild; }
    }
}
