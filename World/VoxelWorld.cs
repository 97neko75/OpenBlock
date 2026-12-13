namespace OpenBlock.World;

public sealed class VoxelWorld
{
    public const int SeaLevel = 18;
    private readonly Dictionary<ChunkPosition, VoxelChunk> _chunks = new();
    private readonly Dictionary<BlockPosition, BlockType> _blockChanges = new();

    public VoxelWorld(
        long seed,
        int generationVersion = TerrainGenerator.CurrentVersion,
        PlayerInventory? inventory = null)
    {
        if (generationVersion is < 1 or > TerrainGenerator.CurrentVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(generationVersion));
        }

        Seed = seed;
        GenerationVersion = generationVersion;
        Inventory = inventory ?? new PlayerInventory();
    }

    public long Seed { get; }
    public int GenerationVersion { get; }
    public PlayerInventory Inventory { get; }
    public PlayerView? View { get; internal set; }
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

        chunk = TerrainGenerator.GenerateChunk(position, Seed, GenerationVersion);
        foreach ((BlockPosition blockPosition, BlockType block) in _blockChanges)
        {
            if (ChunkPosition.FromWorld(blockPosition.X, blockPosition.Z) == position)
            {
                chunk.SetBlock(
                    ChunkPosition.LocalCoordinate(blockPosition.X),
                    blockPosition.Y,
                    ChunkPosition.LocalCoordinate(blockPosition.Z),
                    block);
            }
        }

        _chunks.Add(position, chunk);
        return chunk;
    }

    public int UnloadChunksOutside(ChunkPosition center, int radius)
    {
        ChunkPosition[] toUnload = _chunks.Keys
            .Where(position => Math.Abs(position.X - center.X) > radius || Math.Abs(position.Z - center.Z) > radius)
            .ToArray();

        foreach (ChunkPosition position in toUnload)
        {
            _chunks.Remove(position);
        }

        return toUnload.Length;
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
        if (type == TerrainGenerator.GetBaseBlock(worldX, y, worldZ, Seed, GenerationVersion))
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

public readonly record struct PlayerView(float X, float Y, float Z, float Yaw, float Pitch, bool Flying);
