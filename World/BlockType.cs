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
    Nursery,
    Basalt, Clay, Chalk, Copper, Gravel, Sprout, Fruit, Switch, Active, Wire, Lamp, Lit, Spring, Flow, Mill, Bread, Reaper, RainGauge, Pulse, Drill, Solar, Collector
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
    public static float Surface(BlockType type, bool top) => (int)(type == BlockType.Flow ? BlockType.Water : type) + (top ? 256 : 0);

    internal static readonly Dictionary<BlockType, BlockMaterial> Overrides = new();
    public static BlockMaterial Get(BlockType type) =>
        Overrides.TryGetValue(type, out var custom) ? custom : Default(type);

    internal static BlockMaterial Default(BlockType type) => type switch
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
        BlockType.Basalt => new("Basalt", 'b', 56/255f, 61/255f, 79/255f, true),
        BlockType.Clay => new("Clay", 'c', 195/255f, 108/255f, 71/255f, true),
        BlockType.Chalk => new("Chalk", 'k', 235/255f, 219/255f, 188/255f, true),
        BlockType.Copper => new("Copper", 'u', 210/255f, 124/255f, 73/255f, true),
        BlockType.Gravel => new("Gravel", 'g', 122/255f, 121/255f, 137/255f, true),
        BlockType.Sprout => new("Sprout", 'p', 124/255f, 210/255f, 58/255f, true),
        BlockType.Fruit => new("Fruit", 'f', 255/255f, 108/255f, 47/255f, true),
        BlockType.Switch => new("Switch", 's', 82/255f, 64/255f, 99/255f, true),
        BlockType.Active => new("Active", 'A', 252/255f, 120/255f, 58/255f, true),
        BlockType.Wire => new("Wire", 'w', 157/255f, 95/255f, 57/255f, true),
        BlockType.Lamp => new("Lamp", 'l', 64/255f, 110/255f, 121/255f, true),
        BlockType.Lit => new("Lit", 'L', 117/255f, 255/255f, 227/255f, true),
        BlockType.Spring => new("Spring", 'S', 63/255f, 175/255f, 236/255f, true),
        BlockType.Flow => new("Flow", '~', 46/255f, 150/255f, 200/255f, false),
        BlockType.Mill => new("Mill", 'm', 141/255f, 73/255f, 52/255f, true),
        BlockType.Reaper => new("Reaper", 'H', .88f,.53f,.13f,true),
        BlockType.RainGauge => new("Rain Gauge", 'R', .12f,.58f,.82f,true),
        BlockType.Pulse => new("Pulse", 'P', .65f,.38f,.85f,true),
        BlockType.Drill => new("Drill",'D',.92f,.56f,.17f,true),
        BlockType.Solar => new("Solar",'V',.17f,.51f,.74f,true),
        BlockType.Collector => new("Collector",'C',.25f,.83f,.61f,true),
        BlockType.Bread => new("Bread", 'r', 246/255f, 178/255f, 80/255f, true),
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
