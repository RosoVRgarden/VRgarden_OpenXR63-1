// Builds a character prefab from a GoDNA export copied into Assets/.
// Select the .gdna in the Project window, then Assets > GoDNA > Build Character Prefab (also on the right-click menu).
//
// Stage 1: body, face and clothes on one skeleton, materials and textures, hair cards on the head bone, a
// Humanoid avatar. Not yet: the ARKit blend shape bake, skin weights for the cards (eyebrows don't follow the face).
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GoDNA.UnityImport.Editor
{
    public class GdnaBuildContext
    {
        public readonly GdnaManifest Manifest;
        public readonly string Root;        // the export folder, e.g. Assets/Characters/one
        public readonly string Generated;   // <Root>/Generated: meshes, materials and textures the builder makes
        public readonly GdnaMaterials Materials;

        public GdnaBuildContext(GdnaManifest manifest, string root)
        {
            Manifest = manifest;
            Root = root;
            Generated = root + "/Generated";
            if (!AssetDatabase.IsValidFolder(Generated)) AssetDatabase.CreateFolder(root, "Generated");
            Materials = new GdnaMaterials(this);
        }

        public string FullPath(string rel) => Root + "/" + rel;

        public Texture2D Texture(string rel) =>
            string.IsNullOrEmpty(rel) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(FullPath(rel));

        /// Saves into Generated/, overwriting a previous build's asset in place so references to it survive.
        public T SaveAsset<T>(T obj, string fileName) where T : Object
        {
            string path = Generated + "/" + Sanitize(fileName);
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null && !(obj is Avatar))
            {
                EditorUtility.CopySerialized(obj, existing);
                existing.name = Path.GetFileNameWithoutExtension(path);
                return existing;
            }
            if (existing != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        public static string Sanitize(string name) =>
            new string(name.Select(c => char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-' ? c : '_').ToArray());
    }

    public static class GdnaCharacterBuilder
    {
        const string Menu = "Assets/GoDNA/";

        [MenuItem(Menu + "Build Character Prefab", true)]
        static bool CanBuild() => SelectedManifest() != null;

        [MenuItem(Menu + "Build Character Prefab", false, 2000)]
        static void BuildSelected() => Build(SelectedManifest());

        [MenuItem(Menu + "Reapply Import Settings", true)]
        static bool CanReimport() => SelectedManifest() != null;

        /// For an export copied in before this package: re-imports its textures and FBX with the manifest's settings.
        [MenuItem(Menu + "Reapply Import Settings", false, 2001)]
        static void Reimport()
        {
            string root = Path.GetDirectoryName(SelectedManifest()).Replace('\\', '/');
            foreach (var sub in new[] { "textures", "meshes" })
                if (AssetDatabase.IsValidFolder(root + "/" + sub))
                    AssetDatabase.ImportAsset(root + "/" + sub, ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        }

        static string SelectedManifest()
        {
            string p = Selection.activeObject != null ? AssetDatabase.GetAssetPath(Selection.activeObject) : null;
            return p != null && p.EndsWith(".gdna") ? p : null;
        }

        public static GameObject Build(string gdnaPath)
        {
            var m = GdnaManifest.Load(gdnaPath);
            var ctx = new GdnaBuildContext(m, Path.GetDirectoryName(gdnaPath).Replace('\\', '/'));
            Report(m);

            var character = new GameObject(m.Name);
            try
            {
                Progress("Body", 0.1f);
                var body = InstantiateFbx(ctx, m.Body.File);
                if (body == null) { Object.DestroyImmediate(character); return null; }
                body.name = m.Body.Component;
                body.transform.SetParent(character.transform, false);
                var bones = new Dictionary<string, Transform>(System.StringComparer.OrdinalIgnoreCase);   // the face FBX says "Root", the body "root"
                foreach (var t in body.GetComponentsInChildren<Transform>(true))
                    if (!bones.ContainsKey(t.name)) bones[t.name] = t;
                foreach (var smr in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    ApplyMaterials(ctx, m.Body, smr);

                if (m.Head != null)
                {
                    Progress("Face", 0.3f);
                    Attach(ctx, m.Head, body.transform, bones);
                }
                for (int i = 0; i < m.Clothes.Count; i++)
                {
                    Progress("Clothes", 0.45f);
                    Attach(ctx, m.Clothes[i], body.transform, bones);
                }
                for (int i = 0; i < m.Grooms.Count; i++)
                {
                    Progress("Hair cards: " + m.Grooms[i].Component, 0.6f + 0.2f * i / Mathf.Max(1, m.Grooms.Count));
                    AttachGroom(ctx, m.Grooms[i], character.transform, bones);
                }

                Progress("Humanoid avatar", 0.85f);
                GdnaHumanoid.Setup(ctx, character, bones);

                Progress("Prefab", 0.95f);
                string prefabPath = $"{ctx.Root}/{GdnaBuildContext.Sanitize(m.Name)}.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(character, prefabPath, InteractionMode.UserAction);
                // A rebuild replaces the avatar file, which can leave the saved prefab pointing at nothing.
                var built = character.GetComponent<Animator>();
                var saved = prefab.GetComponent<Animator>();
                if (built != null && saved != null && saved.avatar != built.avatar)
                {
                    saved.avatar = built.avatar;
                    PrefabUtility.SavePrefabAsset(prefab);
                }
                AssetDatabase.SaveAssets();
                Debug.Log($"[GoDNA] Built {prefabPath}.");
                EditorGUIUtility.PingObject(prefab);
                return character;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        static void Progress(string step, float t) => EditorUtility.DisplayProgressBar("GoDNA", step, t);

        static void Report(GdnaManifest m)
        {
            if (m.Compatibility?.Limitations != null)
                foreach (var l in m.Compatibility.Limitations)
                    Debug.LogWarning($"[GoDNA] Exporter: [{l.Area}] {l.Message}");
            foreach (var s in m.Skipped)
                Debug.Log($"[GoDNA] Not in the export: {s.Part} ({s.Reason})");
            if (QualitySettings.skinWeights != SkinWeights.Unlimited)
                Debug.LogWarning($"[GoDNA] Project Settings > Quality > Skin Weights is {QualitySettings.skinWeights}. MetaHuman faces " +
                                 "use up to 8 bone influences per vertex; set it to Unlimited or the face deforms badly.");
        }

        static GameObject InstantiateFbx(GdnaBuildContext ctx, string rel)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ctx.FullPath(rel));
            if (asset == null)
            {
                Debug.LogError($"[GoDNA] {ctx.FullPath(rel)} is missing or hasn't been imported.");
                return null;
            }
            var go = (GameObject)Object.Instantiate(asset);   // a plain copy, not a prefab instance: it gets taken apart
            go.name = asset.name;
            return go;
        }

        /// A skinned part (face, clothing): its renderers move onto the body's skeleton, bone by bone (matched by
        /// name). Bones the body doesn't have, such as the face's FACIAL_* joints, move over from the part.
        static void Attach(GdnaBuildContext ctx, MeshPart part, Transform body, Dictionary<string, Transform> bones)
        {
            var temp = InstantiateFbx(ctx, part.File);
            if (temp == null) return;
            var renderers = temp.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var smr = renderers[i];
                smr.bones = smr.bones.Select(b => Resolve(b, temp.transform, body, bones)).ToArray();
                smr.rootBone = Resolve(smr.rootBone, temp.transform, body, bones);
                smr.transform.SetParent(body, true);
                smr.name = renderers.Length == 1 ? part.Component : part.Component + "_" + i;
                ApplyMaterials(ctx, part, smr);
            }
            Object.DestroyImmediate(temp);
        }

        static Transform Resolve(Transform bone, Transform partRoot, Transform body, Dictionary<string, Transform> bones)
        {
            if (bone == null) return null;
            if (bone == partRoot) return body;
            if (bones.TryGetValue(bone.name, out var match)) return match;
            var parent = Resolve(bone.parent, partRoot, body, bones);
            bone.SetParent(parent, false);   // both FBX share the skeleton's rest pose, so the local transform carries over
            foreach (var t in bone.GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(t.name)) bones[t.name] = t;
            return bone;
        }

        /// Submesh i is LOD0 section i, which draws surfaces[section_slots[i]]. Hidden surfaces lose their triangles.
        static void ApplyMaterials(GdnaBuildContext ctx, MeshPart part, SkinnedMeshRenderer smr)
        {
            var mesh = smr.sharedMesh;
            if (mesh == null) return;
            int n = mesh.subMeshCount;
            var slots = part.SectionSlots;
            if (slots == null || slots.Count != n)
            {
                Debug.LogWarning($"[GoDNA] {part.Component}: the mesh has {n} submeshes but the manifest lists " +
                                 $"{slots?.Count ?? 0} sections; assigning surfaces in order. Check its materials.");
                slots = Enumerable.Range(0, n).ToList();
            }
            var materials = new Material[n];
            var hidden = new List<int>();
            for (int i = 0; i < n; i++)
            {
                var surface = part.SurfaceAt(slots[i]);
                var entry = ctx.Manifest.Material(surface?.Material);
                if (entry != null && GdnaMaterials.IsHidden(entry)) { hidden.Add(i); continue; }
                materials[i] = ctx.Materials.Get(surface?.Material);
            }
            if (hidden.Count > 0)
            {
                var copy = Object.Instantiate(mesh);
                copy.name = mesh.name;
                // The face FBX carries Unreal's ~850 RigLogic corrective shapes. Without RigLogic they do nothing,
                // and with them the copy is over 1 GB, more than Unity can save. ARKit shapes are baked in stage 2.
                if (copy.blendShapeCount > 0) copy.ClearBlendShapes();
                foreach (int i in hidden)
                {
                    copy.SetTriangles(new int[0], i);
                    materials[i] = ctx.Materials.Placeholder;
                }
                smr.sharedMesh = ctx.SaveAsset(copy, part.Component + "_" + mesh.name + ".asset");
            }
            smr.sharedMaterials = materials;
        }

        /// Hair cards are static meshes. In Unreal a groom binding makes them follow the face mesh; here they sit
        /// rigidly on the head bone for now (fine for scalp hair; eyebrows won't follow expressions yet).
        static void AttachGroom(GdnaBuildContext ctx, GroomPart g, Transform character, Dictionary<string, Transform> bones)
        {
            var go = InstantiateFbx(ctx, g.File);
            if (go == null) return;
            go.name = g.Component;
            go.transform.SetParent(bones.TryGetValue("head", out var head) ? head : character, true);
            var mat = ctx.Materials.Hair(g);
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                int count = mf != null && mf.sharedMesh != null ? mf.sharedMesh.subMeshCount : 1;
                r.sharedMaterials = Enumerable.Repeat(mat, count).ToArray();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
            }
        }
    }
}
