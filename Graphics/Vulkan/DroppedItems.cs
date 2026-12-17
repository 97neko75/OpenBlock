using OpenBlock.World;
using Silk.NET.Input;
using Silk.NET.Vulkan;
using System.Numerics;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private static readonly int[] ItemFace = [0,1,2,0,2,3];
    private readonly ChunkBuffer _itemMesh = new();
    private GpuVertex[]? _itemVertices;

    private void DropFrom(int slot)
    {
        if ((uint)slot >= PlayerInventory.SlotCount || _world.Inventory[slot].IsEmpty) return;
        bool stack = _keyboard.IsKeyPressed(Key.ControlLeft) || _keyboard.IsKeyPressed(Key.ControlRight);
        var item = _world.Inventory[slot];
        CancelActions();
        if (!_world.Throw(slot,stack,_cameraPosition,GetForwardDirection()))
        {
            Notify("CANNOT DROP HERE");
            return;
        }
        InventoryChanged($"DROPPED {item.Block} X{(stack ? item.Count : 1)}");
    }

    // Reuse the same coherent buffer after the draw fence. Terrain meshes stay untouched.
    private void UploadItems()
    {
        _itemMesh.Count = 0;
        var pets = _world.Simulation.State.Pets;
        var players = _world.Connection?.Others ?? [];
        if (_world.Drops.Count == 0 && pets.Count==0 && players.Length==0) return;
        if (_itemVertices == null)
        {
            _itemVertices = new GpuVertex[(VoxelWorld.MaxDrops+180)*36];
            Upload(_itemMesh,_itemVertices);
        }
        int count = 0;
        float t = (float)(_world.Clock.Phase * WorldClock.SecondsPerDay);

        foreach (var drop in _world.Drops)
        {
            if (!IsInsideRenderedArea((int)MathF.Floor(drop.X),(int)MathF.Floor(drop.Z))) continue;
            var block=drop.Stack.Block;
            float phase = t*1.5f + (int)block;
            var center = drop.Center + Vector3.UnitY*(.07f + .035f*MathF.Sin(phase*2));
            var rotation = Matrix4x4.CreateRotationY(phase);
            float scale = .245f + .046f * MathF.Log2(drop.Stack.Count)/6;
            foreach (var face in ChunkMesher.Faces)
            {
                var tint = BlockCatalog.ColorFor(block, face.Dy > 0, face.Shade);
                float surface = BlockCatalog.Surface(block,face.Dy>0);
                foreach (int i in ItemFace)
                {
                    var offset = Vector3.Transform((face.Corners[i] - new Vector3(.5f))*scale,rotation);
                    _itemVertices[count++] = new(center+offset,tint,surface,new(.88f,.23f));
                }
            }
        }
        void Part(Vector3 center,Vector3 size,BlockType type)
        {
            foreach(var face in ChunkMesher.Faces)
            foreach(int k in ItemFace)
            {
                var v=center+(face.Corners[k]-new Vector3(.5f))*size;
                _itemVertices[count++]=new(v,BlockCatalog.ColorFor(type,face.Dy>0,face.Shade),
                    BlockCatalog.Surface(type,face.Dy>0),new(.94f,.45f));
            }
        }
        foreach (var pet in pets)
        {
            if (!IsInsideRenderedArea((int)pet.X,(int)pet.Z)) continue;
            var center=new Vector3(pet.X,pet.Y+.06f*MathF.Sin(t*4+pet.Id),pet.Z);
            Part(center,new(.34f,.29f,.34f),BlockType.Lit);
            Part(center+new Vector3(0,.16f,0),new(.23f,.06f,.23f),BlockType.Basalt);
            for(int sign=-1;sign<=1;sign+=2)
                Part(center+new Vector3(sign*.26f,.1f+.08f*MathF.Sin(16*t),0),new(.21f,.05f,.18f),BlockType.Copper);
        }
        foreach (var p in players)
        {
            Part(p-new Vector3(0,.12f,0),new(.5f,.5f,.5f),BlockType.Chalk);
            Part(p-new Vector3(0,.76f,0),new(.56f,.74f,.38f),BlockType.Lit);
            for(int sign=-1;sign<=1;sign+=2)
                Part(p+new Vector3(sign*.16f,-1.37f,0),new(.23f,.5f,.28f),BlockType.Basalt);
        }
        if (count == 0) return;
        ulong length = (ulong)(count*sizeof(GpuVertex));
        void* ptr;
        Ensure(_vk.MapMemory(_device,_itemMesh.Memory,0,length,default,&ptr),"map ground items");
        try
        {
            fixed (GpuVertex* src = _itemVertices) System.Buffer.MemoryCopy(src,ptr,length,length);
            _itemMesh.Count=(uint)count;
        }
        finally { _vk.UnmapMemory(_device,_itemMesh.Memory); }
    }
}
