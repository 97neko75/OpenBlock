namespace OpenBlock.World;

internal static class TerrainGenerator
{
    public static BlockType GetBaseBlock(int worldX, int y, int worldZ, long seed)
    {
        if ((uint)y >= VoxelChunk.Height)
        {
            return BlockType.Air;
        }

        int surfaceY = GetSurfaceHeight(worldX, worldZ, seed);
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

    public static VoxelChunk GenerateChunk(ChunkPosition position, long seed)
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
                int surfaceY = GetSurfaceHeight(worldX, worldZ, seed);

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

    private static int GetSurfaceHeight(int x, int z, long seed)
    {
        float broad = ValueNoise.Sample(x * 0.018f, z * 0.018f, seed);
        float detail = ValueNoise.Sample(x * 0.052f, z * 0.052f, seed + 7919);
        float fine = ValueNoise.Sample(x * 0.12f, z * 0.12f, seed + 104729);

        int height = (int)MathF.Round(23f + broad * 10f + detail * 4f + fine * 1.5f);
        return Math.Clamp(height, 5, VoxelChunk.Height - 2);
    }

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

        private static float Hash(int x, int z, long seed)
        {
            unchecked
            {
                ulong value = (ulong)seed;
                value ^= (ulong)(uint)x * 0x9E3779B185EBCA87UL;
                value ^= (ulong)(uint)z * 0xC2B2AE3D27D4EB4FUL;
                value ^= value >> 30;
                value *= 0xBF58476D1CE4E5B9UL;
                value ^= value >> 27;
                value *= 0x94D049BB133111EBUL;
                value ^= value >> 31;

                double normalized = value / (double)ulong.MaxValue;
                return (float)(normalized * 2.0 - 1.0);
            }
        }

        private static float Smooth(float value) => value * value * (3f - 2f * value);
        private static float Lerp(float a, float b, float amount) => a + (b - a) * amount;
    }
}
