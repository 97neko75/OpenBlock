using System.Buffers;
using System.Numerics;

namespace OpenBlock.World;

// Two independent channels let the sun change continuously without re-meshing.
// Exactly one light radius of padding covers every path reaching a face,
// including faces on the neighboring side of the chunk boundary.
internal sealed class ChunkLighting : IDisposable
{
    public const int Radius = 8;
    private const int Width = VoxelChunk.Size + 2 * Radius + 2;
    private const int Plane = Width * Width;
    private const int Volume = Plane * (VoxelChunk.Height + 2);
    private const int Halo = Radius + 1;
    private readonly byte[] _sky = Rent();
    private readonly byte[] _glow = Rent();
    private readonly byte[] _solid = Rent();
    private readonly Queue<int> _front = new();

    private static byte[] Rent() => ArrayPool<byte>.Shared.Rent(Volume);
    public void Dispose()
    {
        ArrayPool<byte>.Shared.Return(_sky);
        ArrayPool<byte>.Shared.Return(_glow);
        ArrayPool<byte>.Shared.Return(_solid);
    }

    private static int Index(int x, int y, int z) => x + Halo + (z + Halo) * Width + (y + 1) * Plane;

    public void Bake(VoxelWorld world, ChunkPosition position)
    {
        int top = 0;
        for (int dz=-1; dz<=1; dz++)
        for (int dx=-1; dx<=1; dx++)
            top = Math.Max(top, world.GetChunk(new(position.X+dx,position.Z+dz)).UsedHeight);
        int used = (top+2)*Plane;
        Array.Clear(_sky, 0, used);
        Array.Clear(_glow, 0, used);
        Array.Fill(_solid, (byte)1, 0, used);
        int originX = position.X * VoxelChunk.Size;
        int originZ = position.Z * VoxelChunk.Size;
        for (int z = -Radius; z < VoxelChunk.Size + Radius; z++)
        for (int x = -Radius; x < VoxelChunk.Size + Radius; x++)
        {
            VoxelChunk chunk = world.GetChunk(ChunkPosition.FromWorld(originX + x, originZ + z));
            int lx = ChunkPosition.LocalCoordinate(x);
            int lz = ChunkPosition.LocalCoordinate(z);
            byte sunlight = Radius;
            int i = Index(x, top, z);
            _sky[i] = sunlight;
            for (int y = top - 1; y >= 0; y--)
            {
                i -= Plane;
                BlockType block = chunk.GetBlock(lx, y, lz);
                if (block is BlockType.Air or BlockType.Water or BlockType.Flow)
                {
                    _solid[i] = 0;
                    _sky[i] = sunlight;
                    continue;
                }
                sunlight = 0;
                if (block is BlockType.Lantern or BlockType.Lumen or BlockType.Lit or BlockType.Active)
                {
                    _glow[i] = block == BlockType.Lumen ? (byte)3 : (byte)Radius;
                    _front.Enqueue(i);
                }
            }
        }
        Spread(_glow);

        // Only seed open edges of skylit columns, not the entire atmosphere.
        for (int i = Plane; i < used - Plane; i++)
        {
            if (_solid[i] != 0 || _sky[i] != 0) continue;
            if (_sky[i-1] == Radius || _sky[i+1] == Radius ||
                _sky[i-Width] == Radius || _sky[i+Width] == Radius)
            {
                _sky[i] = Radius - 1;
                _front.Enqueue(i);
            }
        }
        Spread(_sky);
    }

    private void Spread(byte[] channel)
    {
        ReadOnlySpan<int> offsets = [-1, 1, -Width, Width, -Plane, Plane];
        while (_front.TryDequeue(out int i))
        {
            byte level = (byte)(channel[i] - 1);
            foreach (int offset in offsets)
            {
                int n = i + offset;
                if (_solid[n] != 0 || channel[n] >= level) continue;
                channel[n] = level;
                if (level > 1) _front.Enqueue(n);
            }
        }
    }

    public Vector2 Sample(int x, int y, int z)
    {
        int i = Index(x, y, z);
        return new Vector2(_sky[i], _glow[i]) / Radius;
    }
}
