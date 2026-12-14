using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private double _growthInterval;
    private readonly List<BlockPosition> _treeEdits = new();

    private void UpdatePlants(double elapsed)
    {
        if ((_growthInterval-=elapsed)>0) return;
        _growthInterval=1;
        if (_world.Plants.Count==0) return;
        if (!_hideHud) UpdateOverlayVertices();
        _treeEdits.Clear();
        // Restrict simulation to the visible area. Elapsed game time survives unloading.
        foreach (var plant in _world.Plants.Values.ToArray())
        {
            var p=plant.Root;
            if (!IsInsideRenderedArea(p.X,p.Z)) continue;
            if (!plant.Mature && _world.Clock.Days>=plant.Due)
                _world.Grow(p,WouldIntersectPlayer,_treeEdits);
            if (plant.Automatic && _world.Plants[p].Mature)
                _world.Harvest(p,true,_treeEdits);
        }
        if (_treeEdits.Count>0) RefreshBatch(_treeEdits.ToArray());
    }

    private void UseNursery()
    {
        CancelActions();
        if (!TryRaycast(6,out var hit) || !_world.Plants.TryGetValue(new(hit.X,hit.Y,hit.Z),out var plant))
        { Notify("AIM AT NURSERY"); return; }
        var p=plant.Root;
        if (ShiftDown)
        {
            _world.Plants[p]=plant with {Automatic=!plant.Automatic};
            InventoryChanged(plant.Automatic ? "MANUAL HARVEST" : "AUTO ON / ADD SIDE CRATE");
            return;
        }
        _treeEdits.Clear();
        string message = plant.Mature ? _world.Harvest(p,false,_treeEdits)
            : _world.Grow(p,WouldIntersectPlayer,_treeEdits);
        if (_treeEdits.Count>0) RefreshBatch(_treeEdits.ToArray());
        Notify(message);
    }
}
