using System.Numerics;

namespace OpenBlock.World;

public readonly record struct VoxelVertex(Vector3 Position, Vector3 Color, float Surface, Vector2 Light);

public sealed record ChunkMesh(VoxelVertex[] Vertices, uint[] Indices)
{
    public int TriangleCount => Indices.Length / 3;
}
