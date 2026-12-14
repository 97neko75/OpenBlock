using System.Globalization;
using System.Text.Json;

namespace OpenBlock.World;

public static class WorldSaveStore
{
    private const int CurrentFormatVersion = 8;
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    public static VoxelWorld LoadOrCreate(long seed)
    {
        string path = GetSavePath(seed);
        if (!File.Exists(path))
        {
            return new VoxelWorld(seed);
        }

        WorldSaveDocument document = JsonSerializer.Deserialize<WorldSaveDocument>(File.ReadAllText(path), SerializerOptions)
            ?? throw new InvalidDataException($"The world save at '{path}' is empty or invalid.");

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
        foreach (BlockChange change in document.Changes)
        {
            if ((uint)change.Y >= VoxelChunk.Height || !Enum.IsDefined(change.Block))
            {
                throw new InvalidDataException($"The world save at '{path}' contains an invalid block change.");
            }

            world.RestoreChange(change);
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
                        PlayerInventory.GetDrop(s.Block) == BlockType.Air)) ||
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
        string path = GetSavePath(world.Seed);
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var document = new WorldSaveDocument
        {
            FormatVersion = CurrentFormatVersion,
            Seed = world.Seed,
            GeneratorVersion = world.GenerationVersion,
            SelectedSlot = world.Inventory.SelectedSlot,
            View = world.View,
            Days = world.Clock.Days,
            Beacon = world.Beacon,
            Pin = world.Pin,
            Slots = world.Inventory.Snapshot(),
            Plants = world.Plants.Values.ToArray(),
            Crates = world.Crates.Where(pair => pair.Value.Any(s => !s.IsEmpty))
                .Select(pair => new CrateRecord(pair.Key, pair.Value)).ToArray(),
            Changes = world.BlockChanges.ToArray()
        };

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
        return path;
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
        public BlockChange[] Changes { get; set; } = [];
    }
}
