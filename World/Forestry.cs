namespace OpenBlock.World;

internal readonly record struct Plant(BlockPosition Root, double Due, bool Automatic)
{
    public bool Mature => Due == 0;
}

public sealed partial class PlayerInventory
{
    // Stage all inputs and outputs together. A full crate never consumes part of a harvest.
    internal bool Exchange(ReadOnlySpan<ItemStack> costs, ReadOnlySpan<ItemStack> gains, ItemStack[]? crate = null)
    {
        if (!Carried.IsEmpty) return false;
        var destination = crate ?? _slots;
        Span<ItemStack> next = stackalloc ItemStack[destination.Length];
        destination.CopyTo(next);
        foreach (var cost in costs)
        {
            int left = cost.Count;
            for (int i=next.Length-1;i>=0 && left>0;i--)
            {
                if (next[i].Block!=cost.Block) continue;
                int amount=Math.Min(left,next[i].Count);
                next[i]=next[i].Remove(amount);
                left-=amount;
            }
            if (left!=0) return false;
        }
        foreach (var gain in gains)
            if (Insert(next,gain.Block,gain.Count)!=0) return false;
        next.CopyTo(destination);
        return true;
    }
}

public sealed partial class VoxelWorld
{
    internal Dictionary<BlockPosition,Plant> Plants { get; } = new();
    internal double NextGrowth => Clock.Days + 120 / WorldClock.SecondsPerDay;
    private static readonly BlockChange[] Tree = TreeShape().ToArray();

    private static IEnumerable<BlockChange> TreeShape()
    {
        for (int i=1;i<=5;i++) yield return new(0,i,0,BlockType.Log);
        for (int y=3;y<=6;y++)
        for (int z=-2;z<=2;z++)
        for (int x=-2;x<=2;x++)
        {
            int r = Math.Abs(x)+Math.Abs(z);
            if ((r==0 && y<6) || r> (y==4 ? 3 : y==6 ? 1 : 2)) continue;
            yield return new(x,y,z,BlockType.Leaves);
        }
    }

    internal bool HasSoil(BlockPosition p) => GetBlock(p.X,p.Y-1,p.Z) is BlockType.Dirt or BlockType.Grass;

    internal string Grow(BlockPosition root, Func<int,int,int,bool> occupied, List<BlockPosition> changed)
    {
        Plant plant=Plants[root];
        if (plant.Mature) return "READY";
        if (!HasSoil(root)) return "NEED SOIL";
        if (root.Y+6 >= VoxelChunk.Height) return "NEED HEIGHT";
        if (Clock.Days < plant.Due)
            return $"GROWING {Math.Ceiling((plant.Due-Clock.Days)*WorldClock.SecondsPerDay)} S";
        for(int y=root.Y+1;y<VoxelChunk.Height;y++)
            if (GetBlock(root.X,y,root.Z)!=BlockType.Air) return "NEED OPEN SKY";
        foreach(var t in Tree)
        {
            int x=root.X+t.X,y=root.Y+t.Y,z=root.Z+t.Z;
            if (GetBlock(x,y,z)!=BlockType.Air || occupied(x,y,z)) return "NEED CLEARANCE";
        }
        foreach(var t in Tree)
        {
            var p=new BlockPosition(root.X+t.X,root.Y+t.Y,root.Z+t.Z);
            SetBlock(p.X,p.Y,p.Z,t.Block);
            changed.Add(p);
        }
        Plants[root]=plant with { Due=0 };
        return "READY";
    }

    internal string Harvest(BlockPosition root, bool toCrate, List<BlockPosition> changed)
    {
        Plant plant=Plants[root];
        if (!plant.Mature) return "STILL GROWING";
        foreach(var t in Tree)
            if (GetBlock(root.X+t.X,root.Y+t.Y,root.Z+t.Z)!=t.Block)
                return "DAMAGED / REPLACE NURSERY";
        ItemStack[]? crate = null;
        if (toCrate)
        {
            ReadOnlySpan<(int X,int Z)> offsets=[(1,0),(-1,0),(0,1),(0,-1)];
            foreach(var d in offsets)
            {
                var p=new BlockPosition(root.X+d.X,root.Y,root.Z+d.Z);
                if (GetBlock(p.X,p.Y,p.Z)==BlockType.Crate) { crate=OpenCrate(p); break; }
            }
            if (crate==null) return "NEED SIDE CRATE";
        }
        if (!Inventory.Exchange([], [new(BlockType.Log,5),new(BlockType.Leaves,2)],crate))
            return toCrate ? "CRATE FULL" : "PACK FULL";
        foreach(var t in Tree)
        {
            var p=new BlockPosition(root.X+t.X,root.Y+t.Y,root.Z+t.Z);
            SetBlock(p.X,p.Y,p.Z,BlockType.Air);
            changed.Add(p);
        }
        Plants[root]=plant with { Due=NextGrowth };
        return "5 LOGS / 2 LEAVES / REPLANTED";
    }
}
