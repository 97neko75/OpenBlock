using System.Numerics;

namespace OpenBlock.World;

public static class ChunkMesher
{
    internal static readonly Face[] Faces =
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

    public static ChunkMesh Build(
        VoxelWorld world,
        ChunkPosition position,
        ChunkPosition? visibleCenter = null,
        int visibleRadius = 0)
    {
        VoxelChunk chunk = world.GetChunk(position);
        using var lighting = new ChunkLighting();
        lighting.Bake(world, position);
        var vertices = new List<VoxelVertex>();
        var indices = new List<uint>();
        int originX = position.X * VoxelChunk.Size;
        int originZ = position.Z * VoxelChunk.Size;

        for (int y = 0; y < chunk.UsedHeight; y++)
        {
            if (y % VoxelChunk.Size == 0 && !chunk.HasSection(y))
            {
                y += VoxelChunk.Size - 1;
                continue;
            }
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

                        int nx = x + face.Dx, nz = z + face.Dz;
                        BlockType neighbor;
                        if ((uint)nx < VoxelChunk.Size && (uint)nz < VoxelChunk.Size)
                            neighbor = chunk.GetBlock(nx, y + face.Dy, nz);
                        else
                        {
                            var adjacent = ChunkPosition.FromWorld(originX + nx, originZ + nz);
                            neighbor = visibleCenter is { } center && !IsWithinVisibleArea(adjacent, center, visibleRadius)
                                ? BlockType.Air
                                : world.GetBlock(originX + nx, y + face.Dy, originZ + nz);
                        }
                        if (!IsFaceVisible(block, neighbor))
                        {
                            continue;
                        }

                        Vector2 light = lighting.Sample(nx, y + face.Dy, nz);
                        AddFace(vertices, indices, block, x, y, z, face, world, worldX, worldZ, light);
                    }
                }
            }
        }

        return new ChunkMesh(vertices.ToArray(), indices.ToArray());
    }

    private static bool IsWithinVisibleArea(ChunkPosition position, ChunkPosition center, int radius) =>
        Math.Abs(position.X - center.X) <= radius && Math.Abs(position.Z - center.Z) <= radius;

    private static bool IsFaceVisible(BlockType block, BlockType neighbor)
    {
        if (neighbor == BlockType.Air)
        {
            return true;
        }

        if (block is BlockType.Water or BlockType.Flow)
        {
            return neighbor is not (BlockType.Water or BlockType.Flow) && !BlockCatalog.Get(neighbor).IsOpaque;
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
        Face face, VoxelWorld world, int worldX, int worldZ, Vector2 light)
    {
        uint firstVertex = (uint)vertices.Count;
        bool topFace = face.Dy > 0;
        Vector3 color = BlockCatalog.ColorFor(block, topFace, face.Shade);

        // Sample the two side cells and diagonal just outside each face.
        // All coordinates are global so a border vertex sees the same neighbors.
        int nx = worldX + face.Dx, ny = y + face.Dy, nz = worldZ + face.Dz;
        bool Solid(int dx, int dy, int dz) =>
            BlockCatalog.Get(world.GetBlock(nx + dx, ny + dy, nz + dz)).IsOpaque;
        Span<int> levels = stackalloc int[4];
        for (int i = 0; i < 4; i++)
        {
            Vector3 corner = face.Corners[i];
            int dx = face.Dx == 0 ? (int)corner.X * 2 - 1 : 0;
            int dy = face.Dy == 0 ? (int)corner.Y * 2 - 1 : 0;
            int dz = face.Dz == 0 ? (int)corner.Z * 2 - 1 : 0;
            bool a = dx != 0 ? Solid(dx, 0, 0) : Solid(0, dy, 0);
            bool b = dz != 0 ? Solid(0, 0, dz) : Solid(0, dy, 0);
            int level = a && b ? 3 : (a || b ? 1 : 0) + (Solid(dx, dy, dz) ? 1 : 0);
            levels[i] = level;
            Vector3 shaded = color * (1 - level * .105f);
            vertices.Add(new VoxelVertex(corner + new Vector3(x, y, z), shaded,
                BlockCatalog.Surface(block, topFace), light));
        }

        // Prefer the brighter diagonal to keep shadows close to corners.
        uint offset = levels[0] + levels[2] > levels[1] + levels[3] ? 1u : 0u;
        indices.Add(firstVertex + offset);
        indices.Add(firstVertex + offset + 1);
        indices.Add(firstVertex + offset + 2);
        indices.Add(firstVertex + offset);
        indices.Add(firstVertex + offset + 2);
        indices.Add(firstVertex + ((offset + 3) % 4));
    }

    internal sealed record Face(int Dx, int Dy, int Dz, float Shade, Vector3[] Corners);
}
