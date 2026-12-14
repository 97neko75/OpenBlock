namespace OpenBlock.World;

// A five-by-five timber shelter. The origin is the threshold, facing into the room.
internal static class Cabin
{
    private static readonly BlockChange[] Template = Generate().ToArray();
    internal static readonly ItemStack[] Costs = Template.GroupBy(b=>b.Block)
        .Select(g=>new ItemStack(g.Key,g.Count())).ToArray();

    private static IEnumerable<BlockChange> Generate()
    {
        for(int z=0;z<5;z++)
        for(int x=-2;x<=2;x++)
        {
            int side=Math.Abs(x);
            yield return new(x,0,z,BlockType.Boards);
            int roof=6-side;
            for(int y=1;y<roof;y++)
            {
                if (side==2 && z is 0 or 4) yield return new(x,y,z,BlockType.Log);
                else if (side==2 || z is 0 or 4)
                {
                    if (z==0 && x==0 && y<=2) continue;
                    if (y==2 && (z==2 || (z==4 && x==0))) continue;
                    yield return new(x,y,z,BlockType.Boards);
                }
            }
            yield return new(x,roof,z,BlockType.Slate);
        }
    }

    internal static int Layout(BlockPosition start,int dx,int dz,Span<BlockPosition> cells)
    {
        for(int i=0;i<Template.Length;i++)
        {
            var t=Template[i];
            cells[i]=new(start.X+t.Z*dx-t.X*dz,start.Y+t.Y,start.Z+t.Z*dz+t.X*dx);
        }
        return Template.Length;
    }

    internal static string? Validate(VoxelWorld world, ReadOnlySpan<BlockPosition> cells)
    {
        if (cells.Length!=Template.Length) return "INVALID PLAN";
        foreach (var p in cells)
        {
            if ((uint)p.Y>=VoxelChunk.Height || world.GetBlock(p.X,p.Y,p.Z)!=BlockType.Air) return "BLOCKED";
            if (p.Y==cells[0].Y)
            {
                if (!BlockCatalog.Get(world.GetBlock(p.X,p.Y-1,p.Z)).IsOpaque) return "NEED FLAT GROUND";
                for(int dy=1;dy<=5;dy++)
                    if(world.GetBlock(p.X,p.Y+dy,p.Z)!=BlockType.Air) return "CLEAR SITE";
            }
        }
        foreach(var cost in Costs)
            if(world.Inventory.GetCount(cost.Block)<cost.Count) return $"NEED {cost.Block}";
        return null;
    }

    internal static bool Place(VoxelWorld world, ReadOnlySpan<BlockPosition> cells)
    {
        if (Validate(world,cells)!=null || !world.Inventory.Exchange(Costs,[])) return false;
        for(int i=0;i<cells.Length;i++)
        {
            var p=cells[i];
            world.SetBlock(p.X,p.Y,p.Z,Template[i].Block);
        }
        return true;
    }

    internal static bool Undo(VoxelWorld world, ReadOnlySpan<BlockPosition> cells)
    {
        if (cells.Length!=Template.Length) return false;
        for(int i=0;i<cells.Length;i++)
        {
            var p=cells[i];
            if(world.GetBlock(p.X,p.Y,p.Z)!=Template[i].Block) return false;
        }
        if(!world.Inventory.Exchange([],Costs)) return false;
        foreach(var p in cells) world.SetBlock(p.X,p.Y,p.Z,BlockType.Air);
        return true;
    }
}
