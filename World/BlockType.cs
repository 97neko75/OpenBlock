namespace OpenBlock.World;

public enum BlockType : byte
{
    Air,
    Grass,
    Dirt,
    Stone,
    Bedrock,
    Water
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
    public static BlockMaterial Get(BlockType type) => type switch
    {
        BlockType.Air => new("Air", ' ', 0f, 0f, 0f, false),
        BlockType.Grass => new("Grass", 'g', 0.30f, 0.72f, 0.24f, true),
        BlockType.Dirt => new("Dirt", 'd', 0.48f, 0.31f, 0.16f, true),
        BlockType.Stone => new("Stone", 's', 0.51f, 0.53f, 0.56f, true),
        BlockType.Bedrock => new("Bedrock", '#', 0.25f, 0.27f, 0.30f, true),
        BlockType.Water => new("Water", '~', 0.18f, 0.43f, 0.82f, false),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown block type.")
    };

    public static System.Numerics.Vector3 ColorFor(BlockType type, bool topFace, float shade)
    {
        System.Numerics.Vector3 color = type switch
        {
            BlockType.Grass when !topFace => new(0.44f, 0.34f, 0.18f),
            _ => new(Get(type).Red, Get(type).Green, Get(type).Blue)
        };

        return color * shade;
    }
}
