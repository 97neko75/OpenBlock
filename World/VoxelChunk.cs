namespace OpenBlock.World;

public sealed class VoxelChunk
{
    public const int Size = 16;
    public const int Height = 64;
    private readonly BlockType[] _blocks = new BlockType[Size * Height * Size];

    public VoxelChunk(ChunkPosition position)
    {
        Position = position;
    }

    public ChunkPosition Position { get; }

    public BlockType GetBlock(int x, int y, int z)
    {
        if (!IsInBounds(x, y, z))
        {
            return BlockType.Air;
        }

        return _blocks[GetIndex(x, y, z)];
    }

    public void SetBlock(int x, int y, int z, BlockType type)
    {
        if (!IsInBounds(x, y, z))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Block coordinates must be inside this chunk.");
        }

        _blocks[GetIndex(x, y, z)] = type;
    }

    public int CountNonAirBlocks()
    {
        int count = 0;
        foreach (BlockType block in _blocks)
        {
            if (block != BlockType.Air)
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsInBounds(int x, int y, int z) =>
        (uint)x < Size && (uint)y < Height && (uint)z < Size;

    private static int GetIndex(int x, int y, int z) => (y * Size + z) * Size + x;
}
