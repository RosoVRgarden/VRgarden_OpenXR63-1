using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TexelDensity.Editor
{
    /// <summary>A snapshot of one object's mesh data, ready for the TD math.</summary>
    public class TDMeshTarget
    {
        public GameObject gameObject;
        public Mesh mesh;
        public Matrix4x4 localToWorld;
        public Vector3[] localVerts;
        public Vector3[] worldVerts;
        public Vector2[] uvs;
        public int[] tris;          // all triangle-topology sub-meshes, concatenated
        public int TriangleCount => tris.Length / 3;

        /// <summary>Returns null (with a reason) if the object has no usable mesh/UVs.</summary>
        public static TDMeshTarget Create(GameObject go, int uvChannel, out string error)
        {
            error = null;
            Mesh mesh = TDMeshUtil.GetSharedMesh(go);
            if (mesh == null) { error = $"{go.name}: no mesh"; return null; }

            var verts = new List<Vector3>();
            mesh.GetVertices(verts);
            if (verts.Count == 0)
            {
                error = mesh.isReadable
                    ? $"{go.name}: mesh is empty"
                    : $"{go.name}: mesh data is not readable (enable Read/Write in the model's import settings)";
                return null;
            }

            var uvList = new List<Vector2>();
            mesh.GetUVs(uvChannel, uvList);
            if (uvList.Count != verts.Count) { error = $"{go.name}: no UVs in channel {uvChannel}"; return null; }

            var triList = new List<int>();
            var sub = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                sub.Clear();
                mesh.GetTriangles(sub, s);
                triList.AddRange(sub);
            }
            if (triList.Count == 0) { error = $"{go.name}: mesh has no triangles"; return null; }

            var t = new TDMeshTarget
            {
                gameObject = go,
                mesh = mesh,
                localToWorld = go.transform.localToWorldMatrix,
                localVerts = verts.ToArray(),
                uvs = uvList.ToArray(),
                tris = triList.ToArray(),
            };
            t.worldVerts = new Vector3[t.localVerts.Length];
            for (int i = 0; i < t.localVerts.Length; i++) t.worldVerts[i] = t.localToWorld.MultiplyPoint3x4(t.localVerts[i]);
            return t;
        }
    }

    public static class TDMeshUtil
    {
        public const string GeneratedFolder = "Assets/TexelDensityChecker_Generated";

        public static Mesh GetSharedMesh(GameObject go)
        {
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null) return mf.sharedMesh;
            var smr = go.GetComponent<SkinnedMeshRenderer>();
            if (smr != null) return smr.sharedMesh;
            return null;
        }

        public static Renderer GetRenderer(GameObject go)
        {
            var r = go.GetComponent<MeshRenderer>();
            if (r != null) return r;
            return go.GetComponent<SkinnedMeshRenderer>();
        }

        static bool HasMesh(GameObject go) => GetSharedMesh(go) != null;

        /// <summary>Selected objects with a mesh (optionally their children too). The active object comes first.</summary>
        public static List<GameObject> GetTargets(bool includeChildren)
        {
            var result = new List<GameObject>();
            var seen = new HashSet<GameObject>();

            void AddOne(GameObject g)
            {
                if (g != null && HasMesh(g) && seen.Add(g)) result.Add(g);
            }

            void AddWithChildren(GameObject g)
            {
                if (g == null) return;
                if (!includeChildren) { AddOne(g); return; }
                AddOne(g);
                foreach (var mf in g.GetComponentsInChildren<MeshFilter>()) AddOne(mf.gameObject);
                foreach (var smr in g.GetComponentsInChildren<SkinnedMeshRenderer>()) AddOne(smr.gameObject);
            }

            AddWithChildren(Selection.activeGameObject);
            foreach (var g in Selection.gameObjects) AddWithChildren(g);
            return result;
        }

        public static void EnsureGeneratedFolder()
        {
            if (!AssetDatabase.IsValidFolder(GeneratedFolder))
                AssetDatabase.CreateFolder("Assets", Path.GetFileName(GeneratedFolder));
        }

        /// <summary>
        /// Returns a mesh whose UVs can be changed and saved.
        /// Meshes inside model files (FBX/OBJ/...) or Unity's built-in meshes cannot be saved,
        /// so they are copied once into Assets/TexelDensityChecker_Generated/Meshes and the object
        /// (and any MeshCollider using the same mesh) is pointed at the copy. Undoable.
        /// <paramref name="copies"/> lets several objects that share a mesh share one copy.
        /// </summary>
        public static Mesh PrepareWritableMesh(GameObject go, Dictionary<Mesh, Mesh> copies)
        {
            Mesh mesh = GetSharedMesh(go);
            if (mesh == null) return null;

            if (copies.TryGetValue(mesh, out Mesh existing))
            {
                AssignMesh(go, mesh, existing);
                return existing;
            }

            string path = AssetDatabase.GetAssetPath(mesh);
            bool editableInPlace = string.IsNullOrEmpty(path)                       // scene mesh
                                   || (path.EndsWith(".asset") && AssetDatabase.IsMainAsset(mesh));

            if (string.IsNullOrEmpty(path) && go.GetComponent("ProBuilderMesh") != null)
                Debug.LogWarning($"[Texel Density] {go.name} is a ProBuilder mesh: ProBuilder may overwrite UV changes when the mesh is rebuilt. Use ProBuilder's UV editor or 'Export' the mesh first.", go);

            if (editableInPlace) return mesh;

            string folder = GeneratedFolder + "/Meshes";
            EnsureGeneratedFolder();
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(GeneratedFolder, "Meshes");

            Mesh copy = Object.Instantiate(mesh);
            copy.name = mesh.name;
            string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{SafeName(mesh.name)}_TD.asset");
            AssetDatabase.CreateAsset(copy, assetPath);
            copies[mesh] = copy;
            AssignMesh(go, mesh, copy);
            Debug.Log($"[Texel Density] '{mesh.name}' lives in a read-only model file, so an editable copy was created at {assetPath} and assigned to {go.name}.", copy);
            return copy;
        }

        static string SafeName(string n)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return string.IsNullOrEmpty(n) ? "Mesh" : n;
        }

        static void AssignMesh(GameObject go, Mesh from, Mesh to)
        {
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh == from)
            {
                Undo.RecordObject(mf, "Texel Density: assign editable mesh");
                mf.sharedMesh = to;
            }
            var smr = go.GetComponent<SkinnedMeshRenderer>();
            if (smr != null && smr.sharedMesh == from)
            {
                Undo.RecordObject(smr, "Texel Density: assign editable mesh");
                smr.sharedMesh = to;
            }
            foreach (var mc in go.GetComponents<MeshCollider>())
            {
                if (mc.sharedMesh != from) continue;
                Undo.RecordObject(mc, "Texel Density: assign editable mesh");
                mc.sharedMesh = to;
            }
        }
    }
}
