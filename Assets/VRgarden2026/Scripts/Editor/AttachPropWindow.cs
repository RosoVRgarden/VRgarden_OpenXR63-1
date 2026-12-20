using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/// <summary>
/// Tools › VRgarden › Attach Prop to Hand.
/// Choose a Timeline animation clip: select the clip, the character's track (in the Timeline window)
/// or the character itself (in the Hierarchy), or drop its animation here,
/// a prop (a knife, a cup…) and a hand. The prop is parented to the character's hand bone, so it follows
/// the animation, and an Activation track shows it only while that clip plays.
/// </summary>
public class AttachPropWindow : EditorWindow
{
    enum Hand { Right, Left }
    enum Placement { SnapToHand, KeepWhereItIs }

    PlayableDirector m_Director;
    TimelineAsset m_Timeline;
    TimelineClip m_Clip;
    AnimationTrack m_Track;
    AnimationClip m_DroppedClip;
    GameObject m_Prop;
    Hand m_Hand = Hand.Right;
    Placement m_Placement = Placement.SnapToHand;
    bool m_OnlyDuringClip = true;
    string m_Message;
    MessageType m_MessageType;

    [MenuItem("Tools/Animation/Attach Prop to Hand", false, -999997)]
    static void Open()
    {
        var w = GetWindow<AttachPropWindow>("Attach Prop to Hand");
        w.minSize = new Vector2(360, 330);
        w.UseSelectedClip(false);
    }

    void OnFocus() { if (m_Clip == null) UseSelectedClip(false); }
    void OnSelectionChange() => UseSelectedClip(false);   // follows the clip, track or character you select

    // ------------------------------------------------------------------ UI

    void OnGUI()
    {
        // After a script reload, or if the clip was deleted, the stored clip has no track any more.
        if (m_Clip != null && m_Clip.GetParentTrack() == null) { m_Clip = null; m_Track = null; UseSelectedClip(false); }
        VRgardenStyles.Banner("Attach Prop to Hand");

        // 1. clip
        VRgardenStyles.BeginSection("1. Select a Timeline clip", "Select the character (Hierarchy), its track or one of its clips (Timeline window).");
        using (new EditorGUILayout.HorizontalScope())
        {
            var clips = m_Clip != null ? m_Clip.GetParentTrack().GetClips().OrderBy(c => c.start).ToArray() : new TimelineClip[0];
            if (clips.Length > 1)
            {
                // Several clips on the character's track: pick one.
                int i = System.Array.IndexOf(clips, m_Clip);
                int n = EditorGUILayout.Popup(i, clips.Select(ClipLabel).ToArray());
                if (n != i && n >= 0) SetClip(clips[n], m_Director);
            }
            else EditorGUILayout.LabelField(m_Clip != null ? ClipLabel(m_Clip) : "none: select the character or its clip", EditorStyles.textField);
            if (GUILayout.Button(new GUIContent("Use selected", "The clip or track selected in the Timeline window, or the character selected in the Hierarchy."), GUILayout.Width(95))) UseSelectedClip(true);
        }
        GUILayout.Space(6);
        EditorGUI.BeginChangeCheck();
        m_DroppedClip = (AnimationClip)EditorGUILayout.ObjectField(new GUIContent("…or drop its animation", "Drop the animation clip (e.g. from the Animation Browser): the tool finds it on the Timeline open in the Timeline window."), m_DroppedClip, typeof(AnimationClip), false);
        if (EditorGUI.EndChangeCheck() && m_DroppedClip != null) FindClip(m_DroppedClip);
        Animator animator = CharacterAnimator();
        if (m_Clip != null)
            EditorGUILayout.LabelField("Character: " + (animator != null ? animator.name : "track not bound"), EditorStyles.miniLabel);
        VRgardenStyles.EndSection();

        // 2. prop and hand
        VRgardenStyles.BeginSection("2. Choose prop and hand");
        m_Prop = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Prop", "An object in the scene, or a prefab/model from the Project window (a copy is placed in the scene)."), m_Prop, typeof(GameObject), true);
        m_Hand = (Hand)EditorGUILayout.EnumPopup("Hand", m_Hand);
        m_Placement = (Placement)EditorGUILayout.EnumPopup(new GUIContent("Placement",
            "Snap To Hand: the prop's pivot goes to the hand (then rotate it into the grip).\nKeep Where It Is: place the prop in the hand yourself first (scrub the Timeline to a frame where the hand holds it), then attach."), m_Placement);
        GUILayout.Space(8);
        m_OnlyDuringClip = EditorGUILayout.ToggleLeft(new GUIContent("Show the prop only during this clip", "Adds an Activation track for the prop with the clip's start and end."), m_OnlyDuringClip);
        VRgardenStyles.EndSection();

        GUILayout.Space(4);
        Transform hand = HandBone(animator);
        bool ready = m_Clip != null && animator != null && hand != null && m_Prop != null;
        using (new EditorGUI.DisabledScope(!ready))
            if (GUILayout.Button("Attach to " + m_Hand.ToString().ToLower() + " hand", GUILayout.Height(30))) Attach(animator, hand);
        if (m_Clip != null && animator != null && hand == null)
            EditorGUILayout.HelpBox("No " + m_Hand.ToString().ToLower() + " hand bone found. The character should be Humanoid (or have a bone called hand_r / hand_l).", MessageType.Warning);
        if (!string.IsNullOrEmpty(m_Message)) EditorGUILayout.HelpBox(m_Message, m_MessageType);

        DrawAttachedProps(animator);
    }

    /// <summary>Props already in the character's hands (and props shown by Activation tracks), each with a Select button.</summary>
    void DrawAttachedProps(Animator animator)
    {
        var props = new List<GameObject>();
        if (animator != null)
            foreach (var bone in new[] { HandBoneFor(animator, Hand.Right), HandBoneFor(animator, Hand.Left) })
                if (bone != null) foreach (Transform child in bone) if (child.GetComponentInChildren<Renderer>(true) != null && !IsBone(child)) props.Add(child.gameObject);
        if (m_Timeline != null && m_Director != null)
            foreach (var t in m_Timeline.GetOutputTracks().OfType<ActivationTrack>())
                if (m_Director.GetGenericBinding(t) is GameObject go && !props.Contains(go)) props.Add(go);
        if (props.Count == 0) return;

        GUILayout.Space(6);
        VRgardenStyles.BeginSection("Props on this character", "Click Select to rotate or move a prop in the Scene view.");
        foreach (var go in props)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string where = go.transform.parent != null ? go.transform.parent.name : "scene";
                GUILayout.Label(new GUIContent(go.name + "  (" + where + ")", "Click Select to rotate or move it in the Scene view."));
                if (GUILayout.Button("Select", GUILayout.Width(60)))
                {
                    Selection.activeGameObject = go;
                    EditorGUIUtility.PingObject(go);   // opens the Hierarchy down to the hand
                    SceneView.FrameLastActiveSceneView();
                }
            }
        }
        VRgardenStyles.EndSection();
    }

    static bool IsBone(Transform t) => t.GetComponent<Renderer>() == null && t.childCount > 0 && t.GetComponentsInChildren<Renderer>(true).Length == 0;

    // ------------------------------------------------------------------ find the clip

    static string ClipLabel(TimelineClip c) => c.displayName.Replace("/", "∕") + "  (" + c.start.ToString("0.0") + " – " + c.end.ToString("0.0") + " s)";

    // 1. a clip selected in the Timeline window, 2. a selected track, 3. the character selected in the Hierarchy.
    void UseSelectedClip(bool report)
    {
        var sel = TimelineEditor.selectedClips;
        var clip = sel != null ? sel.FirstOrDefault(c => c.asset is AnimationPlayableAsset) : null;
        if (clip != null) { SetClip(clip, TimelineEditor.inspectedDirector); return; }

        var director = TimelineEditor.inspectedDirector;
        var track = Selection.objects.OfType<AnimationTrack>().FirstOrDefault();
        if (track == null && Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject))
            track = TrackOfCharacter(Selection.activeGameObject, ref director);
        if (track != null)
        {
            if (!report && track == m_Track && m_Clip != null) return;   // same character (e.g. its prop selected): keep the chosen clip
            var best = ClipAtPlayhead(track, director);
            if (best != null)
            {
                if (best != m_Clip) SetClip(best, director);
                return;
            }
            if (report) Say("'" + track.name + "' has no animation clip yet.", MessageType.Info);
            return;
        }
        if (report) Say("Select the character (in the Hierarchy or its track in the Timeline window), or one of its clips.", MessageType.Info);
    }

    /// <summary>The animation track a character is bound to: on the Timeline open in the Timeline window first, otherwise any Timeline in the scene.</summary>
    static AnimationTrack TrackOfCharacter(GameObject go, ref PlayableDirector director)
    {
        var animator = go.GetComponentInParent<Animator>();
        if (animator == null) return null;
        var open = director;
        var directors = new List<PlayableDirector>();
        if (open != null) directors.Add(open);
        directors.AddRange(Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(d => d != open));
        foreach (var d in directors)
        {
            var timeline = d.playableAsset as TimelineAsset;
            if (timeline == null) continue;
            foreach (var t in timeline.GetOutputTracks().OfType<AnimationTrack>().Where(t => !t.isSubTrack))
            {
                var b = d.GetGenericBinding(t);
                if (b == animator || (b is GameObject g && g == animator.gameObject)) { director = d; return t; }
            }
        }
        return null;
    }

    /// <summary>The clip under the Timeline playhead, or else the first one (override tracks included).</summary>
    static TimelineClip ClipAtPlayhead(AnimationTrack track, PlayableDirector director)
    {
        var clips = track.GetClips().Concat(track.GetChildTracks().SelectMany(t => t.GetClips()))
                         .Where(c => c.asset is AnimationPlayableAsset).OrderBy(c => c.start).ToList();
        if (clips.Count == 0) return null;
        double time = director != null ? director.time : 0;
        return clips.FirstOrDefault(c => time >= c.start && time < c.end) ?? clips[0];
    }

    void FindClip(AnimationClip anim)
    {
        var director = TimelineEditor.inspectedDirector;
        var timeline = director != null ? director.playableAsset as TimelineAsset : TimelineEditor.inspectedAsset;
        if (timeline == null) { Say("Open the Timeline in the Timeline window first.", MessageType.Info); return; }
        var found = timeline.GetOutputTracks().OfType<AnimationTrack>().SelectMany(t => t.GetClips())
                            .Where(c => c.asset is AnimationPlayableAsset a && a.clip == anim).ToList();
        if (found.Count == 0) { Say("'" + anim.name + "' is not on the Timeline '" + timeline.name + "'. Drag it onto a track first.", MessageType.Info); return; }
        SetClip(found[0], director);
        if (found.Count > 1) Say("'" + anim.name + "' is " + found.Count + " times on the Timeline: the first one is used. Select one in the Timeline window and press Use selected to choose.", MessageType.Info);
    }

    void SetClip(TimelineClip clip, PlayableDirector director)
    {
        m_Clip = clip;
        m_Track = clip.GetParentTrack() as AnimationTrack;
        while (m_Track != null && m_Track.isSubTrack) m_Track = m_Track.parent as AnimationTrack;   // override tracks: use the parent's binding
        m_Timeline = clip.GetParentTrack().timelineAsset;
        m_Director = director != null && director.playableAsset == m_Timeline ? director
                   : Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(d => d.playableAsset == m_Timeline);
        m_Message = null;
        Repaint();
    }

    Animator CharacterAnimator()
    {
        if (m_Clip == null || m_Track == null || m_Director == null) return null;
        var b = m_Director.GetGenericBinding(m_Track);
        if (b is Animator a) return a;
        if (b is GameObject go) return go.GetComponent<Animator>();
        return null;
    }

    Transform HandBone(Animator animator) => HandBoneFor(animator, m_Hand);

    static Transform HandBoneFor(Animator animator, Hand handSide)
    {
        if (animator == null) return null;
        if (animator.isHuman)
        {
            var bone = animator.GetBoneTransform(handSide == Hand.Right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            if (bone != null) return bone;
        }
        string[] names = handSide == Hand.Right ? new[] { "hand_r", "righthand", "hand.r", "r_hand", "mixamorig:righthand" } : new[] { "hand_l", "lefthand", "hand.l", "l_hand", "mixamorig:lefthand" };
        return animator.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => names.Contains(t.name.ToLowerInvariant()));
    }

    // ------------------------------------------------------------------ attach

    void Attach(Animator animator, Transform hand)
    {
        GameObject prop = m_Prop;
        if (EditorUtility.IsPersistent(prop))   // a prefab or model: place a copy in the scene
        {
            prop = PrefabUtility.InstantiatePrefab(m_Prop, animator.gameObject.scene) as GameObject ?? Object.Instantiate(m_Prop);
            prop.name = m_Prop.name;
            Undo.RegisterCreatedObjectUndo(prop, "Attach prop");
            if (m_Placement == Placement.KeepWhereItIs) prop.transform.position = hand.position;
        }

        Undo.SetTransformParent(prop.transform, hand, "Attach prop to hand");
        if (m_Placement == Placement.SnapToHand)
        {
            Undo.RecordObject(prop.transform, "Attach prop to hand");
            prop.transform.localPosition = Vector3.zero;
            prop.transform.localRotation = Quaternion.identity;
        }
        // A static prop would not follow the hand.
        foreach (var t in prop.GetComponentsInChildren<Transform>(true)) if (t.gameObject.isStatic) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
        // A physics prop must not fall out of the hand.
        foreach (var rb in prop.GetComponentsInChildren<Rigidbody>(true)) { Undo.RecordObject(rb, "Attach prop"); rb.isKinematic = true; }

        string extra = "";
        if (m_OnlyDuringClip)
        {
            Undo.RegisterCompleteObjectUndo(m_Timeline, "Prop activation track");
            string trackName = prop.name + " (" + m_Hand.ToString().ToLower() + " hand)";
            var track = m_Timeline.GetOutputTracks().OfType<ActivationTrack>().FirstOrDefault(t => m_Director.GetGenericBinding(t) == prop)
                        ?? m_Timeline.CreateTrack<ActivationTrack>(null, trackName);
            track.postPlaybackState = ActivationTrack.PostPlaybackState.Inactive;
            var shown = track.CreateDefaultClip();
            shown.start = m_Clip.start;
            shown.duration = m_Clip.duration;
            shown.displayName = m_Clip.displayName;
            Undo.RecordObject(m_Director, "Prop activation track");
            m_Director.SetGenericBinding(track, prop);
            EditorUtility.SetDirty(m_Timeline);
            EditorUtility.SetDirty(m_Director);
            extra = " Activation track '" + track.name + "' shows it from " + m_Clip.start.ToString("0.0") + " to " + m_Clip.end.ToString("0.0") + " s.";
        }

        TimelineEditor.Refresh(RefreshReason.ContentsAddedOrRemoved);
        if (m_Director != null) m_Director.Evaluate();
        Selection.activeGameObject = prop;   // ready to rotate it into the grip
        Say("'" + prop.name + "' is attached to " + hand.name + "." + extra + "\nScrub the Timeline and rotate / move the prop (it's selected) until it sits in the hand.", MessageType.Info);
    }

    void Say(string text, MessageType type) { m_Message = text; m_MessageType = type; Repaint(); }
}
