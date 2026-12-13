namespace OpenBlock.World;

public sealed class PlayerInventory
{
    public const int SlotCount = 12;
    public const int MaximumStackSize = 64;

    private static readonly BlockType[] SlotBlocks =
    [
        BlockType.Grass,
        BlockType.Dirt,
        BlockType.Stone,
        BlockType.Water,
        BlockType.Sand,
        BlockType.Log,
        BlockType.Leaves,
        BlockType.Snow,
        BlockType.Boards, BlockType.Slate, BlockType.Adobe, BlockType.Mosaic
    ];

    private readonly int[] _counts;

    public PlayerInventory()
    {
        _counts = [32, 32, 16, 4, 0, 0, 0, 0, 0, 0, 0, 0];
    }

    private PlayerInventory(int selectedSlot, int[] counts)
    {
        if ((uint)selectedSlot >= SlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(selectedSlot));
        }

        if (counts.Length != SlotCount || counts.Any(count => count < 0 || count > MaximumStackSize))
        {
            throw new ArgumentException("Inventory counts must contain twelve stacks between 0 and 64.", nameof(counts));
        }

        SelectedSlot = selectedSlot;
        _counts = (int[])counts.Clone();
    }

    public int SelectedSlot { get; private set; }
    public BlockType SelectedBlock => SlotBlocks[SelectedSlot];
    public int SelectedCount => _counts[SelectedSlot];

    public static BlockType GetBlockType(int slot)
    {
        if ((uint)slot >= SlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }

        return SlotBlocks[slot];
    }

    public int GetCount(int slot)
    {
        if ((uint)slot >= SlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }

        return _counts[slot];
    }

    public int GetCount(BlockType block)
    {
        int slot = Array.IndexOf(SlotBlocks, block);
        return slot < 0 ? 0 : _counts[slot];
    }

    public bool SelectSlot(int slot)
    {
        if ((uint)slot >= SlotCount)
        {
            return false;
        }

        SelectedSlot = slot;
        return true;
    }

    public bool CanAdd(BlockType block, int amount = 1)
    {
        int slot = Array.IndexOf(SlotBlocks, block);
        return amount > 0 && slot >= 0 && _counts[slot] <= MaximumStackSize - amount;
    }

    public static BlockType GetDrop(BlockType block) =>
        Array.IndexOf(SlotBlocks, block) >= 0 ? block : BlockType.Air;

    public int AvailableBatches(Recipe recipe)
    {
        int space = (MaximumStackSize - GetCount(recipe.Output)) / recipe.Yield;
        foreach (Ingredient cost in recipe.Costs)
            space = Math.Min(space, GetCount(cost.Block) / cost.Quantity);
        return space;
    }

    public int Craft(int recipeIndex, bool all)
    {
        Recipe recipe = Recipe.Book[recipeIndex];
        int batches = Math.Min(AvailableBatches(recipe), all ? MaximumStackSize : 1);
        if (batches == 0) return 0;
        foreach (Ingredient cost in recipe.Costs)
            _counts[Array.IndexOf(SlotBlocks, cost.Block)] -= batches * cost.Quantity;
        SelectedSlot = Array.IndexOf(SlotBlocks, recipe.Output);
        _counts[SelectedSlot] += batches * recipe.Yield;
        return batches * recipe.Yield;
    }

    public bool TryAdd(BlockType block, int amount = 1)
    {
        if (!CanAdd(block, amount))
        {
            return false;
        }

        _counts[Array.IndexOf(SlotBlocks, block)] += amount;
        return true;
    }

    public bool TryConsumeSelected(int amount = 1)
    {
        if (amount <= 0 || _counts[SelectedSlot] < amount)
        {
            return false;
        }

        _counts[SelectedSlot] -= amount;
        return true;
    }

    internal int[] CopyCounts() => (int[])_counts.Clone();

    internal static PlayerInventory Restore(int selectedSlot, int[] counts)
    {
        try
        {
            return new PlayerInventory(selectedSlot, counts);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("The world save contains invalid inventory data.", exception);
        }
    }
}
