namespace OpenBlock.World;

public sealed partial class PlayerInventory
{
    public ItemStack Carried { get; private set; }
    private int _origin;

    public bool Take(int slot, bool half)
    {
        if (!Carried.IsEmpty || (uint)slot >= SlotCount || _slots[slot].IsEmpty) return false;
        var item = _slots[slot];
        int amount = half ? (item.Count + 1) / 2 : item.Count;
        _origin = slot;
        Carried = new(item.Block, amount);
        _slots[slot] = item.Remove(amount);
        return true;
    }

    public bool CanDistributeTo(int slot) => !Carried.IsEmpty && (uint)slot < SlotCount &&
        _slots[slot].RoomFor(Carried.Block) > 0;

    public bool DropInto(int slot, bool one)
    {
        if (Carried.IsEmpty || (uint)slot >= SlotCount) return false;
        var other = _slots[slot];
        if (other.IsEmpty || other.Block == Carried.Block)
            return Deposit(slot, one ? 1 : Carried.Count);
        if (one) return false;

        // A swap after splitting a stack must not leave a 37th stack stranded.
        if (Capacity(_slots, other.Block) - other.RoomFor(other.Block) < other.Count) return false;
        (_slots[slot], Carried) = (Carried, other);
        return true;
    }

    private bool Deposit(int slot, int amount)
    {
        int moved = Math.Min(_slots[slot].RoomFor(Carried.Block), amount);
        if (moved <= 0) return false;
        _slots[slot] = new(Carried.Block, _slots[slot].Count + moved);
        Carried = Carried.Remove(moved);
        return true;
    }

    // The HUD and the release event use the same allocation, including partial stacks.
    internal int PlanDistribution(IReadOnlyList<int> path, bool oneEach, Span<int> amounts)
    {
        amounts.Clear();
        Span<int> targets = stackalloc int[SlotCount];
        int n = 0;
        for (int i = 0; i < path.Count; i++)
        {
            int slot = path[i];
            if (n >= Carried.Count) break;
            if (CanDistributeTo(slot) && !targets[..n].Contains(slot)) targets[n++] = slot;
        }
        if (n == 0) return 0;
        int share = oneEach ? 1 : Carried.Count / n;
        int total = 0;
        foreach (int slot in targets[..n])
        {
            amounts[slot] = Math.Min(share, _slots[slot].RoomFor(Carried.Block));
            total += amounts[slot];
        }
        return total;
    }

    public int Distribute(IReadOnlyList<int> path, bool oneEach)
    {
        Span<int> amounts = stackalloc int[SlotCount];
        int moved = PlanDistribution(path, oneEach, amounts);
        for (int i = 0; i < SlotCount; i++)
            if (amounts[i] != 0) Deposit(i, amounts[i]);
        return moved;
    }

    public bool Gather()
    {
        if (Carried.IsEmpty) return false;
        int start = Carried.Count;
        for (int pass = 0; pass < 2; pass++)
        for (int i = 0; i < SlotCount && Carried.Count < MaximumStackSize; i++)
        {
            var item = _slots[i];
            if (item.Block != Carried.Block || (pass == 0 && item.Count == MaximumStackSize)) continue;
            int amount = Math.Min(MaximumStackSize - Carried.Count, item.Count);
            _slots[i] = item.Remove(amount);
            Carried = new(item.Block, Carried.Count + amount);
        }
        return Carried.Count != start;
    }

    private void Settle(Span<ItemStack> destination)
    {
        if (Carried.IsEmpty) return;
        ref ItemStack source = ref destination[_origin];
        int amount = Math.Min(source.RoomFor(Carried.Block), Carried.Count);
        if (amount > 0) source = new(Carried.Block, source.Count + amount);
        if (Insert(destination, Carried.Block, Carried.Count - amount) != 0)
            throw new InvalidOperationException("No return space for carried items.");
    }

    public void ReturnCarried()
    {
        Settle(_slots);
        Carried = default;
    }

    // Autosave can occur halfway through a drag. Persist a complete, playable layout
    // without changing the player's live cursor or writing a separate transient slot.
    internal ItemStack[] Snapshot()
    {
        var copy = (ItemStack[])_slots.Clone();
        Settle(copy);
        return copy;
    }
}
