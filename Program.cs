using OpenBlock.World;
using OpenBlock.Graphics;

namespace OpenBlock;

internal static class Program
{
    private const long DefaultSeed = 9701;

    private static int Main(string[] args)
    {
        if (args.Contains("--help", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("-h", StringComparer.OrdinalIgnoreCase))
        {
            PrintUsage();
            return 0;
        }

        if (!TryReadInt64(args, "--seed", DefaultSeed, out long seed))
        {
            Console.Error.WriteLine("Invalid seed. Run with --help for usage.");
            return 2;
        }

        foreach (string action in new[]{"--archive","--check-archive","--import-archive"})
        {
            int i=Array.IndexOf(args,action);
            if (i<0) continue;
            if (i+1>=args.Length) return 2;
            try
            {
                string path=args[i+1];
                if (action=="--archive")
                {
                    if (!File.Exists(WorldSaveStore.GetSavePath(seed))) throw new FileNotFoundException("Seed has no save.");
                    WorldSaveStore.ExportArchive(WorldSaveStore.LoadOrCreate(seed),path);
                }
                else
                {
                    var source=WorldSaveStore.ReadArchive(path);
                    seed=source.Seed;
                    if (action=="--import-archive") WorldSaveStore.ImportNew(source);
                }
                Console.WriteLine($"{action} OK / seed {seed}");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
        int join=Array.IndexOf(args,"--join");
        if (join>=0)
        {
            if (join+1>=args.Length || !System.Net.IPEndPoint.TryParse(args[join+1],out var endpoint) || endpoint.Port==0)
            {
                Console.Error.WriteLine("Use --join 127.0.0.1:28841");
                return 2;
            }
            try
            {
                using var peer=new SharedClient(endpoint);
                OpenBlockGame.Run(peer.World,false);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
        }

        VoxelWorld world;
        try
        {
            world = args.Contains("--showcase") ? WorkshopIsland.Create() : WorldSaveStore.LoadOrCreate(seed);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"OpenBlock could not load the world for seed {seed}:");
            Console.Error.WriteLine(exception.Message);
            return 1;
        }

        if (args.Contains("--map", StringComparer.OrdinalIgnoreCase))
        {
            if (!TryReadInt32(args, "--chunk-x", 0, out int chunkX) ||
                !TryReadInt32(args, "--chunk-z", 0, out int chunkZ))
            {
                Console.Error.WriteLine("Invalid chunk coordinate. Run with --help for usage.");
                return 2;
            }

            PrintWorldMap(world, new ChunkPosition(chunkX, chunkZ));
            return 0;
        }

        try
        {
            OpenBlockGame.Run(world, !args.Contains("--no-mods",StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("OpenBlock could not start the Vulkan window:");
            Console.Error.WriteLine(exception);
            return 1;
        }

        try
        {
            if (world.IsPractice) return 0;
            string savePath = WorldSaveStore.Save(world);
            Console.WriteLine($"World saved: {savePath}");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("OpenBlock could not save the world:");
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void PrintWorldMap(VoxelWorld world, ChunkPosition position)
    {
        int chunkX = position.X;
        int chunkZ = position.Z;
        VoxelChunk chunk = world.GetChunk(position);
        ChunkMesh mesh = ChunkMesher.Build(world, position);

        Console.WriteLine("OpenBlock");
        Console.WriteLine($"Seed: {world.Seed}");
        Console.WriteLine($"Chunk: ({chunkX}, {chunkZ}), {VoxelChunk.Size}×{VoxelChunk.Height}×{VoxelChunk.Size}");
        Console.WriteLine($"Terrain blocks: {chunk.CountNonAirBlocks():N0}");
        Console.WriteLine($"Mesh: {mesh.Vertices.Length:N0} vertices, {mesh.Indices.Length / 3:N0} triangles");

        Console.WriteLine();
        Console.WriteLine("Top view (north is at the top):");
        PrintMap(world, position);

        Console.WriteLine();
        Console.WriteLine("Run with --help to see available options.");
    }

    private static void PrintMap(VoxelWorld world, ChunkPosition position)
    {
        int originX = position.X * VoxelChunk.Size;
        int originZ = position.Z * VoxelChunk.Size;

        for (int z = 0; z < VoxelChunk.Size; z++)
        {
            for (int x = 0; x < VoxelChunk.Size; x++)
            {
                BlockType block = world.GetSurfaceBlock(originX + x, originZ + z);
                Console.Write(BlockCatalog.Get(block).MapSymbol);
            }

            Console.WriteLine();
        }

        Console.WriteLine("Legend: grass = g, leaves = t, dirt = d, log = l, sand = a, snow = *, stone = s, water = ~, bedrock = #, boards = b, slate = r, adobe = c, mosaic = m, lumen = v, lantern = o, crate = k, nursery = n");
    }

    private static bool TryReadInt32(string[] args, string option, int fallback, out int value)
    {
        value = fallback;
        int index = Array.FindIndex(args, item => string.Equals(item, option, StringComparison.OrdinalIgnoreCase));
        return index < 0 || (index + 1 < args.Length && int.TryParse(args[index + 1], out value));
    }

    private static bool TryReadInt64(string[] args, string option, long fallback, out long value)
    {
        value = fallback;
        int index = Array.FindIndex(args, item => string.Equals(item, option, StringComparison.OrdinalIgnoreCase));
        return index < 0 || (index + 1 < args.Length && long.TryParse(args[index + 1], out value));
    }

    private static void PrintUsage()
    {
        Console.WriteLine("OpenBlock");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  (no arguments)        Open the Vulkan 3D voxel-world window");
        Console.WriteLine("  --seed <number>       Choose the deterministic world seed (default: 9701)");
        Console.WriteLine("  --map                 Print a 16×16 map instead of opening the window");
        Console.WriteLine("  --no-mods             Skip external mods this session, retain their saved data");
        Console.WriteLine("  --chunk-x <number>    Map option: select the chunk's X coordinate");
        Console.WriteLine("  --chunk-z <number>    Map option: select the chunk's Z coordinate");
        Console.WriteLine("  --archive NAME.obr    Export an existing seed to a new archive");
        Console.WriteLine("  --check-archive FILE  Verify the complete archive");
        Console.WriteLine("  --import-archive FILE Restore only if the seed has no local save");
        Console.WriteLine("  --showcase            Open the practice island without saving");
        Console.WriteLine("  --join <IP:port>      Join a trusted shared building room");
        Console.WriteLine("  --help, -h            Show this help");
    }
}
