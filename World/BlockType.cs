namespace OpenBlock.World;

public enum BlockType : byte
{
    Air,
    Grass,
    Dirt,
    Stone,
    Bedrock,
    Water,
    Sand,
    Log,
    Leaves,
    Snow,
    Boards,
    Slate,
    Adobe,
    Mosaic,
    Lumen,
    Lantern,
    Crate,
    Nursery
}

public readonly record struct BlockMaterial(
    string Name,
    char MapSymbol,
    float Red,
    float Green,
    float Blue,
    bool IsOpaque);

public static class BlockCatalog
{
    // Reserve the low byte for the block ID.
    public static float Surface(BlockType type, bool top) => (int)type + (top ? 256 : 0);

    public static BlockMaterial Get(BlockType type) => type switch
    {
        BlockType.Air => new("Air", ' ', 0f, 0f, 0f, false),
        BlockType.Grass => new("Grass", 'g', 0.49f, 0.74f, 0.34f, true),
        BlockType.Dirt => new("Dirt", 'd', 0.56f, 0.37f, 0.25f, true),
        BlockType.Stone => new("Stone", 's', 0.51f, 0.53f, 0.56f, true),
        BlockType.Bedrock => new("Bedrock", '#', 0.25f, 0.27f, 0.30f, true),
        BlockType.Water => new("Water", '~', 0.16f, 0.61f, 0.77f, false),
        BlockType.Sand => new("Sand", 'a', 0.83f, 0.75f, 0.50f, true),
        BlockType.Log => new("Log", 'l', 0.49f, 0.31f, 0.20f, true),
        BlockType.Leaves => new("Leaves", 't', 0.20f, 0.55f, 0.33f, true),
        BlockType.Snow => new("Snow", '*', 0.88f, 0.93f, 1.00f, true),
        BlockType.Boards => new("Boards", 'b', .90f, .60f, .29f, true),
        BlockType.Slate => new("Slate", 'r', .32f, .42f, .54f, true),
        BlockType.Adobe => new("Adobe", 'c', .85f, .41f, .27f, true),
        BlockType.Mosaic => new("Mosaic", 'm', .16f, .77f, .71f, true),
        BlockType.Lumen => new("Lumen", 'v', .29f, .34f, .48f, true),
        BlockType.Lantern => new("Lantern", 'o', .89f, .53f, .19f, true),
        BlockType.Crate => new("Crate", 'k', .65f, .37f, .16f, true),
        BlockType.Nursery => new("Nursery", 'n', .33f, .66f, .34f, true),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown block type.")
    };

    public static System.Numerics.Vector3 ColorFor(BlockType type, bool topFace, float shade)
    {
        System.Numerics.Vector3 color = type switch
        {
            BlockType.Grass when !topFace => new(0.57f, 0.40f, 0.26f),
            BlockType.Log when topFace => new(0.68f, 0.48f, 0.26f),
            BlockType.Sand when !topFace => new(0.70f, 0.61f, 0.39f),
            _ => new(Get(type).Red, Get(type).Green, Get(type).Blue)
        };

        return color * shade;
    }
}
