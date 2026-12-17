namespace OpenBlock.World;



public readonly record struct Ingredient(BlockType Block, int Quantity);

public sealed record Recipe(BlockType Output, int Yield, params Ingredient[] Costs)
{
    public string? DisplayName { get; init; }
    internal string? SourceModId { get; init; }
    internal string? SourceRecipeId { get; init; }

    internal string? OwnerKey { get; init; }
    internal BlockType[]? Pattern { get; init; }
    private static readonly List<Recipe> MutableBook =
    [
        new(BlockType.Boards, 3, new Ingredient(BlockType.Log, 1)),
        new(BlockType.Slate, 2, new Ingredient(BlockType.Stone, 2)),
        new(BlockType.Adobe, 4, new Ingredient(BlockType.Dirt, 3), new Ingredient(BlockType.Sand, 1)),
        new(BlockType.Mosaic, 4, new Ingredient(BlockType.Slate, 2), new Ingredient(BlockType.Leaves, 2),
            new Ingredient(BlockType.Water, 1)),
        new(BlockType.Lumen, 1, new Ingredient(BlockType.Stone, 6),
            new Ingredient(BlockType.Dirt, 3), new Ingredient(BlockType.Water, 1)),
        new(BlockType.Lantern, 4, new Ingredient(BlockType.Lumen, 1), new Ingredient(BlockType.Slate, 1)),
        new(BlockType.Crate, 1, new Ingredient(BlockType.Boards, 6), new Ingredient(BlockType.Slate, 1)),
        new(BlockType.Nursery, 1, new Ingredient(BlockType.Leaves, 2), new Ingredient(BlockType.Dirt, 1))
    ];
    public static readonly IReadOnlyList<Recipe> Book = MutableBook.AsReadOnly();
    internal static int Revision { get; private set; }

    internal static bool RegisterMod(string ownerKey, string modId, string recipeId, string name,
        BlockType output, int quantity, Ingredient[] costs, BlockType[]? pattern = null)
    {
        if (string.IsNullOrWhiteSpace(recipeId) || recipeId.Length > 48 ||
            string.IsNullOrWhiteSpace(name) || name.Length > 32 ||
            quantity is < 1 or > 64 || costs.Length is < 1 or > 4 ||
            !PlayerInventory.Stackable(output) ||
            costs.Any(c => c.Quantity is < 1 or > 64 || !PlayerInventory.Stackable(c.Block)) ||
            costs.Select(c => c.Block).Distinct().Count() != costs.Length ||
            MutableBook.Any(r => string.Equals(r.SourceModId, modId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.SourceRecipeId, recipeId, StringComparison.OrdinalIgnoreCase))) return false;
        MutableBook.Add(new(output, quantity, costs)
        {
            DisplayName = name.Trim(), SourceModId = modId, SourceRecipeId = recipeId,
            OwnerKey = ownerKey, Pattern = pattern
        });
        Revision++;
        return true;
    }

    internal static void RemoveOwner(string ownerKey)
    {
        if (MutableBook.RemoveAll(r => r.OwnerKey == ownerKey) > 0) Revision++;
    }
}
