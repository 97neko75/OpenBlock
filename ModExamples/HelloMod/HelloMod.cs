using OpenBlock.Mods;

namespace HelloMod;

public sealed class HelloMod : IOpenBlockPlugin
{
    private IOpenBlockModContext _context = null!;
    private long _changes;
    public string Name => "Hello Mod";

    public void OnLoad(IOpenBlockModContext context)
    {
        _context = context;
        long.TryParse(context.GetConfig("changedBlocks","0"),out _changes);
        if (!context.RegisterRecipe("resonance-core","Resonance Core",ModBlock.Lumen,1,
            new(ModBlock.Lantern,4),new(ModBlock.Leaves,2)))
            throw new InvalidOperationException("Duplicate resonance recipe.");
        context.RegisterKey("F6",ToggleLantern);
        context.RegisterCommand("events","SHOW TOTAL BLOCK CHANGES",_ => $"BLOCK EVENTS {_changes}");
    }

    public void OnBlockChanged(ModBlockChange change)
    {
        _changes++;
        if (change is { X: 0, Z: 0, Before: ModBlock.Lantern } &&
            _context.GetWorldData("originLamp") == change.Y.ToString())
            _context.SetWorldData("originLamp",null);
    }
    public void OnUnload() => _context.SetConfig("changedBlocks",_changes.ToString());

    private void ToggleLantern()
    {
        const string key = "originLamp";
        if (int.TryParse(_context.GetWorldData(key),out int height) && height >= 1 && height < _context.WorldHeight &&
            _context.GetBlock(0,height,0) == ModBlock.Lantern)
        {
            if (!_context.SetBlock(0,height,0,ModBlock.Air)) { _context.Notify("LAMP BLOCKED"); return; }
            _context.SetWorldData(key,null);
            _context.Notify("ORIGIN LAMP REMOVED");
            return;
        }
        for (int y=_context.WorldHeight-1; y>=0; y--)
        {
            var ground = _context.GetBlock(0,y,0);
            if (ground == ModBlock.Air) continue;
            if (ground == ModBlock.Lantern) { _context.Notify("EXISTING LAMP AT ORIGIN"); return; }
            if (y >= _context.WorldHeight-1 || !_context.SetWorldData(key,(y+1).ToString()))
            { _context.Notify("NO ROOM FOR LAMP"); return; }
            if (!_context.SetBlock(0,y+1,0,ModBlock.Lantern))
            {
                _context.SetWorldData(key,null);
                _context.Notify("LAMP BLOCKED");
                return;
            }
            _context.Notify($"ORIGIN LAMP ON / 0 {y+1} 0");
            return;
        }
        _context.Notify("NO GROUND AT ORIGIN");
    }
}
