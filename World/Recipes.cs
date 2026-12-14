namespace OpenBlock.World;

using System.Collections.ObjectModel;

public readonly record struct Ingredient(BlockType Block, int Quantity);

public sealed record Recipe(BlockType Output, int Yield, params Ingredient[] Costs)
{
    public string? DisplayName { get; init; }
    internal string? SourceModId { get; init; }
    internal string? SourceRecipeId { get; init; }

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
    private static readonly ReadOnlyCollection<Recipe> ReadOnlyBook=MutableBook.AsReadOnly();
    public static IReadOnlyList<Recipe> Book=>ReadOnlyBook;

    internal static bool RegisterMod(string modId,string recipeId,string name,BlockType output,int yield,Ingredient[] costs)
    {
        if(string.IsNullOrWhiteSpace(recipeId)||recipeId.Length>48||string.IsNullOrWhiteSpace(name)||name.Length>32||
           yield is <1 or >64||costs.Length is <1 or >4||output is BlockType.Air or BlockType.Bedrock||
           costs.Any(c=>c.Quantity is <1 or >64||c.Block is BlockType.Air or BlockType.Bedrock)||
           costs.Select(c=>c.Block).Distinct().Count()!=costs.Length||
           MutableBook.Any(r=>r.SourceModId==modId&&r.SourceRecipeId==recipeId))return false;
        MutableBook.Add(new Recipe(output,yield,costs){DisplayName=name,SourceModId=modId,SourceRecipeId=recipeId});
        return true;
    }

    internal static void RemoveMod(string modId)=>MutableBook.RemoveAll(r=>r.SourceModId==modId);
}
