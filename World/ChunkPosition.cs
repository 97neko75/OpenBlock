namespace OpenBlock.World;

public readonly record struct ChunkPosition(int X, int Z)
{
    public static ChunkPosition FromWorld(int worldX, int worldZ) =>
        new(FloorDiv(worldX, VoxelChunk.Size), FloorDiv(worldZ, VoxelChunk.Size));

    public static int LocalCoordinate(int worldCoordinate)
    {
        int remainder = worldCoordinate % VoxelChunk.Size;
        return remainder < 0 ? remainder + VoxelChunk.Size : remainder;
    }

    private static int FloorDiv(int value, int divisor)
    {
        int quotient = value / divisor;
        int remainder = value % divisor;
        return remainder < 0 ? quotient - 1 : quotient;
    }
}
