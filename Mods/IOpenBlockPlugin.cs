namespace OpenBlock.Mods;

/// <summary>Implement this interface in a .NET class library placed in the Mods folder.</summary>
public interface IOpenBlockPlugin
{
    string Name { get; }
    void OnLoad(IOpenBlockModContext context);
    void OnUpdate(double elapsedSeconds) { }
    void OnBlockChanged(ModBlockChange change) { }
    void OnCrafted(ModCraft craft) { }
    void OnDayChanged(int day) { }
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
    int ApiVersion => 1;
    (string Name, int Height) Survey(int x, int z) => ("UNKNOWN",0);
    (ModBlock Block,int Depth) Probe(ModPoint origin) => default;
    int WorldHeight => 64;
    ModBlock? RegisterBlock(string id,string name,int rgb) => null;
    ModBlock? ResolveBlock(string key) => null;
    ModVitals Vitals => default;
    bool HasSignal(ModPoint point) => false;
    ModClock Clock => default;
    ModTarget? Target => null;
    ModDrop? NearestDrop(ModBlock? material = null) => null;
    int Count(ModBlock block) => 0;
    bool TryExchange(ModIngredient[] costs, ModIngredient[] gains) => false;
    bool SetWaypoint(ModPoint? point) => false;
    string GetWorldData(string key, string fallback = "") => fallback;
    bool SetWorldData(string key, string? value) => false;
    bool RegisterCommand(string name, string help, Func<string[],string> run) => false;
    bool RegisterPattern(string id, string name, ModBlock output, int quantity, params ModBlock[] cells) => false;
    void SetObjective(string? text, int current = 0, int goal = 0) { }
}

public readonly record struct ModVitals(long Tick,int Health,int Food,int Oxygen,bool Survival,bool Raining);
public readonly record struct ModClock(int Day, int Minute);
public readonly record struct ModPoint(int X, int Y, int Z);
public readonly record struct ModDrop(ModPoint Position, ModBlock Material, int Count);
public readonly record struct ModTarget(ModPoint Position, ModPoint Adjacent, ModBlock Block);
public readonly record struct ModCraft(string Source, string RecipeId, ModBlock Output, int Quantity, int Batches);

/// <summary>Position and camera state for the local player.</summary>
public readonly record struct OpenBlockPlayerState(float X,float Y,float Z,float Yaw,float Pitch,bool IsFlying);

/// <summary>A block mutation made by the player, world simulation, or a mod.</summary>
public readonly record struct ModBlockChange(int X,int Y,int Z,ModBlock Before,ModBlock After);
public readonly record struct ModIngredient(ModBlock Block,int Quantity);

/// <summary>Block identifiers currently available to extensions.</summary>
public enum ModBlock : byte
{
    Air, Grass, Dirt, Stone, Bedrock, Water, Sand, Log, Leaves, Snow,
    Boards, Slate, Adobe, Mosaic, Lumen, Lantern, Crate, Nursery,
    Basalt, Clay, Chalk, Copper, Gravel, Sprout, Fruit, Switch, Active, Wire, Lamp, Lit, Spring, Flow, Mill, Bread, Reaper, RainGauge, Pulse, Drill, Solar, Collector
}
