using System.Numerics;
using System.Text.Json.Nodes;
using OpenBlock.World;
using static OpenBlock.World.BlockType;

internal static class SimulationTests
{
    internal static void Run(Action<bool,string> check)
    {
        var chunk=new VoxelChunk(new(-1,0));
        check(chunk.AllocatedSections==0,"no empty allocation");
        var types=Enum.GetValues<BlockType>();
        for (int i=0;i<types.Length;i++) chunk.SetBlock(i%16,383,i/16,types[i]);
        check(chunk.AllocatedSections==1 && chunk.UsedHeight==384 && chunk.CountNonAirBlocks()==types.Length-1,"palette overflow");
        check(types.Select((t,i)=>chunk.GetBlock(i%16,383,i/16)==t).All(x=>x),"direct format preserves cells");
        for (int i=0;i<types.Length;i++) chunk.SetBlock(i%16,383,i/16,Air);
        check(chunk.AllocatedSections==0 && chunk.UsedHeight==0,"release final section");
        foreach (int fps in new[]{10,30,60,144})
        {
            var sim=new VoxelWorld(9).Simulation;
            for (int i=0;i<fps*3;i++) sim.Advance(1d/fps,Vector3.Zero,true,(_,_,_)=>false);
            check(sim.State.Ticks==60,"fixed simulation rate at "+fps);
        }

        var demo=WorkshopIsland.Create();
        void Tick(VoxelWorld level,int frames)
        {
            for(int i=0;i<frames;i++) level.Simulation.Advance(.05,new(-1,40,0),true,(_,_,_)=>false);
        }
        check(demo.GetBlock(5,37,2)==Lit,"switch powered lamp");
        check(demo.GetBlock(1,36,-4)==Flow,"spring irrigates");
        var stock=demo.OpenCrate(new(1,37,4));
        Tick(demo,100);
        check(stock.Sum(i=>i.Block==Bread?i.Count:0)==1 && stock.Sum(i=>i.Block==Fruit?i.Count:0)==32,"mill consumes both harvested fruit");
        check(demo.GetBlock(0,37,5)==Sprout && demo.GetBlock(-1,37,4)==Sprout,"reaper replants");
        var jammed=WorkshopIsland.Create();
        var full=jammed.OpenCrate(new(1,37,4));
        Array.Fill(full,new ItemStack(Stone,64));
        Tick(jammed,100);
        check(jammed.GetBlock(0,37,5)==Fruit && full.All(s=>s.Count==64 && s.Block==Stone),"no harvest into full crate");
        var mine=new VoxelWorld(1);
        mine.SetBlock(0,100,0,Solar);
        mine.SetBlock(1,100,0,Drill);
        mine.SetBlock(2,100,0,Crate);
        mine.SetBlock(1,97,0,Copper);
        mine.SetBlock(1,96,0,Boards);
        var bin=mine.OpenCrate(new(2,100,0));
        check(mine.Simulation.Probe(new(1,100,0))==(Copper,3),"probe depth");
        mine.SetBlock(0,112,0,Stone);
        Tick(mine,100);
        check(mine.GetBlock(1,97,0)==Copper,"covered solar stops");
        mine.SetBlock(0,112,0,Air);
        Array.Fill(bin,new ItemStack(Stone,64));
        Tick(mine,100);
        check(mine.GetBlock(1,97,0)==Copper,"full drill buffer");
        Array.Clear(bin);
        Tick(mine,200);
        check(bin[0]==new ItemStack(Copper,1) && mine.GetBlock(1,97,0)==Air &&
            mine.GetBlock(1,96,0)==Boards,"extract once and protect structure");
        mine.SetBlock(3,100,0,Collector);
        mine.SetBlock(4,100,0,Active);
        mine.Drops.Add(new(new(Clay,3),3,101,0,0,0,0,1));
        Tick(mine,100);
        check(mine.Drops.Count==1,"collector respects cooldown");
        mine.Drops[0]=mine.Drops[0] with {Cooldown=0};
        Tick(mine,100);
        check(mine.Drops.Count==0 && bin[1]==new ItemStack(Clay,3),"collector stores drop once");
        var rev=mine.Revision;
        var area=mine.CaptureArea(new(0,0),1);
        var task=Task.Run(()=>{area.Warm(new(0,0),1);return ChunkMesher.Build(area,new(0,0));});
        mine.SetBlock(1,96,0,Stone);
        check(task.GetAwaiter().GetResult().TriangleCount>0 && area.GetBlock(1,96,0)==Boards &&
            !mine.AdoptArea(area,rev),"stale mesh cannot overwrite edits");
        var fresh=mine.CaptureArea(new(0,0),1);
        fresh.Warm(new(0,0),1);
        check(mine.AdoptArea(fresh,mine.Revision) && mine.GetBlock(1,96,0)==Stone,"accept current mesh");
        var bench=new VoxelWorld(3);
        bench.SetBlock(0,100,0,Pulse);
        bench.SetBlock(1,100,0,Lamp);
        bench.SetBlock(4,100,0,RainGauge);
        bench.SetBlock(5,100,0,Lamp);
        Tick(bench,4);
        check(bench.GetBlock(1,100,0)==Lit && bench.GetBlock(5,100,0)==Lit,"pulse and rain on");
        Tick(bench,96);
        check(bench.GetBlock(1,100,0)==Lamp,"pulse off");
        Tick(bench,1100);
        check(bench.GetBlock(1,100,0)==Lit && bench.GetBlock(5,100,0)==Lamp,"rain ends");
        bench.SetBlock(0,100,0,Air);
        check(!bench.HasEdit(0,100,0),"restored cell releases save quota");
        bench.SetBlock(1,120,0,Stone);
        var route=bench.Simulation.Detour(new(.5f,120.5f,.5f),new(2.5f,120.5f,.5f));
        check(route.X==.5f && (route.Y!=120.5f || route.Z!=.5f),"pet detour around stone");
        var site=TerrainGenerator.Survey(bench,-120,18);
        check(site.Height>0 && site.Name.Length>0,"survey negative coordinates");
        demo.Simulation.Toggle(new(-2,37,2));
        Tick(demo,100);
        check(demo.GetBlock(5,37,2)==Lamp && stock.Sum(i=>i.Block==Bread?i.Count:0)==1,"switch disables mill");
        Tick(demo,400);
        check(demo.GetBlock(0,37,-5)==Fruit,"irrigated crop");
        demo.SetBlock(-3,36,-4,Air);
        Tick(demo,4);
        check(demo.GetBlock(1,36,-4)==Air,"flow drains");
        try {WorldSaveStore.Save(demo); throw new Exception("practice saved");}
        catch(InvalidOperationException){check(true,"practice save protection");}
        check(demo.Simulation.State.Pets.Count==1,"flying companion");
        var world=new VoxelWorld(Random.Shared.NextInt64());
        world.SetBlock(0,90,0,Stone);
        world.SetBlock(0,98,0,Gravel);
        Tick(world,40);
        check(world.GetBlock(0,91,0)==Gravel && world.GetBlock(0,98,0)==Air,"gravity");
        var survival=world.Simulation;
        survival.State.Survival=true;
        survival.Landing(new(0,98,0),false,false,false);
        survival.Landing(new(0,90,0),false,true,false);
        check(survival.State.Health==15,"fall damage");
        world.SetBlock(0,94,0,Water);
        for (int i=0;i<320;i++) survival.Advance(.05,new(0,94,0),false,(_,_,_)=>false);
        check(survival.State.AirSeconds==0 && survival.State.Health<15,"submerged");
        for (int i=0;i<200;i++) survival.Advance(.05,new(0,94,0),false,(_,_,_)=>false);
        check(survival.RespawnPending && survival.Respawn().Y>94,"safe respawn");
        world.Inventory.TryAdd(Bread);
        survival.State.Food=7;
        check(survival.Eat()=="FOOD 16/20" && world.Inventory.GetCount(Bread)==0,"eating consumes one");

        world.Warm(new(-2,1),2);
        check(world.LoadedChunkCount>=25,"parallel generation");
        var mesh=ChunkMesher.Build(world,new(-2,1));
        var again=ChunkMesher.Build(world,new(-2,1));
        check(mesh.Indices.SequenceEqual(again.Indices) && mesh.Vertices.SequenceEqual(again.Vertices),"deterministic mesh");
        check(mesh.Indices.All(k=>k<mesh.Vertices.Length),"all indices in bounds");
        check(!ChunkVisibility.Visible(new(5,5),16,Matrix4x4.Identity) &&
            ChunkVisibility.Visible(new(0,0),16,Matrix4x4.Identity),"clip rejection");
        var save=WorldSaveStore.GetSavePath(world.Seed);
        try
        {
            var before=Recipe.Book.Count;
            try { Content.Install("""{"Id":"reject","Colors":{},"Blocks":[{"Id":"x","Name":"Tile","Rgb":255}],"Recipes":[{"Name":"Bad","Output":"air","Quantity":1,"Costs":{"Stone":1}}]}"""); }
            catch(InvalidDataException){}
            check(Materials.Resolve("reject:x")==null && Recipe.Book.Count==before,"invalid pack rollback");
            Content.Install(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"valley.json")));
            check(Recipe.Book.Count==before+24,"valley loaded");
            var tile=Materials.Resolve("valley:reed")!.Value;
            world.SetBlock(-20,383,21,tile);
            world.Inventory.TryAdd(tile,5);
            survival.State.Pets.Add(new(1,2,70,4,true));
            survival.State.Survival=false;
            survival.State.Creative=true;
            world.Inventory.ChooseCreative(Lamp);
            WorldSaveStore.Save(world);
            Materials.Restore([]);
            var back=WorldSaveStore.LoadOrCreate(world.Seed);
            check(back.Simulation.State.Creative && back.Pack.GetCount(tile)==5 && back.Pack.GetCount(Lamp)==0,
                "save keeps separate creative inventory");
            back.Simulation.State.Creative=false;
            check(back.GetBlock(-20,383,21)==tile && back.Inventory.GetCount(tile)==5 &&
                BlockCatalog.Get(tile).Name=="Reed Tile","uninstalled pack fallback");
            check(back.Simulation.State.Pets.Count==1 && back.Simulation.State.Food==16 &&
                back.Simulation.State.Ticks==survival.State.Ticks,"simulation persistence");
            back.SetBlock(512,382,-513,Basalt);
            var archive=save+".obr";
            WorldSaveStore.ExportArchive(back,archive);
            var recovered=WorldSaveStore.ReadArchive(archive);
            check(recovered.BlockChanges.SequenceEqual(back.BlockChanges) &&
                recovered.Inventory.GetCount(tile)==5 && recovered.Simulation.State.Pets.Count==1,"region archive round trip");
            try { WorldSaveStore.ImportNew(recovered); throw new Exception("overwrote existing save"); }
            catch(IOException) { check(true,"archive will not replace existing seed"); }
            File.Delete(save);
            WorldSaveStore.ImportNew(recovered);
            check(WorldSaveStore.LoadOrCreate(world.Seed).GetBlock(512,382,-513)==Basalt,"restore into new save");
            var damaged=File.ReadAllBytes(archive);
            damaged[^4]^=1;
            File.WriteAllBytes(archive,damaged);
            try { WorldSaveStore.ReadArchive(archive); throw new Exception("corrupt archive"); }
            catch(InvalidDataException) {check(true,"checksum detects damage");}
            var malformed=JsonNode.Parse(File.ReadAllText(save))!;
            malformed["Simulation"]!["Health"]=200;
            File.WriteAllText(save,malformed.ToJsonString());
            try {WorldSaveStore.LoadOrCreate(world.Seed); throw new Exception("bad HP");}
            catch(InvalidDataException){check(true,"invalid HP rejected");}
            var legacy=new VoxelWorld(world.Seed,3);
            legacy.Inventory.TryAdd(Boards,17);
            WorldSaveStore.Save(legacy);
            var v9=JsonNode.Parse(File.ReadAllText(save))!;
            v9["FormatVersion"]=9;
            v9.AsObject().Remove("Materials");
            v9.AsObject().Remove("Simulation");
            File.WriteAllText(save,v9.ToJsonString());
            var migrated=WorldSaveStore.LoadOrCreate(world.Seed);
            WorldSaveStore.Save(migrated);
            check(migrated.Inventory.GetCount(Boards)==17 && migrated.GenerationVersion==3 &&
                File.ReadAllText(save+".v9.bak")==v9.ToJsonString(),"v9 archive");
        }
        finally {foreach(var suffix in new[]{"",".tmp",".bak",".v9.bak",".obr"}) File.Delete(save+suffix);}
    }
}
