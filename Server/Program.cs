using System.Net;
using System.Numerics;
using OpenBlock.World;

using var quit=new CancellationTokenSource();
Console.CancelKeyPress+=(_,e)=>{ e.Cancel=true; quit.Cancel(); };
if (args.Contains("--self-test"))
{
    var stress=new VoxelWorld(9701);
    var history=new Room(stress,new(IPAddress.Loopback,0),false);
    for (int i=0;i<SharedClient.Limit+2;i++)
        history.Apply(new(0,80,0),new(1,80,1,i%2==0 ? BlockType.Stone : BlockType.Air));
    history.Apply(new(0,80,0),new(1,80,1,BlockType.Boards));
    if (stress.GetBlock(1,80,1)!=BlockType.Boards || stress.BlockChanges.Count!=1)
        throw new Exception("Repeated edits exhausted the room.");
    Console.WriteLine("History rollover passed.");
    var test=new VoxelWorld(9701);
    var room=new Room(test,new(IPAddress.Loopback,0),false);
    Task loop=room.Run(quit.Token);
    try
    {
        using var a=new SharedClient(room.Address);
        using var b=new SharedClient(room.Address);
        a.Position(new(0,80,0));
        b.Position(new(2,80,0));
        a.Request(new(100,80,0,BlockType.Stone));
        a.Request(new(1,80,1,BlockType.Boards));
        static async Task Expect(SharedClient client, BlockType block)
        {
            for(int i=0;i<150;i++)
            {
                if(client.Take(out var b))
                {
                    if (b!=new BlockChange(1,80,1,block)) throw new Exception("Unexpected edit.");
                    return;
                }
                await Task.Delay(20);
            }
            throw new TimeoutException("Replication failed");
        }
        await Expect(a,BlockType.Boards);
        await Expect(b,BlockType.Boards);
        using var late=new SharedClient(room.Address);
        if (late.World.GetBlock(1,80,1)!=BlockType.Boards || late.World.GetBlock(100,80,0)!=BlockType.Air)
            throw new Exception("Snapshot or reach failed");
        b.Request(new(1,80,1,BlockType.Air));
        await Expect(a,BlockType.Air);
        await Expect(late,BlockType.Air);
        if (a.Days<=test.Clock.Days || Math.Abs(a.Days-late.Days)>.002)
            throw new Exception("Room clock did not advance or synchronize.");
        if (a.Others.Length==0) throw new Exception("No peer positions");
        Console.WriteLine("Three clients passed: reach, placement, late join, removal and position.");
    }
    finally { quit.Cancel(); await loop; }
    return;
}
string Value(string key,string fallback)
{
    int i=Array.IndexOf(args,key);
    return i>=0 && i+1<args.Length ? args[i+1] : fallback;
}
if (args.Contains("--help"))
{
    Console.WriteLine("OpenBlock.Server --listen 127.0.0.1 --port 28841 --seed 9701");
    return;
}
var endpoint=new IPEndPoint(IPAddress.Parse(Value("--listen","127.0.0.1")),int.Parse(Value("--port","28841")));
long seed=long.Parse(Value("--seed","9701"));
string path=WorldSaveStore.GetSavePath(seed);
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
using var lease=File.Open(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
var world=WorldSaveStore.LoadOrCreate(seed);
if (world.BlockChanges.Count>SharedClient.Limit || world.BlockChanges.Any(c=>c.Y<1 || c.X is <-2048 or >2048 ||
    c.Z is <-2048 or >2048 || (c.Block!=BlockType.Air && !SharedClient.Palette.Contains(c.Block))))
    throw new InvalidDataException("Use a dedicated creative room save.");
await new Room(world,endpoint,true).Run(quit.Token);
