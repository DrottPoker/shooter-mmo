namespace Mmorpg.Client.Tests.EditMode
{
    // The layouts of the two keep cellar maps as the layout made them before the Cave kit joined
    // the room map format, so they never change by accident. A piece is "name kind x y z yaw
    // [joins] transition", a face "start-x start-z end-x end-z normal-x normal-z bottom top".
    internal static class UndergroundRoomPinnedLayouts
    {
        public static readonly string[] UpperCellarPieces =
        {
            "WallB Wall 2 0 13 90 []",
            "PartitionB Partition 14 0 13 90 []",
            "Wall Wall 20 0 13 270 []",
            "Wall Wall 2 0 11 90 []",
            "Partition Partition 14 0 11 90 []",
            "WallB Wall 20 0 11 270 []",
            "WallB Wall 2 0 9 90 []",
            "Arch Arch 14 0 9 90 [4,12]",
            "GateLeaf GateLeaf 14.23 0 9.77 90 []",
            "GateLeaf GateLeaf 14.23 0 8.28 90 []",
            "Wall Wall 20 0 9 270 []",
            "Wall Wall 2 0 7 90 []",
            "Partition Partition 14 0 7 90 []",
            "WallB Wall 20 0 7 270 []",
            "WallB Wall 2 0 5 90 []",
            "PartitionB Partition 14 0 5 90 []",
            "Wall Wall 20 0 5 270 []",
            "Wall Wall 2 0 3 90 []",
            "Partition Partition 14 0 3 90 []",
            "WallB Wall 20 0 3 270 []",
            "StairUp StairUp 3 0 14 180 [] keep-cellar-entry",
            "WallB Wall 5 0 14 180 []",
            "Wall Wall 7 0 14 180 []",
            "WallB Wall 9 0 14 180 []",
            "Wall Wall 11 0 14 180 []",
            "WallB Wall 13 0 14 180 []",
            "Wall Wall 15 0 14 180 []",
            "WallB Wall 17 0 14 180 []",
            "Wall Wall 19 0 14 180 []",
            "WallB Wall 3 0 2 0 []",
            "Wall Wall 5 0 2 0 []",
            "WallB Wall 7 0 2 0 []",
            "Wall Wall 9 0 2 0 []",
            "WallB Wall 11 0 2 0 []",
            "Wall Wall 13 0 2 0 []",
            "WallB Wall 15 0 2 0 []",
            "Wall Wall 17 0 2 0 []",
            "WallB Wall 19 0 2 0 []",
            "StairDown StairDown 19 0 6 0 [] keep-cellar-stair",
            "Post Post 1.8 0 14.2 0 [20,0]",
            "Post Post 4 0 14.2 0 [21,20]",
            "Post Post 14 0 14.2 0 [26,1,25]",
            "Post Post 20.2 0 14.2 0 [2,28]",
            "Post Post 14 0 10 0 [4,7]",
            "Post Post 14 0 8 0 [7,12]",
            "Post Post 1.8 0 1.8 0 [17,29]",
            "Post Post 14 0 1.8 0 [18,35,34]",
            "Post Post 20.2 0 1.8 0 [19,37]",
            "Barrel Prop 9 0 13 0 []",
            "Barrels Prop 11 0 13 0 []",
            "Barrels Prop 13 0 13 0 []",
            "Torch Prop 7 0 11 0 []",
            "Torch Prop 13 0 11 0 []",
            "Torch Prop 19 0 9 0 []",
            "CrateStack Prop 2.7 0 7 0 []",
            "Crate Prop 2.7 0 4.8 0 []",
            "Table Prop 7 0 5 0 []",
            "CrateStack Prop 2.7 0 3 0 []",
            "Crate Prop 4.7 0 2.8 0 []",
            "Stool Prop 7 0 3.6 0 []",
            "Barrel Prop 13 0 3 0 []",
        };

        public static readonly string[] UpperCellarLedges =
        {
        };

        public static readonly string[] UpperCellarFoundations =
        {
        };

        public static readonly string[] LowerCellarPieces =
        {
            "Wall Wall 2 0 11 90 []",
            "WallB Wall 22 1 11 270 []",
            "WallB Wall 2 0 9 90 []",
            "Wall Wall 22 1 9 270 []",
            "Wall Wall 2 0 7 90 []",
            "WallB Wall 22 1 7 270 []",
            "WallB Wall 2 0 5 90 []",
            "Wall Wall 22 1 5 270 []",
            "Wall Wall 2 0 3 90 []",
            "WallB Wall 22 1 3 270 []",
            "StairUp StairUp 3 0 12 180 [] keep-cellar-stair",
            "WallB Wall 5 0 12 180 []",
            "Wall Wall 7 0 12 180 []",
            "WallB Wall 9 0 12 180 []",
            "Wall Wall 11 0 12 180 []",
            "WallB Wall 13 0 12 180 []",
            "Wall Wall 15 0 12 180 []",
            "WallB Wall 17 1 12 180 []",
            "Wall Wall 19 1 12 180 []",
            "WallB Wall 21 1 12 180 []",
            "WallB Wall 3 0 2 0 []",
            "Wall Wall 5 0 2 0 []",
            "WallB Wall 7 0 2 0 []",
            "Wall Wall 9 0 2 0 []",
            "WallB Wall 11 0 2 0 []",
            "Wall Wall 13 0 2 0 []",
            "WallB Wall 15 0 2 0 []",
            "Wall Wall 17 1 2 0 []",
            "WallB Wall 19 1 2 0 []",
            "Wall Wall 21 1 2 0 []",
            "Post Post 1.8 0 12.2 0 [10,0]",
            "Post Post 4 0 12.2 0 [11,10]",
            "Post Post 16 0 12.2 0 [17,16]",
            "Post Post 22.2 1 12.2 0 [1,19]",
            "Post Post 1.8 0 1.8 0 [8,20]",
            "Post Post 16 0 1.8 0 [27,26]",
            "Post Post 22.2 1 1.8 0 [9,29]",
            "Tomb Prop 7 0 11.4 0 []",
            "Torch Prop 11 0 11 0 []",
            "Tomb Prop 13 0 11.4 0 []",
            "Pillar Prop 9 0 9 0 []",
            "Stair10 Stair 15 0 9 90 []",
            "Torch Prop 5 0 7 0 []",
            "Stair10 Stair 15 0 7 90 []",
            "Altar Prop 21.4 1 7 0 []",
            "Pillar Prop 9 0 5 0 []",
            "Stair10 Stair 15 0 5 90 []",
            "Tomb Prop 7 0 2.6 0 []",
            "Tomb Prop 13 0 2.6 0 []",
            "Torch Prop 19 1 3 0 []",
        };

        public static readonly string[] LowerCellarLedges =
        {
            "16 10 16 12 -1 0 0 1",
            "16 2 16 4 -1 0 0 1",
        };

        public static readonly string[] LowerCellarFoundations =
        {
            "22 10 22 12 1 0 0 1",
            "22 8 22 10 1 0 0 1",
            "22 6 22 8 1 0 0 1",
            "22 4 22 6 1 0 0 1",
            "22 2 22 4 1 0 0 1",
            "16 12 18 12 0 1 0 1",
            "18 12 20 12 0 1 0 1",
            "20 12 22 12 0 1 0 1",
            "16 2 18 2 0 -1 0 1",
            "18 2 20 2 0 -1 0 1",
            "20 2 22 2 0 -1 0 1",
        };
    }
}
