using System.Numerics;
using System.Text.Json;
using OpenBlock.World;
using static OpenBlock.World.BlockType;

int checks = 0;
void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
}
void Reject(Action action, string name)
{
    try { action(); }
    catch (InvalidDataException) { checks++; return; }
    throw new Exception("Accepted invalid " + name);
}

var bag = new PlayerInventory();
Require(bag.Snapshot().Length == 36 && bag.Snapshot().All(s => s == default), "empty start");
Require(!bag.SelectSlot(9) && !bag.SelectSlot(-1) && !bag.TryConsumeSelected(), "empty selection");
Require(!bag.TryAdd(Air) && !bag.TryAdd(Bedrock) && !bag.TryAdd(Grass,-1), "invalid item");
Require(bag.TryAdd(Stone, 130) && bag[0].Count == 64 && bag[2].Count == 2, "stack overflow");
Require(bag.QuickMove(2) && bag[9] == new ItemStack(Stone,2) && bag[2].IsEmpty, "quick move");
Require(bag.TryAdd(Stone, 3) && bag[9].Count == 5 && bag[2].IsEmpty, "merge before empty");
Require(bag.Take(9,true) && bag.Carried.Count == 3 && bag[9].Count == 2, "odd split");
Require(bag.DropInto(3,true) && bag[3].Count == 1 && bag.Carried.Count == 2, "place one");
var during = bag.Snapshot();
Require(during[9].Count == 4 && bag.Carried.Count == 2 && bag[9].Count == 2, "save keeps cursor");
bag.ReturnCarried();
Require(bag.Snapshot().SequenceEqual(during), "return on close");
Span<int> preview = stackalloc int[36];
Require(bag.Take(0,false) && bag.PlanDistribution([2,4,4,-1,6,90],false,preview)==63 &&
    preview[2]==21 && preview[4]==21 && preview[6]==21 && bag.Carried.Count==64, "non-destructive preview");
Require(bag.Distribute([2,4,4,-1,6,90],false) == 63 && bag.Carried.Count == 1 &&
    bag[2].Count == 21 && bag[4].Count == 21 && bag[6].Count == 21, "divide");
bag.ReturnCarried();
Require(bag.Take(2,false) && bag.Distribute([2,3,4],true)==3 && bag[3].Count == 2, "single drag");
Require(bag.Gather() && bag.Carried.Count == 64, "gather");
bag.ReturnCarried();
bag.StowHotbar();
Require(bag.Snapshot().Take(9).All(s=>s.IsEmpty) && bag.GetCount(Stone)==133, "stow");
bag.SortBackpack();
Require(bag[9].Count==64 && bag[10].Count==64 && bag[11].Count==5, "compact");
Require(bag.SwapWithHotbar(11,8) && bag.SelectSlot(8) && bag.TryConsumeSelected(5) &&
    bag.SelectedBlock == Air && bag[8]==default, "consume final item");
Require(!bag.Equip(Grass) && bag.Equip(Stone) && bag.SelectedSlot == 8, "pick block from backpack");

var full = new PlayerInventory();
Require(full.TryAdd(Dirt,35*64) && full.TryAdd(Log,64), "fill all slots");
var before = full.Snapshot();
Require(!full.CanAdd(Stone) && !full.TryAdd(Dirt) && full.Craft(0,true)==0 &&
    full.Snapshot().SequenceEqual(before), "no losses on overflow");
Require(full.Take(0,true) && !full.DropInto(35,false) && full.Snapshot().SequenceEqual(before),
    "no stranded stack after split");
full.ReturnCarried();
Require(full.Take(0,false) && full.DropInto(35,false) && full.Carried.Block==Log, "swap");
full.ReturnCarried();
Require(full[0].Block==Log && full[35].Block==Dirt, "swap return");
Require(full.TryConsumeSelected(62) && full.Preview(Recipe.Book[0])==new CraftPreview(true,false,2)
    && full.Craft(0,false)==0 && full.Craft(0,true)==6 && full[0].Block==Boards, "free slot during crafting");
var partial = new PlayerInventory();
partial.TryAdd(Stone, 64);
partial.TryAdd(Dirt, 8 * 64);
partial.TryAdd(Stone, 62);
partial.TryAdd(Grass, 26 * 64);
Require(partial.QuickMove(0) && partial[0].Count==62 && partial[9].Count==64, "partial transfer");
Require(partial.Equip(Grass) && partial[0].Block==Grass && partial.GetCount(Stone)==126, "pick into full bar");

var crafting = new PlayerInventory();
crafting.TryAdd(Stone,8);
crafting.TryAdd(Dirt,3);
crafting.TryAdd(Water,1);
crafting.Take(0,true);
crafting.DropInto(35,false);
crafting.QuickMove(1);
Require(crafting.Craft(1,false)==2 && crafting.Craft(4,false)==1 && crafting.Craft(5,false)==4 &&
    crafting.GetCount(Lantern)==4 && crafting.GetCount(Slate)==1 && crafting.GetCount(Stone)==0,
    "craft across both sections");
Require(crafting.TryAdd(Log,65) && crafting.Craft(0,true)==195 && crafting.GetCount(Boards)==195, "multi-stack batch");

var packed = new PlayerInventory();
packed.TryAdd(Log,128);
packed.TryAdd(Dirt,34*64);
packed.TryConsumeSelected(63);
Require(packed.Exchange([new(Log,3)],[new(Lumen,1)]) && packed.GetCount(Log)==62 &&
    packed.GetCount(Lumen)==1,"full pack uses the smallest input stack to make room for a reward");
var afterReward=packed.Snapshot();
Require(!packed.Exchange([new(Log,10), new(Sand,3)],[new(Slate,1)]) &&
    afterReward.SequenceEqual(packed.Snapshot()),"failed second cost rolls back the first");

var invalid = new ItemStack[36];
invalid[0]=new(Stone,65);
Reject(()=>PlayerInventory.Restore(0,invalid),"large count");
invalid[0]=new(Air,3);
Reject(()=>PlayerInventory.Restore(0,invalid),"air");
Reject(()=>PlayerInventory.Restore(9,new ItemStack[36]),"selection");
Reject(()=>PlayerInventory.Migrate(5,0,new int[12]),"legacy inventory");

// Exercise actual JSON and backup files in this test executable's own directory.
for (int version=1; version<=5; version++)
{
    long seed = Random.Shared.NextInt64();
    string file = WorldSaveStore.GetSavePath(seed);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    int n = version switch { 3=>8, 4=>12, 5=>14, _=>0 };
    var legacy = new { FormatVersion=version, Seed=seed, GeneratorVersion=2, SelectedSlot=Math.Max(n-1,0),
        InventoryCounts=Enumerable.Range(1,n).ToArray(), Days=1.75,
        Changes=new[]{ new BlockChange(3,55,2,Lantern) } };
    string json = JsonSerializer.Serialize(legacy);
    try
    {
        File.WriteAllText(file,json);
        var world=WorldSaveStore.LoadOrCreate(seed);
        var inv=world.Inventory;
        Require(inv.Snapshot().Take(9).All(s=>s.IsEmpty) && inv.Snapshot().Sum(s=>s.Count)==n*(n+1)/2,
            "migrated totals");
        Require(inv.GetCount(Stone)==(n>=3?3:0) && inv.GetCount(Lantern)==(n==14?14:0), "legacy mapping");
        if (n>0) inv.Take(11,true);
        inv.SelectSlot(7);
        WorldSaveStore.Save(world);
        WorldSaveStore.Save(world);
        var restored=WorldSaveStore.LoadOrCreate(seed);
        Require(restored.Inventory.Snapshot().SequenceEqual(inv.Snapshot()) &&
            restored.Inventory.SelectedSlot==7 && restored.GetBlock(3,55,2)==Lantern, "v6 round trip");
        Require(File.ReadAllText(file+$".v{version}.bak")==json, "retained old version");
    }
    finally
    {
        foreach(string suffix in new[]{"", ".bak", ".tmp", $".v{version}.bak"}) File.Delete(file+suffix);
    }
}

var prior = new VoxelWorld(Random.Shared.NextInt64());
prior.Inventory.TryAdd(Stone,72);
prior.Inventory.SwapWithHotbar(0,8);
prior.Inventory.SelectSlot(8);
var priorFile = WorldSaveStore.GetSavePath(prior.Seed);
string v6 = JsonSerializer.Serialize(new { FormatVersion=6, Seed=prior.Seed, GeneratorVersion=3,
    SelectedSlot=8, Slots=prior.Inventory.Snapshot(), Changes=Array.Empty<BlockChange>() });
try
{
    File.WriteAllText(priorFile,v6);
    var migrated=WorldSaveStore.LoadOrCreate(prior.Seed);
    Require(migrated.Inventory.SelectedSlot==8 && migrated.Inventory.Snapshot().SequenceEqual(prior.Inventory.Snapshot()),"v6 layout");
    WorldSaveStore.Save(migrated);
    Require(File.ReadAllText(priorFile+".v6.bak")==v6,"v6 backup");
}
finally
{
    File.Delete(priorFile);
    File.Delete(priorFile+".v6.bak");
    File.Delete(priorFile+".bak");
}

var depot = new VoxelWorld(Random.Shared.NextInt64());
var stock = depot.Inventory;
stock.TryAdd(Log,2);
stock.TryAdd(Stone,2);
Require(stock.Craft(0,true)==6 && stock.Craft(1,false)==2 && stock.Craft(6,false)==1,"crate recipe");
BlockPosition site=new(-1,56,16);
Require(depot.SetBlock(site.X,site.Y,site.Z,Crate) && stock.Equip(Crate) && stock.TryConsumeSelected(),"crate placed");
var box=depot.OpenCrate(site);
stock.TryAdd(Stone,100);
stock.Equip(Stone);
Require(stock.Transfer(box,stock.SelectedSlot,true,true)==1,"store one");
Require(stock.TransferMany(box,true,true)==99 && stock.GetCount(Slate)==1,"matching");
Require(!depot.SetBlock(-1,56,16,Air),"nonempty protection");
depot.UnloadChunksOutside(new(100,100),1);
Require(depot.OpenCrate(site)[0].Count==64,"chunk reload");
string storeFile=WorldSaveStore.Save(depot);
try
{
    var loaded=WorldSaveStore.LoadOrCreate(depot.Seed);
    var stored=loaded.OpenCrate(site);
    Require(stored.SequenceEqual(box),"crate save");
    Require(loaded.Inventory.TransferMany(stored,false,false)==100 && loaded.SetBlock(-1,56,16,Air),"take all");
    var v7=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(storeFile))!;
    v7["FormatVersion"]=7;
    foreach(var key in new[]{"Plants","ModData","Drops"}) v7.AsObject().Remove(key);
    File.WriteAllText(storeFile,v7.ToJsonString());
    var restored7=WorldSaveStore.LoadOrCreate(depot.Seed);
    WorldSaveStore.Save(restored7);
    Require(File.ReadAllText(storeFile+".v7.bak")==v7.ToJsonString() &&
        WorldSaveStore.LoadOrCreate(depot.Seed).OpenCrate(site).SequenceEqual(box),"v7 preserves stored items");
}
finally { foreach (string suffix in new[]{"",".bak",".tmp",".v7.bak"}) File.Delete(storeFile+suffix); }
var blueprint=new BlockPosition[15];
foreach (var (mode,len) in new[]{(BuildMode.Path,5),(BuildMode.Floor,9),(BuildMode.Wall,15),(BuildMode.Frame,11)})
foreach(var (x,z) in new[]{(1,0),(-1,0),(0,1),(0,-1)})
{
    int size=Building.Layout(mode,new(0,55,0),x,z,blueprint);
    Require(size==len && blueprint.Take(len).Distinct().Count()==len,"shape");
}
int wall=Building.Layout(BuildMode.Wall,new(0,55,0),1,0,blueprint);
stock.TryAdd(Stone,10);
stock.Equip(Stone);
Require(!Building.Place(depot,blueprint) && stock.GetCount(Stone)==10,"not enough");
stock.TryAdd(Stone,5);
depot.SetBlock(0,55,0,Log);
Require(!Building.Place(depot,blueprint) && stock.GetCount(Stone)==15,"occupied");
depot.SetBlock(0,55,0,Air);
Require(Building.Place(depot,blueprint) && stock.GetCount(Stone)==0 &&
    blueprint.All(p=>depot.GetBlock(p.X,p.Y,p.Z)==Stone),"wall placed");

var farm=new VoxelWorld(Random.Shared.NextInt64());
var root=new BlockPosition(15,50,-1);
farm.SetBlock(15,49,-1,Grass);
farm.SetBlock(15,50,-1,Nursery);
farm.SetBlock(16,50,-1,Crate);
farm.Plants[root]=farm.Plants[root] with {Automatic=true};
var treeChanges=new List<BlockPosition>();
farm.Clock.Advance(121);
farm.Grow(root,(_,_,_)=>true,treeChanges);
Require(!farm.Plants[root].Mature && treeChanges.Count==0,"player obstruction");
farm.Grow(root,(_,_,_)=>false,treeChanges);
Require(farm.Plants[root].Mature && treeChanges.Any(p=>p.X>=16),"grow across chunk");
string farmFile=WorldSaveStore.Save(farm);
try
{
    var orchard=WorldSaveStore.LoadOrCreate(farm.Seed);
    Require(orchard.Plants[root].Automatic && orchard.Plants[root].Mature,"reload nursery");
    var chest=orchard.OpenCrate(new(16,50,-1));
    Array.Fill(chest,new ItemStack(Stone,64));
    Require(orchard.Harvest(root,true,treeChanges)=="CRATE FULL" && orchard.GetBlock(15,51,-1)==Log,"full crate");
    orchard.SetBlock(14,50,-1,Crate);
    var spare=orchard.OpenCrate(new(14,50,-1));
    orchard.Harvest(root,true,treeChanges);
    Require(chest.All(s=>s==new ItemStack(Stone,64)), "do not modify full crate");
    Require(!orchard.Plants[root].Mature && spare.Where(s=>s.Block==Log).Sum(s=>s.Count)==5 &&
        spare.Where(s=>s.Block==Leaves).Sum(s=>s.Count)==2,"harvest into spare crate and replant");
}
finally {File.Delete(farmFile);}

var town=new VoxelWorld(123);
for(int x=-2;x<=2;x++)for(int z=0;z<5;z++)town.SetBlock(x,49,z,Grass);
var hut=new BlockPosition[128];
int length=Cabin.Layout(new(0,50,0),0,1,hut);
var layout=hut.AsSpan(0,length);
Require(!Cabin.Place(town,layout),"missing materials");
foreach(var c in Cabin.Costs)
{
    Console.WriteLine($"{c.Block} {c.Count}");
    town.Inventory.TryAdd(c.Block,c.Count);
}
Require(Cabin.Place(town,layout),"build cabin");
Require(Cabin.Undo(town,layout),"undo cabin");
Require(Cabin.Place(town,layout),"refund usable");
town.SetBlock(0,50,0,Air);
Require(!Cabin.Undo(town,layout),"no refund after damage");

var grid=new WorkshopGrid();
var offsetRecipe=new Recipe(Boards,1,new Ingredient(Log,1),new Ingredient(Stone,1))
    { Pattern=[Log,Stone,Air,Air,Air,Air,Air,Air,Air] };
Require(grid.Set(7,Log) && grid.Set(8,Stone) && grid.Matches(offsetRecipe),"shape translation");
grid.Clear();
grid.Set(2,Log);
grid.Set(3,Stone);
Require(!grid.Matches(offsetRecipe) && !grid.Set(3,Bedrock) && !grid.Set(9,Stone),"pattern cannot wrap rows");
Require(!grid.Fill(Recipe.Book[4]) && grid.Used==2,"reject oversized recipe without wiping plan");

var field=new VoxelWorld(Random.Shared.NextInt64());
for(int x=-4;x<=7;x++) for(int z=-1;z<=1;z++) field.SetBlock(x,49,z,Stone);
var eye=new Vector3(-.5f,51.62f,.5f);
field.Inventory.TryAdd(Log,64);
Require(field.Throw(0,false,eye,Vector3.UnitX) && field.Inventory.GetCount(Log)==63 &&
    field.Throw(0,true,eye,Vector3.UnitX) && field.Inventory.GetCount(Log)==0,"single and full stack drop");
Require(field.AdvanceDrops(eye,.1f)==0 && field.Drops.Count==2,"pickup delay");
for (int frame=0;frame<180;frame++) field.AdvanceDrops(eye,1/60f);
Require(field.Drops.Count==1 && field.Drops[0].Stack==new ItemStack(Log,64) &&
    field.Drops[0].Y is >50 and <50.2f && field.Drops[0].X>0,"collide, settle and merge");
field.Inventory.TryAdd(Stone,35*64);
field.Inventory.TryAdd(Log,60);
var near=field.Drops[0].Center+Vector3.UnitY*1.5f;
Require(field.AdvanceDrops(near,.1f)==4 && field.Drops[0].Stack.Count==60 &&
    field.AdvanceDrops(near,.1f)==0 && field.Inventory.GetCount(Log)==64,"partial pickup into full pack");
var fieldFile=WorldSaveStore.Save(field);
try
{
    var reloaded=WorldSaveStore.LoadOrCreate(field.Seed);
    Require(reloaded.Drops.SequenceEqual(field.Drops) && reloaded.Inventory.GetCount(Log)==64,"save ground stacks");
    var doc=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(fieldFile))!;
    doc["Drops"]![0]!["Stack"]!["Count"]=65;
    File.WriteAllText(fieldFile,doc.ToJsonString());
    Reject(()=>WorldSaveStore.LoadOrCreate(field.Seed),"invalid ground stack");
    doc["Drops"]=null;
    File.WriteAllText(fieldFile,doc.ToJsonString());
    Reject(()=>WorldSaveStore.LoadOrCreate(field.Seed),"missing v9 ground stacks");
    doc["FormatVersion"]=8;
    doc.AsObject().Remove("Drops");
    doc.AsObject().Remove("ModData");
    string old=doc.ToJsonString();
    File.WriteAllText(fieldFile,old);
    var priorWorld=WorldSaveStore.LoadOrCreate(field.Seed);
    WorldSaveStore.Save(priorWorld);
    Require(priorWorld.Drops.Count==0 && priorWorld.ModData.Count==0 &&
        File.ReadAllText(fieldFile+".v8.bak")==old,"upgrade v8 without changing old save");
    doc["Changes"]!.AsArray().Add(doc["Changes"]![0]!.DeepClone());
    File.WriteAllText(fieldFile,doc.ToJsonString());
    Reject(()=>WorldSaveStore.LoadOrCreate(field.Seed),"duplicate block edit");
}
finally { foreach(string suffix in new[]{"",".bak",".tmp",".v8.bak"}) File.Delete(fieldFile+suffix); }

field.Drops.Clear();
for(int y=50;y<54;y++) field.SetBlock(0,y,0,Water);
field.Drops.Add(new(new(Log,1),.5f,50.25f,.5f,0,0,0,0));
for(int i=0;i<240;i++) field.AdvanceDrops(eye+Vector3.UnitX*10,1/60f);
Require(field.Drops.Single().Y is >53.5f and <54.5f,"floating drop");
field.Drops.Clear();
field.Inventory.TryConsumeSelected(64);
field.SetBlock(1,50,0,Stone);
field.Drops.Add(new(new(Log,1),.83f,50.2f,.5f,0,0,0,0));
Require(field.AdvanceDrops(new(2.1f,51.6f,.5f),.01f)==0,"no pickups through walls");
field.SetBlock(1,50,0,Air);
Require(field.AdvanceDrops(new(2.1f,51.6f,.5f),.01f)==1 && field.Drops.Count==0,"unblocked pickup");
var occupied=new GroundItem(new(Log,1),.83f,50.2f,.5f,0,0,0,0);
field.Drops.AddRange(Enumerable.Repeat(occupied,VoxelWorld.MaxDrops));
int totalBefore=field.Inventory.GetCount(Log);
Require(!field.Throw(0,true,eye,Vector3.UnitX) && field.Inventory.GetCount(Log)==totalBefore,"drop limit keeps stack");

var rng=new Random(9701);
var mixed=new PlayerInventory();
BlockType[] types=[Stone,Dirt,Grass,Log,Lantern,Slate,Adobe,Mosaic,Boards,Sand,Leaves];
foreach(var block in types) mixed.TryAdd(block, 143);
var totals=types.Select(mixed.GetCount).ToArray();
for(int i=0;i<10000;i++)
{
    int slot=rng.Next(36);
    switch(rng.Next(10))
    {
        case 0: mixed.Take(slot,rng.Next(2)==0); break;
        case 1: case 2: mixed.DropInto(slot,rng.Next(2)==0); break;
        case 3: mixed.SwapWithHotbar(slot,rng.Next(9)); break;
        case 4: mixed.QuickMove(slot); break;
        case 5: mixed.ReturnCarried(); break;
        case 6: mixed.Gather(); break;
        case 7: mixed.Distribute([slot,rng.Next(36),rng.Next(36)],rng.Next(2)==0); break;
        case 8: mixed.SortBackpack(); break;
        case 9: mixed.Equip(types[rng.Next(types.Length)]); break;
    }
    var saved=PlayerInventory.Restore(mixed.SelectedSlot,mixed.Snapshot());
    Require(types.Select(saved.GetCount).SequenceEqual(totals), $"inventory conservation on step {i}");
}
SimulationTests.Run(Require);
Console.WriteLine($"Inventory checks passed: {checks} including 10000 deterministic random interactions.");
