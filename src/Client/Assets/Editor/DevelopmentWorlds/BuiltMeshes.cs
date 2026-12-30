using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Editor
{
    // The meshes that a World's builder makes and keeps as assets, such as the floor of an
    // underground room and its walls that lean beside a ramp. A mesh is made the first time and
    // cleared and filled again on every rebuild, so its asset keeps its GUID and the scene's
    // reference to it holds.
    internal static class BuiltMeshes
    {
        // Fills an empty mesh, with one submesh per list of triangles. With tangents, it also gets
        // the tangents a normal map needs.
        public static Mesh Fill(
            Mesh mesh,
            List<Vector3> vertices,
            List<Vector3> normals,
            List<Vector2> uvs,
            IReadOnlyList<List<int>> submeshes,
            bool tangents = false)
        {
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
            return mesh;
        }

        // The mesh asset at the path, named as its file, empty and marked to be saved.
        public static Mesh LoadOrCreate(string path)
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
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        // Deletes every mesh asset whose path starts with the prefix and that nothing below the
        // root draws any more.
        public static void DeleteUnused(Transform root, string prefix)
        {
            var used = new HashSet<string>(root.GetComponentsInChildren<MeshFilter>(true)
                .Select(filter => AssetDatabase.GetAssetPath(filter.sharedMesh)));
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(prefix), Path.GetFileName(prefix) + "*.asset"))
            {
                var path = file.Replace('\\', '/');
                if (!used.Contains(path))
                {
                    AssetDatabase.DeleteAsset(path);
                }
            }
        }

        // The mesh asset at the path as a copy of the source, with its own vertices, normals, and
        // tangents: the source's texture coordinates, colors, and submeshes stay.
        public static Mesh CreateOrUpdateCopy(string path, Mesh source, Vector3[] vertices, Vector3[] normals, Vector4[] tangents)
        {
            var mesh = LoadOrCreate(path);
            mesh.indexFormat = source.indexFormat;
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.tangents = tangents;
            for (var channel = 0; channel < 8; channel++)
            {
                var attribute = VertexAttribute.TexCoord0 + channel;
                if (!source.HasVertexAttribute(attribute))
                {
                    continue;
                }

                switch (source.GetVertexAttributeDimension(attribute))
                {
                    case 2:
                        var flat = new List<Vector2>();
                        source.GetUVs(channel, flat);
                        mesh.SetUVs(channel, flat);
                        break;
                    case 3:
                        var deep = new List<Vector3>();
                        source.GetUVs(channel, deep);
                        mesh.SetUVs(channel, deep);
                        break;
                    default:
                        var full = new List<Vector4>();
                        source.GetUVs(channel, full);
                        mesh.SetUVs(channel, full);
                        break;
                }
            }

            mesh.colors = source.colors;
            mesh.subMeshCount = source.subMeshCount;
            for (var submesh = 0; submesh < source.subMeshCount; submesh++)
            {
                mesh.SetIndices(source.GetIndices(submesh), source.GetTopology(submesh), submesh);
            }

            mesh.RecalculateBounds();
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
