using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives the "Skybox/Blend Cubemaps" shader.
/// Cycle mode: moves through an unlimited list of skyboxes by swapping the
/// shader's two slots (A = current, B = next) and animating the blend.
/// Blend Two mode: blends two chosen skyboxes with the Blend slider.
/// </summary>
public class SkyboxTransition : MonoBehaviour
{
    public enum Mode { Cycle, BlendTwo }

    [System.Serializable]
    public class SkyboxEntry
    {
        public Cubemap cubemap;
        public Color tint = new Color(0.5f, 0.5f, 0.5f, 0.5f);
        [Range(0f, 8f)] public float exposure = 1f;
        [Range(0f, 360f)] public float rotation = 0f;
    }

    [Tooltip("A material using the Skybox/Blend Cubemaps shader. Set its Transition Mode (Crossfade or Wipe) on the material.")]
    public Material blendMaterial;
    public Mode mode = Mode.Cycle;

    [Header("Cycle")]
    public List<SkyboxEntry> skyboxes = new List<SkyboxEntry>();
    [Min(0.01f)] public float transitionDuration = 3f;
    [Min(0f)] public float holdDuration = 5f;
    public bool autoPlay = true;
    public bool loop = true;
    public AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("Blend Two")]
    public SkyboxEntry skyboxA = new SkyboxEntry();
    public SkyboxEntry skyboxB = new SkyboxEntry();
    [Range(0f, 1f)] public float blend = 0f;

    [Header("Lighting")]
    [Tooltip("Update ambient light and reflections while the sky changes. This is expensive, so keep it off on standalone headsets such as the Quest.")]
    public bool updateEnvironmentLighting = false;

    public int CurrentIndex { get; private set; }
    public bool IsTransitioning { get; private set; }

    static readonly int TexA = Shader.PropertyToID("_TexA");
    static readonly int TintA = Shader.PropertyToID("_TintA");
    static readonly int ExposureA = Shader.PropertyToID("_ExposureA");
    static readonly int RotationA = Shader.PropertyToID("_RotationA");
    static readonly int TexB = Shader.PropertyToID("_TexB");
    static readonly int TintB = Shader.PropertyToID("_TintB");
    static readonly int ExposureB = Shader.PropertyToID("_ExposureB");
    static readonly int RotationB = Shader.PropertyToID("_RotationB");
    static readonly int BlendId = Shader.PropertyToID("_Blend");

    Material _mat;
    Coroutine _autoPlayRoutine;
    Coroutine _transitionRoutine;
    int _pendingIndex;
    float _lastBlend = -1f;

    void Awake()
    {
        if (blendMaterial == null)
        {
            Debug.LogError("SkyboxTransition: assign a material that uses the Skybox/Blend Cubemaps shader.", this);
            enabled = false;
            return;
        }

        // Work on a copy so the material asset isn't modified in Play mode.
        _mat = new Material(blendMaterial);
        RenderSettings.skybox = _mat;
    }

    void Start()
    {
        if (mode == Mode.Cycle)
        {
            if (skyboxes.Count == 0) return;
            CurrentIndex = 0;
            ApplyToSlot(skyboxes[0], true);
            ApplyToSlot(skyboxes[0], false);
            _mat.SetFloat(BlendId, 0f);
            RefreshLighting();

            if (autoPlay && skyboxes.Count > 1)
                _autoPlayRoutine = StartCoroutine(AutoPlay());
        }
        else
        {
            ApplyBlendTwo(true);
        }
    }

    void Update()
    {
        if (mode == Mode.BlendTwo)
            ApplyBlendTwo(false);
    }

    void OnDestroy()
    {
        if (_mat != null) Destroy(_mat);
    }

    // ---------- Public controls (call from UI, triggers or other scripts) ----------

    public void Next() => GoTo(CurrentIndex + 1);
    public void Previous() => GoTo(CurrentIndex - 1);

    public void GoTo(int index)
    {
        if (mode != Mode.Cycle || skyboxes.Count == 0) return;

        int n = skyboxes.Count;
        index = loop ? ((index % n) + n) % n : Mathf.Clamp(index, 0, n - 1);

        // If a transition is running, finish it instantly before starting the next one.
        if (IsTransitioning)
        {
            StopCoroutine(_transitionRoutine);
            FinishTransition();
        }

        if (index == CurrentIndex) return;
        _transitionRoutine = StartCoroutine(Transition(index));
    }

    public void StartAutoPlay()
    {
        if (_autoPlayRoutine == null && mode == Mode.Cycle && skyboxes.Count > 1)
            _autoPlayRoutine = StartCoroutine(AutoPlay());
    }

    public void StopAutoPlay()
    {
        if (_autoPlayRoutine != null)
        {
            StopCoroutine(_autoPlayRoutine);
            _autoPlayRoutine = null;
        }
    }

    // ---------- Internals ----------

    IEnumerator AutoPlay()
    {
        while (true)
        {
            yield return new WaitForSeconds(holdDuration);
            if (!loop && CurrentIndex >= skyboxes.Count - 1)
            {
                _autoPlayRoutine = null;
                yield break;
            }
            Next();
            yield return new WaitWhile(() => IsTransitioning);
        }
    }

    IEnumerator Transition(int target)
    {
        IsTransitioning = true;
        _pendingIndex = target;
        ApplyToSlot(skyboxes[target], false);

        float t = 0f;
        while (t < transitionDuration)
        {
            t += Time.deltaTime;
            _mat.SetFloat(BlendId, easing.Evaluate(Mathf.Clamp01(t / transitionDuration)));
            RefreshLighting();
            yield return null;
        }

        FinishTransition();
    }

    void FinishTransition()
    {
        // The target becomes the new "current" sky in slot A.
        ApplyToSlot(skyboxes[_pendingIndex], true);
        _mat.SetFloat(BlendId, 0f);
        CurrentIndex = _pendingIndex;
        IsTransitioning = false;
        RefreshLighting();
    }

    void ApplyBlendTwo(bool force)
    {
        ApplyToSlot(skyboxA, true);
        ApplyToSlot(skyboxB, false);
        if (force || !Mathf.Approximately(blend, _lastBlend))
        {
            _mat.SetFloat(BlendId, blend);
            _lastBlend = blend;
            RefreshLighting();
        }
    }

    void ApplyToSlot(SkyboxEntry e, bool slotA)
    {
        if (e == null) return;
        _mat.SetTexture(slotA ? TexA : TexB, e.cubemap);
        _mat.SetColor(slotA ? TintA : TintB, e.tint);
        _mat.SetFloat(slotA ? ExposureA : ExposureB, e.exposure);
        _mat.SetFloat(slotA ? RotationA : RotationB, e.rotation);
    }

    void RefreshLighting()
    {
        if (updateEnvironmentLighting)
            DynamicGI.UpdateEnvironment();
    }
}
