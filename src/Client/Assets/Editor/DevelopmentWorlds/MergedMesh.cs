using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Editor
{
    // Several meshes as one, with what the lit shader reads of them. Its normals and tangents are
    // packed in bytes, which nearly halves a mesh that is kept as an asset.
    internal sealed class MergedMesh
    {
        private readonly List<Vertex> vertices = new List<Vertex>();
        private readonly List<int>[] triangles;

        public MergedMesh(int submeshes)
        {
            triangles = Enumerable.Range(0, submeshes).Select(_ => new List<int>()).ToArray();
        }

        // Adds the mesh as the matrix places it, each of its submeshes to the given one of this.
        public void Add(Mesh mesh, Matrix4x4 matrix, IReadOnlyList<int> submeshes)
        {
            var positions = mesh.vertices;
            var normals = mesh.normals;
            var tangents = mesh.tangents;
            var uvs = mesh.uv;
            if (matrix.determinant <= 0f || mesh.subMeshCount != submeshes.Count || normals.Length != positions.Length
                || tangents.Length != positions.Length || uvs.Length != positions.Length)
            {
                throw new InvalidOperationException(mesh.name + " cannot be merged. It is mirrored, or it lacks a material, "
                    + "normals, tangents or texture coordinates.");
            }

            var first = vertices.Count;
            var toNormal = matrix.inverse.transpose;
            for (var index = 0; index < positions.Length; index++)
            {
                vertices.Add(new Vertex(
                    matrix.MultiplyPoint3x4(positions[index]),
                    toNormal.MultiplyVector(normals[index]).normalized,
                    matrix.MultiplyVector(tangents[index]).normalized,
                    tangents[index].w,
                    uvs[index]));
            }

            for (var submesh = 0; submesh < submeshes.Count; submesh++)
            {
                triangles[submeshes[submesh]].AddRange(mesh.GetTriangles(submesh).Select(index => first + index));
            }
        }

        public Mesh CreateOrUpdate(string path)
        {
            var mesh = BuiltMeshes.LoadOrCreate(path);
            mesh.indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertexBufferParams(vertices.Count,
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.SNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Count);
            mesh.subMeshCount = triangles.Length;
            for (var submesh = 0; submesh < triangles.Length; submesh++)
            {
                mesh.SetTriangles(triangles[submesh], submesh);
            }

            mesh.RecalculateBounds();
            return mesh;
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct Vertex
        {
            private readonly Vector3 position;
            private readonly int normal;
            private readonly int tangent;
            private readonly Vector2 uv;

            public Vertex(Vector3 position, Vector3 normal, Vector3 tangent, float side, Vector2 uv)
            {
                this.position = position;
                this.normal = Pack(normal, 0f);
                this.tangent = Pack(tangent, side);
                this.uv = uv;
            }

            // Four signed bytes, x lowest.
            private static int Pack(Vector3 direction, float w)
            {
                static int Byte(float value) => Mathf.RoundToInt(value * 127f) & 0xFF;
                return Byte(direction.x) | (Byte(direction.y) << 8) | (Byte(direction.z) << 16) | (Byte(w) << 24);
            }
        }
    }
}
