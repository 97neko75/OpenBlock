using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using OpenBlock.World;

namespace OpenBlock.Mods;

internal sealed class ModLoader : IDisposable
{
    internal const string GameVersion="0.8";
    private static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true,PropertyNameCaseInsensitive=true};
    private readonly Dictionary<string,(PluginHandle Owner,Action Action)> _keys=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PluginLoadContext> _loadContexts=new();
    private readonly List<PluginHandle> _plugins=new();
    private readonly Queue<ModBlockChange> _blockChanges=new();
    private Action<string> _notify=_=>{};
    private Func<int,int,int,ModBlock> _getBlock=(_,_,_)=>ModBlock.Air;
    private Func<int,int,int,ModBlock,bool> _setBlock=(_,_,_,_)=>false;
    private Func<OpenBlockPlayerState> _player=()=>default;
    private bool _dispatchingChanges;

    public void LoadAll(string directory,long worldSeed,Action<string> notify,
        Func<int,int,int,ModBlock> getBlock,Func<int,int,int,ModBlock,bool> setBlock,
        Func<OpenBlockPlayerState> player)
    {
        _notify=notify;_getBlock=getBlock;_setBlock=setBlock;_player=player;
        Directory.CreateDirectory(directory);
        var candidates=new List<ModCandidate>();
        foreach(string manifestPath in Directory.EnumerateFiles(directory,"mod.json",SearchOption.AllDirectories)
                    .Where(p=>!p.Contains(Path.DirectorySeparatorChar+"config"+Path.DirectorySeparatorChar))
                    .Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string folder=Path.GetDirectoryName(manifestPath)!;
                var manifest=JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(manifestPath),JsonOptions)
                    ??throw new InvalidDataException("Empty manifest.");
                if(!ValidId(manifest.Id))throw new InvalidDataException("Mod id must use letters, digits, dot, dash or underscore.");
                if(!manifest.Enabled){Console.WriteLine($"[Mods] Disabled {manifest.Id} (mod.json).");continue;}
                if(manifest.GameVersion!="*" && manifest.GameVersion!=GameVersion)
                {Console.Error.WriteLine($"[Mods] Skipped {manifest.Id}: requires game {manifest.GameVersion}, current {GameVersion}.");continue;}
                if(string.IsNullOrWhiteSpace(manifest.Assembly))throw new InvalidDataException("Manifest needs an assembly path.");
                string assembly=Path.GetFullPath(Path.Combine(folder,manifest.Assembly));
                string relative=Path.GetRelativePath(folder,assembly);
                if(relative==".." || relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal) || Path.IsPathRooted(relative))
                    throw new InvalidDataException("Assembly path must stay inside the mod folder.");
                if(!File.Exists(assembly))throw new FileNotFoundException("Mod assembly not found.",assembly);
                candidates.Add(new(manifest.Id,assembly,folder,manifest.Version,Path.Combine(folder,"config.json")));
            }
            catch(Exception error){Console.Error.WriteLine($"[Mods] Invalid {manifestPath}: {error.GetBaseException().Message}");}
        }

        // Keep supporting the original flat Mods/*.dll layout for existing installations.
        foreach(string assembly in Directory.EnumerateFiles(directory,"*.dll").Order(StringComparer.OrdinalIgnoreCase))
        {
            string id=Path.GetFileNameWithoutExtension(assembly);
            candidates.Add(new(id,assembly,directory,"legacy",Path.Combine(directory,"config",id+".json")));
        }

        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var candidate in candidates)
        {
            if(!ValidId(candidate.Id) || !ids.Add(candidate.Id))
            {Console.Error.WriteLine($"[Mods] Skipped duplicate or invalid mod id '{candidate.Id}'.");continue;}
            Load(candidate,worldSeed);
        }
        Console.WriteLine($"[Mods] {_plugins.Count} extension(s) loaded from {directory}.");
    }

    private void Load(ModCandidate candidate,long seed)
    {
        PluginLoadContext? alc=null;
        try
        {
            alc=new(candidate.Assembly);
            Assembly assembly=alc.LoadFromAssemblyPath(candidate.Assembly);
            Type[] types;
            try{types=assembly.GetTypes();}
            catch(ReflectionTypeLoadException error)
            {
                types=error.Types.Where(t=>t!=null).Cast<Type>().ToArray();
                foreach(var e in error.LoaderExceptions)Console.Error.WriteLine($"[Mods] {candidate.Id}: {e?.Message}");
            }
            var found=types.Where(t=>!t.IsAbstract&&!t.IsInterface&&typeof(IOpenBlockPlugin).IsAssignableFrom(t)).ToArray();
            if(found.Length==0){alc.Unload();return;}
            _loadContexts.Add(alc);
            foreach(Type type in found)
            {
                var handle=new PluginHandle(candidate.Id,type.FullName??candidate.Id);
                try
                {
                    if(Activator.CreateInstance(type) is not IOpenBlockPlugin plugin)
                        throw new InvalidOperationException("Plugin needs a public parameterless constructor.");
                    handle.Plugin=plugin;_plugins.Add(handle);
                    plugin.OnLoad(new Context(this,handle,candidate,seed));
                    Console.WriteLine($"[Mods] Loaded {plugin.Name} ({candidate.Id} {candidate.Version}).");
                }
                catch(Exception error)
                {
                    Disable(handle);
                    Console.Error.WriteLine($"[Mods] Could not start {type.FullName}: {error.GetBaseException().Message}");
                }
            }
        }
        catch(Exception error)
        {
            alc?.Unload();
            Console.Error.WriteLine($"[Mods] Could not load {candidate.Id}: {error.GetBaseException().Message}");
        }
    }

    public bool InvokeKey(string key)
    {
        if(!_keys.TryGetValue(key,out var binding))return false;
        try{binding.Action();}
        catch(Exception error){Disable(binding.Owner);Console.Error.WriteLine($"[Mods] {binding.Owner.Id} action failed: {error.GetBaseException().Message}");_notify("MOD ACTION FAILED / CHECK CONSOLE");}
        return true;
    }

    public void Update(double elapsed)
    {
        foreach(var handle in _plugins.ToArray())
        {
            if(!handle.Enabled)continue;
            try{handle.Plugin!.OnUpdate(elapsed);}
            catch(Exception error){Disable(handle);Console.Error.WriteLine($"[Mods] {handle.Id} update failed: {error.GetBaseException().Message}");_notify("MOD DISABLED / CHECK CONSOLE");}
        }
    }

    public void BlockChanged(ModBlockChange change)
    {
        _blockChanges.Enqueue(change);
        if(_dispatchingChanges)return;
        _dispatchingChanges=true;
        try
        {
            int count=0;
            while(_blockChanges.TryDequeue(out var next))
            {
                if(++count>1024){_blockChanges.Clear();Console.Error.WriteLine("[Mods] Dropped block events after a mod feedback loop.");_notify("MOD BLOCK LOOP STOPPED");break;}
                foreach(var handle in _plugins.ToArray())
                {
                    if(!handle.Enabled)continue;
                    try{handle.Plugin!.OnBlockChanged(next);}
                    catch(Exception error){Disable(handle);Console.Error.WriteLine($"[Mods] {handle.Id} block event failed: {error.GetBaseException().Message}");}
                }
            }
        }
        finally{_dispatchingChanges=false;}
    }

    private void RegisterKey(PluginHandle owner,string key,Action action)
    {
        key=key.ToUpperInvariant();
        if(key is not("F6" or "F7" or "F8" or "F9" or "F10" or "F11" or "F12"))
            throw new ArgumentException("Mods may register F6 through F12.",nameof(key));
        ArgumentNullException.ThrowIfNull(action);
        if(!_keys.TryAdd(key,(owner,action)))throw new InvalidOperationException($"Key {key} is already registered.");
    }

    private bool RegisterRecipe(PluginHandle owner,string id,string name,ModBlock output,int yield,ModIngredient[] costs)
    {
        if(!Enum.IsDefined(output)||costs.Any(c=>!Enum.IsDefined(c.Block)))return false;
        return Recipe.RegisterMod(owner.Id,id,name,(BlockType)output,yield,
            costs.Select(c=>new Ingredient((BlockType)c.Block,c.Quantity)).ToArray());
    }

    private void Disable(PluginHandle handle)
    {
        handle.Enabled=false;
        foreach(string key in _keys.Where(x=>x.Value.Owner==handle).Select(x=>x.Key).ToArray())_keys.Remove(key);
        Recipe.RemoveMod(handle.Id);
    }

    private static bool ValidId(string id)=>!string.IsNullOrWhiteSpace(id)&&id.Length<=64&&id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '-' or '_');

    public void Dispose()
    {
        _keys.Clear();
        foreach(var handle in _plugins.AsEnumerable().Reverse())
        {
            try{handle.Plugin?.OnUnload();}
            catch(Exception error){Console.Error.WriteLine($"[Mods] Unload failed for {handle.Id}: {error.GetBaseException().Message}");}
        }
        _plugins.Clear();
        foreach(var context in _loadContexts)context.Unload();
        _loadContexts.Clear();
    }

    private sealed class PluginHandle(string id,string typeName)
    {public string Id=id;public string TypeName=typeName;public IOpenBlockPlugin? Plugin;public bool Enabled=true;}
    private sealed record ModCandidate(string Id,string Assembly,string Folder,string Version,string ConfigPath);
    private sealed class ModManifest
    {public string Id{get;set;}="";public string Name{get;set;}="";public string Version{get;set;}="1.0.0";public string GameVersion{get;set;}="*";public string Assembly{get;set;}="";public bool Enabled{get;set;}=true;}

    private sealed class Context(ModLoader owner,PluginHandle plugin,ModCandidate mod,long seed):IOpenBlockModContext
    {
        private readonly string _configPath=mod.ConfigPath;
        private Dictionary<string,string>? _config;
        public string GameVersion=>ModLoader.GameVersion;
        public long WorldSeed=>seed;
        public OpenBlockPlayerState Player=>owner._player();
        public void RegisterKey(string key,Action action)=>owner.RegisterKey(plugin,key,action);
        public void Notify(string message)=>owner._notify(message);
        public ModBlock GetBlock(int x,int y,int z)=>owner._getBlock(x,y,z);
        public bool SetBlock(int x,int y,int z,ModBlock block)=>owner._setBlock(x,y,z,block);
        public string GetConfig(string key,string defaultValue)=>Config().GetValueOrDefault(key,defaultValue);
        public void SetConfig(string key,string value)
        {
            Config()[key]=value;
            Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
            string temp=_configPath+".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(Config(),JsonOptions));
            File.Move(temp,_configPath,true);
        }
        public bool RegisterRecipe(string id,string name,ModBlock output,int yield,params ModIngredient[] costs)=>
            owner.RegisterRecipe(plugin,id,name,output,yield,costs);
        private Dictionary<string,string> Config()
        {
            if(_config!=null)return _config;
            try{_config=File.Exists(_configPath)?JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(_configPath),JsonOptions)??new():new();}
            catch(Exception error){Console.Error.WriteLine($"[Mods] Invalid config for {mod.Id}: {error.Message}");_config=new();}
            return _config;
        }
    }

    private sealed class PluginLoadContext:AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;
        public PluginLoadContext(string path):base(Path.GetFileNameWithoutExtension(path),true)=>_resolver=new(path);
        protected override Assembly? Load(AssemblyName name)
        {
            if(name.Name==typeof(IOpenBlockPlugin).Assembly.GetName().Name)return typeof(IOpenBlockPlugin).Assembly;
            string? path=_resolver.ResolveAssemblyToPath(name);return path is null?null:LoadFromAssemblyPath(path);
        }
        protected override IntPtr LoadUnmanagedDll(string name)
        {string? path=_resolver.ResolveUnmanagedDllToPath(name);return path is null?IntPtr.Zero:LoadUnmanagedDllFromPath(path);}
    }
}
