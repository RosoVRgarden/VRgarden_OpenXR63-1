#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/// <summary>
/// Move where a character's Timeline animation clips start, by Shift+clicking in the Scene view.
/// Choose the character and its Timeline asset, then either a single clip or all clips of that
/// character. Shift+click on the ground to place them (or type a position and press Apply).
/// </summary>
public class TimelineOffsetEditor : EditorWindow
{
    GameObject m_Character;
    TimelineAsset m_Timeline;
    PlayableDirector m_Director;          // found automatically: the director playing this timeline
    TimelineClip m_SelectedClip;
    bool m_ApplyToAllClips = true;

    bool m_SetFacing;
    float m_FacingY;
    Vector3 m_TargetWorld;                // shown and editable in the window
    bool m_HasTarget;                     // a position was applied (Shift+click or typed): new clips can get it too
    const string k_PrefMarkers = "VRgarden.ClipOffset.ShowMarkers";
    bool m_ShowMarkers;                   // clip starts and names in the Scene view (always shown while SHIFT is held)
    HashSet<TimelineClip> m_KnownClips;
    TimelineAsset m_KnownTimeline;
    double m_NextWatch;

    Vector3? m_Preview;                   // where Shift+click would land
    Vector2 m_Scroll;
    List<TimelineAsset> m_OtherTimelines; // other timelines that also animate this character

    struct ClipRef { public AnimationTrack track; public TimelineClip clip; public AnimationPlayableAsset asset; }

    [MenuItem("Tools/Animation/Character Offset Tool", false, -999994)]
    public static void ShowWindow() => GetWindow<TimelineOffsetEditor>("Character Offset Tool");

    // Hook into the Scene view whenever the window exists (also after recompiling or restarting Unity).
    void OnEnable()
    {
        m_ShowMarkers = EditorPrefs.GetBool(k_PrefMarkers, false);
        EditorApplication.update -= WatchNewClips;
        EditorApplication.update += WatchNewClips;
        SceneView.duringSceneGui += OnSceneGUI;
        // Opened with a character selected: fill in the character and its Timeline automatically.
        if (m_Character == null && m_Timeline == null)
            FillFromSelection();
    }

    /// <summary>
    /// Use the object selected in the Hierarchy: find the character (the selected object or one of its
    /// parents) that is bound to an Animation Track, and the Timeline / Playable Director that animates it.
    /// </summary>
    // Selecting a character in the Hierarchy (or any part of it) switches the tool to that character.
    // Other objects (a chair, a light…) are ignored, so the current character stays.
    void OnSelectionChange()
    {
        var selected = Selection.activeGameObject;
        if (selected == null || EditorUtility.IsPersistent(selected)) return;
        if (m_Character != null && selected.transform.IsChildOf(m_Character.transform)) return;   // same character
        if (FillFromSelection(true)) Repaint();
    }

    bool FillFromSelection() => FillFromSelection(false);

    /// <param name="onlyAnimated">True: only a character that a Timeline animates (nothing changes otherwise).</param>
    bool FillFromSelection(bool onlyAnimated)
    {
        var selected = Selection.activeGameObject;
        if (selected == null) return false;

        var directors = Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                              .Where(d => d.playableAsset is TimelineAsset).ToList();

        // 1. The selection (or a parent) is a character bound in a timeline.
        for (var t = selected.transform; t != null; t = t.parent)
        {
            foreach (var d in directors)
            {
                var tl = (TimelineAsset)d.playableAsset;
                foreach (var track in tl.GetOutputTracks().OfType<AnimationTrack>())
                {
                    var b = d.GetGenericBinding(track);
                    var boundGo = b is GameObject g ? g : b is Component c ? c.gameObject : null;
                    if (boundGo == t.gameObject)
                    {
                        m_Character = boundGo;
                        m_Timeline = tl;
                        m_Director = d;
                        m_SelectedClip = null;
                        m_OtherTimelines = directors.Where(o => o != d && o.playableAsset != null &&
                            ((TimelineAsset)o.playableAsset).GetOutputTracks().OfType<AnimationTrack>().Any(tr =>
                            { var ob = o.GetGenericBinding(tr); return (ob is GameObject og ? og : ob is Component oc ? oc.gameObject : null) == boundGo; }))
                            .Select(o => (TimelineAsset)o.playableAsset).Distinct().ToList();
                        SceneView.RepaintAll();
                        return true;
                    }
                }
            }
        }

        // 2. Not found in any timeline: still use it as the character (only when asked with Use Selected).
        if (onlyAnimated) return false;
        m_Character = selected;
        m_Timeline = null;          // no Timeline animates it: don't keep the previous character's one
        m_Director = null;
        m_SelectedClip = null;
        m_OtherTimelines = null;
        return true;
    }

    void OnDisable()
    {
        EditorApplication.update -= WatchNewClips;
        SceneView.duringSceneGui -= OnSceneGUI;
        m_Preview = null;
        SceneView.RepaintAll();
    }

    // ================================================================= window

    void OnGUI()
    {
        VRgardenStyles.Banner("Character Offset Tool", "Place where a character's Timeline clips start.");
        m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
        VRgardenStyles.BeginSection("Character", "The character and the Timeline that animates it.");
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(Selection.activeGameObject == null))
                if (GUILayout.Button(new GUIContent("Use Selected", "Fill in the character selected in the Hierarchy and the Timeline that animates it."), GUILayout.Width(100)))
                    FillFromSelection();
        }

        EditorGUI.BeginChangeCheck();
        m_Character = (GameObject)EditorGUILayout.ObjectField("Character", m_Character, typeof(GameObject), true);
        m_Timeline = (TimelineAsset)EditorGUILayout.ObjectField("Timeline Asset", m_Timeline, typeof(TimelineAsset), false);
        if (EditorGUI.EndChangeCheck())
        {
            m_SelectedClip = null;   // never keep a clip from another timeline/character
            m_OtherTimelines = null;
            m_Director = FindDirector();
        }
        if (m_Director == null && m_Timeline != null) m_Director = FindDirector();

        if (m_OtherTimelines != null && m_OtherTimelines.Count > 0 && m_Timeline != null)
        {
            EditorGUILayout.LabelField("This character is also animated in:", EditorStyles.miniLabel);
            foreach (var other in m_OtherTimelines.ToList())
                if (GUILayout.Button("Use " + other.name, EditorStyles.miniButton))
                {
                    m_OtherTimelines.Remove(other);
                    m_OtherTimelines.Add(m_Timeline);
                    m_Timeline = other;
                    m_SelectedClip = null;
                    m_Director = FindDirector();
                }
        }

        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.ObjectField(new GUIContent("Playable Director", "Found automatically: the director in the scene that plays this Timeline."), m_Director, typeof(PlayableDirector), true);
        VRgardenStyles.EndSection();

        if (m_Timeline == null || m_Character == null)
        {
            EditorGUILayout.HelpBox("Choose the character and its Timeline asset.", MessageType.Info);
            EditorGUILayout.EndScrollView();
            return;
        }
        if (m_Director == null)
        {
            EditorGUILayout.HelpBox("No Playable Director in the open scene uses this Timeline, so the character's tracks can't be found.", MessageType.Warning);
            EditorGUILayout.EndScrollView();
            return;
        }

        var clips = CharacterClips();
        if (clips.Count == 0)
        {
            EditorGUILayout.HelpBox($"'{m_Character.name}' has no animation clips in this Timeline (no Animation Track is bound to it).", MessageType.Warning);
            EditorGUILayout.EndScrollView();
            return;
        }

        VRgardenStyles.BeginSection("Clips", "Which clips move, and what the Scene view shows.");
        m_ApplyToAllClips = EditorGUILayout.ToggleLeft(new GUIContent($"Apply offset to all clips of {m_Character.name} ({clips.Count})",
            "Ticked: Shift+click (or typing a position) moves every clip of the character, and new clips dropped on its track (e.g. from the Animation Browser) get the same position" + (m_SetFacing ? " and facing" : "") + " straight away.\nUnticked: choose one clip below; only that one moves."), m_ApplyToAllClips);

        if (!m_ApplyToAllClips)
        {
            EditorGUILayout.Space();
            GUILayout.Label("Select a Clip to Modify:");
            foreach (var c in clips)
            {
                bool selected = c.clip == m_SelectedClip;
                if (GUILayout.Toggle(selected, $"{c.track.name} › {c.clip.displayName}", "Button") && !selected)
                {
                    m_SelectedClip = c.clip;
                    m_TargetWorld = ClipToWorld(c, c.asset.position);
                    m_FacingY = ClipFacingWorld(c);
                    SceneView.RepaintAll();
                }
            }
        }

        bool ready = m_ApplyToAllClips || m_SelectedClip != null;
        if (!ready) { VRgardenStyles.EndSection(); EditorGUILayout.EndScrollView(); return; }

        EditorGUILayout.Space(4);
        EditorGUI.BeginChangeCheck();
        m_ShowMarkers = EditorGUILayout.ToggleLeft(new GUIContent("Show clip starts in the Scene view", "A circle and the clip name where each clip starts. Off: they only show while you hold SHIFT."), m_ShowMarkers);
        if (EditorGUI.EndChangeCheck()) { EditorPrefs.SetBool(k_PrefMarkers, m_ShowMarkers); SceneView.RepaintAll(); }
        m_SetFacing = EditorGUILayout.ToggleLeft("Set facing direction", m_SetFacing);
        if (m_SetFacing)
            m_FacingY = EditorGUILayout.Slider("Facing (Y angle)", m_FacingY, 0f, 360f);
        VRgardenStyles.EndSection();

        VRgardenStyles.BeginSection("Clip Position");
        EditorGUILayout.HelpBox("Hold SHIFT and click in the Scene view to place the clip start.\nA circle shows where it will land (the character itself is ignored).\nAlternatively, you can set the position manually below.", MessageType.Info);
        GUILayout.Space(8);
        // Typing a value moves the clips straight away (no button).
        EditorGUI.BeginChangeCheck();
        m_TargetWorld = EditorGUILayout.Vector3Field("Position", Tidy(m_TargetWorld));
        if (EditorGUI.EndChangeCheck()) ApplyOffset(m_TargetWorld);
        VRgardenStyles.EndSection();

        EditorGUILayout.EndScrollView();
    }

    /// <summary>Rounded to the millimetre, so tiny float leftovers (8.9e-17) read as 0.</summary>
    static Vector3 Tidy(Vector3 v)
    {
        float R(float f) { float x = Mathf.Round(f * 1000f) / 1000f; return x == 0f ? 0f : x; }   // no "-0"
        return new Vector3(R(v.x), R(v.y), R(v.z));
    }

    // ============================================================ scene view

    void OnSceneGUI(SceneView sceneView)
    {
        if (m_Timeline == null || m_Character == null || m_Director == null) return;
        if (!m_ApplyToAllClips && m_SelectedClip == null) return;

        Event e = Event.current;

        // Only take over mouse clicks while SHIFT is held, so normal selection keeps working.
        if (e.type == EventType.Layout && e.shift)
            HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        // Update the preview only when the mouse moves or SHIFT changes (no constant repainting).
        if (e.type == EventType.MouseMove || e.type == EventType.MouseDrag ||
            e.type == EventType.KeyDown || e.type == EventType.KeyUp)
        {
            Vector3? before = m_Preview;
            m_Preview = e.shift ? RaycastIgnoringCharacter(e.mousePosition) : null;
            if (before != m_Preview || e.keyCode == KeyCode.LeftShift || e.keyCode == KeyCode.RightShift) sceneView.Repaint();
        }

        if (e.type == EventType.Repaint)
        {
            // Current clip starts (the ones that will move in orange): when switched on, or while SHIFT is held.
            if (m_ShowMarkers || e.shift)
            {
                var clips = CharacterClips();
                // One name only, so the labels don't pile up: the selected clip, or else the first one on the Timeline.
                var named = !m_ApplyToAllClips && m_SelectedClip != null ? m_SelectedClip
                          : clips.OrderBy(x => x.clip.start).Select(x => x.clip).FirstOrDefault();
                foreach (var c in clips)
                {
                    bool sel = m_ApplyToAllClips || c.clip == m_SelectedClip;
                    Vector3 p = ClipToWorld(c, c.asset.position);
                    Handles.color = sel ? new Color(1f, 0.6f, 0.1f, 0.9f) : new Color(1f, 1f, 1f, 0.4f);
                    Handles.DrawWireDisc(p, Vector3.up, 0.25f);
                    if (c.clip == named) Handles.Label(p + Vector3.up * 0.1f, c.clip.displayName);
                }
            }

            if (m_Preview.HasValue && e.shift)
            {
                Handles.color = new Color(1f, 0.5f, 0f, 0.7f);
                Handles.DrawSolidDisc(m_Preview.Value, Vector3.up, 0.3f);
                if (m_SetFacing)
                    Handles.ArrowHandleCap(0, m_Preview.Value, Quaternion.Euler(0f, m_FacingY, 0f), 0.8f, EventType.Repaint);
            }
        }

        if (e.type == EventType.MouseDown && e.button == 0 && e.shift)
        {
            var hit = RaycastIgnoringCharacter(e.mousePosition);
            if (hit.HasValue)
            {
                m_TargetWorld = hit.Value;
                ApplyOffset(hit.Value);
                Repaint();
                e.Use();
            }
        }
    }

    Vector3? RaycastIgnoringCharacter(Vector2 mouse)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(mouse);
        foreach (var h in Physics.RaycastAll(ray, 1000f).OrderBy(h => h.distance))
            if (!h.transform.IsChildOf(m_Character.transform))
                return h.point;
        return null;
    }

    // ============================================================== apply

    // ========================================================= new clips

    void WatchNewClips()
    {
        if (EditorApplication.timeSinceStartup < m_NextWatch || EditorApplication.isPlayingOrWillChangePlaymode) return;
        m_NextWatch = EditorApplication.timeSinceStartup + 0.25;
        if (m_Timeline == null || m_Character == null || m_Director == null) { m_KnownClips = null; return; }
        var clips = CharacterClips();
        if (m_KnownClips == null || m_KnownTimeline != m_Timeline)
        {
            m_KnownClips = new HashSet<TimelineClip>(clips.Select(c => c.clip));
            m_KnownTimeline = m_Timeline;
            return;
        }
        var added = clips.Where(c => !m_KnownClips.Contains(c.clip)).ToList();
        foreach (var c in clips) m_KnownClips.Add(c.clip);
        if (added.Count > 0 && m_ApplyToAllClips && m_HasTarget) ApplyTo(added, m_TargetWorld, "new clip");
    }

    void ApplyOffset(Vector3 worldPosition)
    {
        var targets = CharacterClips().Where(c => m_ApplyToAllClips || c.clip == m_SelectedClip).ToList();
        if (targets.Count == 0)
        {
            Debug.LogWarning("Character Offset Tool: no clip selected.");
            return;
        }

        m_HasTarget = true;
        m_TargetWorld = Tidy(worldPosition);   // new clips get the same position
        ApplyTo(targets, worldPosition, m_ApplyToAllClips ? null : targets[0].clip.displayName);
        // From now on, only clips added after this point count as new.
        m_KnownClips = new HashSet<TimelineClip>(CharacterClips().Select(c => c.clip));
        m_KnownTimeline = m_Timeline;
    }

    void ApplyTo(List<ClipRef> targets, Vector3 worldPosition, string what)
    {
        // The offsets live on each clip's AnimationPlayableAsset (a sub-asset of the timeline):
        // record and dirty those, so Undo works and the change is saved.
        var objects = new List<Object> { m_Timeline };
        objects.AddRange(targets.Select(t => (Object)t.asset));
        Undo.RecordObjects(objects.ToArray(), "Move Timeline clip offset");

        foreach (var c in targets)
        {
            c.asset.position = WorldToClip(c, worldPosition);
            if (m_SetFacing)
                c.asset.rotation = WorldFacingToClip(c, m_FacingY);
            EditorUtility.SetDirty(c.asset);
        }
        EditorUtility.SetDirty(m_Timeline);

        // Show the result straight away in the Timeline window and the scene.
        TimelineEditor.Refresh(RefreshReason.ContentsModified);
        if (m_Director != null) m_Director.Evaluate();
        SceneView.RepaintAll();

        Debug.Log(what == null
            ? $"Character Offset Tool: moved {targets.Count} clip(s) of {m_Character.name} to {worldPosition}"
            : what == "new clip" ? $"Character Offset Tool: placed new clip '{targets[0].clip.displayName}' at {worldPosition}"
            : $"Character Offset Tool: moved '{what}' to {worldPosition}");
    }

    // ========================================================= helpers

    PlayableDirector FindDirector()
    {
        if (m_Timeline == null) return null;
        var directors = Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                              .Where(d => d.playableAsset == m_Timeline).ToList();
        if (m_Character != null)
        {
            // Prefer the director that actually binds this character.
            var binding = directors.FirstOrDefault(d => m_Timeline.GetOutputTracks().Any(t => IsBoundToCharacter(d, t)));
            if (binding != null) return binding;
        }
        return directors.FirstOrDefault();
    }

    bool IsBoundToCharacter(PlayableDirector d, TrackAsset track)
    {
        if (m_Character == null || d == null) return false;
        var b = d.GetGenericBinding(track);
        if (b is GameObject go) return go == m_Character;
        if (b is Component comp) return comp.gameObject == m_Character;
        return false;
    }

    /// <summary>Clips on the main Animation Tracks bound to the chosen character.</summary>
    List<ClipRef> CharacterClips()
    {
        var list = new List<ClipRef>();
        if (m_Timeline == null || m_Director == null) return list;
        foreach (var track in m_Timeline.GetOutputTracks().OfType<AnimationTrack>())
        {
            if (track.isSubTrack) continue;               // override sub-tracks follow their parent's offsets
            if (!IsBoundToCharacter(m_Director, track)) continue;
            foreach (var clip in track.GetClips())
                if (clip.asset is AnimationPlayableAsset a)
                    list.Add(new ClipRef { track = track, clip = clip, asset = a });
        }
        return list;
    }

    // Clip offsets are relative to the track's space (the track offset, or the character's scene
    // position when the track uses "Apply Scene Offsets"), which itself is in the character's parent space.
    void TrackSpace(AnimationTrack track, out Vector3 basePos, out Quaternion baseRot, out Transform parent)
    {
        parent = m_Character.transform.parent;
        if (track.trackOffset == TrackOffset.ApplySceneOffsets)
        {
            basePos = m_Character.transform.localPosition;
            baseRot = m_Character.transform.localRotation;
        }
        else
        {
            basePos = track.position;
            baseRot = track.rotation;
        }
    }

    Vector3 WorldToClip(ClipRef c, Vector3 world)
    {
        TrackSpace(c.track, out var bp, out var br, out var parent);
        Vector3 local = parent != null ? parent.InverseTransformPoint(world) : world;
        return Quaternion.Inverse(br) * (local - bp);
    }

    Vector3 ClipToWorld(ClipRef c, Vector3 clipPos)
    {
        TrackSpace(c.track, out var bp, out var br, out var parent);
        Vector3 local = bp + br * clipPos;
        return parent != null ? parent.TransformPoint(local) : local;
    }

    Quaternion WorldFacingToClip(ClipRef c, float worldY)
    {
        TrackSpace(c.track, out _, out var br, out var parent);
        Quaternion world = Quaternion.Euler(0f, worldY, 0f);
        Quaternion local = parent != null ? Quaternion.Inverse(parent.rotation) * world : world;
        return Quaternion.Inverse(br) * local;
    }

    float ClipFacingWorld(ClipRef c)
    {
        TrackSpace(c.track, out _, out var br, out var parent);
        Quaternion local = br * c.asset.rotation;
        Quaternion world = parent != null ? parent.rotation * local : local;
        return Mathf.Repeat(world.eulerAngles.y, 360f);
    }
}
#endif