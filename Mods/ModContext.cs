using OpenBlock.World;
using System.Text.Json;

namespace OpenBlock.Mods;

internal sealed record ModServices(VoxelWorld World, Action<string> Notify, Func<OpenBlockPlayerState> Player,
    Func<ModTarget?> Target, Func<int,int,int,bool> Occupied, Action<BlockPosition> Edited,
    Action Changed, Action PinChanged);

internal readonly record struct ModObjective(string Text, int Current, int Goal);

internal sealed partial class ModLoader
{
    private sealed class Context(ModLoader owner, PluginHandle handle, ModCandidate mod) : IOpenBlockModContext
    {
        private ModServices Game => owner._game;
        private VoxelWorld World => Game.World;
        private void Check(bool storage = false)
        {
            if (Environment.CurrentManagedThreadId != owner._thread ||
                (!handle.Enabled && !(storage && handle.Unloading)))
                throw new InvalidOperationException("Use the mod API on the game thread during an active callback.");
        }

        public ModBlock? RegisterBlock(string id,string name,int rgb)
        {
            Check();
            if (!handle.Starting || !ValidId(id)) return null;
            try { return (ModBlock)Materials.Register(mod.Id+":"+id,name,rgb); }
            catch (InvalidDataException) { return null; }
        }

        public ModBlock? ResolveBlock(string key)
        {
            Check();
            return Materials.Resolve(key.ToLowerInvariant()) is {} type ? (ModBlock)type : null;
        }

        public ModVitals Vitals
        {
            get
            {
                Check();
                var s=World.Simulation.State;
                return new(s.Ticks,s.Health,s.Food,s.AirSeconds,s.Survival,World.Simulation.Raining);
            }
        }

        public bool HasSignal(ModPoint point)
        {
            Check();
            return World.Simulation.Powered(new(point.X,point.Y,point.Z));
        }

        public int ApiVersion => Api;
        public (string Name, int Height) Survey(int x, int z)
        {
            Check();
            return TerrainGenerator.Survey(World,x,z);
        }
        public (ModBlock Block,int Depth) Probe(ModPoint origin)
        {
            Check();
            if (origin.Y is <1 or >VoxelChunk.Height || origin.X is <-4000000 or >4000000 ||
                origin.Z is <-4000000 or >4000000) return default;
            var b=World.Simulation.Probe(new(origin.X,origin.Y,origin.Z));
            return ((ModBlock)b.Block,b.Depth);
        }

        public int WorldHeight => VoxelChunk.Height;
        public string GameVersion => ModLoader.GameVersion;
        public long WorldSeed => World.Seed;
        public OpenBlockPlayerState Player { get { Check(); return Game.Player(); } }
        public ModTarget? Target { get { Check(); return Game.Target(); } }
        public ModDrop? NearestDrop(ModBlock? material = null)
        {
            Check();
            var eye = Player;
            double closest = double.PositiveInfinity;
            ModDrop? match = null;
            foreach (var item in World.Drops)
            {
                if (material.HasValue && (ModBlock)item.Stack.Block != material.Value) continue;
                double x = item.X-eye.X, y = item.Y-eye.Y, z = item.Z-eye.Z;
                double distance = x*x + y*y + z*z;
                if (distance >= closest) continue;
                closest = distance;
                var p = new ModPoint((int)MathF.Floor(item.X),
                    Math.Clamp((int)MathF.Floor(item.Y),0,VoxelChunk.Height-1),(int)MathF.Floor(item.Z));
                match = new(p,(ModBlock)item.Stack.Block,item.Stack.Count);
            }
            return match;
        }
        public ModClock Clock { get { Check(); return new(World.Clock.DayNumber,World.Clock.Minute); } }

        public void Notify(string message)
        {
            Check();
            Game.Notify(Short(message,48));
        }

        public void RegisterKey(string key, Action action)
        {
            Check();
            owner.RegisterKey(handle,key,action);
        }

        public bool RegisterCommand(string name, string help, Func<string[],string> run)
        {
            Check();
            return handle.Starting && owner.AddCommand(handle,name,help,run);
        }

        public bool RegisterRecipe(string id, string name, ModBlock output, int yield, params ModIngredient[] costs)
        {
            Check();
            if (!handle.Starting || costs is not { Length: >= 1 and <= 4 }) return false;
            return Recipe.RegisterMod(handle.OwnerKey,mod.Id,id,name,(BlockType)output,yield,
                costs.Select(c => new Ingredient((BlockType)c.Block,c.Quantity)).ToArray());
        }

        public bool RegisterPattern(string id, string name, ModBlock output, int quantity, params ModBlock[] cells)
        {
            Check();
            if (!handle.Starting || cells is not { Length: 9 }) return false;
            var pattern = cells.Select(b => (BlockType)b).ToArray();
            var costs = pattern.Where(b => b != BlockType.Air).GroupBy(b => b)
                .Select(g => new Ingredient(g.Key,g.Count())).ToArray();
            return Recipe.RegisterMod(handle.OwnerKey,mod.Id,id,name,(BlockType)output,quantity,costs,pattern);
        }

        private static bool Inside(int x, int y, int z) => (uint)y < VoxelChunk.Height &&
            x is >= -4000000 and <= 4000000 && z is >= -4000000 and <= 4000000;

        public ModBlock GetBlock(int x, int y, int z)
        {
            Check();
            return Inside(x,y,z) ? (ModBlock)World.GetBlock(x,y,z) : ModBlock.Air;
        }

        public bool SetBlock(int x, int y, int z, ModBlock block)
        {
            Check();
            if (!Inside(x,y,z) || !Materials.Known((BlockType)block) || block is ModBlock.Bedrock or ModBlock.Flow or ModBlock.Lit or ModBlock.Active ||
                World.GetBlock(x,y,z) == BlockType.Bedrock ||
                (BlockCatalog.Get((BlockType)block).IsOpaque && Game.Occupied(x,y,z)) ||
                (block == ModBlock.Nursery && (!World.HasSoil(new(x,y,z)) || y+6 >= VoxelChunk.Height)))
                return false;
            if (owner._dispatching && owner._feedbackWrites >= 256)
                throw new InvalidOperationException("Block feedback limit exceeded.");
            if (!World.SetBlock(x,y,z,(BlockType)block)) return false;
            if (owner._dispatching) owner._feedbackWrites++;
            Game.Edited(new(x,y,z));
            return true;
        }

        public bool SetWaypoint(ModPoint? point)
        {
            Check();
            if (point is { } p && !Inside(p.X,p.Y,p.Z)) return false;
            World.Pin = point is { } v ? new(v.X,v.Y,v.Z) : null;
            Game.PinChanged();
            Game.Changed();
            return true;
        }

        public int Count(ModBlock block)
        {
            Check();
            return World.Inventory.GetCount((BlockType)block);
        }

        public bool TryExchange(ModIngredient[] costs, ModIngredient[] gains)
        {
            Check();
            static bool Valid(ModIngredient[] items) => items is { Length: <= 36 } &&
                items.All(i => i.Quantity is >= 1 and <= 2304 && PlayerInventory.Stackable((BlockType)i.Block));
            static ItemStack[] ConvertItems(ModIngredient[] items) =>
                items.Select(i => new ItemStack((BlockType)i.Block,i.Quantity)).ToArray();
            if (!Valid(costs) || !Valid(gains) || costs.Length + gains.Length == 0 ||
                !World.Inventory.Exchange(ConvertItems(costs),ConvertItems(gains))) return false;
            Game.Changed();
            return true;
        }

        public void SetObjective(string? text, int current = 0, int goal = 0)
        {
            Check();
            ModObjective? next = string.IsNullOrWhiteSpace(text) ? null :
                new(Short(text,32),Math.Max(0,current),Math.Max(0,goal));
            if (next == handle.Objective) return;
            handle.Objective = next;
            Game.Changed();
        }

        public string GetWorldData(string key, string fallback = "")
        {
            Check(true);
            return World.ModData.TryGetValue(mod.Id,out var records) ? records.GetValueOrDefault(key,fallback) : fallback;
        }

        public bool SetWorldData(string key, string? value)
        {
            Check(true);
            if (string.IsNullOrWhiteSpace(key) || key.Length > 64 || value?.Length > 8192) return false;
            if (!World.ModData.TryGetValue(mod.Id,out var records))
            {
                if (value == null) return true;
                World.ModData[mod.Id] = records = new();
            }
            if (value == null) records.Remove(key);
            else
            {
                if (records.Count >= 256 && !records.ContainsKey(key)) return false;
                records[key] = value;
            }
            if (!handle.Unloading) Game.Changed();
            return true;
        }

        private Dictionary<string,string> Settings()
        {
            Check(true);
            if (mod.Settings != null) return mod.Settings;
            if (!File.Exists(mod.ConfigPath)) return mod.Settings = new();
            // Reject invalid JSON before changing the file. Keep the original available for repair.
            return mod.Settings = JsonSerializer.Deserialize<Dictionary<string,string>>(
                File.ReadAllText(mod.ConfigPath),JsonOptions) ?? throw new InvalidDataException("Empty mod config.");
        }

        public string GetConfig(string key, string defaultValue) => Settings().GetValueOrDefault(key,defaultValue);

        public void SetConfig(string key, string value)
        {
            var copy = new Dictionary<string,string>(Settings()) { [key] = value };
            Directory.CreateDirectory(Path.GetDirectoryName(mod.ConfigPath)!);
            string temporary = mod.ConfigPath + ".tmp";
            File.WriteAllText(temporary,JsonSerializer.Serialize(copy,JsonOptions));
            File.Move(temporary,mod.ConfigPath,true);
            mod.Settings = copy;
        }
    }
}
