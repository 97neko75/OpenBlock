using System.Globalization;
using System.Text.Json;

namespace OpenBlock.World;

public static partial class WorldSaveStore
{
    private const int CurrentFormatVersion = 10;
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    public static VoxelWorld LoadOrCreate(long seed)
    {
        string path = GetSavePath(seed);
        if (!File.Exists(path))
        {
            Materials.Restore([]);
            return new VoxelWorld(seed);
        }

        WorldSaveDocument document = JsonSerializer.Deserialize<WorldSaveDocument>(File.ReadAllText(path), SerializerOptions)
            ?? throw new InvalidDataException($"The world save at '{path}' is empty or invalid.");

        return Decode(document,seed,path);
    }

    private static VoxelWorld Decode(WorldSaveDocument document,long seed,string path)
    {
        if (document.FormatVersion is < 1 or > CurrentFormatVersion)
        {
            throw new InvalidDataException($"The world save at '{path}' uses unsupported format version {document.FormatVersion}.");
        }

        if (document.Seed != seed)
        {
            throw new InvalidDataException($"The world save at '{path}' does not match seed {seed}.");
        }

        if (document.Changes is null)
        {
            throw new InvalidDataException($"The world save at '{path}' has no block-change list.");
        }

        int generatorVersion = document.FormatVersion == 1 ? 1 : document.GeneratorVersion;
        if (generatorVersion is < 1 or > TerrainGenerator.CurrentVersion)
        {
            throw new InvalidDataException($"The world save at '{path}' uses unsupported terrain generator version {generatorVersion}.");
        }

        Materials.Restore(document.FormatVersion>=10
            ? document.Materials ?? throw new InvalidDataException("Missing material table.") : []);
        PlayerInventory inventory = document.FormatVersion switch
        {
            1 or 2 => new PlayerInventory(),
            3 or 4 or 5 => PlayerInventory.Migrate(document.FormatVersion,
                document.SelectedSlot, document.InventoryCounts ?? []),
            _ => PlayerInventory.Restore(document.SelectedSlot, document.Slots ?? [])
        };
        var world = new VoxelWorld(seed, generatorVersion, inventory);
        if (document.FormatVersion < CurrentFormatVersion)
            world.LegacySaveVersion = document.FormatVersion;
        if (document.FormatVersion >= 4 && document.View is PlayerView view &&
            Math.Abs(view.X) <= 4_000_000 && Math.Abs(view.Z) <= 4_000_000 &&
            view.Y >= 1 && view.Y <= VoxelChunk.Height + 16 && Math.Abs(view.Pitch) <= 1.54f &&
            float.IsFinite(view.Yaw))
            world.View = view;
        var changedPositions = new HashSet<BlockPosition>();
        foreach (BlockChange change in document.Changes)
        {
            if ((uint)change.Y >= VoxelChunk.Height || !Materials.Known(change.Block) ||
                !changedPositions.Add(new(change.X, change.Y, change.Z)) ||
                (document.FormatVersion < 8 && change.Block == BlockType.Nursery) ||
                (document.FormatVersion < 7 && change.Block == BlockType.Crate))
            {
                throw new InvalidDataException($"The world save at '{path}' contains an invalid block change.");
            }

            world.RestoreChange(change);
        }
        if (document.FormatVersion >= 10)
            world.Simulation.Restore(document.Simulation ?? throw new InvalidDataException("Missing simulation."));
        if (document.FormatVersion >= 9)
        {
            if (document.Drops == null || document.Drops.Length > VoxelWorld.MaxDrops || document.Drops.Any(d => !d.Valid))
                throw new InvalidDataException("Invalid dropped items.");
            world.Drops.AddRange(document.Drops);
            if (document.ModData is null) throw new InvalidDataException("Missing mod records.");
            foreach (var (id, records) in document.ModData)
            {
                if (string.IsNullOrWhiteSpace(id) || records == null || records.Count > 256 ||
                    records.Any(x => string.IsNullOrWhiteSpace(x.Key) || x.Key.Length > 64 ||
                        x.Value is null || x.Value.Length > 8192) || !world.ModData.TryAdd(id, records))
                    throw new InvalidDataException("Invalid mod records.");
            }
        }

        if (document.FormatVersion >= 7)
        {
            if (document.Crates == null) throw new InvalidDataException("Missing crate data.");
            var locations = document.Changes.Where(c => c.Block == BlockType.Crate)
                .Select(c => new BlockPosition(c.X,c.Y,c.Z)).ToHashSet();
            foreach (var crate in document.Crates)
            {
                if (crate.Slots is not {Length: VoxelWorld.CrateSize} ||
                    crate.Slots.Any(s => s != default && (s.Count is < 1 or > PlayerInventory.MaximumStackSize ||
                        !PlayerInventory.Stackable(s.Block))) ||
                    !locations.Contains(crate.Position) || !world.Crates.TryAdd(crate.Position, crate.Slots))
                    throw new InvalidDataException("Invalid storage crate.");
            }
        }
        if (document.FormatVersion >= 8)
        {
            var roots = document.Changes.Where(c=>c.Block==BlockType.Nursery)
                .Select(c=>new BlockPosition(c.X,c.Y,c.Z)).ToHashSet();
            if (document.Plants == null || roots.Count != document.Plants.Length)
                throw new InvalidDataException("Missing nursery records.");
            foreach (var plant in document.Plants)
                if (!roots.Remove(plant.Root) || !double.IsFinite(plant.Due) || plant.Due < 0 ||
                    !world.Plants.TryAdd(plant.Root,plant))
                    throw new InvalidDataException("Invalid nursery record.");
        }
        if (document.FormatVersion >= 5)
        {
            world.Clock.Restore(document.Days);
            world.MarkLantern(document.Beacon);
            if (document.Pin is { Y: >= 0 and < VoxelChunk.Height } pin)
                world.Pin = pin;
        }
        Console.WriteLine($"Loaded {document.Changes.Length:N0} block changes for seed {seed}.");
        return world;
    }

    public static string Save(VoxelWorld world)
    {
        if (world.IsPractice || world.Connection!=null) throw new InvalidOperationException("Not a local save.");
        string path = GetSavePath(world.Seed);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var document = Capture(world);
        Write(path,world,document);
        return path;
    }

    private static WorldSaveDocument Capture(VoxelWorld world) =>
        new()
        {
            FormatVersion = CurrentFormatVersion,
            Seed = world.Seed,
            GeneratorVersion = world.GenerationVersion,
            SelectedSlot = world.Pack.SelectedSlot,
            View = world.View,
            Days = world.Clock.Days,
            Beacon = world.Beacon,
            Pin = world.Pin,
            Slots = world.Pack.Snapshot(),
            Materials = Materials.Snapshot(),
            Simulation = world.Simulation.State,
            ModData = world.ModData,
            Drops = world.Drops.ToArray(),
            Plants = world.Plants.Values.ToArray(),
            Crates = world.Crates.Where(pair => pair.Value.Any(s => !s.IsEmpty))
                .Select(pair => new CrateRecord(pair.Key, pair.Value)).ToArray(),
            Changes = world.BlockChanges.ToArray()
        };

    private static void Write(string path,VoxelWorld world,WorldSaveDocument document)
    {
        string temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(document, SerializerOptions));
        if (File.Exists(path))
        {
            // Keep an old-format copy separate from the rolling autosave backup.
            if (world.LegacySaveVersion is int legacy)
            {
                string archive = path + $".v{legacy}.bak";
                if (!File.Exists(archive)) File.Copy(path, archive);
            }
            File.Replace(temporaryPath, path, path + ".bak");
        }
        else
            File.Move(temporaryPath, path);
        world.LegacySaveVersion = null;
    }

    public static string GetSavePath(long seed)
    {
        string outputDirectory = AppContext.BaseDirectory;
        string targetFrameworkDirectory = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        DirectoryInfo? current = new(outputDirectory);
        while (current is not null)
        {
            if (string.Equals(current.Name, targetFrameworkDirectory, StringComparison.OrdinalIgnoreCase))
            {
                outputDirectory = current.FullName;
                break;
            }

            current = current.Parent;
        }

        string filename = $"world-{seed.ToString(CultureInfo.InvariantCulture)}.json";
        return Path.Combine(outputDirectory, "cseed", filename);
    }

    private readonly record struct CrateRecord(BlockPosition Position, ItemStack[] Slots);
    private sealed class WorldSaveDocument
    {
        public MaterialRecord[]? Materials { get; set; }
        public SimulationState? Simulation { get; set; }
        public CrateRecord[]? Crates { get; set; }
        public Plant[]? Plants { get; set; }
        public int FormatVersion { get; set; }
        public long Seed { get; set; }
        public int GeneratorVersion { get; set; }
        public PlayerView? View { get; set; }
        public double Days { get; set; }
        public BlockPosition? Beacon { get; set; }
        public BlockPosition? Pin { get; set; }
        public int SelectedSlot { get; set; }
        public ItemStack[]? Slots { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int[]? InventoryCounts { get; set; }
        public BlockChange[]? Changes { get; set; }
        public Dictionary<string, Dictionary<string, string>>? ModData { get; set; }
        public GroundItem[]? Drops { get; set; }
    }
}
