using System.Numerics;
using OpenBlock.World;
using Silk.NET.Vulkan;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private sealed class ChunkBuffer
    {
        public Silk.NET.Vulkan.Buffer Buffer;
        public DeviceMemory Memory;
        public uint Count;
        public int Edges;
    }

    private void FreeMesh(ChunkBuffer mesh)
    {
        if (mesh.Buffer.Handle != 0) _vk.DestroyBuffer(_device, mesh.Buffer, null);
        if (mesh.Memory.Handle != 0) _vk.FreeMemory(_device, mesh.Memory, null);
    }

    // Each rendered frame waits for presentation. Only mutate buffers between frames.
    private void ReplaceMesh(ChunkPosition position, int edges)
    {
        ChunkMesh mesh = ChunkMesher.Build(_world, position, _renderedChunkCenter, SceneChunkRadius);
        Vector3 origin = new(position.X * VoxelChunk.Size, 0, position.Z * VoxelChunk.Size);
        var vertices = new GpuVertex[mesh.Indices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            VoxelVertex vertex = mesh.Vertices[mesh.Indices[i]];
            vertices[i] = new GpuVertex(origin + vertex.Position, vertex.Color, vertex.Surface, vertex.Light);
        }

        var next = new ChunkBuffer { Count = (uint)vertices.Length, Edges = edges };
        try
        {
            if (vertices.Length > 0) Upload(next, vertices);
        }
        catch
        {
            FreeMesh(next);
            throw;
        }
        if (_meshes.Remove(position, out ChunkBuffer? previous)) FreeMesh(previous);
        _meshes.Add(position, next);
    }

    private void RefreshBlock(int x, int z, HashSet<ChunkPosition>? refreshed = null)
    {
        var center = ChunkPosition.FromWorld(x, z);
        void Neighbor(int dx, int dz)
        {
            var position = new ChunkPosition(center.X + dx, center.Z + dz);
            if ((refreshed == null || refreshed.Add(position)) && _meshes.TryGetValue(position, out var mesh))
                ReplaceMesh(position, mesh.Edges);
        }
        Neighbor(0, 0);
        int localX = ChunkPosition.LocalCoordinate(x);
        int localZ = ChunkPosition.LocalCoordinate(z);
        // A changed opening can redirect skylight down an entire shaft.
        const int reach = ChunkLighting.Radius;
        int dx = localX < reach ? -1 : localX >= VoxelChunk.Size - reach ? 1 : 0;
        int dz = localZ < reach ? -1 : localZ >= VoxelChunk.Size - reach ? 1 : 0;
        if (dx != 0) Neighbor(dx, 0);
        if (dz != 0) Neighbor(0, dz);
        int distanceX = Math.Min(localX + 1, VoxelChunk.Size - localX);
        int distanceZ = Math.Min(localZ + 1, VoxelChunk.Size - localZ);
        if (dx != 0 && dz != 0 && distanceX + distanceZ <= reach) Neighbor(dx, dz);
    }

    private void StreamMeshes()
    {
        const int r = SceneChunkRadius;
        var center = _renderedChunkCenter;
        foreach (ChunkPosition key in _meshes.Keys.ToArray())
        {
            if (Math.Abs(key.X - center.X) <= r && Math.Abs(key.Z - center.Z) <= r) continue;
            FreeMesh(_meshes[key]);
            _meshes.Remove(key);
        }

        for (int z = -r; z <= r; z++)
        for (int x = -r; x <= r; x++)
        {
            var position = new ChunkPosition(center.X + x, center.Z + z);
            // The mesher caps the four external edges of the visible region.
            int edges = (x == -r ? 1 : 0) | (x == r ? 2 : 0) | (z == -r ? 4 : 0) | (z == r ? 8 : 0);
            if (!_meshes.TryGetValue(position, out var mesh) || mesh.Edges != edges)
                ReplaceMesh(position, edges);
        }
    }
}
