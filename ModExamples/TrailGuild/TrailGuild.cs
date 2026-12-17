using OpenBlock.Mods;
using static OpenBlock.Mods.ModBlock;

namespace TrailGuild;

public sealed class TrailGuild : IOpenBlockPlugin
{
    public string Name => "Trail Guild";
    private IOpenBlockModContext _game = null!;
    private bool _show;
    private double _timer;
    private long _made;
    private sealed record Order(ModBlock Cost, int Need, ModBlock Reward, int Quantity);
    private static readonly Order[] Orders =
    [
        new(Log,3,Lumen,1), new(Stone,12,Lantern,3), new(Boards,9,Mosaic,4),
        new(Sand,8,Nursery,2), new(Slate,6,Crate,1)
    ];
    private Order Today => Orders[(_game.Clock.Day-1) % Orders.Length];
    private bool Delivered => _game.GetWorldData("lastOrder") == _game.Clock.Day.ToString();

    public void OnLoad(IOpenBlockModContext game)
    {
        _game = game;
        _show = game.GetConfig("showOrder","yes") != "no";
        long.TryParse(game.GetWorldData("crafted"),out _made);
        Bind("job","SHOW TODAYS ORDER / F7 TO HIDE",_ => Describe());
        Bind("turnin","DELIVER TODAYS MATERIALS / F8",_ => Deliver());
        Bind("made","SHOW ITEMS CRAFTED IN THIS WORLD",_ => $"CRAFTED {_made} ITEMS");
        Bind("mark","NAME  SAVE THE BLOCK YOU ARE LOOKING AT",Mark);
        Bind("marks","LIST YOUR SAVED DESTINATIONS",_ => Names().Length > 0 ? string.Join("/",Names()) : "NO MARKS / TRY MARK CAMP");
        Bind("lost","[MATERIAL]  PIN NEAREST DROPPED STACK",FindLost);
        Bind("route","NAME  NAVIGATE TO A SAVED DESTINATION",Route);
        Bind("forget","NAME  REMOVE A SAVED DESTINATION",Forget);
        game.RegisterKey("F7",() =>
        {
            _show = !_show;
            game.SetConfig("showOrder",_show ? "yes" : "no");
            UpdateOrder();
            game.Notify(_show ? Describe() : "ORDER HIDDEN / F7 TO SHOW");
        });
        game.RegisterKey("F8",() => game.Notify(Deliver()));
        if (!game.RegisterPattern("waylight","Waylight",Lantern,2,
            Air,Boards,Air,
            Slate,Lumen,Slate,
            Air,Boards,Air)) throw new InvalidOperationException("Waylight registration failed.");
        if (!game.RegisterRecipe("quay","Quay tiles",Mosaic,6,
            new(Sand,2),new(Slate,1),new(Leaves,1),new(Water,1)))
            throw new InvalidOperationException("Quay tiles registration failed.");
        UpdateOrder();
    }

    private void Bind(string name,string help,Func<string[],string> action)
    {
        if (!_game.RegisterCommand(name,help,action)) throw new InvalidOperationException($"Command /{name} already registered.");
    }

    private string Describe() => Delivered ? "DONE / NEXT ORDER AT MIDNIGHT" :
        $"GIVE {Today.Need} {Today.Cost} / GET {Today.Quantity} {Today.Reward} / F8";

    private string Deliver()
    {
        if (Delivered) return "ALREADY DELIVERED TODAY";
        var o = Today;
        if (_game.Count(o.Cost) < o.Need) return Describe();
        string previous = _game.GetWorldData("lastOrder");
        if (!_game.SetWorldData("lastOrder",_game.Clock.Day.ToString())) return "ORDER RECORD FULL";
        if (!_game.TryExchange([new(o.Cost,o.Need)],[new(o.Reward,o.Quantity)]))
        {
            _game.SetWorldData("lastOrder",previous.Length == 0 ? null : previous);
            return "FREE PACK SPACE AND TRY AGAIN";
        }
        UpdateOrder();
        return $"DELIVERED / +{o.Quantity} {o.Reward}";
    }

    public void OnUpdate(double elapsedSeconds)
    {
        _timer -= elapsedSeconds;
        if (_timer > 0) return;
        _timer = .25;
        UpdateOrder();
    }

    public void OnDayChanged(int day)
    {
        UpdateOrder();
        if (_show) _game.Notify(Describe());
    }

    public void OnCrafted(ModCraft craft)
    {
        _made += craft.Quantity;
        _game.SetWorldData("crafted",_made.ToString());
        UpdateOrder();
    }

    private void UpdateOrder()
    {
        if (!_show || Delivered) { _game.SetObjective(null); return; }
        int n = Math.Min(Today.Need,_game.Count(Today.Cost));
        _game.SetObjective($"F8  ORDER   {Today.Cost}  {n}/{Today.Need}",n,Today.Need);
    }

    private string[] Names() => _game.GetWorldData("marks").Split(' ',StringSplitOptions.RemoveEmptyEntries);
    private static bool Valid(string[] a) => a.Length == 1 && a[0].Length is >= 1 and <= 9 &&
        a[0].All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private string Mark(string[] args)
    {
        if (!Valid(args)) return "USE MARK NAME / UP TO 9 LETTERS DIGITS OR DASH";
        var names = Names();
        string name = args[0].ToLowerInvariant();
        if (names.Length >= 7 && !names.Contains(name)) return "7 MARKS FULL / USE FORGET NAME";
        var eye = _game.Player;
        var p = _game.Target?.Position ?? new ModPoint((int)MathF.Floor(eye.X),
            Math.Clamp((int)MathF.Floor(eye.Y),0,_game.WorldHeight-1),(int)MathF.Floor(eye.Z));
        string key="point."+name;
        string previous=_game.GetWorldData(key);
        if (!_game.SetWorldData(key,$"{p.X} {p.Y} {p.Z}")) return "MARK RECORD FULL";
        if (!_game.SetWorldData("marks",string.Join(" ",names.Append(name).Distinct())))
        {
            _game.SetWorldData(key,previous.Length == 0 ? null : previous);
            return "MARK RECORD FULL";
        }
        return $"SAVED {name}  {p.X} / {p.Y} / {p.Z}";
    }

    private string FindLost(string[] args)
    {
        ModBlock? filter = null;
        if (args.Length != 0)
        {
            if (args.Length != 1 || !args[0].All(char.IsAsciiLetter) ||
                !Enum.TryParse<ModBlock>(args[0],true,out var type) || type is Air or Bedrock)
                return "USE LOST OR LOST MATERIAL / EXAMPLE LOST LOG";
            filter = type;
        }
        if (_game.NearestDrop(filter) is not { } stack) return "NO MATCHING DROP / PIN UNCHANGED";
        var p = stack.Position;
        if (!_game.SetWaypoint(p)) return "OUT OF MAP RANGE";
        return $"PINNED {stack.Material} X{stack.Count} AT {p.X} / {p.Y} / {p.Z}";
    }

    private string Route(string[] args)
    {
        if (!Valid(args)) return "USE ROUTE NAME";
        string name=args[0].ToLowerInvariant();
        var parts=_game.GetWorldData("point."+name).Split(' ');
        if (parts.Length!=3 || !int.TryParse(parts[0],out int x) || !int.TryParse(parts[1],out int y) ||
            !int.TryParse(parts[2],out int z) || !_game.SetWaypoint(new(x,y,z))) return "UNKNOWN MARK / TRY MARKS";
        return $"ROUTE TO {name} / M TO VIEW OR CLEAR PIN";
    }

    private string Forget(string[] args)
    {
        if (!Valid(args)) return "USE FORGET NAME";
        string name = args[0].ToLowerInvariant();
        if (!Names().Contains(name)) return "UNKNOWN MARK";
        _game.SetWorldData("point."+name,null);
        _game.SetWorldData("marks",string.Join(" ",Names().Where(n=>n!=name)));
        return $"REMOVED {name}";
    }
}
