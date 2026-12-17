using System.Numerics;
using static OpenBlock.World.BlockType;

namespace OpenBlock.World;

internal sealed partial class Simulation
{
    private bool Exposed(BlockPosition p)
    {
        for (int y=p.Y+1;y<VoxelChunk.Height;y++)
            if (world.GetBlock(p.X,y,p.Z)!=Air) return false;
        return true;
    }

    internal (BlockType Block,int Depth) Probe(BlockPosition p)
    {
        for (int depth=1;depth<=32 && p.Y-depth>=1;depth++)
        {
            var b=At(p with {Y=p.Y-depth});
            if (b!=Air) return (b,depth);
        }
        return (Air,0);
    }

    private void RunMachine(BlockPosition p,BlockType kind)
    {
        foreach (var box in Sides(p))
        {
            if (At(box)!=Crate) continue;
            var slots=world.OpenCrate(box);
            if (kind==Collector)
            {
                var center=new Vector3(p.X+.5f,p.Y+.5f,p.Z+.5f);
                for (int i=0;i<world.Drops.Count;i++)
                {
                    var item=world.Drops[i];
                    if (item.Cooldown>0 || Vector3.DistanceSquared(center,item.Center)>16) continue;
                    if (!world.Inventory.Exchange([], [item.Stack], slots)) continue;
                    world.Drops.RemoveAt(i);
                    return;
                }
                continue;
            }
            var (rock,depth)=Probe(p);
            if (rock is not (Stone or Gravel or Clay or Copper or Lumen or Chalk or Sand or Basalt or Dirt or Grass)) return;
            if (!world.Inventory.Exchange([], [new(rock,1)],slots)) continue;
            if (!Put(p with {Y=p.Y-depth},Air))
                world.Inventory.Exchange([new(rock,1)],[],slots);
            else _rebuild=true;
            return;
        }
    }
}
