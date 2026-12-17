using System.Numerics;
using static OpenBlock.World.BlockType;

namespace OpenBlock.World;

internal sealed partial class Simulation
{
    private readonly HashSet<BlockPosition> _powered = new();
    internal bool Powered(BlockPosition p) => Sides(p).Any(_powered.Contains);

    private void Recalculate(Func<int,int,int,bool> occupied)
    {
        _rebuild=false;
        _powered.Clear();
        var pending = new Queue<BlockPosition>();
        var water = new Queue<(BlockPosition Cell,int Distance)>();
        var filled = new HashSet<BlockPosition>();
        var snapshot = _active.ToArray();
        foreach (var (p,kind) in snapshot)
        {
            if ((kind==Active || kind==Solar && Daylight && Exposed(p) || kind==Pulse && PulseHigh || kind==RainGauge && Raining) && _powered.Add(p)) pending.Enqueue(p);
            if (kind==Spring) water.Enqueue((p,0));
            if (kind!=Gravel || p.Y<=1 || At(Below(p))!=Air) continue;
            if (occupied(p.X,p.Y-1,p.Z)) { _rebuild=true; continue; }
            if (Put(Below(p),Gravel)) Put(p,Air);
        }
        while (pending.TryDequeue(out var source))
            foreach (var q in Sides(source))
                if (_active.GetValueOrDefault(q)==Wire && _powered.Add(q)) pending.Enqueue(q);
        foreach (var (p,kind) in snapshot)
            if (kind is Lit or Lamp) Put(p,Powered(p) ? Lit : Lamp);

        // Multi-source flood with a fixed travel budget. Only generated water drains.
        while (water.TryDequeue(out var entry))
        {
            var p=entry.Cell;
            if (entry.Distance>=8 || p.Y<=1) continue;
            var down=Below(p);
            if (At(down) is Air or Flow)
            {
                if (filled.Add(down)) water.Enqueue((down,entry.Distance+1));
                continue;
            }
            foreach (var q in Sides(p))
                if (At(q) is Air or Flow && filled.Add(q))
                    water.Enqueue((q,entry.Distance+1));
        }
        foreach (var (p,kind) in snapshot)
            if (kind==Flow && !filled.Contains(p)) Put(p,Air);
        foreach (var p in filled)
            if (At(p)==Air) Put(p,Flow);
    }

    internal string Companion(Vector3 eye)
    {
        var pets=State.Pets;
        int index=pets.FindIndex(p=>Vector3.Distance(new(p.X,p.Y,p.Z),eye)<4);
        if (index>=0)
        {
            Pet pet=pets[index];
            pets[index]=pet with {Following=!pet.Following};
            return pet.Following ? "MOTE WAITING" : "MOTE FOLLOWING";
        }
        if (pets.Count>=12) return "MOTE LIMIT";
        if (!world.Inventory.Exchange([new(Fruit,1),new(Lumen,1)],[])) return "NEED 1 FRUIT AND 1 LUMEN";
        pets.Add(new(pets.Count+1,eye.X,Math.Clamp(eye.Y-.3f,1,VoxelChunk.Height-1),eye.Z,true));
        return "MOTE JOINED / USE PET TO WAIT";
    }

    // Search a local six-neighbour volume only when straight flight is obstructed.
    internal Vector3 Detour(Vector3 start, Vector3 target)
    {
        var origin = new BlockPosition((int)MathF.Floor(start.X),(int)MathF.Floor(start.Y),(int)MathF.Floor(start.Z));
        var visited = new HashSet<BlockPosition> { origin };
        var queue = new Queue<(BlockPosition Cell,Vector3 First)>();
        queue.Enqueue((origin,start));
        float best = Vector3.DistanceSquared(start,target);
        var result = start;
        while (queue.TryDequeue(out var node) && visited.Count < 256)
        {
            var p=node.Cell;
            foreach (var q in Sides(p).Append(p with {Y=p.Y+1}).Append(Below(p)))
            {
                if (q.Y is <1 or >=VoxelChunk.Height || !visited.Add(q) || At(q)!=Air) continue;
                var center = new Vector3(q.X+.5f,q.Y+.5f,q.Z+.5f);
                var first = p==origin ? center : node.First;
                float score = Vector3.DistanceSquared(center,target);
                if (score < best)
                {
                    best=score;
                    result=first;
                    if (score < 1) return first;
                }
                queue.Enqueue((q,first));
            }
        }
        return result;
    }

    private void MovePets(Vector3 eye)
    {
        for(int i=0;i<State.Pets.Count;i++)
        {
            var pet=State.Pets[i];
            if (!pet.Following) continue;
            var pos=new Vector3(pet.X,pet.Y,pet.Z);
            if (!State.Creative && State.Ticks%10==0 && Vector3.DistanceSquared(pos,eye)<36)
            {
                for (int j=0;j<world.Drops.Count;j++)
                {
                    var drop=world.Drops[j];
                    if (drop.Cooldown>0 || Vector3.DistanceSquared(drop.Center,pos)>1) continue;
                    int taken=world.Inventory.PickUp(drop.Stack);
                    if (taken==drop.Stack.Count) world.Drops.RemoveAt(j);
                    else if (taken>0) world.Drops[j]=drop with { Stack=drop.Stack.Remove(taken) };
                    break;
                }
            }
            float angle=pet.Id*2.4f + State.Ticks*.013f;
            var goal=eye + new Vector3(MathF.Cos(angle)*2.25f,.55f+.22f*MathF.Sin(angle*3),MathF.Sin(angle)*2.25f);
            var delta=goal-pos;
            if (delta.LengthSquared()<.01f) continue;
            var next=pos+Vector3.Normalize(delta)*Math.Min(.5f,delta.Length());
            bool Clear(Vector3 v) => v.Y is >=1 and <VoxelChunk.Height &&
                MathF.Abs(v.X)<=4000100 && MathF.Abs(v.Z)<=4000100 &&
                At(new((int)MathF.Floor(v.X),(int)MathF.Floor(v.Y),(int)MathF.Floor(v.Z)))==Air;
            if (delta.LengthSquared()>32*32) next=goal;
            if (!Clear(next))
            {
                var step=Detour(pos,goal)-pos;
                if (step.LengthSquared()<.001f) continue;
                next=pos+Vector3.Normalize(step)*Math.Min(.5f,step.Length());
            }
            if (Clear(next)) State.Pets[i]=pet with {X=next.X,Y=next.Y,Z=next.Z};
        }
    }
}
