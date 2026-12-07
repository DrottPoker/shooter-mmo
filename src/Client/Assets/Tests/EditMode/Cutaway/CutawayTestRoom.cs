using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // A small underground room of cube primitives for the room cutaway tests, 10 m along x and
    // 8 m along z, with its footprint out to the back faces of its outer walls. Every piece is
    // 3 m high on the floor at local y 0: a base of 1 m that stays and 2 m above it below the
    // piece's cut root. The pieces, in this order: four outer walls of 0.2 m, North, South, East,
    // and West, that leave the corners free; a partition along x 0 from the south wall to z -0.8;
    // a pillar of 0.4 m at x 2.5, z 2; and a post of 0.4 m in the north-east corner that joins the
    // north and east walls. Every cube draws with one URP Lit material and has its box collider.
    internal sealed class CutawayTestRoom : IDisposable
    {
        public const int North = 0;
        public const int South = 1;
        public const int East = 2;
        public const int West = 3;
        public const int Partition = 4;
        public const int Pillar = 5;
        public const int NorthEastPost = 6;

        public static readonly string[] PieceNames =
            { "North", "South", "East", "West", "Partition", "Pillar", "NorthEastPost" };

        private readonly Dictionary<string, Renderer> cubes = new Dictionary<string, Renderer>();
        private readonly Transform[] cutRoots = new Transform[PieceNames.Length];

        public CutawayTestRoom(Vector3 position, Quaternion rotation, string name = "TestRoom")
        {
            Material = new Material(Shader.Find(CutawayTestBuilding.LitShaderName));
            Root = new GameObject(name);
            Root.transform.SetPositionAndRotation(position, rotation);
            Room = Root.AddComponent<RoomCutaway>();

            Piece(North, new Vector2(0f, 3.9f), new Vector2(9.2f, 0.2f));
            Piece(South, new Vector2(0f, -3.9f), new Vector2(9.2f, 0.2f));
            Piece(East, new Vector2(4.9f, 0f), new Vector2(0.2f, 7.2f));
            Piece(West, new Vector2(-4.9f, 0f), new Vector2(0.2f, 7.2f));
            Piece(Partition, new Vector2(0f, -2.3f), new Vector2(0.2f, 3f));
            Piece(Pillar, new Vector2(2.5f, 2f), new Vector2(0.4f, 0.4f));
            Piece(NorthEastPost, new Vector2(4.8f, 3.8f), new Vector2(0.4f, 0.4f));
            Room.Configure(Footprint, Pieces());
        }

        public CutawayTestRoom()
            : this(Vector3.zero, Quaternion.identity)
        {
        }

        // The room's area, out to the back faces of its outer walls.
        public static Vector2[] Footprint
        {
            get { return CutawayTestBuilding.Rectangle(-5f, -4f, 5f, 4f); }
        }

        public GameObject Root { get; }

        public RoomCutaway Room { get; }

        public Material Material { get; }

        // The room's pieces as the constructor configures them, with the pillar joining the
        // given pieces.
        public RoomCutawayPiece[] Pieces(params int[] pillarJoins)
        {
            return new[]
            {
                new RoomCutawayPiece(cutRoots[North], new Vector3(0f, 0f, 4f), Vector3.forward),
                new RoomCutawayPiece(cutRoots[South], new Vector3(0f, 0f, -4f), Vector3.back),
                new RoomCutawayPiece(cutRoots[East], new Vector3(5f, 0f, 0f), Vector3.right),
                new RoomCutawayPiece(cutRoots[West], new Vector3(-5f, 0f, 0f), Vector3.left),
                new RoomCutawayPiece(cutRoots[Partition]),
                new RoomCutawayPiece(cutRoots[Pillar], pillarJoins),
                new RoomCutawayPiece(cutRoots[NorthEastPost], new[] { North, East })
            };
        }

        public Transform CutRoot(int piece)
        {
            return cutRoots[piece];
        }

        // A cube by name: a piece's cut part, such as SouthCut, or its base, such as SouthBase.
        public Renderer Cube(string name)
        {
            return cubes[name];
        }

        public Collider ColliderOf(string name)
        {
            return cubes[name].GetComponent<Collider>();
        }

        // A position in world space from one in the room's local space.
        public Vector3 World(Vector3 local)
        {
            return Root.transform.TransformPoint(local);
        }

        public void Dispose()
        {
            UnityEngine.Object.DestroyImmediate(Root);
            UnityEngine.Object.DestroyImmediate(Material);
        }

        // A piece whose center and size in plan are in the room's local XZ plane.
        private void Piece(int piece, Vector2 center, Vector2 size)
        {
            var name = PieceNames[piece];
            Cube(Root.transform, name + "Base", new Vector3(center.x, 0.5f, center.y), new Vector3(size.x, 1f, size.y));
            var cutRoot = new GameObject(name + "CutRoot").transform;
            cutRoot.SetParent(Root.transform, false);
            Cube(cutRoot, name + "Cut", new Vector3(center.x, 2f, center.y), new Vector3(size.x, 2f, size.y));
            cutRoots[piece] = cutRoot;
        }

        // A cube whose local position and size are in the room's local space.
        private void Cube(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(parent, false);
            cube.transform.position = Root.transform.TransformPoint(center);
            cube.transform.rotation = Root.transform.rotation;
            cube.transform.localScale = size;
            var renderer = cube.GetComponent<Renderer>();
            renderer.sharedMaterial = Material;
            cubes.Add(name, renderer);
        }
    }
}
