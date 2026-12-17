namespace OpenBlock.World;

public readonly record struct CraftPreview(bool HasMaterials, bool CanMakeOne, int Batches);

public sealed partial class PlayerInventory
{
    // Spend small stacks first to free space. For equal stacks prefer backpack slots.
    private static bool SpendSmallest(Span<ItemStack> items, BlockType block, int need)
    {
        while (need > 0)
        {
            int index = -1;
            for (int i = items.Length - 1; i >= 0; i--)
                if (items[i].Block == block && (index < 0 || items[i].Count < items[index].Count))
                    index = i;
            if (index < 0) return false;
            int used = Math.Min(need, items[index].Count);
            items[index] = items[index].Remove(used);
            need -= used;
        }
        return true;
    }

    private static void Spend(Span<ItemStack> items, Recipe recipe, int batches)
    {
        foreach (Ingredient cost in recipe.Costs)
            if (!SpendSmallest(items,cost.Block,cost.Quantity*batches))
                throw new InvalidOperationException("Missing recipe inputs.");
    }

    public CraftPreview Preview(Recipe recipe)
    {
        if (!Carried.IsEmpty) return default;
        int limit = SlotCount * MaximumStackSize;
        foreach (Ingredient cost in recipe.Costs)
            limit = Math.Min(limit, GetCount(cost.Block) / cost.Quantity);
        if (limit == 0) return default;

        Span<ItemStack> trial = stackalloc ItemStack[SlotCount];
        _slots.CopyTo(trial);
        Spend(trial, recipe, 1);
        bool single = Capacity(trial, recipe.Output) >= recipe.Yield;
        // Making a larger batch may free a slot that a single batch cannot.
        // With a fixed consumption order, fewer batches can never free more space.
        while (limit > 1)
        {
            _slots.CopyTo(trial);
            Spend(trial, recipe, limit);
            int fit = Capacity(trial, recipe.Output) / recipe.Yield;
            if (fit >= limit) return new(true, single, limit);
            limit = fit;
        }
        return new(true, single, single ? 1 : 0);
    }

    public int Craft(int recipeIndex, bool all)
    {
        if ((uint)recipeIndex >= Recipe.Book.Count) return 0;
        Recipe recipe = Recipe.Book[recipeIndex];
        var plan = Preview(recipe);
        int batches = all ? plan.Batches : plan.CanMakeOne ? 1 : 0;
        if (batches == 0) return 0;

        Span<ItemStack> result = stackalloc ItemStack[SlotCount];
        _slots.CopyTo(result);
        Spend(result, recipe, batches);
        int made = batches * recipe.Yield;
        if (Insert(result, recipe.Output, made) != 0) return 0;
        result.CopyTo(_slots);
        return made;
    }
}
