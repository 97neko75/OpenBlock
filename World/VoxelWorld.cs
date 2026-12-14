namespace OpenBlock.World;

public sealed partial class VoxelWorld
{
    public const int SeaLevel = 18;
    private readonly Dictionary<ChunkPosition, VoxelChunk> _chunks = new();
    private readonly Dictionary<ChunkPosition, Dictionary<BlockPosition, BlockType>> _blockChanges = new();
    internal event Action<BlockPosition,BlockType,BlockType>? BlockChanged;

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
    public WorldClock Clock { get; } = new();
    internal Dictionary<BlockPosition, ItemStack[]> Crates { get; } = new();
    internal const int CrateSize = 18;

    internal ItemStack[] OpenCrate(BlockPosition p)
    {
        if (GetBlock(p.X,p.Y,p.Z) != BlockType.Crate) throw new InvalidOperationException();
        if (!Crates.TryGetValue(p, out var slots)) Crates[p] = slots = new ItemStack[CrateSize];
        return slots;
    }
    internal BlockPosition? Beacon { get; private set; }
    internal BlockPosition? Pin { get; set; }
    internal int? LegacySaveVersion { get; set; }

    internal bool MarkLantern(BlockPosition? marker)
    {
        if (marker is { } p && GetBlock(p.X, p.Y, p.Z) != BlockType.Lantern) return false;
        Beacon = marker;
        return true;
    }
    public int LoadedChunkCount => _chunks.Count;
    public IReadOnlyList<BlockChange> BlockChanges => _blockChanges
        .Values.SelectMany(chunk => chunk)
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
        if (_blockChanges.TryGetValue(position, out var edits))
        {
            foreach ((BlockPosition blockPosition, BlockType block) in edits)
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

    // Index saved edits without generating the terrain of every place ever visited.
    internal void RestoreChange(BlockChange change)
    {
        var position = new BlockPosition(change.X, change.Y, change.Z);
        var chunk = ChunkPosition.FromWorld(change.X, change.Z);
        if (_chunks.ContainsKey(chunk))
            throw new InvalidOperationException("Restore edits before loading chunks.");
        RecordChange(chunk, position, change.Block);
    }

    private void RecordChange(ChunkPosition chunk, BlockPosition position, BlockType block)
    {
        if (!_blockChanges.TryGetValue(chunk, out var edits))
            _blockChanges.Add(chunk, edits = new());
        edits[position] = block;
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
        BlockType previous=chunk.GetBlock(localX,y,localZ);
        if (previous == type)
        {
            return false;
        }

        var position = new BlockPosition(worldX, y, worldZ);
        if (Crates.TryGetValue(position, out var slots))
        {
            if (slots.Any(s => !s.IsEmpty)) return false;
            Crates.Remove(position);
        }
        chunk.SetBlock(localX, y, localZ, type);
        if (type == BlockType.Nursery) Plants[position] = new(position, NextGrowth, false);
        else Plants.Remove(position);
        if (position == Beacon && type != BlockType.Lantern) Beacon = null;
        if (type == TerrainGenerator.GetBaseBlock(worldX, y, worldZ, Seed, GenerationVersion))
        {
            if (_blockChanges.TryGetValue(chunkPosition, out var edits))
            {
                edits.Remove(position);
                if (edits.Count == 0) _blockChanges.Remove(chunkPosition);
            }
        }
        else
        {
            RecordChange(chunkPosition, position, type);
        }

        BlockChanged?.Invoke(position,previous,type);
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
