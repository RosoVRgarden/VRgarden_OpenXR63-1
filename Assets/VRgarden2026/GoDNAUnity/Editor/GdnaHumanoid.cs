// A Humanoid (Mecanim) avatar for the assembled character, from Unreal's humanoid bone names (the same names
// the GoDNA exporter's compatibility check looks for).
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GoDNA.UnityImport.Editor
{
    internal static class GdnaHumanoid
    {
        /// Mecanim bone name -> Unreal bone name.
        public static IEnumerable<(string human, string bone)> Mapping()
        {
            // MetaHuman has five spine bones; Mecanim takes three.
            yield return ("Hips", "pelvis");
            yield return ("Spine", "spine_01");
            yield return ("Chest", "spine_03");
            yield return ("UpperChest", "spine_05");
            yield return ("Neck", "neck_01");
            yield return ("Head", "head");
            yield return ("LeftEye", "FACIAL_L_Eye");
            yield return ("RightEye", "FACIAL_R_Eye");
            yield return ("Jaw", "FACIAL_C_Jaw");
            foreach (var (side, s) in new[] { ("Left", "_l"), ("Right", "_r") })
            {
                yield return (side + "Shoulder", "clavicle" + s);
                yield return (side + "UpperArm", "upperarm" + s);
                yield return (side + "LowerArm", "lowerarm" + s);
                yield return (side + "Hand", "hand" + s);
                yield return (side + "UpperLeg", "thigh" + s);
                yield return (side + "LowerLeg", "calf" + s);
                yield return (side + "Foot", "foot" + s);
                yield return (side + "Toes", "ball" + s);
                foreach (var (finger, ue) in new[] { ("Thumb", "thumb"), ("Index", "index"), ("Middle", "middle"), ("Ring", "ring"), ("Little", "pinky") })
                {
                    yield return ($"{side} {finger} Proximal", $"{ue}_01{s}");
                    yield return ($"{side} {finger} Intermediate", $"{ue}_02{s}");
                    yield return ($"{side} {finger} Distal", $"{ue}_03{s}");
                }
            }
        }

        public static void Setup(GdnaBuildContext ctx, GameObject character, Dictionary<string, Transform> bones)
        {
            var human = Mapping()
                .Where(p => bones.ContainsKey(p.bone))
                .Select(p => new HumanBone { humanName = p.human, boneName = p.bone, limit = new HumanLimit { useDefaultValues = true } })
                .ToArray();
            // MetaHumans rest in an A-pose, but Mecanim reads the skeleton below as its T-pose. Pose the arms
            // straight out to the sides just while the description is made, then put them back.
            var all = character.GetComponentsInChildren<Transform>(true);
            var rest = all.Select(t => t.localRotation).ToArray();
            PoseArmsT(character.transform, bones);
            PoseLegsStraight(character.transform, bones);
            var skeleton = all
                .Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale })
                .ToArray();
            for (int i = 0; i < all.Length; i++) all[i].localRotation = rest[i];
            var description = new HumanDescription
            {
                human = human,
                skeleton = skeleton,
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
            };
            var avatar = AvatarBuilder.BuildHumanAvatar(character, description);
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                Debug.LogWarning("[GoDNA] Could not build a Humanoid avatar (see the Console for Unity's reason); the character keeps a Generic rig.");
                return;
            }
            avatar.name = ctx.Manifest.Name + "_Avatar";
            avatar = ctx.SaveAsset(avatar, avatar.name + ".asset");
            var animator = character.GetComponent<Animator>();
            if (animator == null) animator = character.AddComponent<Animator>();
            animator.avatar = avatar;
        }

        /// Upper arm, forearm and hand each pointed straight out to the character's side, level (a T-pose).
        static void PoseArmsT(Transform root, Dictionary<string, Transform> bones)
        {
            foreach (var s in new[] { "_l", "_r" })
            {
                if (!bones.TryGetValue("upperarm" + s, out var upper)) continue;
                float side = Mathf.Sign(root.InverseTransformPoint(upper.position).x);
                var outward = root.TransformDirection(new Vector3(side, 0f, 0f));
                Align(bones, "upperarm" + s, "lowerarm" + s, outward);
                Align(bones, "lowerarm" + s, "hand" + s, outward);
                Align(bones, "hand" + s, "middle_01" + s, outward);
            }
        }

        /// Legs straight down and parallel, feet pointing straight ahead (they keep their downward tilt).
        static void PoseLegsStraight(Transform root, Dictionary<string, Transform> bones)
        {
            var down = -root.up;
            foreach (var s in new[] { "_l", "_r" })
            {
                Align(bones, "thigh" + s, "calf" + s, down);
                Align(bones, "calf" + s, "foot" + s, down);
                if (bones.TryGetValue("foot" + s, out var foot) && bones.TryGetValue("ball" + s, out var ball))
                {
                    var d = root.InverseTransformDirection(ball.position - foot.position);
                    float flat = new Vector2(d.x, d.z).magnitude;
                    Align(bones, "foot" + s, "ball" + s, root.TransformDirection(new Vector3(0f, d.y, flat)));
                }
            }
        }

        static void Align(Dictionary<string, Transform> bones, string from, string to, Vector3 direction)
        {
            if (!bones.TryGetValue(from, out var a) || !bones.TryGetValue(to, out var b)) return;
            a.rotation = Quaternion.FromToRotation(b.position - a.position, direction) * a.rotation;
        }
    }
}
