using System.Numerics;

namespace OpenBlock.World;

public static class ChunkMesher
{
    private static readonly Face[] Faces =
    [
        new(0, 1, 0, 1.00f,
        [new(0, 1, 0), new(0, 1, 1), new(1, 1, 1), new(1, 1, 0)]),
        new(0, -1, 0, 0.52f,
        [new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1)]),
        new(1, 0, 0, 0.82f,
        [new(1, 0, 0), new(1, 1, 0), new(1, 1, 1), new(1, 0, 1)]),
        new(-1, 0, 0, 0.72f,
        [new(0, 0, 0), new(0, 0, 1), new(0, 1, 1), new(0, 1, 0)]),
        new(0, 0, 1, 0.78f,
        [new(0, 0, 1), new(1, 0, 1), new(1, 1, 1), new(0, 1, 1)]),
        new(0, 0, -1, 0.68f,
        [new(0, 0, 0), new(0, 1, 0), new(1, 1, 0), new(1, 0, 0)])
    ];

    public static ChunkMesh Build(VoxelWorld world, ChunkPosition position)
    {
        VoxelChunk chunk = world.GetChunk(position);
        var vertices = new List<VoxelVertex>();
        var indices = new List<uint>();
        int originX = position.X * VoxelChunk.Size;
        int originZ = position.Z * VoxelChunk.Size;

        for (int y = 0; y < VoxelChunk.Height; y++)
        {
            for (int z = 0; z < VoxelChunk.Size; z++)
            {
                for (int x = 0; x < VoxelChunk.Size; x++)
                {
                    BlockType block = chunk.GetBlock(x, y, z);
                    if (block == BlockType.Air)
                    {
                        continue;
                    }

                    int worldX = originX + x;
                    int worldZ = originZ + z;
                    foreach (Face face in Faces)
                    {
                        if (y == 0 && face.Dy < 0)
                        {
                            continue;
                        }

                        BlockType neighbor = world.GetBlock(worldX + face.Dx, y + face.Dy, worldZ + face.Dz);
                        if (!IsFaceVisible(block, neighbor))
                        {
                            continue;
                        }

                        AddFace(vertices, indices, block, x, y, z, face);
                    }
                }
            }
        }

        return new ChunkMesh(vertices.ToArray(), indices.ToArray());
    }

    private static bool IsFaceVisible(BlockType block, BlockType neighbor)
    {
        if (neighbor == BlockType.Air)
        {
            return true;
        }

        if (block == BlockType.Water)
        {
            return neighbor != BlockType.Water && !BlockCatalog.Get(neighbor).IsOpaque;
        }

        return !BlockCatalog.Get(neighbor).IsOpaque;
    }

    private static void AddFace(
        List<VoxelVertex> vertices,
        List<uint> indices,
        BlockType block,
        int x,
        int y,
        int z,
        Face face)
    {
        uint firstVertex = (uint)vertices.Count;
        bool topFace = face.Dy > 0;
        Vector3 color = BlockCatalog.ColorFor(block, topFace, face.Shade);

        foreach (Vector3 corner in face.Corners)
        {
            vertices.Add(new VoxelVertex(corner + new Vector3(x, y, z), color));
        }

        indices.Add(firstVertex);
        indices.Add(firstVertex + 1);
        indices.Add(firstVertex + 2);
        indices.Add(firstVertex);
        indices.Add(firstVertex + 2);
        indices.Add(firstVertex + 3);
    }

    private sealed record Face(int Dx, int Dy, int Dz, float Shade, Vector3[] Corners);
}
