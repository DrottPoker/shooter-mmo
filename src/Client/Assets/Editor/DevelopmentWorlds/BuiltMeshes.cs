using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Editor
{
    // The meshes that a World's builder makes and keeps as assets, such as the mine's floor and the
    // floor of an underground room. A mesh is made the first time and cleared and filled again on
    // every rebuild, so its asset keeps its GUID and the scene's reference to it holds.
    internal static class BuiltMeshes
    {
        // The mesh asset at the path, named as its file, with one submesh per list of triangles.
        // With tangents, it also gets the tangents a normal map needs.
        public static Mesh CreateOrUpdate(
            string path,
            List<Vector3> vertices,
            List<Vector3> normals,
            List<Vector2> uvs,
            IReadOnlyList<List<int>> submeshes,
            bool tangents = false)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = new Mesh
                {
                    name = Path.GetFileNameWithoutExtension(path)
                };
                AssetDatabase.CreateAsset(mesh, path);
            }

            mesh.Clear();
            mesh.indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = submeshes.Count;
            for (var submesh = 0; submesh < submeshes.Count; submesh++)
            {
                mesh.SetTriangles(submeshes[submesh], submesh);
            }

            if (tangents)
            {
                mesh.RecalculateTangents();
            }

            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        // A static object without a collider that draws the mesh with one material per submesh,
        // receiving shadows and casting none, as a floor does.
        public static MeshRenderer AddFloorObject(Transform parent, string name, Vector3 localPosition, Mesh mesh, params Material[] materials)
        {
            var floor = new GameObject(name)
            {
                isStatic = true
            };
            floor.transform.SetParent(parent, false);
            floor.transform.localPosition = localPosition;
            floor.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = floor.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            return renderer;
        }
    }
}
