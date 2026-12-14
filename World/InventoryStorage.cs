namespace OpenBlock.World;

public sealed partial class PlayerInventory
{
    internal int Transfer(ItemStack[] crate, int slot, bool store, bool single = false, bool matching = false)
    {
        if (!Carried.IsEmpty) return 0;
        var from = store ? _slots : crate;
        var to = store ? crate : _slots;
        if ((uint)slot >= from.Length || from[slot].IsEmpty) return 0;
        var item = from[slot];
        if (matching && !to.Any(s => s.Block == item.Block)) return 0;
        int count = single ? 1 : item.Count;
        int moved = count - Insert(to, item.Block, count);
        from[slot] = item.Remove(moved);
        return moved;
    }

    internal int TransferMany(ItemStack[] crate, bool store, bool matching)
    {
        int moved = 0;
        for (int i=0; i<(store ? SlotCount : crate.Length); i++)
            moved += Transfer(crate,i,store,matching:matching);
        return moved;
    }

    internal bool SpendSelectedMaterial(int quantity)
    {
        var block = SelectedBlock;
        if (quantity <= 0 || block == BlockType.Air || !Carried.IsEmpty || GetCount(block) < quantity)
            return false;
        // Keep the active stack usable while reserves remain.
        for (int i=SlotCount-1; i>=0 && quantity>0; i--)
        {
            if (i == SelectedSlot || _slots[i].Block != block) continue;
            int used = Math.Min(quantity,_slots[i].Count);
            _slots[i] = _slots[i].Remove(used);
            quantity -= used;
        }
        return quantity == 0 || TryConsumeSelected(quantity);
    }
}
