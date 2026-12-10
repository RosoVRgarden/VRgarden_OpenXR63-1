using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Held in the hand (XR Grab Interactable), the trigger switches the lights on and off, e.g. a flashlight.
/// The lights are the ones under this object, unless you list them. Optional click sound.
/// </summary>
[RequireComponent(typeof(XRBaseInteractable))]
public class ToggleLightOnActivate : MonoBehaviour
{
    [Tooltip("The lights to switch. Empty: every Light under this object.")]
    public Light[] lights;
    [Tooltip("On when the scene starts.")]
    public bool startOn;
    [Tooltip("Optional: a click played when switching.")]
    public AudioClip clickSound;

    XRBaseInteractable m_Interactable;
    bool m_On;

    void Awake()
    {
        m_Interactable = GetComponent<XRBaseInteractable>();
        if (lights == null || lights.Length == 0) lights = GetComponentsInChildren<Light>(true);
        Set(startOn);
    }

    void OnEnable() => m_Interactable.activated.AddListener(OnActivated);
    void OnDisable() => m_Interactable.activated.RemoveListener(OnActivated);

    void OnActivated(ActivateEventArgs args)
    {
        Set(!m_On);
        if (clickSound != null) AudioSource.PlayClipAtPoint(clickSound, transform.position, 0.6f);
    }

    /// <summary>Switch on (true) or off (false); also usable from a UnityEvent.</summary>
    public void Set(bool on)
    {
        m_On = on;
        foreach (var l in lights) if (l != null) l.enabled = on;
    }
}
