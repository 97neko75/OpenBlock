using System.Text.Json.Serialization;

namespace OpenBlock.World;

public readonly record struct ItemStack(BlockType Block, int Count)
{
    [JsonIgnore] public bool IsEmpty => Count == 0;
    internal ItemStack Remove(int amount) => amount == Count ? default : new(Block, Count - amount);
    internal int RoomFor(BlockType block) => IsEmpty || block == Block
        ? PlayerInventory.MaximumStackSize - Count : 0;
}

public sealed partial class PlayerInventory
{
    public const int HotbarSize = 9;
    public const int BackpackSize = 27;
    public const int SlotCount = HotbarSize + BackpackSize;
    public const int MaximumStackSize = 64;
    // The first nine slots ARE the hotbar. No copies or bindings to item IDs.
    private readonly ItemStack[] _slots = new ItemStack[SlotCount];
    public ItemStack this[int slot] => _slots[slot];
    public int SelectedSlot { get; private set; }
    public BlockType SelectedBlock => _slots[SelectedSlot].Block;
    public int SelectedCount => _slots[SelectedSlot].Count;

    internal static bool Stackable(BlockType block) => block != BlockType.Air && GetDrop(block)==block;

    internal bool ChooseCreative(BlockType block)
    {
        if (!Stackable(block) || !Carried.IsEmpty) return false;
        _slots[SelectedSlot]=new(block,MaximumStackSize);
        return true;
    }

    public static BlockType GetDrop(BlockType block) =>
        block switch
        {
            BlockType.Air or BlockType.Bedrock or BlockType.Flow => BlockType.Air,
            BlockType.Lit => BlockType.Lamp,
            BlockType.Active => BlockType.Switch,
            _ => Materials.Known(block) ? block : BlockType.Air
        };

    public int GetCount(BlockType block)
    {
        int total = 0;
        foreach (var item in _slots)
            if (item.Block == block) total += item.Count;
        return total;
    }

    public bool SelectSlot(int slot)
    {
        if ((uint)slot >= HotbarSize) return false;
        SelectedSlot = slot;
        return true;
    }

    public bool Equip(BlockType block)
    {
        if (!Carried.IsEmpty || (GetDrop(block) != block || block == BlockType.Air)) return false;
        if (SelectedBlock == block) return true;
        int free = -1;
        for (int i = 0; i < SlotCount; i++)
        {
            if (i < HotbarSize && _slots[i].IsEmpty && free < 0) free = i;
            if (_slots[i].Block != block) continue;
            if (i < HotbarSize) return SelectSlot(i);
            int target = SelectedBlock == BlockType.Air || free == -1 ? SelectedSlot : free;
            SwapWithHotbar(i, target);
            return SelectSlot(target);
        }
        return false;
    }

    private static int Capacity(ReadOnlySpan<ItemStack> slots, BlockType block)
    {
        int count = 0;
        foreach (var slot in slots) count += slot.RoomFor(block);
        return count;
    }

    // Fill compatible partial stacks before using free slots. Return the unplaced amount.
    private static int Insert(Span<ItemStack> slots, BlockType block, int amount)
    {
        for (int pass = 0; pass < 2 && amount > 0; pass++)
        foreach (ref var item in slots)
        {
            if (item.IsEmpty != (pass == 1)) continue;
            int moved = Math.Min(amount, item.RoomFor(block));
            if (moved == 0) continue;
            item = new(block, item.Count + moved);
            amount -= moved;
            if (amount == 0) break;
        }
        return amount;
    }

    public bool CanAdd(BlockType block, int amount = 1) =>
        Carried.IsEmpty && amount > 0 && GetDrop(block) == block && block != BlockType.Air && Capacity(_slots, block) >= amount;

    public bool TryAdd(BlockType block, int amount = 1)
    {
        if (!CanAdd(block, amount)) return false;
        Insert(_slots, block, amount);
        return true;
    }

    public bool TryConsumeSelected(int amount = 1)
    {
        if (!Carried.IsEmpty || amount <= 0 || SelectedCount < amount) return false;
        _slots[SelectedSlot] = _slots[SelectedSlot].Remove(amount);
        return true;
    }

    public bool SwapWithHotbar(int slot, int target)
    {
        if (!Carried.IsEmpty || (uint)slot >= SlotCount || (uint)target >= HotbarSize || slot == target)
            return false;
        (_slots[slot], _slots[target]) = (_slots[target], _slots[slot]);
        return true;
    }

    public bool QuickMove(int slot)
    {
        if (!Carried.IsEmpty || (uint)slot >= SlotCount || _slots[slot].IsEmpty) return false;
        Span<ItemStack> destination = slot < HotbarSize
            ? _slots.AsSpan(HotbarSize) : _slots.AsSpan(0, HotbarSize);
        var item = _slots[slot];
        int remaining = Insert(destination, item.Block, item.Count);
        _slots[slot] = item.Remove(item.Count - remaining);
        return remaining != item.Count;
    }

    public void StowHotbar()
    {
        for (int i = 0; i < HotbarSize; i++) QuickMove(i);
    }

    public void SortBackpack()
    {
        if (!Carried.IsEmpty) return;
        Span<ItemStack> bag = _slots.AsSpan(HotbarSize);
        Span<ItemStack> sorted = stackalloc ItemStack[BackpackSize];
        sorted.Clear();
        foreach (var item in bag)
            if (!item.IsEmpty) Insert(sorted, item.Block, item.Count);
        sorted.Sort(static (a, b) =>
        {
            int left = a.IsEmpty ? int.MaxValue : (int)a.Block;
            int right = b.IsEmpty ? int.MaxValue : (int)b.Block;
            return left == right ? b.Count.CompareTo(a.Count) : left.CompareTo(right);
        });
        sorted.CopyTo(bag);
    }

    internal static PlayerInventory Restore(int selectedSlot, ItemStack[] items)
    {
        var bag = new PlayerInventory();
        if (items.Length != SlotCount || !bag.SelectSlot(selectedSlot))
            throw new InvalidDataException("Invalid inventory size or hotbar selection.");
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (item == default) continue;
            if (item.Count is < 1 or > MaximumStackSize || !Stackable(item.Block))
                throw new InvalidDataException($"Invalid item in inventory slot {i}.");
            bag._slots[i] = item;
        }
        return bag;
    }

    internal static PlayerInventory Migrate(int version, int selectedSlot, int[] counts)
    {
        ReadOnlySpan<BlockType> legacy =
        [
            BlockType.Grass, BlockType.Dirt, BlockType.Stone, BlockType.Water, BlockType.Sand,
            BlockType.Log, BlockType.Leaves, BlockType.Snow, BlockType.Boards, BlockType.Slate,
            BlockType.Adobe, BlockType.Mosaic, BlockType.Lumen, BlockType.Lantern
        ];
        int size = version switch { 3 => 8, 4 => 12, 5 => 14, _ => throw new InvalidDataException() };
        if (counts.Length != size || (uint)selectedSlot >= size)
            throw new InvalidDataException($"Invalid version {version} inventory.");
        var items = new ItemStack[SlotCount];
        int next = HotbarSize;
        for (int i = 0; i < counts.Length; i++)
            if (counts[i] != 0) items[next++] = new(legacy[i], counts[i]);
        return Restore(0, items);
    }
}
