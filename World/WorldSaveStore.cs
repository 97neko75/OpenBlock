using System.Globalization;
using System.Text.Json;

namespace OpenBlock.World;

public static class WorldSaveStore
{
    private const int CurrentFormatVersion = 1;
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

        if (document.FormatVersion != CurrentFormatVersion)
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

        var world = new VoxelWorld(seed);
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
            Changes = world.BlockChanges.ToArray()
        };

        string temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(document, SerializerOptions));
        File.Move(temporaryPath, path, overwrite: true);
        return path;
    }

    public static string GetSavePath(long seed)
    {
        string outputDirectory = AppContext.BaseDirectory;
        DirectoryInfo? current = new(outputDirectory);
        while (current is not null)
        {
            if (string.Equals(current.Name, "Debug", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(current.Name, "Release", StringComparison.OrdinalIgnoreCase))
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
        public BlockChange[] Changes { get; set; } = [];
    }
}
