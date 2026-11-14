using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Changes the object's colour (black to white) with how far the controller button is pressed.
/// With a Proximity Zone, it only reacts while the player is inside the zone (close to the object).
/// </summary>
public class ColorObject : MonoBehaviour
{
    public InputActionReference colorReference = null;
    [Tooltip("Invisible trigger zone around the object: the colour only changes while the player is inside. Empty = works from anywhere.")]
    public ProximityZone proximityZone = null;

    private MeshRenderer meshRenderer = null;

    void Awake()
    {
        meshRenderer = GetComponent<MeshRenderer>();
    }

    void Update()
    {
        if (colorReference == null || colorReference.action == null) return;
        if (proximityZone != null && !proximityZone.playerInside) return;   // too far: keep the last colour
        float value = colorReference.action.ReadValue<float>();
        UpdateColor(value);
    }

    void UpdateColor(float value)
    {
        meshRenderer.material.color = new Color(value, value, value);
    }
}
