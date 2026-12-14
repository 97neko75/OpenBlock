using OpenBlock.World;
using Silk.NET.Input;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private ItemStack[]? _crate;
    private const int FirstCrateSlot = 80;
    private static Region CrateRect(int i) => new(790+i%6*66,176+i/6*66,62,62);
    private static readonly Region Match = new(790,451,394,43);

    private void OpenStorage(BlockHit hit)
    {
        _crate = _world.OpenCrate(new(hit.X,hit.Y,hit.Z));
        ToggleBackpack();
    }

    private void StorageClick(int id, bool single)
    {
        if (_crate == null) return;
        var bag = _world.Inventory;
        if (id == CloseId) { ToggleBackpack(); return; }
        if (id == SortId) { bag.SortBackpack(); InventoryChanged(); return; }
        if (id == StowId) { bag.StowHotbar(); InventoryChanged(); return; }
        int moved;
        if (IsSlot(id)) moved = bag.Transfer(_crate,id,true,single);
        else if (id >= FirstCrateSlot) moved = bag.Transfer(_crate,id-FirstCrateSlot,false,single);
        else if (id is MakeId or MakeAllId or MatchId)
            moved = bag.TransferMany(_crate,id != MakeAllId,id == MatchId);
        else return;
        if (moved > 0) InventoryChanged($"MOVED {moved}");
        else Notify("NOTHING MOVED");
    }
    private const int MatchId = 65;

    private void DrawStorage(ItemStack[] crate)
    {
        Cube(BlockType.Crate,808,105,18);
        Label("STORAGE",842,96,Paper,3);
        Button(Close,CloseId,"ESC",true);
        for (int i=0;i<crate.Length;i++)
        {
            var rect = CrateRect(i);
            bool hot = _hover == FirstCrateSlot+i;
            Tile(rect,hot ? Amber : Line);
            Tile(new(rect.X+2,rect.Y+2,58,58),hot ? Steel : Well);
            DrawStack(crate[i],rect.X+31,rect.Y+30,21);
        }
        int used = crate.Count(i=>!i.IsEmpty);
        Label($"{used} / 18",790,399,Muted);
        if (_hover >= FirstCrateSlot && !crate[_hover-FirstCrateSlot].IsEmpty)
        {
            var item = crate[_hover-FirstCrateSlot];
            Label($"{item.Block} X{item.Count}",964,399,Amber);
        }
        Button(Match,MatchId,"STORE MATCHING",used>0);
        Button(Make,MakeId,"STORE ALL",true);
        Button(MakeAll,MakeAllId,"TAKE ALL",used>0);
        Label("RIGHT CLICK   MOVE ONE",790,578,Muted);
    }
}
