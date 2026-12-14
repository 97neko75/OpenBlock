using OpenBlock.Mods;

namespace HelloMod;

public sealed class HelloMod : IOpenBlockPlugin
{
    private IOpenBlockModContext _context = null!;
    private int _changedBlocks;
    public string Name => "Hello Mod";

    public void OnLoad(IOpenBlockModContext context)
    {
        _context=context;
        int.TryParse(context.GetConfig("changedBlocks","0"),out _changedBlocks);
        if(!context.RegisterRecipe("resonance-core","Resonance Core",ModBlock.Lumen,1,
            new(ModBlock.Lantern,1),new(ModBlock.Leaves,2)))
            throw new InvalidOperationException("Could not register the Resonance Core recipe.");
        context.RegisterKey("F6",ToggleLantern);
        var player=context.Player;
        context.Notify($"HELLO MOD READY / SEED {context.WorldSeed} / BLOCK EVENTS {_changedBlocks} / PLAYER {player.X:0},{player.Y:0},{player.Z:0}");
    }

    public void OnBlockChanged(ModBlockChange change)=>_changedBlocks++;

    public void OnUnload()=>_context.SetConfig("changedBlocks",_changedBlocks.ToString());

    private void ToggleLantern()
    {
        const int x=0,z=0;
        for(int y=63;y>=0;y--)
        {
            ModBlock block=_context.GetBlock(x,y,z);
            if(block==ModBlock.Air) continue;
            int above=y+1;
            if(above>=64) { _context.Notify("NO ROOM FOR MOD LANTERN"); return; }
            ModBlock target=_context.GetBlock(x,above,z)==ModBlock.Lantern?ModBlock.Air:ModBlock.Lantern;
            if(target==ModBlock.Lantern && _context.GetBlock(x,above,z)!=ModBlock.Air)
            { _context.Notify("SPACE ABOVE ORIGIN IS BLOCKED"); return; }
            _context.Notify(_context.SetBlock(x,above,z,target)?$"MOD LANTERN UPDATED / {_changedBlocks} BLOCK EVENTS":"MOD LANTERN FAILED");
            return;
        }
        _context.Notify("NO GROUND AT ORIGIN");
    }
}
