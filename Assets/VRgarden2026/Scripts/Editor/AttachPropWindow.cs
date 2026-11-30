using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

/// <summary>
/// Tools › VRgarden › Attach Prop to Hand.
/// Choose a Timeline animation clip (select it in the Timeline window, or drop its animation here),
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

    [MenuItem("Tools/Animation/Attach Prop to Hand", false, 1001)]
    static void Open()
    {
        var w = GetWindow<AttachPropWindow>("Attach Prop to Hand");
        w.minSize = new Vector2(360, 330);
        w.UseSelectedClip(false);
    }

    void OnFocus() { if (m_Clip == null) UseSelectedClip(false); }

    // ------------------------------------------------------------------ UI

    void OnGUI()
    {
        GUILayout.Label("Attach Prop to Hand", new GUIStyle(EditorStyles.boldLabel) { fontSize = 15 });
        EditorGUILayout.LabelField("The prop follows the hand and is shown only while the clip plays.", EditorStyles.wordWrappedMiniLabel);
        GUILayout.Space(4);

        // 1. clip
        EditorGUILayout.LabelField("1. Timeline clip", EditorStyles.boldLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField(m_Clip != null ? m_Clip.displayName + "  (" + m_Clip.start.ToString("0.0") + " – " + m_Clip.end.ToString("0.0") + " s)" : "none", EditorStyles.textField);
            if (GUILayout.Button(new GUIContent("Use selected", "The clip selected in the Timeline window."), GUILayout.Width(95))) UseSelectedClip(true);
        }
        EditorGUI.BeginChangeCheck();
        m_DroppedClip = (AnimationClip)EditorGUILayout.ObjectField(new GUIContent("…or drop its animation", "Drop the animation clip (e.g. from the Animation Browser): the tool finds it on the Timeline open in the Timeline window."), m_DroppedClip, typeof(AnimationClip), false);
        if (EditorGUI.EndChangeCheck() && m_DroppedClip != null) FindClip(m_DroppedClip);
        Animator animator = CharacterAnimator();
        if (m_Clip != null)
            EditorGUILayout.LabelField("Character: " + (animator != null ? animator.name : "track not bound"), EditorStyles.miniLabel);

        // 2. prop and hand
        GUILayout.Space(4);
        EditorGUILayout.LabelField("2. Prop and hand", EditorStyles.boldLabel);
        m_Prop = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Prop", "An object in the scene, or a prefab/model from the Project window (a copy is placed in the scene)."), m_Prop, typeof(GameObject), true);
        m_Hand = (Hand)EditorGUILayout.EnumPopup("Hand", m_Hand);
        m_Placement = (Placement)EditorGUILayout.EnumPopup(new GUIContent("Placement",
            "Snap To Hand: the prop's pivot goes to the hand (then rotate it into the grip).\nKeep Where It Is: place the prop in the hand yourself first (scrub the Timeline to a frame where the hand holds it), then attach."), m_Placement);
        m_OnlyDuringClip = EditorGUILayout.ToggleLeft(new GUIContent("Show the prop only during this clip", "Adds an Activation track for the prop with the clip's start and end."), m_OnlyDuringClip);

        GUILayout.Space(6);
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
        EditorGUILayout.LabelField("Props on this character", EditorStyles.boldLabel);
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
    }

    static bool IsBone(Transform t) => t.GetComponent<Renderer>() == null && t.childCount > 0 && t.GetComponentsInChildren<Renderer>(true).Length == 0;

    // ------------------------------------------------------------------ find the clip

    void UseSelectedClip(bool report)
    {
        var sel = TimelineEditor.selectedClips;
        var clip = sel != null ? sel.FirstOrDefault(c => c.asset is AnimationPlayableAsset) : null;
        if (clip == null) { if (report) Say("Select an animation clip in the Timeline window first.", MessageType.Info); return; }
        SetClip(clip, TimelineEditor.inspectedDirector);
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
