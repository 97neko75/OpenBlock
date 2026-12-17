using System.Globalization;
using System.Text.Json;

namespace OpenBlock.World;

internal static class Content
{
    private record Pack(string Id, Dictionary<string,string> Colors, Entry[] Recipes, Custom[]? Blocks=null);
    private record Custom(string Id,string Name,int Rgb);
    private record Entry(string Name,string Output,int Quantity,Dictionary<string,int> Costs);
    private static readonly HashSet<string> Loaded = new(StringComparer.OrdinalIgnoreCase);

    internal static void Load(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var path in Directory.GetFiles(directory,"*.json").Order(StringComparer.Ordinal))
        {
            try { Install(File.ReadAllText(path)); }
            catch (Exception e) { Console.Error.WriteLine($"[Data] {path}: {e.Message}"); }
        }
    }

    private static BlockType Material(string name,bool tint=false)
    {
        if (Materials.Resolve(name) is {} custom) return custom;
        if (!Enum.TryParse<BlockType>(name,true,out var type) || !type.ToString().Equals(name,StringComparison.OrdinalIgnoreCase) ||
            type==BlockType.Air || (!tint && PlayerInventory.GetDrop(type)!=type))
            throw new InvalidDataException("Unknown material " + name);
        return type;
    }

    internal static void Install(string json)
    {
        var pack=JsonSerializer.Deserialize<Pack>(json) ?? throw new InvalidDataException();
        if (string.IsNullOrEmpty(pack.Id) || pack.Id.Length>18 || !pack.Id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-') ||
            Loaded.Contains(pack.Id) || pack.Recipes is not { Length: <=128 } || pack.Colors==null)
            throw new InvalidDataException("Invalid or duplicate data pack.");
        var colors=new Dictionary<BlockType,BlockMaterial>();
        foreach (var (id,rgb) in pack.Colors)
        {
            var type=Material(id,true);
            if (rgb is not {Length:6} || !int.TryParse(rgb,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var value))
                throw new InvalidDataException("Expected RRGGBB.");
            colors[type]=BlockCatalog.Get(type) with
            {
                Red=(value>>16)/255f, Green=((value>>8)&255)/255f, Blue=(value&255)/255f
            };
        }
        var original=Materials.Snapshot();
        string owner="data:"+pack.Id;
        try
        {
            foreach(var block in pack.Blocks ?? [])
                Materials.Register(pack.Id+":"+block.Id,block.Name,block.Rgb);
            int number=0;
            foreach (var r in pack.Recipes)
            {
                var costs=r.Costs.Select(x=>new Ingredient(Material(x.Key),x.Value)).ToArray();
                if (!Recipe.RegisterMod(owner,pack.Id,"recipe-"+(++number),r.Name,Material(r.Output),r.Quantity,costs))
                    throw new InvalidDataException("Rejected recipe "+r.Name);
            }
        }
        catch { Materials.Restore(original); Recipe.RemoveOwner(owner); throw; }
        foreach (var pair in colors) BlockCatalog.Overrides[pair.Key]=pair.Value;
        Loaded.Add(pack.Id);
        Console.WriteLine($"[Data] {pack.Id}: {pack.Recipes.Length} recipes");
    }
}
