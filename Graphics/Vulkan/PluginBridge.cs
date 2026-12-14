using OpenBlock.Mods;
using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private void OnPluginWorldBlockChanged(BlockPosition p,BlockType before,BlockType after)=>
        _mods.BlockChanged(new(p.X,p.Y,p.Z,(ModBlock)before,(ModBlock)after));

    internal void LoadMods(ModLoader mods) => mods.LoadAll(
        Path.Combine(AppContext.BaseDirectory,"Mods"),
        _world.Seed,
        Notify,
        (x,y,z)=>(ModBlock)_world.GetBlock(x,y,z),
        SetPluginBlock,
        ()=>new(_cameraPosition.X,_cameraPosition.Y,_cameraPosition.Z,_cameraYaw,_cameraPitch,_isFlying));

    private bool SetPluginBlock(int x,int y,int z,ModBlock block)
    {
        if(!Enum.IsDefined(block)) return false;
        var type=(BlockType)block;
        if(!_world.SetBlock(x,y,z,type)) return false;
        RefreshBlock(x,z);
        _dirty=true;
        return true;
    }
}
