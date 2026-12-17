using OpenBlock.Mods;
using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private void OnPluginWorldBlockChanged(BlockPosition p,BlockType before,BlockType after)=>
        _mods.BlockChanged(new(p.X,p.Y,p.Z,(ModBlock)before,(ModBlock)after));

    private readonly List<BlockPosition> _modEdits = new();

    internal void LoadMods(bool enabled)
    {
        _mods.LoadAll(Path.Combine(AppContext.BaseDirectory,"Mods"), new(
            _world, msg => Notify(msg),
            () => new(_cameraPosition.X,_cameraPosition.Y,_cameraPosition.Z,_cameraYaw,_cameraPitch,_isFlying),
            () => TryRaycast(6,out var hit) ? new ModTarget(new(hit.X,hit.Y,hit.Z),
                new(hit.PlaceX,hit.PlaceY,hit.PlaceZ),(ModBlock)_world.GetBlock(hit.X,hit.Y,hit.Z)) : null,
            WouldIntersectPlayer, p => { _modEdits.Add(p); _dirty = true; },
            () => { _dirty = true; UpdateOverlayVertices(); }, () => _echo = null),enabled);
        FlushMods();
    }

    private void FlushMods()
    {
        _mods.Flush();
        if (_modEdits.Count != 0)
        {
            RefreshBatch(_modEdits.ToArray());
            _modEdits.Clear();
            UpdateOverlayVertices();
        }
        if (_bookRevision == Recipe.Revision) return;
        _bookRevision = Recipe.Revision;
        _recipe = 0;
        _gridOpen = false;
        UpdateOverlayVertices();
    }
}
