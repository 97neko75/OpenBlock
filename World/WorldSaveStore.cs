using System.Globalization;
using System.Text.Json;

namespace OpenBlock.World;

public static class WorldSaveStore
{
    private const int CurrentFormatVersion = 4;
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

        if (document.FormatVersion == 3)
        {
            if (document.InventoryCounts is not { Length: 8 } || (uint)document.SelectedSlot >= 8)
                throw new InvalidDataException("Invalid version 3 inventory.");
            document.InventoryCounts = [.. document.InventoryCounts, 0, 0, 0, 0];
        }

        PlayerInventory inventory = document.FormatVersion >= 3
            ? PlayerInventory.Restore(document.SelectedSlot, document.InventoryCounts ?? [])
            : new PlayerInventory();
        var world = new VoxelWorld(seed, generatorVersion, inventory);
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

            world.SetBlock(change.X, change.Y, change.Z, change.Block);
        }

        Console.WriteLine($"Loaded {world.BlockChanges.Count:N0} block changes for seed {seed}.");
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
            InventoryCounts = world.Inventory.CopyCounts(),
            Changes = world.BlockChanges.ToArray()
        };

        string temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(document, SerializerOptions));
        if (File.Exists(path))
            File.Replace(temporaryPath, path, path + ".bak");
        else
            File.Move(temporaryPath, path);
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

    private sealed class WorldSaveDocument
    {
        public int FormatVersion { get; set; }
        public long Seed { get; set; }
        public int GeneratorVersion { get; set; }
        public PlayerView? View { get; set; }
        public int SelectedSlot { get; set; }
        public int[]? InventoryCounts { get; set; }
        public BlockChange[] Changes { get; set; } = [];
    }
}
