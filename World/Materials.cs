namespace OpenBlock.World;

internal sealed record MaterialRecord(byte Slot,string Key,string Name,int Rgb);

// The client hosts one world per process. Its table belongs to the save, not mod load order.
// Missing extensions leave their material definitions in place so blocks remain recoverable.
internal static class Materials
{
    private static readonly Dictionary<BlockType,MaterialRecord> Records=new();
    internal static bool Known(BlockType type) => Enum.IsDefined(type) || Records.ContainsKey(type);
    internal static MaterialRecord[] Snapshot() => Records.Values.OrderBy(x=>x.Slot).ToArray();
    internal static BlockType? Resolve(string key) =>
        Records.Values.FirstOrDefault(r=>r.Key==key) is {} r ? (BlockType)r.Slot : null;

    private static bool Valid(MaterialRecord r) => r.Slot is >=128 and <=239 && r.Key is { Length: >=3 and <=100 }
        && r.Key.Split(':') is [ { Length: >0 }, { Length: >0 } ]
        && r.Key.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or ':' or '.')
        && !string.IsNullOrWhiteSpace(r.Name) && r.Name.Length<=12 && r.Name.All(c=>char.IsAsciiLetterOrDigit(c)||c is ' ' or '-')
        && r.Rgb is >=0 and <=0xffffff;

    internal static void Restore(MaterialRecord[] values)
    {
        if (values.Length>112 || values.Any(r=>r==null || !Valid(r)) ||
            values.DistinctBy(r=>r.Slot).Count()!=values.Length || values.DistinctBy(r=>r.Key).Count()!=values.Length)
            throw new InvalidDataException("Invalid material table.");
        foreach (var old in Records.Keys) BlockCatalog.Overrides.Remove(old);
        Records.Clear();
        foreach (var r in values) Define(r);
    }

    private static void Define(MaterialRecord r)
    {
        var type=(BlockType)r.Slot;
        Records[type]=r;
        BlockCatalog.Overrides[type]=new(r.Name,'+', (r.Rgb>>16)/255f, (r.Rgb>>8&255)/255f, (r.Rgb&255)/255f,true);
    }

    internal static BlockType Register(string key,string name,int rgb)
    {
        key=key.ToLowerInvariant();
        int slot=Resolve(key) is {} old ? (byte)old :
            Enumerable.Range(128,112).FirstOrDefault(i=>!Records.ContainsKey((BlockType)i));
        var record=new MaterialRecord((byte)slot,key,name,rgb);
        if (!Valid(record)) throw new InvalidDataException("Invalid material or no free slots: "+key);
        Define(record);
        return (BlockType)slot;
    }
}
