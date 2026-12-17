using System.Numerics;
using static OpenBlock.World.BlockType;

namespace OpenBlock.World;

// A disposable practice ground. It never opens or writes the player's seed file.
internal static class WorkshopIsland
{
    public static VoxelWorld Create()
    {
        var world=new VoxelWorld(9701) { IsPractice=true };
        const int floor=36;
        void Place(int x,int y,int z,BlockType b)=>world.SetBlock(x,floor+y,z,b);
        for(int x=-10;x<=12;x++)
        for(int z=-10;z<=10;z++)
        {
            int edge=Math.Max(Math.Abs(x-1)-1,Math.Abs(z));
            for(int y=1;y<16;y++)
                if(world.GetBlock(x,floor+y,z)!=Air) Place(x,y,z,Air);
            for(int y=-5;y<0;y++) Place(x,y,z,y<-2?Stone:Dirt);
            Place(x,0,z,edge==10 ? Basalt : Math.Abs(z)<=1 ? Boards : Grass);
            if (edge==10 && (x+z)%5==0)
            {
                Place(x,1,z,Log);
                Place(x,2,z,Lantern);
            }
        }
        // A recessed irrigation bed on the left.
        for(int x=-3;x<=6;x++)
        {
            Place(x,0,-4,x==-3 ? Spring : Air);
            for(int z=-5;z<=-3;z+=2) Place(x,1,z,(x+z)%3==0?Fruit:Sprout);
            Place(x,1,-6,Slate);
        }
        // The right side demonstrates a powered mill and its output crate.
        Place(-2,1,2,Active);
        for(int x=-1;x<=4;x++) Place(x,1,2,Wire);
        Place(1,1,3,Mill);
        Place(1,1,4,Crate);
        world.OpenCrate(new(1,floor+1,4))[0]=new(Fruit,32);
        Place(0,1,4,Reaper);
        Place(0,1,3,Wire);
        Place(-1,1,4,Fruit);
        Place(0,1,5,Fruit);
        Place(0,0,6,Spring);
        Place(-1,0,5,Spring);
        Place(4,1,3,Lamp);
        Place(3,1,6,Solar);
        Place(4,1,6,Drill);
        Place(5,1,6,Crate);
        Place(6,1,6,Collector);
        Place(6,1,7,Active);
        Place(4,0,6,Copper);
        Place(4,-1,6,Basalt);
        Place(5,1,2,Lamp);
        for(int x=7;x<=11;x++)
        for(int z=-5;z<=5;z++)
        {
            Place(x,0,z,Chalk);
            if ((x==7 || x==11) && Math.Abs(z)==4)
            {
                for(int y=1;y<=4;y++) Place(x,y,z,Log);
                Place(x,3,z-Math.Sign(z),Lantern);
            }
            Place(x,5,z,Math.Abs(z)==5 ? Basalt : Slate);
            if (Math.Abs(z)<=3) Place(x,6,z,Adobe);
            if (Math.Abs(z)<=1) Place(x,7,z,Copper);
        }
        foreach (var b in new[]{Switch,Wire,Lamp,Spring,Sprout,Fruit,Mill,Crate,Gravel,Log,Stone,Boards,
            Lumen,Slate,Leaves,Dirt,Water,Copper,Chalk,Clay,Basalt,Sand,Bread,Reaper,Pulse,RainGauge,Drill,Solar,Collector})
            world.Inventory.TryAdd(b,24);
        Vector3 eye=new(-7.5f,floor+5.5f,.5f);
        world.View=new(eye.X,eye.Y,eye.Z,0,-.43f,true);
        world.Simulation.Companion(eye+new Vector3(3,0,0));
        world.Simulation.Advance(.2,eye,true,(_,_,_)=>false);
        world.Simulation.Drain();
        return world;
    }
}
