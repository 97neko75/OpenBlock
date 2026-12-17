namespace OpenBlock.World;

internal static class TerrainGenerator
{
    public const int CurrentVersion = 4;
    private const int TreeCellSize = 9;
    private const int TreeCanopyRadius = 2;

    public static BlockType GetBaseBlock(int worldX, int y, int worldZ, long seed, int generatorVersion)
    {
        if ((uint)y >= VoxelChunk.Height)
        {
            return BlockType.Air;
        }

        if (generatorVersion == 1)
        {
            return GetLegacyBaseBlock(worldX, y, worldZ, seed);
        }

        int surfaceY = GetSurfaceHeight(worldX, worldZ, seed,generatorVersion);
        Biome biome = GetBiome(worldX, worldZ, surfaceY, seed);
        BlockType terrain = GetTerrainBlock(worldX, y, worldZ, surfaceY, biome, seed, generatorVersion);
        return terrain == BlockType.Air ? GetTreeBlockAt(worldX, y, worldZ, seed,generatorVersion) : terrain;
    }

    public static VoxelChunk GenerateChunk(ChunkPosition position, long seed, int generatorVersion)
    {
        return generatorVersion == 1
            ? GenerateLegacyChunk(position, seed)
            : GenerateCurrentChunk(position, seed, generatorVersion);
    }

    private static VoxelChunk GenerateCurrentChunk(ChunkPosition position, long seed, int generatorVersion)
    {
        var chunk = new VoxelChunk(position);
        int originX = position.X * VoxelChunk.Size;
        int originZ = position.Z * VoxelChunk.Size;

        for (int z = 0; z < VoxelChunk.Size; z++)
        {
            for (int x = 0; x < VoxelChunk.Size; x++)
            {
                int worldX = originX + x;
                int worldZ = originZ + z;
                int surfaceY = GetSurfaceHeight(worldX, worldZ, seed,generatorVersion);
                Biome biome = GetBiome(worldX, worldZ, surfaceY, seed);

                for (int y = 0; y <= surfaceY; y++)
                {
                    BlockType block = GetTerrainBlock(worldX, y, worldZ, surfaceY, biome, seed, generatorVersion);
                    if (block != BlockType.Air)
                    {
                        chunk.SetBlock(x, y, z, block);
                    }
                }

                for (int y = surfaceY + 1; y <= VoxelWorld.SeaLevel && y < VoxelChunk.Height; y++)
                {
                    chunk.SetBlock(x, y, z, BlockType.Water);
                }
            }
        }

        GenerateTrees(chunk, originX, originZ, seed,generatorVersion);
        return chunk;
    }

    private static BlockType GetLegacyBaseBlock(int x, int y, int z, long seed)
    {
        int surfaceY = GetLegacySurfaceHeight(x, z, seed);
        if (y == 0)
        {
            return BlockType.Bedrock;
        }

        if (y == surfaceY)
        {
            return BlockType.Grass;
        }

        if (y < surfaceY)
        {
            return y >= surfaceY - 3 ? BlockType.Dirt : BlockType.Stone;
        }

        return y <= VoxelWorld.SeaLevel ? BlockType.Water : BlockType.Air;
    }

    private static VoxelChunk GenerateLegacyChunk(ChunkPosition position, long seed)
    {
        var chunk = new VoxelChunk(position);
        int originX = position.X * VoxelChunk.Size;
        int originZ = position.Z * VoxelChunk.Size;

        for (int z = 0; z < VoxelChunk.Size; z++)
        {
            for (int x = 0; x < VoxelChunk.Size; x++)
            {
                int worldX = originX + x;
                int worldZ = originZ + z;
                int surfaceY = GetLegacySurfaceHeight(worldX, worldZ, seed);
                for (int y = 0; y <= surfaceY; y++)
                {
                    BlockType block = y switch
                    {
                        0 => BlockType.Bedrock,
                        _ when y == surfaceY => BlockType.Grass,
                        _ when y >= surfaceY - 3 => BlockType.Dirt,
                        _ => BlockType.Stone
                    };
                    chunk.SetBlock(x, y, z, block);
                }

                for (int y = surfaceY + 1; y <= VoxelWorld.SeaLevel && y < VoxelChunk.Height; y++)
                {
                    chunk.SetBlock(x, y, z, BlockType.Water);
                }
            }
        }

        return chunk;
    }

    private static int GetLegacySurfaceHeight(int x, int z, long seed)
    {
        float broad = ValueNoise.Sample(x * 0.018f, z * 0.018f, seed);
        float detail = ValueNoise.Sample(x * 0.052f, z * 0.052f, seed + 7919);
        float fine = ValueNoise.Sample(x * 0.12f, z * 0.12f, seed + 104729);
        int height = (int)MathF.Round(23f + broad * 10f + detail * 4f + fine * 1.5f);
        return Math.Clamp(height, 5, VoxelChunk.Height - 2);
    }

    private static BlockType GetTerrainBlock(int x, int y, int z, int surfaceY, Biome biome, long seed, int version)
    {
        if (y == 0)
        {
            return BlockType.Bedrock;
        }

        if (y > surfaceY)
        {
            return y <= VoxelWorld.SeaLevel ? BlockType.Water : BlockType.Air;
        }

        if (y >= 3 && y <= surfaceY - 4 && IsCave(x, y, z, seed))
        {
            return BlockType.Air;
        }

        if (version >= 4)
        {
            float erosion = ValueNoise.Sample(x * .013f, z * .013f, seed + 6219);
            if (y == surfaceY && biome == Biome.Shore && erosion < -.22f) return BlockType.Clay;
            if (y == surfaceY && biome == Biome.Mountains && erosion > .3f) return BlockType.Chalk;
            if (y < surfaceY-3 && y > 1)
            {
                float seam = ValueNoise.Sample3D(x*.17f, y*.28f, z*.17f, seed+19777);
                if (seam > .58f) return BlockType.Copper;
                if (seam < -.59f) return BlockType.Gravel;
                if (y < 7 && erosion < 0) return BlockType.Basalt;
            }
        }
        if (y == surfaceY)
        {
            return biome switch
            {
                Biome.Desert or Biome.Shore => BlockType.Sand,
                Biome.Mountains when surfaceY >= 39 => BlockType.Snow,
                Biome.Mountains => BlockType.Stone,
                _ => BlockType.Grass
            };
        }

        bool sandySubsoil = biome is Biome.Desert or Biome.Shore;
        if (y >= surfaceY - (sandySubsoil ? 4 : 3))
        {
            return sandySubsoil ? BlockType.Sand : BlockType.Dirt;
        }

        // Continuous world coordinates keep the sloped seams intact across chunk borders.
        if (version >= 3 && y is >= 3 and <= 24 &&
            ValueNoise.Sample3D(x * .23f, y * .31f + x * .08f, z * .23f, seed + 80357) > .61f)
            return BlockType.Lumen;
        return BlockType.Stone;
    }

    internal static (string Name, int Height) Survey(VoxelWorld world, int x, int z)
    {
        if (world.GenerationVersion == 1) return ("LEGACY",GetLegacySurfaceHeight(x,z,world.Seed));
        int height = GetSurfaceHeight(x,z,world.Seed,world.GenerationVersion);
        return (GetBiome(x,z,height,world.Seed).ToString().ToUpperInvariant(),height);
    }

    private static int GetSurfaceHeight(int x, int z, long seed,int version)
    {
        float broad = ValueNoise.Sample(x * 0.018f, z * 0.018f, seed);
        float detail = ValueNoise.Sample(x * 0.052f, z * 0.052f, seed + 7919);
        float fine = ValueNoise.Sample(x * 0.12f, z * 0.12f, seed + 104729);

        float height = 22f + broad * 10f + detail * 4f + fine * 1.5f;
        if (broad > 0.42f)
        {
            height += (broad - 0.42f) * 26f;
        }

        if (version>=4)
        {
            float bend=ValueNoise.Sample(x*.009f,z*.009f,seed+613)*.34f;
            float river=MathF.Abs(ValueNoise.Sample(x*.006f+bend,z*.006f-bend,seed+7799));
            float bank=Math.Clamp((.075f-river)*17f,0,1);
            height+=(Math.Min(height,15f)-height)*bank*bank*(3-2*bank);
        }
        return Math.Clamp((int)MathF.Round(height), 5, VoxelChunk.Height - 2);
    }

    private static Biome GetBiome(int x, int z, int surfaceY, long seed)
    {
        if (surfaceY <= VoxelWorld.SeaLevel + 1)
        {
            return Biome.Shore;
        }

        if (surfaceY >= 36)
        {
            return Biome.Mountains;
        }

        float temperature = ValueNoise.Sample(x * 0.004f, z * 0.004f, seed + 13007);
        float moisture = ValueNoise.Sample(x * 0.009f, z * 0.009f, seed + 27011);
        if (temperature > 0.18f && moisture < -0.12f)
        {
            return Biome.Desert;
        }

        return moisture > -0.02f ? Biome.Forest : Biome.Plains;
    }

    private static bool IsCave(int x, int y, int z, long seed)
    {
        float broad = ValueNoise.Sample3D(x * 0.075f, y * 0.095f, z * 0.075f, seed + 161803);
        float detail = ValueNoise.Sample3D(x * 0.15f, y * 0.19f, z * 0.15f, seed + 314159);
        return MathF.Abs(broad + detail * 0.30f) < 0.105f;
    }

    private static void GenerateTrees(VoxelChunk chunk, int originX, int originZ, long seed,int version)
    {
        int firstCellX = FloorDiv(originX - TreeCanopyRadius, TreeCellSize);
        int lastCellX = FloorDiv(originX + VoxelChunk.Size - 1 + TreeCanopyRadius, TreeCellSize);
        int firstCellZ = FloorDiv(originZ - TreeCanopyRadius, TreeCellSize);
        int lastCellZ = FloorDiv(originZ + VoxelChunk.Size - 1 + TreeCanopyRadius, TreeCellSize);

        for (int cellZ = firstCellZ; cellZ <= lastCellZ; cellZ++)
        {
            for (int cellX = firstCellX; cellX <= lastCellX; cellX++)
            {
                if (!TryGetTree(cellX, cellZ, seed, version, out Tree tree))
                {
                    continue;
                }

                PlaceTree(chunk, originX, originZ, tree);
            }
        }
    }

    private static bool TryGetTree(int cellX, int cellZ, long seed,int version, out Tree tree)
    {
        float offsetXNoise = ValueNoise.Sample(cellX * 1.37f, cellZ * 1.37f, seed + 401);
        float offsetZNoise = ValueNoise.Sample(cellX * 1.37f, cellZ * 1.37f, seed + 809);
        int x = cellX * TreeCellSize + 2 + (int)((offsetXNoise + 1f) * 1.5f);
        int z = cellZ * TreeCellSize + 2 + (int)((offsetZNoise + 1f) * 1.5f);
        int surfaceY = GetSurfaceHeight(x, z, seed,version);
        float treeChance = ValueNoise.Sample(cellX * 2.11f, cellZ * 2.11f, seed + 1201);

        if (GetBiome(x, z, surfaceY, seed) != Biome.Forest || surfaceY <= VoxelWorld.SeaLevel + 1 || treeChance < -0.35f)
        {
            tree = default;
            return false;
        }

        int height = 4 + (int)((ValueNoise.Sample(cellX * 1.91f, cellZ * 1.91f, seed + 1601) + 1f) * 1.5f);
        tree = new Tree(x, surfaceY, z, height);
        return true;
    }

    private static void PlaceTree(VoxelChunk chunk, int originX, int originZ, Tree tree)
    {
        for (int y = tree.SurfaceY + 1; y <= tree.SurfaceY + tree.Height; y++)
        {
            SetIfInside(chunk, originX, originZ, tree.X, y, tree.Z, BlockType.Log);
        }

        for (int layer = 0; layer < 3; layer++)
        {
            int y = tree.SurfaceY + tree.Height + layer;
            int radius = layer == 2 ? 1 : TreeCanopyRadius;
            for (int dz = -radius; dz <= radius; dz++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (dx == 0 && dz == 0 && layer < 2)
                    {
                        continue;
                    }

                    SetIfInside(chunk, originX, originZ, tree.X + dx, y, tree.Z + dz, BlockType.Leaves, onlyAir: true);
                }
            }
        }
    }

    private static BlockType GetTreeBlockAt(int x, int y, int z, long seed,int version)
    {
        bool hasLeaves = false;
        int firstCellX = FloorDiv(x - TreeCanopyRadius, TreeCellSize);
        int lastCellX = FloorDiv(x + TreeCanopyRadius, TreeCellSize);
        int firstCellZ = FloorDiv(z - TreeCanopyRadius, TreeCellSize);
        int lastCellZ = FloorDiv(z + TreeCanopyRadius, TreeCellSize);

        for (int cellZ = firstCellZ; cellZ <= lastCellZ; cellZ++)
        {
            for (int cellX = firstCellX; cellX <= lastCellX; cellX++)
            {
                if (!TryGetTree(cellX, cellZ, seed, version, out Tree tree))
                {
                    continue;
                }

                int dx = x - tree.X;
                int dz = z - tree.Z;
                if (dx == 0 && dz == 0 && y > tree.SurfaceY && y <= tree.SurfaceY + tree.Height)
                {
                    return BlockType.Log;
                }

                int layer = y - (tree.SurfaceY + tree.Height);
                int radius = layer == 2 ? 1 : TreeCanopyRadius;
                if (layer is >= 0 and <= 2 && Math.Abs(dx) <= radius && Math.Abs(dz) <= radius &&
                    !(dx == 0 && dz == 0 && layer < 2))
                {
                    hasLeaves = true;
                }
            }
        }

        return hasLeaves ? BlockType.Leaves : BlockType.Air;
    }

    private static void SetIfInside(
        VoxelChunk chunk,
        int originX,
        int originZ,
        int worldX,
        int y,
        int worldZ,
        BlockType block,
        bool onlyAir = false)
    {
        int localX = worldX - originX;
        int localZ = worldZ - originZ;
        if ((uint)localX >= VoxelChunk.Size || (uint)y >= VoxelChunk.Height || (uint)localZ >= VoxelChunk.Size)
        {
            return;
        }

        if (onlyAir && chunk.GetBlock(localX, y, localZ) != BlockType.Air)
        {
            return;
        }

        chunk.SetBlock(localX, y, localZ, block);
    }

    private static int FloorDiv(int value, int divisor)
    {
        int quotient = value / divisor;
        int remainder = value % divisor;
        return remainder < 0 ? quotient - 1 : quotient;
    }

    private enum Biome
    {
        Plains,
        Forest,
        Desert,
        Shore,
        Mountains
    }

    private readonly record struct Tree(int X, int SurfaceY, int Z, int Height);

    private static class ValueNoise
    {
        public static float Sample(float x, float z, long seed)
        {
            int x0 = (int)MathF.Floor(x);
            int z0 = (int)MathF.Floor(z);
            int x1 = x0 + 1;
            int z1 = z0 + 1;
            float tx = Smooth(x - x0);
            float tz = Smooth(z - z0);

            float a = Lerp(Hash(x0, z0, seed), Hash(x1, z0, seed), tx);
            float b = Lerp(Hash(x0, z1, seed), Hash(x1, z1, seed), tx);
            return Lerp(a, b, tz);
        }

        public static float Sample3D(float x, float y, float z, long seed)
        {
            int x0 = (int)MathF.Floor(x);
            int y0 = (int)MathF.Floor(y);
            int z0 = (int)MathF.Floor(z);
            float tx = Smooth(x - x0);
            float ty = Smooth(y - y0);
            float tz = Smooth(z - z0);

            float c00 = Lerp(Hash3(x0, y0, z0, seed), Hash3(x0 + 1, y0, z0, seed), tx);
            float c10 = Lerp(Hash3(x0, y0 + 1, z0, seed), Hash3(x0 + 1, y0 + 1, z0, seed), tx);
            float c01 = Lerp(Hash3(x0, y0, z0 + 1, seed), Hash3(x0 + 1, y0, z0 + 1, seed), tx);
            float c11 = Lerp(Hash3(x0, y0 + 1, z0 + 1, seed), Hash3(x0 + 1, y0 + 1, z0 + 1, seed), tx);
            return Lerp(Lerp(c00, c10, ty), Lerp(c01, c11, ty), tz);
        }

        private static float Hash(int x, int z, long seed)
        {
            unchecked
            {
                ulong value = (ulong)seed;
                value ^= (ulong)(uint)x * 0x9E3779B185EBCA87UL;
                value ^= (ulong)(uint)z * 0xC2B2AE3D27D4EB4FUL;
                return ToSignedFloat(Mix(value));
            }
        }

        private static float Hash3(int x, int y, int z, long seed)
        {
            unchecked
            {
                ulong value = (ulong)seed;
                value ^= (ulong)(uint)x * 0x9E3779B185EBCA87UL;
                value ^= (ulong)(uint)y * 0xC2B2AE3D27D4EB4FUL;
                value ^= (ulong)(uint)z * 0x165667B19E3779F9UL;
                return ToSignedFloat(Mix(value));
            }
        }

        private static ulong Mix(ulong value)
        {
            unchecked
            {
                value ^= value >> 30;
                value *= 0xBF58476D1CE4E5B9UL;
                value ^= value >> 27;
                value *= 0x94D049BB133111EBUL;
                return value ^ (value >> 31);
            }
        }

        private static float ToSignedFloat(ulong value) =>
            (float)(value / (double)ulong.MaxValue * 2.0 - 1.0);

        private static float Smooth(float value) => value * value * (3f - 2f * value);
        private static float Lerp(float a, float b, float amount) => a + (b - a) * amount;
    }
}
