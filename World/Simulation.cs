using System.Numerics;
using static OpenBlock.World.BlockType;

namespace OpenBlock.World;

internal sealed class SimulationState
{
    public long Ticks { get; set; }
    public bool Creative {get;set;}
    public bool Survival { get; set; }
    public int Health { get; set; } = 20;
    public int Food { get; set; } = 20;
    public int AirSeconds { get; set; } = 15;
    public List<Pet> Pets { get; set; } = [];
}

internal sealed record Pet(int Id,float X,float Y,float Z,bool Following);

internal sealed partial class Simulation(VoxelWorld world)
{
    internal SimulationState State { get; private set; } = new();
    private readonly Dictionary<BlockPosition, BlockType> _active = new();
    private readonly HashSet<BlockPosition> _edits = new();
    private int _pulses, _gauges, _solar;
    internal bool Daylight => world.Clock.Minute is >=360 and <1080 && !Raining;
    private bool _lastSun;
    internal bool PulseHigh => State.Ticks % 200 < 100;
    internal int SignalCount => _powered.Count;
    private double _fraction;
    private bool _rebuild = true;
    private bool _updating;
    private float? _fallTop;
    public bool Raining => (State.Ticks/1200 + (world.Seed & 7)) % 5 == 3;
    public bool RespawnPending { get; private set; }
    public int ActiveBlocks => _active.Count;

    internal void Restore(SimulationState state)
    {
        if ((state.Creative && state.Survival) || state.Ticks < 0 || state.Ticks > long.MaxValue/2 ||
            state.Health is <1 or >20 || state.Food is <0 or >20 || state.AirSeconds is <0 or >15 ||
            state.Pets is not {Count: <= 12} || state.Pets.Any(p=>p is null || p.Id<1 ||
                !(Math.Abs(p.X)<=4000100 && Math.Abs(p.Z)<=4000100 && p.Y is >=0 and <=VoxelChunk.Height)) ||
            state.Pets.Select(p=>p.Id).Distinct().Count()!=state.Pets.Count)
            throw new InvalidDataException("Invalid simulation state.");
        State = state;
    }

    internal void Changed(BlockPosition p, BlockType before, BlockType after)
    {
        _solar += (after==Solar ? 1 : 0)-(before==Solar ? 1 : 0);
        _pulses += (after == Pulse ? 1 : 0) - (before == Pulse ? 1 : 0);
        _gauges += (after == RainGauge ? 1 : 0) - (before == RainGauge ? 1 : 0);
        if (after is Sprout or Switch or Active or Wire or Lamp or Lit or Spring or Flow or Mill or Gravel or Reaper or RainGauge or Pulse or Solar or Drill or Collector)
            _active[p]=after;
        else _active.Remove(p);
        if (!_updating || after == Gravel || before == Gravel) _rebuild=true;
        if (_updating) _edits.Add(p);
    }

    internal BlockPosition[] Drain()
    {
        if (_edits.Count==0) return [];
        var result = _edits.ToArray();
        _edits.Clear();
        return result;
    }

    private BlockType At(BlockPosition p) => world.GetBlock(p.X,p.Y,p.Z);
    private bool Put(BlockPosition p, BlockType type) => world.SetBlock(p.X,p.Y,p.Z,type);
    private static BlockPosition Below(BlockPosition p) => p with {Y=p.Y-1};
    private static IEnumerable<BlockPosition> Sides(BlockPosition p)
    {
        yield return p with {X=p.X+1};
        yield return p with {X=p.X-1};
        yield return p with {Z=p.Z+1};
        yield return p with {Z=p.Z-1};
    }

    internal int Advance(double seconds, Vector3 eye, bool flying, Func<int,int,int,bool> occupied)
    {
        if (!double.IsFinite(seconds) || seconds<=0) return 0;
        _fraction += Math.Min(.25,seconds);
        int steps=0;
        _updating=true;
        try
        {
            while (_fraction+1e-10>=.05)
            {
                _fraction-=.05;
                steps++;
                State.Ticks++;
                world.Clock.Advance(.05);
                if (_solar>0 && _lastSun!=Daylight) { _lastSun=Daylight; _rebuild=true; }
                if ((_pulses > 0 && State.Ticks % 100 == 0) ||
                    (_gauges > 0 && State.Ticks % 1200 == 0)) _rebuild = true;
                if (_rebuild && State.Ticks%4==0) Recalculate(occupied);
                if (State.Ticks%20==0)
                {
                    if (State.Survival && !flying) Breathe(eye);
                    if (State.Ticks%100==0) Produce(eye);
                }
                if (State.Ticks%2==0) MovePets(eye);
            }
        }
        finally { _updating=false; }
        return steps;
    }

    private void Breathe(Vector3 eye)
    {
        bool wet = world.GetBlock((int)MathF.Floor(eye.X),(int)MathF.Floor(eye.Y),(int)MathF.Floor(eye.Z)) is Water or Flow;
        State.AirSeconds=wet ? Math.Max(0,State.AirSeconds-1) : Math.Min(15,State.AirSeconds+4);
        if (State.Ticks%600==0) State.Food=Math.Max(0,State.Food-1);
        if (State.AirSeconds==0) Damage(2);
        else if (State.Food==0 && State.Ticks%80==0) Damage(1);
        else if (State.Food>=15 && State.Health<20 && State.Ticks%100==0)
        {
            State.Health++;
            State.Food--;
        }
    }

    internal void Landing(Vector3 eye,bool flying,bool grounded,bool wet)
    {
        if (!State.Survival || flying || wet) { _fallTop=null; return; }
        _fallTop=Math.Max(_fallTop ?? eye.Y,eye.Y);
        if (!grounded) return;
        int damage=(int)MathF.Floor(_fallTop.Value-eye.Y-3f);
        if (damage>0) Damage(damage);
        _fallTop=null;
    }

    private void Damage(int amount)
    {
        State.Health-=amount;
        if (State.Health>0) return;
        RespawnPending=true;
        State.Health=20;
        State.Food=12;
        State.AirSeconds=15;
        _fallTop=null;
    }

    internal Vector3 Respawn()
    {
        RespawnPending=false;
        int x=world.Beacon?.X ?? 0, z=world.Beacon?.Z ?? 0;
        int y=VoxelChunk.Height-1;
        while (y>0 && world.GetBlock(x,y,z)==Air) y--;
        return new(x+.5f,y+1.01f+PlayerMovement.EyeHeight,z+.5f);
    }

    internal string Eat()
    {
        if (!State.Survival) return "USE /MODE SURVIVAL";
        if (State.Food==20) return "ALREADY FULL";
        var food=world.Inventory.SelectedBlock;
        if (food is not (Fruit or Bread) || !world.Inventory.TryConsumeSelected()) return "SELECT FRUIT OR BREAD";
        State.Food=Math.Min(20,State.Food+(food==Bread ? 9 : 3));
        return $"FOOD {State.Food}/20";
    }

    internal bool Toggle(BlockPosition p) => At(p) switch
    {
        Switch => Put(p,Active),
        Active => Put(p,Switch),
        _ => false
    };

    private void Produce(Vector3 eye)
    {
        // Separate the phases so save order cannot affect whether the mill sees a harvest.
        var nearby = _active.Where(pair => Math.Abs(pair.Key.X-eye.X)<=40 &&
            Math.Abs(pair.Key.Z-eye.Z)<=40 && pair.Value is Sprout or Reaper or Mill or Drill or Collector)
            .OrderBy(pair => pair.Value == Sprout ? 0 : pair.Value == Reaper ? 1 : 2)
            .ThenBy(pair => pair.Key.X).ThenBy(pair => pair.Key.Z).ThenBy(pair => pair.Key.Y).ToArray();
        foreach (var (p,kind) in nearby)
        {
            if (kind is Drill or Collector && Powered(p))
            {
                RunMachine(p,kind);
                continue;
            }
            if (kind == Reaper && Powered(p))
            {
                foreach (var crop in Sides(p))
                {
                    if (At(crop) != Fruit || At(Below(crop)) is not (Grass or Dirt)) continue;
                    foreach (var box in Sides(p))
                    {
                        if (At(box) != Crate) continue;
                        var storage = world.OpenCrate(box);
                        if (!world.Inventory.Exchange([], [new(Fruit,1)], storage)) continue;
                        if (!Put(crop,Sprout)) world.Inventory.Exchange([new(Fruit,1)], [], storage);
                        break;
                    }
                }
                continue;
            }
            if (kind==Sprout && State.Ticks%600==0 && At(Below(p)) is Grass or Dirt &&
                (Raining || Sides(p).Any(q=>At(q) is Spring or Water or Flow || At(Below(q)) is Water or Flow)))
                Put(p,Fruit);
            if (kind!=Mill || !Powered(p)) continue;
            foreach (var q in Sides(p))
            {
                if (At(q)!=Crate) continue;
                if (world.Inventory.Exchange([new(Fruit,2)],[new(Bread,1)],world.OpenCrate(q))) break;
            }
        }
    }
}
