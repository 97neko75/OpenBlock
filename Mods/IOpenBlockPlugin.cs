namespace OpenBlock.Mods;

/// <summary>Implement this interface in a .NET class library placed in the Mods folder.</summary>
public interface IOpenBlockPlugin
{
    string Name { get; }
    void OnLoad(IOpenBlockModContext context);
    void OnUpdate(double elapsedSeconds) { }
    void OnBlockChanged(ModBlockChange change) { }
    void OnUnload() { }
}

/// <summary>Small, renderer-independent API exposed to trusted extensions.</summary>
public interface IOpenBlockModContext
{
    string GameVersion { get; }
    long WorldSeed { get; }
    void RegisterKey(string key, Action action);
    void Notify(string message);
    ModBlock GetBlock(int x, int y, int z);
    bool SetBlock(int x, int y, int z, ModBlock block);
    OpenBlockPlayerState Player => default;
    string GetConfig(string key, string defaultValue) => defaultValue;
    void SetConfig(string key, string value) { }
    bool RegisterRecipe(string id,string name,ModBlock output,int yield,params ModIngredient[] costs)=>false;
}

/// <summary>Position and camera state for the local player.</summary>
public readonly record struct OpenBlockPlayerState(float X,float Y,float Z,float Yaw,float Pitch,bool IsFlying);

/// <summary>A block mutation made by the player, world simulation, or a mod.</summary>
public readonly record struct ModBlockChange(int X,int Y,int Z,ModBlock Before,ModBlock After);
public readonly record struct ModIngredient(ModBlock Block,int Quantity);

/// <summary>Block identifiers currently available to extensions.</summary>
public enum ModBlock : byte
{
    Air, Grass, Dirt, Stone, Bedrock, Water, Sand, Log, Leaves, Snow,
    Boards, Slate, Adobe, Mosaic, Lumen, Lantern, Crate, Nursery
}
