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
        Simulation = new(this);
        GenerationVersion = generationVersion;
        Pack = inventory ?? new PlayerInventory();
    }

    internal Simulation Simulation { get; }
    public long Seed { get; }
    public int GenerationVersion { get; }
    internal PlayerInventory Pack {get;}
    private PlayerInventory? _palette;
    public PlayerInventory Inventory => Simulation.State.Creative ? _palette ??= CreatePalette() : Pack;

    private static PlayerInventory CreatePalette()
    {
        var bag=new PlayerInventory();
        foreach (BlockType b in Enum.GetValues<BlockType>().Concat(Materials.Snapshot().Select(r=>(BlockType)r.Slot)))
            if (PlayerInventory.Stackable(b)) bag.TryAdd(b,64);
        return bag;
    }
    public PlayerView? View { get; internal set; }
    public WorldClock Clock { get; } = new();
    // Preserve inactive mods' records when the world is saved without their DLLs.
    internal Dictionary<string, Dictionary<string, string>> ModData { get; } = new(StringComparer.OrdinalIgnoreCase);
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
    internal bool IsPractice {get; init;}
    internal SharedClient? Connection { get; set; }

    internal long Revision { get; private set; }

    internal VoxelWorld CaptureArea(ChunkPosition center,int radius)
    {
        var copy = new VoxelWorld(Seed,GenerationVersion);
        for(int z=-radius;z<=radius;z++)
        for(int x=-radius;x<=radius;x++)
        {
            var key = new ChunkPosition(center.X+x,center.Z+z);
            if (_chunks.TryGetValue(key,out var chunk)) copy._chunks.Add(key,chunk.Snapshot());
            else if (_blockChanges.TryGetValue(key,out var edits)) copy._blockChanges.Add(key,new(edits));
        }
        return copy;
    }

    internal bool AdoptArea(VoxelWorld copy,long revision)
    {
        if (revision!=Revision || copy.Seed!=Seed || copy.GenerationVersion!=GenerationVersion) return false;
        foreach (var pair in copy._chunks) _chunks.TryAdd(pair.Key,pair.Value);
        return true;
    }

    internal void Warm(ChunkPosition center,int radius)
    {
        var missing=new List<ChunkPosition>();
        for(int z=-radius;z<=radius;z++)
        for(int x=-radius;x<=radius;x++)
        {
            var pos=new ChunkPosition(center.X+x,center.Z+z);
            if (!_chunks.ContainsKey(pos)) missing.Add(pos);
        }
        var generated=new VoxelChunk[missing.Count];
        Parallel.For(0,missing.Count,new ParallelOptions { MaxDegreeOfParallelism=GameSettings.Current.Workers },
            i=>generated[i]=Generate(missing[i]));
        foreach(var chunk in generated) _chunks.Add(chunk.Position,chunk);
    }

    public int LoadedChunkCount => _chunks.Count;
    internal bool HasEdit(int x,int y,int z) =>
        _blockChanges.TryGetValue(ChunkPosition.FromWorld(x,z),out var edits) &&
        edits.ContainsKey(new(x,y,z));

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

        chunk=Generate(position);
        _chunks.Add(position,chunk);
        return chunk;
    }

    private VoxelChunk Generate(ChunkPosition position)
    {
        var chunk = TerrainGenerator.GenerateChunk(position, Seed, GenerationVersion);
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
        Simulation.Changed(position,BlockType.Air,change.Block);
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
        if ((uint)y >= VoxelChunk.Height || !Materials.Known(type))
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
        Revision++;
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

        Simulation.Changed(position, previous, type);
        BlockChanged?.Invoke(position,previous,type);
        return true;
    }

    public BlockType GetSurfaceBlock(int worldX, int worldZ)
    {
        for (int y = GetChunk(ChunkPosition.FromWorld(worldX,worldZ)).UsedHeight - 1; y >= 0; y--)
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
