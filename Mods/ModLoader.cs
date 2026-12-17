using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using OpenBlock.World;

namespace OpenBlock.Mods;

// Callbacks run on the game thread. Level events wait for the enclosing world operation
// to finish so a plugin never edits a partially constructed house or a half-grown tree.
internal sealed partial class ModLoader : IDisposable
{
    internal const string GameVersion = "0.8";
    internal const int Api = 6;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented=true, PropertyNameCaseInsensitive=true };
    private readonly Dictionary<string,(PluginHandle Owner, Action Action)> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PluginLoadContext> _loadContexts = new();
    private readonly List<PluginHandle> _plugins = new();
    private readonly Queue<ModBlockChange> _blockChanges = new();
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private ModServices _game = null!;
    private int _day;
    private bool _closing, _dispatching;
    private int _feedbackWrites;
    internal int ActiveCount => _plugins.Count(x => x.Enabled);
    internal IEnumerable<PluginHandle> Active => _plugins.Where(x => x.Enabled);

    internal void LoadAll(string directory, ModServices game, bool enabled = true)
    {
        _game = game;
        _day = game.World.Clock.DayNumber;
        AddBuiltins();
        if (!enabled) { Console.WriteLine("[Mods] External mods disabled for this session."); return; }
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var candidate in Discover(Path.GetFullPath(directory))) Load(candidate);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Mods] Cannot scan {directory}: {error.Message}");
        }
        Flush();
        Console.WriteLine($"[Mods] {ActiveCount} extension(s) loaded from {directory}.");
    }

    private static IEnumerable<ModCandidate> Discover(string directory)
    {
        var options = new EnumerationOptions { RecurseSubdirectories=true, IgnoreInaccessible=true,
            AttributesToSkip=FileAttributes.ReparsePoint, MaxRecursionDepth=8 };
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var packaged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<ModCandidate>();
        foreach (string file in Directory.EnumerateFiles(directory,"mod.json",options).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string folder = Path.GetDirectoryName(file)!;
                var m = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(file),JsonOptions)
                    ?? throw new InvalidDataException("Empty manifest.");
                if (string.IsNullOrWhiteSpace(m.Assembly) || Path.IsPathRooted(m.Assembly) ||
                    !m.Assembly.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Entry must be a relative DLL path.");
                string dll = Path.GetFullPath(m.Assembly,folder);
                string rel = Path.GetRelativePath(folder,dll);
                if (rel == ".." || rel.StartsWith(".."+Path.DirectorySeparatorChar) || Path.IsPathRooted(rel))
                    throw new InvalidDataException("Entry outside mod folder.");
                // A disabled or incompatible manifest must not be bypassed by legacy discovery.
                if (!reserved.Add(dll)) throw new InvalidDataException("Duplicate entry assembly.");
                packaged.Add(Path.GetFileName(dll));
                if (!ValidId(m.Id) || !ids.Add(m.Id)) throw new InvalidDataException("Invalid or duplicate ID.");
                if (!m.Enabled) { Console.WriteLine($"[Mods] Disabled {m.Id}."); continue; }
                if ((m.GameVersion != "*" && m.GameVersion != GameVersion) || m.ApiVersion is < 1 or > Api)
                    throw new InvalidDataException($"Requires game {m.GameVersion}, API {m.ApiVersion}.");
                if (!File.Exists(dll)) throw new FileNotFoundException("Missing entry DLL.",dll);
                candidates.Add(new(m.Id,dll,m.Version,Path.Combine(folder,"config.json")));
            }
            catch (Exception error) { Console.Error.WriteLine($"[Mods] Skipped {file}: {error.GetBaseException().Message}"); }
        }
        foreach (string dll in Directory.EnumerateFiles(directory,"*.dll").Order(StringComparer.OrdinalIgnoreCase))
        {
            string id = Path.GetFileNameWithoutExtension(dll);
            if (packaged.Contains(Path.GetFileName(dll)) || !ValidId(id) || !ids.Add(id)) continue;
            candidates.Add(new(id,dll,"legacy",Path.Combine(directory,"config",id+".json")));
        }
        return candidates;
    }

    private void Load(ModCandidate candidate)
    {
        PluginLoadContext? context = null;
        try
        {
            context = new(candidate.Assembly);
            var assembly = context.LoadFromAssemblyPath(candidate.Assembly);
            var entries = assembly.GetTypes().Where(t => !t.IsAbstract && !t.IsInterface &&
                !t.ContainsGenericParameters && typeof(IOpenBlockPlugin).IsAssignableFrom(t)).ToArray();
            if (entries.Length == 0) return;
            _loadContexts.Add(context);
            context = null;
            foreach (var type in entries)
            {
                var materialSnapshot=Materials.Snapshot();
                var entry = new PluginHandle(candidate.Id, type.FullName ?? type.Name, candidate.Version);
                try
                {
                    var plugin = (IOpenBlockPlugin)Activator.CreateInstance(type)!;
                    entry.Plugin = plugin;
                    entry.Starting = true;
                    plugin.OnLoad(new Context(this,entry,candidate));
                    entry.Starting = false;
                    Console.WriteLine($"[Mods] Loaded {plugin.Name} ({candidate.Id} {candidate.Version}).");
                    _plugins.Add(entry);
                }
                catch (Exception ex)
                {
                    // Keep definitions if a plugin already wrote them to the world.
                    var assigned = Materials.Snapshot();
                    if (assigned.Length==materialSnapshot.Length) Materials.Restore(materialSnapshot);
                    Fault(entry,"load",ex);
                    Unload(entry);
                }
            }
        }
        catch (Exception ex) { Console.Error.WriteLine($"[Mods] Skipped {candidate.Id}: {ex.GetBaseException().Message}"); }
        finally { context?.Unload(); }
    }

    internal bool InvokeKey(string key)
    {
        if (!_keys.TryGetValue(key,out var binding)) return false;
        try { binding.Action(); }
        catch (Exception error) { Fault(binding.Owner,key,error); }
        Flush();
        return true;
    }

    internal void Update(double elapsed)
    {
        foreach (var handle in _plugins)
        {
            if (!handle.Enabled) continue;
            try { handle.Plugin!.OnUpdate(elapsed); }
            catch (Exception ex) { Fault(handle,"update",ex); }
        }
    }

    internal void Crafted(Recipe recipe, int made)
    {
        var craft = new ModCraft(recipe.SourceModId ?? "openblock",recipe.SourceRecipeId ?? recipe.Output.ToString(),
            (ModBlock)recipe.Output,made,made / recipe.Yield);
        foreach (var handle in _plugins)
        {
            if (!handle.Enabled) continue;
            try { handle.Plugin!.OnCrafted(craft); }
            catch (Exception ex) { Fault(handle,"craft",ex); }
        }
        Flush();
    }

    internal void BlockChanged(ModBlockChange change)
    {
        if (_plugins.Count > 0) _blockChanges.Enqueue(change);
    }

    internal void Flush()
    {
        if (_closing || _dispatching || _game == null) return;
        _dispatching = true;
        _feedbackWrites = 0;
        try
        {
            int day = _game.World.Clock.DayNumber;
            if (_day != day)
            {
                _day = day;
                foreach (var h in _plugins)
                {
                    if (!h.Enabled) continue;
                    try { h.Plugin!.OnDayChanged(day); }
                    catch (Exception ex) { Fault(h,"day",ex); }
                }
            }
            while (_blockChanges.TryDequeue(out var change))
            {
                foreach (var h in _plugins)
                {
                    if (!h.Enabled) continue;
                    try { h.Plugin!.OnBlockChanged(change); }
                    catch (Exception ex) { Fault(h,"block",ex); }
                }
            }
        }
        finally { _dispatching = false; }
    }

    private void RegisterKey(PluginHandle owner, string key, Action action)
    {
        key = key.ToUpperInvariant();
        if (key is not ("F6" or "F7" or "F8" or "F9" or "F10" or "F11" or "F12"))
            throw new ArgumentException("Mods may register F6 through F12.");
        ArgumentNullException.ThrowIfNull(action);
        if (!_keys.TryAdd(key,(owner,action))) throw new InvalidOperationException($"Key {key} in use.");
    }

    private void Fault(PluginHandle h, string stage, Exception ex)
    {
        Disable(h);
        Console.Error.WriteLine($"[Mods] Disabled {h.Id}/{h.TypeName} during {stage}: {ex.GetBaseException().Message}");
        _game.Notify("MOD DISABLED / CHECK CONSOLE");
    }

    private void Disable(PluginHandle h)
    {
        h.Enabled = false;
        h.Starting = false;
        h.Objective = null;
        foreach (var key in _keys.Where(x => x.Value.Owner == h).Select(x => x.Key).ToArray()) _keys.Remove(key);
        foreach (var cmd in _commands.Where(x => x.Value.Owner == h).Select(x => x.Key).ToArray()) _commands.Remove(cmd);
        Recipe.RemoveOwner(h.OwnerKey);
    }

    internal static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 64 &&
        id is not ("." or "..") && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    private static void Unload(PluginHandle h)
    {
        h.Unloading = true;
        try { h.Plugin?.OnUnload(); }
        catch (Exception error) { Console.Error.WriteLine($"[Mods] Unload failed for {h.Id}: {error.GetBaseException().Message}"); }
        finally { h.Unloading = false; }
    }

    public void Dispose()
    {
        if (_closing) return;
        Flush();
        _closing = true;
        foreach (var h in _plugins.AsEnumerable().Reverse())
        {
            Disable(h);
            Unload(h);
        }
        _commands.Clear();
        _plugins.Clear();
        _blockChanges.Clear();
        foreach (var context in _loadContexts) context.Unload();
        _loadContexts.Clear();
    }

    internal sealed class PluginHandle(string id, string typeName, string version)
    {
        internal readonly string Id = id, TypeName = typeName, Version = version, OwnerKey = id + "/" + typeName;
        internal IOpenBlockPlugin? Plugin;
        internal bool Enabled = true, Starting, Unloading;
        internal ModObjective? Objective;
    }

    private sealed record ModCandidate(string Id,string Assembly,string Version,string ConfigPath)
    {
        internal Dictionary<string,string>? Settings;
    }

    private sealed class ModManifest
    {
        public string Id { get; set; } = "";
        public string Version { get; set; } = "1.0.0";
        public string GameVersion { get; set; } = "*";
        public int ApiVersion { get; set; } = 1;
        public string Assembly { get; set; } = "";
        public bool Enabled { get; set; } = true;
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
