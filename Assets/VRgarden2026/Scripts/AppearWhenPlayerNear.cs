using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Hides a character (all its renderers) until the object tagged "Player" comes closer than Distance,
/// then shows it, fading in. Optionally hides it again when the player walks away.
/// Only the renderers are switched: the character's Animator, Timeline and scripts keep working.
/// With Animator › Culling Mode set to Cull Update Transforms, a hidden character also stops computing its bones.
/// Fade in: during the fade the character is drawn with simple transparent copies of its materials
/// (made from Fade Material), then its own materials come back. Untick Fade In if a character looks wrong while fading.
/// Added and set per character by Tools › Animation › Character Creator Import (section 3).
/// </summary>
[DisallowMultipleComponent]
public class AppearWhenPlayerNear : MonoBehaviour
{
    [Tooltip("The character appears when the player is closer than this (metres, measured on the ground).")]
    [Min(0.5f)] public float distance = 8f;

    [Tooltip("Hide the character again when the player goes further than Distance (+1 m, so it doesn't flicker at the edge).")]
    public bool hideWhenFar = true;

    [Tooltip("Fade the character in when it appears. Untick it if the character looks wrong while fading: it then appears at once.")]
    public bool fadeIn = true;

    [Tooltip("How long the fade in lasts (seconds).")]
    [Range(0.1f, 3f)] public float fadeDuration = 0.8f;

    [Tooltip("A transparent URP Lit material used as the model for the fade (set automatically). It also makes sure the transparent shader is in the build.")]
    public Material fadeMaterial;

    Renderer[] m_Renderers;
    Transform m_Player;
    bool m_Shown = true;
    float m_NextCheck;
    Coroutine m_Fade;
    readonly Dictionary<Renderer, Material[]> m_Original = new Dictionary<Renderer, Material[]>();
    readonly Dictionary<Material, Material> m_FadeCopies = new Dictionary<Material, Material>();

    static readonly string[] k_TexNames = { "_BaseMap", "_MainTex", "_DiffuseMap", "_BaseColorMap" };
    static readonly string[] k_ColorNames = { "_BaseColor", "_Color", "_DiffuseColor" };

    void Start()
    {
        m_Renderers = GetComponentsInChildren<Renderer>(true);
        FindPlayer();
        SetShown(IsNear(distance), false);   // no fade at the start
    }

    void FindPlayer()
    {
        var p = GameObject.FindGameObjectWithTag("Player");
        if (p == null) return;
        // With an XR Origin, follow the headset (its camera), not the origin on the floor.
        var cam = p.GetComponentInChildren<Camera>();
        m_Player = cam != null ? cam.transform : p.transform;
    }

    bool IsNear(float d)
    {
        if (m_Player == null) return true;   // no player: keep the character visible
        Vector3 a = m_Player.position, b = transform.position;
        a.y = b.y = 0;
        return (a - b).sqrMagnitude < d * d;
    }

    void Update()
    {
        if (Time.time < m_NextCheck) return;
        m_NextCheck = Time.time + 0.2f;   // five checks per second are enough
        if (m_Player == null) { FindPlayer(); if (m_Player == null) return; }
        if (!m_Shown && IsNear(distance)) SetShown(true, fadeIn);
        else if (m_Shown && hideWhenFar && !IsNear(distance + 1f)) SetShown(false, false);
    }

    void SetShown(bool shown, bool fade)
    {
        StopFade();
        m_Shown = shown;
        foreach (var r in m_Renderers) if (r != null) r.enabled = shown;
        if (shown && fade && fadeMaterial != null && fadeDuration > 0f) m_Fade = StartCoroutine(Fade());
    }

    IEnumerator Fade()
    {
        // Swap in transparent copies of the materials (made once, then reused).
        foreach (var r in m_Renderers)
        {
            if (r == null) continue;
            var mats = r.sharedMaterials;
            m_Original[r] = mats;
            var copies = new Material[mats.Length];
            for (int i = 0; i < mats.Length; i++) copies[i] = FadeCopy(mats[i]);
            r.sharedMaterials = copies;
        }
        for (float t = 0f; t < fadeDuration; t += Time.deltaTime)
        {
            SetAlpha(t / fadeDuration);
            yield return null;
        }
        RestoreMaterials();
        m_Fade = null;
    }

    Material FadeCopy(Material original)
    {
        if (original == null) return null;
        if (m_FadeCopies.TryGetValue(original, out var copy)) return copy;
        copy = new Material(fadeMaterial) { name = original.name + " (fade)" };
        foreach (var n in k_TexNames)
            if (original.HasProperty(n) && original.GetTexture(n) != null) { copy.SetTexture("_BaseMap", original.GetTexture(n)); break; }
        Color c = Color.white;
        foreach (var n in k_ColorNames)
            if (original.HasProperty(n)) { c = original.GetColor(n); break; }
        c.a = 0f;
        copy.SetColor("_BaseColor", c);
        m_FadeCopies[original] = copy;
        return copy;
    }

    void SetAlpha(float a)
    {
        foreach (var copy in m_FadeCopies.Values)
        {
            var c = copy.GetColor("_BaseColor");
            c.a = a;
            copy.SetColor("_BaseColor", c);
        }
    }

    void RestoreMaterials()
    {
        foreach (var kv in m_Original) if (kv.Key != null) kv.Key.sharedMaterials = kv.Value;
        m_Original.Clear();
    }

    void StopFade()
    {
        if (m_Fade != null) { StopCoroutine(m_Fade); m_Fade = null; }
        RestoreMaterials();
    }

    void OnDisable() => StopFade();

    void OnDestroy()
    {
        foreach (var copy in m_FadeCopies.Values) if (copy != null) Destroy(copy);
        m_FadeCopies.Clear();
    }

#if UNITY_EDITOR
    // Adding the component (here or from the importer) finds or makes the transparent fade material.
    void Reset() => fadeMaterial = FindOrCreateFadeMaterial();

    void OnValidate() { if (fadeMaterial == null) fadeMaterial = FindFadeMaterial(); }   // only finds: assets can't be made here

    static Material FindFadeMaterial()
    {
        var ids = UnityEditor.AssetDatabase.FindAssets("M_AppearFade t:Material");
        return ids.Length > 0 ? UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(UnityEditor.AssetDatabase.GUIDToAssetPath(ids[0])) : null;
    }

    public static Material FindOrCreateFadeMaterial()
    {
        var found = FindFadeMaterial();
        if (found != null) return found;
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null || UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return null;
        var mat = new Material(shader) { name = "M_AppearFade" };
        // Transparent, alpha blended, still writing depth so the character's own parts sort correctly.
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 1f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        mat.SetOverrideTag("RenderType", "Transparent");
        // Next to the VRgarden prefabs: <VRgarden folder>/Prefab, else beside this script.
        string script = UnityEditor.AssetDatabase.GUIDToAssetPath(UnityEditor.AssetDatabase.FindAssets("AppearWhenPlayerNear t:MonoScript")[0]);
        string folder = System.IO.Path.GetDirectoryName(script).Replace('\\', '/');
        string prefabs = System.IO.Path.GetDirectoryName(folder).Replace('\\', '/') + "/Prefab";
        if (UnityEditor.AssetDatabase.IsValidFolder(prefabs)) folder = prefabs;
        UnityEditor.AssetDatabase.CreateAsset(mat, folder + "/M_AppearFade.mat");
        return mat;
    }
#endif

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.8f);
        const int n = 48;
        Vector3 c = transform.position, prev = c + new Vector3(distance, 0, 0);
        for (int i = 1; i <= n; i++)
        {
            float a = i * Mathf.PI * 2 / n;
            var p = c + new Vector3(Mathf.Cos(a) * distance, 0, Mathf.Sin(a) * distance);
            Gizmos.DrawLine(prev, p);
            prev = p;
        }
    }
}
