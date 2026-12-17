using OpenBlock.World;

namespace OpenBlock.Mods;

internal sealed partial class ModLoader
{
    internal sealed record Command(string Name, string Help, PluginHandle? Owner, Func<string[],string> Run);
    private readonly SortedDictionary<string,Command> _commands = new(StringComparer.OrdinalIgnoreCase);
    internal IEnumerable<Command> Commands => _commands.Values;

    internal static string Short(string? value, int width)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var line = value.Trim();
        if (line.Length > width) line = line[..(width-3)] + "...";
        return line.Replace('\n',' ').Replace('\r',' ');
    }

    private bool AddCommand(PluginHandle? owner, string name, string help, Func<string[],string> run)
    {
        if (!ValidId(name) || name.Length > 18 || !char.IsAsciiLetter(name[0]) ||
            string.IsNullOrWhiteSpace(help) || run == null) return false;
        return _commands.TryAdd(name,new(name.ToLowerInvariant(),Short(help,45),owner,run));
    }

    private void AddBuiltins()
    {
        AddCommand(null,"help","[NAME]  SHOW COMMAND HELP",args =>
            args.Length == 0 ? "TYPE A PREFIX / TAB TO COMPLETE / PAGE DOWN FOR MORE" :
            _commands.TryGetValue(args[0],out var cmd) ? $"/{cmd.Name}  {cmd.Help}" : "UNKNOWN COMMAND");
        AddCommand(null,"mods","LIST ACTIVE ENTRIES AND THEIR KEYS",args =>
            ActiveCount == 0 ? "NO ACTIVE MODS" : string.Join(" / ",Active.Select(h =>
                $"{h.Id} {h.Version} {string.Join(" ",_keys.Where(k => k.Value.Owner == h).Select(k => k.Key))}".Trim())));
        AddCommand(null,"mode","FREE / CREATIVE / SURVIVAL",args =>
        {
            if (_game.World.Connection!=null) return "SHARED BUILD";
            if (args.Length!=1 || args[0] is not ("survival" or "free" or "creative")) return "USE MODE FREE / MODE CREATIVE / MODE SURVIVAL";
            _game.World.Simulation.State.Creative=args[0]=="creative";
            
            _game.World.Simulation.State.Survival=args[0]=="survival";
            _game.Changed();
            return args[0] switch
            {
                "survival" => "SURVIVAL / H EAT",
                "creative" => "CREATIVE / E PALETTE / PICK NAME",
                _ => "FREE EXPLORATION"
            };
        });
        AddCommand(null,"pick","MATERIAL  SET CREATIVE SLOT",args =>
        {
            var w=_game.World;
            if (!w.Simulation.State.Creative || args.Length==0) return "USE MODE CREATIVE THEN PICK NAME";
            string name=string.Join(' ',args);
            for(int i=1;i<256;i++)
            {
                var type=(BlockType)i;
                if (!PlayerInventory.Stackable(type) ||
                    !BlockCatalog.Get(type).Name.Equals(name,StringComparison.OrdinalIgnoreCase)) continue;
                if (!w.Inventory.ChooseCreative(type)) break;
                _game.Changed();
                return "SELECTED "+name;
            }
            return "UNKNOWN MATERIAL";
        });
        AddCommand(null,"locate","FOREST PLAINS SHORE DESERT MOUNTAINS",args =>
        {
            if (args.Length!=1 || args[0] is not ("forest" or "plains" or "shore" or "desert" or "mountains"))
                return "USE LOCATE FOREST PLAINS SHORE DESERT MOUNTAINS";
            var w = _game.World;
            if (w.GenerationVersion==1) return "LEGACY TERRAIN";
            if (w.Connection!=null) return "SOLO ONLY";
            var eye = _game.Player();
            int best = int.MaxValue;
            BlockPosition? match = null;
            // Sample a 16-block grid without materializing any terrain chunks.
            for (int dz=-32;dz<=32;dz++)
            for (int dx=-32;dx<=32;dx++)
            {
                int distance = dx*dx+dz*dz;
                if (distance>1024 || distance>=best) continue;
                int x=(int)MathF.Floor(eye.X)+dx*16, z=(int)MathF.Floor(eye.Z)+dz*16;
                if (Math.Abs(x)>4000000 || Math.Abs(z)>4000000) continue;
                var site=TerrainGenerator.Survey(w,x,z);
                if (!site.Name.Equals(args[0],StringComparison.OrdinalIgnoreCase)) continue;
                match=new(x,site.Height,z);
                best=distance;
            }
            if (match is not {} pin) return "NO SAMPLE WITHIN 512";
            w.Pin=pin;
            _game.PinChanged();
            _game.Changed();
            return $"PIN {args[0].ToUpperInvariant()} {pin.X} {pin.Z}";
        });
        AddCommand(null,"probe","READ SHAFT BELOW TARGET",_ =>
        {
            if (_game.Target() is not {} hit) return "AIM AT A BLOCK";
            var p=hit.Position;
            var (block,depth)=_game.World.Simulation.Probe(new(p.X,p.Y,p.Z));
            return depth==0 ? "EMPTY SHAFT / 32" : $"{block} / DEPTH {depth} / Y {p.Y-depth}";
        });
        AddCommand(null,"vein","SCAN LOCAL COPPER OR LUMEN",args =>
        {
            var w=_game.World;
            if (w.Connection!=null) return "SOLO ONLY";
            if (args.Length>1 || args.Length==1 && args[0] is not ("copper" or "lumen")) return "USE VEIN COPPER OR LUMEN";
            var ore=args.Length==1 && args[0]=="lumen" ? BlockType.Lumen : BlockType.Copper;
            var eye=_game.Player();
            int cx=(int)MathF.Floor(eye.X),cy=(int)MathF.Floor(eye.Y),cz=(int)MathF.Floor(eye.Z);
            int best=int.MaxValue;
            BlockPosition? match=null;
            for(int dz=-12;dz<=12;dz++)
            for(int dx=-12;dx<=12;dx++)
            {
                if (dx*dx+dz*dz>144 || Math.Abs(cx+dx)>4000000 || Math.Abs(cz+dz)>4000000) continue;
                for(int y=Math.Min(cy,VoxelChunk.Height-1); y>=Math.Max(1,cy-48);y--)
                {
                    int score=dx*dx+dz*dz+(cy-y)*(cy-y);
                    if (score>=best) break;
                    if (w.GetBlock(cx+dx,y,cz+dz)!=ore) continue;
                    match=new(cx+dx,y,cz+dz);
                    best=score;
                    break;
                }
            }
            if (match is not {} pin) return $"NO {ore} / R12 DEPTH 48";
            w.Pin=pin;
            _game.PinChanged();
            _game.Changed();
            return $"{ore} / X {pin.X} Y {pin.Y} Z {pin.Z}";
        });
        AddCommand(null,"survey","BIOME AND BASE HEIGHT",_ =>
        {
            var eye = _game.Player();
            var site = TerrainGenerator.Survey(_game.World,(int)MathF.Floor(eye.X),(int)MathF.Floor(eye.Z));
            return $"{site.Name} / BASE Y {site.Height}";
        });
        AddCommand(null,"grid","POWER NETWORK",_ =>
        {
            var sim = _game.World.Simulation;
            return $"LIVE {sim.SignalCount} / PULSE {(sim.PulseHigh ? "ON" : "OFF")} / {(sim.Raining ? "RAIN" : "DRY")}";
        });
        AddCommand(null,"weather","SHOW LOCAL WEATHER",_=>_game.World.Simulation.Raining?"RAIN / CROPS WATERED":"CLEAR");
        AddCommand(null,"pet","1 FRUIT AND 1 LUMEN / FOLLOW OR WAIT",_=>{
            if (_game.World.Connection!=null) return "SHARED BUILD";
            var eye=_game.Player();
            string result=_game.World.Simulation.Companion(new(eye.X,eye.Y,eye.Z));
            _game.Changed();
            return result;
        });
        AddCommand(null,"seed","SHOW WORLD SEED",_ => $"SEED {_game.World.Seed}");
        AddCommand(null,"time","SHOW DAY AND WORLD TIME",_ =>
        {
            var t = _game.World.Clock;
            return $"DAY {t.DayNumber}   {t.Minute/60:D2}:{t.Minute%60:D2}";
        });
        AddCommand(null,"where","SHOW YOUR CURRENT POSITION",_ =>
        {
            var p = _game.Player();
            return $"X {MathF.Floor(p.X)}  Y {MathF.Floor(p.Y)}  Z {MathF.Floor(p.Z)}";
        });
        AddCommand(null,"inspect","SHOW TARGET AND MATERIAL COUNT",_ =>
            _game.Target() is { } t ?
                $"{BlockCatalog.Get((BlockType)t.Block).Name}  {t.Position.X} / {t.Position.Y} / {t.Position.Z}   PACK {_game.World.Inventory.GetCount((BlockType)t.Block)}" :
                "AIM AT A BLOCK WITHIN 6 M");
    }

    internal string Execute(string input)
    {
        string[] words = input.Trim().TrimStart('/').Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !_commands.TryGetValue(words[0],out var command)) return "UNKNOWN COMMAND / TRY HELP";
        try
        {
            var result = command.Run(words[1..]);
            Console.WriteLine($"[/{command.Name}] {Short(result,512)}");
            return Short(result,76);
        }
        catch (Exception error)
        {
            if (command.Owner != null) Fault(command.Owner,command.Name,error);
            else Console.Error.WriteLine(error.Message);
            return "COMMAND FAILED / SEE CONSOLE";
        }
        finally { Flush(); }
    }
}
