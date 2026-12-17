using System.Numerics;
using System.Text.Json;
using OpenBlock.Mods;
using OpenBlock.World;
using static OpenBlock.World.BlockType;

// Keep the real file-based plugin loader. Windows releases all mapped DLLs
// once the worker exits, even when a test retains references to a plugin.
try
{
    if (args is ["--worker", var folder])
    {
        RunTests(new DirectoryInfo(folder));
        return 0;
    }

    var temp = Directory.CreateTempSubdirectory("openblock-mods-");
    int result = 1;
    try
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            ArgumentList = { typeof(HealthySibling).Assembly.Location, "--worker", temp.FullName }
        };
        using var worker = System.Diagnostics.Process.Start(start)
            ?? throw new InvalidOperationException("Cannot start integration worker.");
        worker.WaitForExit();
        result = worker.ExitCode;
    }
    finally
    {
        temp.Delete(recursive: true);
    }
    return result;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Integration failed on {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
    Console.Error.WriteLine(ex);
    return 1;
}

static void RunTests(DirectoryInfo sandbox)
{
    int checks = 0;
    void Check(bool ok,string message)
    {
        if (!ok) throw new Exception(message);
        checks++;
    }


    var world = new VoxelWorld(Random.Shared.NextInt64());
    var file = WorldSaveStore.GetSavePath(world.Seed);
    var examples = Path.Combine(AppContext.BaseDirectory,"Examples");
    string Pack(string folder,string id,string name,bool enabled=true,int api=3)
    {
        string dir=Directory.CreateDirectory(Path.Combine(sandbox.FullName,folder)).FullName;
        File.Copy(Path.Combine(examples,name+".dll"),Path.Combine(dir,name+".dll"));
        File.WriteAllText(Path.Combine(dir,"mod.json"),JsonSerializer.Serialize(new {id,enabled,assembly=name+".dll",apiVersion=api}));
        return dir;
    }
    ModServices Services(VoxelWorld w) => new(w,_=>{},()=>new(42,48,30,0,0,false),
        ()=>new(new(7,22,-8),new(7,23,-8),ModBlock.Grass),(_,_,_)=>false,_=>{},()=>{},()=>{});
    try
    {
        using (var instruments=new ModLoader())
        {
            var shaft=new VoxelWorld(9701);
            instruments.LoadAll(sandbox.FullName,Services(shaft));
            shaft.SetBlock(42,47,30,BlockType.Copper);
            Check(instruments.Execute("vein copper").Contains("47") && shaft.Pin==new BlockPosition(42,47,30),"ore waypoint");
            shaft.Pin=null;
            shaft.SetBlock(42,47,30,BlockType.Air);
            Check(instruments.Execute("probe").Length>0,"probe target");
        }
        string hello = Pack("A","hello-mod","HelloMod");
        Pack("B","trail-guild","TrailGuild");
        Pack("C","future","TrailGuild",api:100);
        Pack("D","disabled","HelloMod",false);
        Pack("E","HELLO-MOD","HelloMod");
        File.WriteAllText(Path.Combine(sandbox.FullName,"broken.dll"),"not a .NET library");
        using (var loader = new ModLoader())
        {
            world.BlockChanged += (p,a,b) => loader.BlockChanged(new(p.X,p.Y,p.Z,(ModBlock)a,(ModBlock)b));
            loader.LoadAll(sandbox.FullName,Services(world));
            Check(loader.ActiveCount==2 && Recipe.Book.Count==11,"discover two real DLLs and three recipes");
            var survey=loader.Execute("survey");
            Check(survey.Contains("BASE Y") && loader.Execute("grid").Contains("PULSE"),"field instruments");
            int countBefore=world.LoadedChunkCount;
            Check(loader.Execute("locate "+survey.Split(' ')[0].ToLowerInvariant()).StartsWith("PIN ") &&
                world.Pin!=null && world.LoadedChunkCount==countBefore,"locate without loading chunks");
            world.Pin=null;
            Check(loader.Execute("/MoDs").Contains("trail-guild"),"mixed case");
            Check(loader.Execute("missing").StartsWith("UNKNOWN"),"unknown command");
            Check(loader.Execute("mode creative").Contains("CREATIVE") && loader.Execute("pick chalk")=="SELECTED chalk" &&
                world.Inventory.SelectedBlock==Chalk && world.Pack.GetCount(Chalk)==0,"creative palette separate from normal pack");
            Check(loader.Execute("mode survival").Contains("SURVIVAL") && world.Simulation.State.Survival &&
                !world.Simulation.State.Creative && world.Inventory.GetCount(Chalk)==0,"survival restores pack");
            Check(loader.Execute("mode free").Contains("FREE") && !world.Simulation.State.Survival,"free mode");
            var original=Enumerable.Range(0,64).Select(y=>world.GetBlock(0,y,0)).ToArray();
            Check(loader.InvokeKey("F6") && loader.InvokeKey("F6"),"lantern key");
            Check(original.SequenceEqual(Enumerable.Range(0,64).Select(y=>world.GetBlock(0,y,0))),"second F6 restores terrain");
            Check(loader.Execute("events").EndsWith(" 2"),"deferred block events");
            loader.InvokeKey("F6");
            int lamp = int.Parse(world.ModData["hello-mod"]["originLamp"]);
            world.SetBlock(0,lamp,0,Air);
            world.SetBlock(0,lamp,0,Lantern);
            loader.Flush();
            loader.InvokeKey("F6");
            Check(world.GetBlock(0,lamp,0)==Lantern && !world.ModData["hello-mod"].ContainsKey("originLamp"),
                "do not remove replacement lamp");
            Check(loader.Execute("mark camp").Contains("SAVED") && loader.Execute("route camp").Contains("ROUTE") &&
                world.Pin == new BlockPosition(7,22,-8),"target waypoint");
            world.Drops.Add(new(new(Log,4),-1.2f,35.5f,3.4f,0,0,0,0));
            world.Drops.Add(new(new(Stone,16),42.2f,41.2f,30.8f,0,0,0,0));
            Check(loader.Execute("lost").Contains("Stone X16") && world.Pin==new BlockPosition(42,41,30),"find nearest drop");
            Check(loader.Execute("lost log").Contains("Log X4") && world.Pin==new BlockPosition(-2,35,3),"negative drop coordinates");
            Check(loader.Execute("lost sand").Contains("UNCHANGED") && world.Pin==new BlockPosition(-2,35,3),"missing drop keeps pin");
            world.Drops.Clear();
            Check(loader.Execute("turnin").Contains("GIVE"),"cannot pay without logs");
            world.Inventory.TryAdd(Log,3);
            var trail = world.ModData["trail-guild"];
            var padding=Enumerable.Range(0,256-trail.Count).Select(i=>"padding"+i).ToArray();
            foreach (var name in padding) trail.Add(name,"0");
            Check(loader.Execute("turnin").Contains("RECORD FULL") && world.Inventory.GetCount(Log)==3 &&
                world.Inventory.GetCount(Lumen)==0,"cannot duplicate rewards on record overflow");
            foreach (var name in padding) trail.Remove(name);
            Check(loader.Execute("turnin").Contains("DELIVERED") && world.Inventory.GetCount(Lumen)==1 &&
                world.Inventory.GetCount(Log)==0,"reward issued once");
            Check(loader.Execute("turnin").Contains("ALREADY"),"cannot claim twice");
            world.Inventory.TryAdd(Boards,2);
            world.Inventory.TryAdd(Slate,2);
            var grid = new WorkshopGrid();
            var shaped = Recipe.Book.Single(r=>r.SourceRecipeId=="waylight");
            Check(grid.Fill(shaped) && grid.Matches(shaped) && grid.Used==5,"shaped preview");
            grid.Set(0,Boards);
            Check(!grid.Matches(shaped),"no extra cells");
            grid.Set(0,Air);
            grid.Set(1,Slate);
            grid.Set(3,Boards);
            Check(!grid.Matches(shaped),"permuted shape");
            grid.Clear();
            grid.Set(8,Log);
            Check(grid.Matches(Recipe.Book[0]),"shapeless translation");
            int made=world.Inventory.Craft(Recipe.Book.ToList().IndexOf(shaped),false);
            loader.Crafted(shaped,made);
            Check(made==2 && world.Inventory.GetCount(Lantern)==2 && loader.Execute("made").Contains(" 2 "),"craft callback");
            var four=Recipe.Book.Single(r=>r.SourceRecipeId=="quay");
            foreach(var cost in four.Costs) world.Inventory.TryAdd(cost.Block,cost.Quantity*2);
            Check(world.Inventory.Craft(Recipe.Book.ToList().IndexOf(four),true)==12,"four inputs and batch craft");
            Check(loader.InvokeKey("F7") && loader.InvokeKey("F7"),"toggle setting");
            WorldSaveStore.Save(world);
        }
        Check(Recipe.Book.Count==8 && File.Exists(Path.Combine(hello,"config.json")),"cleanup and config");
        var loaded=WorldSaveStore.LoadOrCreate(world.Seed);
        using (var off = new ModLoader())
        {
            off.LoadAll(sandbox.FullName,Services(loaded),false);
            Check(off.ActiveCount==0 && !off.InvokeKey("F6"),"no-mods");
            WorldSaveStore.Save(loaded);
        }
        loaded=WorldSaveStore.LoadOrCreate(world.Seed);
        using (var again=new ModLoader())
        {
            again.LoadAll(sandbox.FullName,Services(loaded));
            Check(again.Execute("marks")=="camp" && again.Execute("turnin").StartsWith("ALREADY"),"retain data without mods");
            loaded.Clock.Advance(900);
            again.Flush();
            Check(again.Execute("job").Contains("Stone") && again.Active.Any(h=>h.Objective!=null),"daily change");
            loaded.Inventory.TryAdd(Stone,13);
            int free=loaded.Inventory.Snapshot().Count(s=>s.IsEmpty);
            loaded.Inventory.TryAdd(Dirt,free*64);
            int priorLamps=loaded.Inventory.GetCount(Lantern);
            loaded.Inventory.TryAdd(Lantern,64-priorLamps);
            Check(again.Execute("turnin").Contains("SPACE") && loaded.Inventory.GetCount(Stone)==13 &&
                  !again.Execute("job").Contains("DONE"),"full inventory leaves order open and input intact");
            loaded.Inventory.Equip(Dirt);
            loaded.Inventory.TryConsumeSelected(64);
            Check(again.Execute("turnin").Contains("DELIVERED") && loaded.Inventory.GetCount(Stone)==1 &&
                  loaded.Inventory.GetCount(Lantern)==67,"retry after freeing space");
            Check(again.Execute("forget camp").StartsWith("REMOVED") && again.Execute("route camp").StartsWith("UNKNOWN"),"delete mark");
        }
        // Load the integration assembly as a third-party plugin with failures in different phases.
        string bad = Directory.CreateDirectory(Path.Combine(sandbox.FullName,"faults")).FullName;
        File.Copy(typeof(HealthySibling).Assembly.Location,Path.Combine(bad,"fault.dll"));
        using (var faults=new ModLoader())
        {
            loaded.BlockChanged += (p,a,b) => faults.BlockChanged(new(p.X,p.Y,p.Z,(ModBlock)a,(ModBlock)b));
            faults.LoadAll(bad,Services(loaded));
            Check(faults.ActiveCount==3 && !faults.InvokeKey("F12") && faults.Execute("failed").StartsWith("UNKNOWN"),"failed startup rollback");
            Check(faults.Execute("fail").Contains("FAILED") && faults.Execute("alive")=="alive" && Recipe.Book.Count==9,"sibling isolation");
            loaded.SetBlock(0,60,0,Stone);
            Check(loaded.GetBlock(0,60,0)==Stone && faults.ActiveCount==2,"deferred edits");
            faults.Flush();
            Check(faults.ActiveCount==1 && faults.Execute("alive")=="alive","stop feedback loop");
        }
        Check(Recipe.Book.Count==8,"no leaked recipes");
        string root=Directory.CreateDirectory(Path.Combine(sandbox.FullName,"legacy")).FullName;
        File.Copy(Path.Combine(examples,"HelloMod.dll"),Path.Combine(root,"HelloMod.dll"));
        string manifest=Path.Combine(root,"mod.json");
        File.WriteAllText(manifest,"{\"id\":\"old\",\"enabled\":false,\"assembly\":\"HelloMod.dll\"}");
        using (var old = new ModLoader())
        {
            old.LoadAll(root,Services(loaded));
            Check(old.ActiveCount==0,"disabled root manifest");
        }
        File.Delete(manifest);
        using (var old = new ModLoader())
        {
            old.LoadAll(root,Services(loaded));
            Check(old.ActiveCount==1,"flat DLL layout");
        }
        string nested=Pack("legacy/HelloMod","new-hello","HelloMod",false);
        using (var upgraded=new ModLoader())
        {
            upgraded.LoadAll(root,Services(loaded));
            Check(upgraded.ActiveCount==0 && Recipe.Book.Count==8,"nested disabled mod suppresses legacy copy");
        }
        File.WriteAllText(Path.Combine(nested,"mod.json"),"{\"id\":\"new-hello\",\"assembly\":\"HelloMod.dll\"}");
        using (var upgraded=new ModLoader())
        {
            upgraded.LoadAll(root,Services(loaded));
            Check(upgraded.ActiveCount==1 && Recipe.Book.Count==9 && upgraded.Execute("mods").Contains("new-hello"),
                "single installation takes precedence over root DLL");
        }
        string notes=Pack("FieldNotes","field-notes","FieldNotes");
        using (var first=new ModLoader())
        {
            first.LoadAll(notes,Services(loaded));
            var ink=Materials.Resolve("field-notes:ink");
            Check(ink.HasValue && Recipe.Book.Last().Output==ink && BlockCatalog.Get(ink.Value).Name=="Ink Tile","API 4 runtime block");
            Check(first.InvokeKey("F9") && first.Execute("note find sand")=="SAVED / find sand","template hotkey and command");
        }
        using (var second=new ModLoader())
        {
            second.LoadAll(notes,Services(loaded));
            Check(Materials.Snapshot().Count(m=>m.Key=="field-notes:ink")==1,"stable custom ID");
            Check(second.Execute("note")=="find sand" && second.Execute("note clear")=="NOTE CLEARED" &&
                second.Execute("note").StartsWith("NO NOTE"),"template reload and clear");
        }
        Console.WriteLine($"Mod integration checks passed: {checks}");
    }
    finally
    {

        foreach (string suffix in new[]{"",".tmp",".bak"}) File.Delete(file+suffix);
    }
}
