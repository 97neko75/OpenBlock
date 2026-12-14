using System.Numerics;
using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private BuildMode _buildMode;
    private readonly BlockPosition[] _plan = new BlockPosition[128];
    private bool _lastCabin;
    private BlockPosition[]? _lastBatch;
    private BlockType _lastMaterial;

    private void CycleBuild()
    {
        CancelActions();
        _buildMode = (BuildMode)(((int)_buildMode + 1) % 6);
        Notify($"BUILD / {_buildMode}");
    }

    private string? Plan(BlockHit hit, out int count)
    {
        Vector3 look = GetForwardDirection();
        int x = Math.Abs(look.X)>Math.Abs(look.Z) ? Math.Sign(look.X) : 0;
        int z = x==0 ? Math.Sign(look.Z) : 0;
        count = Building.Layout(_buildMode,new(hit.PlaceX,hit.PlaceY,hit.PlaceZ),x,z,_plan);
        if (_buildMode != BuildMode.Cabin && SelectedBlock is BlockType.Air or BlockType.Crate or BlockType.Nursery)
            return "SELECT MATERIAL";
        foreach (var p in _plan.AsSpan(0,count))
        {
            if ((uint)p.Y>=VoxelChunk.Height || !IsInsideRenderedArea(p.X,p.Z) ||
                WouldIntersectPlayer(p.X,p.Y,p.Z) || _world.GetBlock(p.X,p.Y,p.Z)!=BlockType.Air)
                return "BLOCKED";
        }
        if (_buildMode==BuildMode.Cabin) return Cabin.Validate(_world,_plan.AsSpan(0,count));
        return _world.Inventory.GetCount(SelectedBlock)<count ? "NEED MORE" : null;
    }

    private void RefreshBatch(BlockPosition[] cells)
    {
        var refreshed = new HashSet<ChunkPosition>();
        foreach (var p in cells) RefreshBlock(p.X,p.Z,refreshed);
        _dirty = true;
    }

    private void BuildBatch(BlockHit hit)
    {
        string? error=Plan(hit,out int count);
        if (error!=null) { Notify(error); return; }
        var type=SelectedBlock;
        bool cabin = _buildMode==BuildMode.Cabin;
        if (!(cabin ? Cabin.Place(_world,_plan.AsSpan(0,count)) : Building.Place(_world,_plan.AsSpan(0,count)))) return;
        _lastCabin=cabin;
        _lastBatch=_plan[..count];
        _lastMaterial=type;
        RefreshBatch(_lastBatch);
        Notify($"BUILT {count} / Z UNDO");
    }

    private void UndoBuild()
    {
        CancelActions();
        if (_lastCabin && _lastBatch is { } house)
        {
            if(!Cabin.Undo(_world,house)) { Notify("CHECK HOUSE AND PACK SPACE"); return; }
            RefreshBatch(house);
            _lastBatch=null;
            Notify("CABIN UNDONE");
            return;
        }
        if (_lastBatch is not { } cells || cells.Any(p=>_world.GetBlock(p.X,p.Y,p.Z)!=_lastMaterial))
        { Notify("NO RECENT BUILD"); return; }
        if (!_world.Inventory.TryAdd(_lastMaterial,cells.Length))
        { Notify("NEED RETURN SPACE"); return; }
        foreach (var p in cells) _world.SetBlock(p.X,p.Y,p.Z,BlockType.Air);
        RefreshBatch(cells);
        _lastBatch=null;
        Notify("BUILD UNDONE");
    }

    private void DrawBuildPreview()
    {
        if (_buildMode==BuildMode.Single) return;
        string title = $"B  {_buildMode}   AIM AT SURFACE";
        Vector3 tint = Muted;
        if (_cursorCaptured && TryRaycast(6f,out var hit))
        {
            string? error=Plan(hit,out int count);
            bool storage=_world.GetBlock(hit.X,hit.Y,hit.Z)==BlockType.Crate && !ShiftDown;
            if (storage) error="SHIFT TO BUILD";
            title=$"B  {_buildMode}   {count} / {_world.Inventory.GetCount(SelectedBlock)}   {error ?? "READY"}";
            if (_buildMode==BuildMode.Cabin) title=$"B  CABIN   {error ?? "READY"}";
            tint=error==null ? Mint : Coral;
            var vp=CreateViewProjectionMatrix();
            Span<Vector4> corners=stackalloc Vector4[8];
            foreach (var p in _plan.AsSpan(0,count))
            {
                for (int i=0;i<8;i++)
                    corners[i]=Vector4.Transform(new Vector4(p.X+(i&1),p.Y+((i>>1)&1),p.Z+(i>>2),1),vp);
                for (int i=0;i<8;i++)
                for (int bit=1;bit<=4;bit*=2)
                {
                    if ((i&bit)!=0) continue;
                    var a=corners[i]; var b=corners[i|bit];
                    if (a.W<.12f || b.W<.12f) continue;
                    Vector2 u=new(640+640*a.X/a.W,360+360*a.Y/a.W);
                    Vector2 v=new(640+640*b.X/b.W,360+360*b.Y/b.W);
                    if (Vector2.DistanceSquared(u,v)<1) continue;
                    var normal=Vector2.Normalize(new(u.Y-v.Y,v.X-u.X));
                    Quad(u-normal,v-normal,v+normal,u+normal,tint,.68f);
                }
            }
        }
        if (_buildMode==BuildMode.Cabin)
        {
            string costs=string.Join("    ",Cabin.Costs.Select(c=>$"{c.Block} {_world.Inventory.GetCount(c.Block)}/{c.Count}"));
            int w=costs.Length*12+30;
            Tile(new(640-w/2,425,w,35),Ink,.94f);
            Label(costs,641-costs.Length*6,435,Paper);
        }
        int half=title.Length*6+18;
        Tile(new(640-half,470,2*half,35),Ink,.94f);
        Label(title,641-title.Length*6,480,tint);
    }
}
