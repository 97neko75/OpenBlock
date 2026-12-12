namespace OpenBlock.World;

public sealed class VoxelWorld
{
    public const int SeaLevel = 18;
    private readonly Dictionary<ChunkPosition, VoxelChunk> _chunks = new();
    private readonly Dictionary<BlockPosition, BlockType> _blockChanges = new();

    public VoxelWorld(long seed)
    {
        Seed = seed;
    }

    public long Seed { get; }
    public int LoadedChunkCount => _chunks.Count;
    public IReadOnlyList<BlockChange> BlockChanges => _blockChanges
        .Select(pair => new BlockChange(pair.Key.X, pair.Key.Y, pair.Key.Z, pair.Value))
        .OrderBy(change => change.X)
        .ThenBy(change => change.Y)
        .ThenBy(change => change.Z)
        .ToArray();

    public VoxelChunk GetChunk(ChunkPosition position)
    {
        if (_chunks.TryGetValue(position, out VoxelChunk? chunk))
        {
            return chunk;
        }

        chunk = TerrainGenerator.GenerateChunk(position, Seed);
        _chunks.Add(position, chunk);
        return chunk;
    }

    public BlockType GetBlock(int worldX, int y, int worldZ)
    {
        if ((uint)y >= VoxelChunk.Height)
        {
            return BlockType.Air;
        }

        ChunkPosition position = ChunkPosition.FromWorld(worldX, worldZ);
        return GetChunk(position).GetBlock(
            ChunkPosition.LocalCoordinate(worldX),
            y,
            ChunkPosition.LocalCoordinate(worldZ));
    }

    public bool SetBlock(int worldX, int y, int worldZ, BlockType type)
    {
        if ((uint)y >= VoxelChunk.Height)
        {
            return false;
        }

        ChunkPosition chunkPosition = ChunkPosition.FromWorld(worldX, worldZ);
        VoxelChunk chunk = GetChunk(chunkPosition);
        int localX = ChunkPosition.LocalCoordinate(worldX);
        int localZ = ChunkPosition.LocalCoordinate(worldZ);
        if (chunk.GetBlock(localX, y, localZ) == type)
        {
            return false;
        }

        chunk.SetBlock(localX, y, localZ, type);
        var position = new BlockPosition(worldX, y, worldZ);
        if (type == TerrainGenerator.GetBaseBlock(worldX, y, worldZ, Seed))
        {
            _blockChanges.Remove(position);
        }
        else
        {
            _blockChanges[position] = type;
        }

        return true;
    }

    public BlockType GetSurfaceBlock(int worldX, int worldZ)
    {
        for (int y = VoxelChunk.Height - 1; y >= 0; y--)
        {
            BlockType block = GetBlock(worldX, y, worldZ);
            if (block != BlockType.Air)
            {
                return block;
            }
        }

        return BlockType.Air;
    }
}

public readonly record struct BlockChange(int X, int Y, int Z, BlockType Block);

internal readonly record struct BlockPosition(int X, int Y, int Z);
