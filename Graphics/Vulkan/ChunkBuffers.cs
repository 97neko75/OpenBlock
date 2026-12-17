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
        public int Top;
        public ulong Capacity, IndexOffset;
    }

    private void FreeMesh(ChunkBuffer mesh)
    {
        if (mesh.Buffer.Handle != 0) _vk.DestroyBuffer(_device, mesh.Buffer, null);
        if (mesh.Memory.Handle != 0) _vk.FreeMemory(_device, mesh.Memory, null);
    }

    // Each rendered frame waits for presentation. Only mutate buffers between frames.
    private void ReplaceMesh(ChunkPosition position, int edges, ChunkMesh? prepared=null)
    {
        ChunkMesh mesh = prepared ?? ChunkMesher.Build(_world, position, _renderedChunkCenter, SceneChunkRadius);
        Vector3 origin = new(position.X * VoxelChunk.Size, 0, position.Z * VoxelChunk.Size);
        var vertices = new GpuVertex[mesh.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            VoxelVertex vertex = mesh.Vertices[i];
            vertices[i] = new GpuVertex(origin + vertex.Position, vertex.Color, vertex.Surface, vertex.Light);
        }

        ulong size=(ulong)vertices.Length*(ulong)sizeof(GpuVertex)+(ulong)mesh.Indices.Length*4;
        if (_meshes.TryGetValue(position,out var reuse) && size<=reuse.Capacity)
        {
            if (size>0) CopyMesh(reuse,vertices,mesh.Indices);
            reuse.Count=(uint)mesh.Indices.Length;
            reuse.Top=_world.GetChunk(position).UsedHeight;
            reuse.Edges=edges;
            return;
        }

        var next = new ChunkBuffer { Count = (uint)mesh.Indices.Length, Edges = edges, Top=_world.GetChunk(position).UsedHeight };
        try
        {
            if (vertices.Length > 0) Upload(next,vertices,mesh.Indices);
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

    private sealed record MeshShift(ChunkPosition Center,long Revision,VoxelWorld Area,
        List<(ChunkPosition Position,int Edges)> Pending,ChunkMesh[] Output);
    private Task<MeshShift>? _shift;

    private void ScheduleShift(ChunkPosition center)
    {
        int r=SceneChunkRadius;
        var area=_world.CaptureArea(center,r+1);
        var revision=_world.Revision;
        var pending=PendingMeshes(center,r);
        _shift=Task.Run(() =>
        {
            area.Warm(center,r+1);
            return new MeshShift(center,revision,area,pending,Bake(area,pending,center,r));
        });
    }

    private void StreamMeshes()
    {
        var center=_renderedChunkCenter;
        int r=SceneChunkRadius;
        Prune(center,r);
        _world.Warm(center,r+1);
        var pending=PendingMeshes(center,r);
        var output=Bake(_world,pending,center,r);
        for(int i=0;i<pending.Count;i++) ReplaceMesh(pending[i].Position,pending[i].Edges,output[i]);
    }

    private void Prune(ChunkPosition center,int r)
    {

        foreach (ChunkPosition key in _meshes.Keys.ToArray())
        {
            if (Math.Abs(key.X - center.X) <= r && Math.Abs(key.Z - center.Z) <= r) continue;
            FreeMesh(_meshes[key]);
            _meshes.Remove(key);
        }

    }

    private List<(ChunkPosition Position,int Edges)> PendingMeshes(ChunkPosition center,int r)
    {
        var pending=new List<(ChunkPosition Position,int Edges)>();
        for (int z = -r; z <= r; z++)
        for (int x = -r; x <= r; x++)
        {
            var position = new ChunkPosition(center.X + x, center.Z + z);
            // The mesher caps the four external edges of the visible region.
            int edges = (x == -r ? 1 : 0) | (x == r ? 2 : 0) | (z == -r ? 4 : 0) | (z == r ? 8 : 0);
            if (!_meshes.TryGetValue(position, out var mesh) || mesh.Edges != edges)
                pending.Add((position,edges));
        }

        return pending;
    }

    private static ChunkMesh[] Bake(VoxelWorld area,List<(ChunkPosition Position,int Edges)> pending,
        ChunkPosition center,int r)
    {
        var output=new ChunkMesh[pending.Count];
        Parallel.For(0,pending.Count,new ParallelOptions { MaxDegreeOfParallelism=GameSettings.Current.Workers },
            i=>output[i]=ChunkMesher.Build(area,pending[i].Position,center,r));
        return output;
    }
}
