namespace OpenBlock.World;

public readonly record struct Ingredient(BlockType Block, int Quantity);

public sealed record Recipe(BlockType Output, int Yield, params Ingredient[] Costs)
{
    public static readonly IReadOnlyList<Recipe> Book = Array.AsReadOnly<Recipe>(
    [
        new(BlockType.Boards, 3, new Ingredient(BlockType.Log, 1)),
        new(BlockType.Slate, 2, new Ingredient(BlockType.Stone, 2)),
        new(BlockType.Adobe, 4, new Ingredient(BlockType.Dirt, 3), new Ingredient(BlockType.Sand, 1)),
        new(BlockType.Mosaic, 4, new Ingredient(BlockType.Slate, 2), new Ingredient(BlockType.Leaves, 2),
            new Ingredient(BlockType.Water, 1))
    ]);
}
