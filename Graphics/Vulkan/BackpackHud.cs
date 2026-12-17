using System.Numerics;
using OpenBlock.Mods;
using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private static readonly Vector3 Well = Rgb(0x172d3c), Line = Rgb(0x345064);
    private readonly int[] _dropAmounts = new int[PlayerInventory.SlotCount];

    private void DrawStack(ItemStack item, int cx, int cy, int radius)
    {
        if (item.IsEmpty) return;
        Cube(item.Block, cx, cy, radius);
        if (item.Count == 1) return;
        string digits = item.Count.ToString();
        int width = digits.Length * 12;
        int x = cx + 26 - width;
        Tile(new(x-4, cy+11, width+6, 19),Deep,.92f,3);
        Label(digits,x,cy+14,Paper);
    }

    private void DrawSlot(int slot, Region rect, bool inPack)
    {
        var bag = _world.Inventory;
        bool selected = bag.SelectedSlot == slot;
        bool hover = inPack && _hover == slot;
        bool trail = inPack && _trail.Contains(slot);
        int x = rect.X, y = rect.Y;
        int border = hover || trail || selected ? 3 : 1;
        Vector3 outline = trail ? Amber : hover ? Paper : selected ? Mint : Line;
        Tile(rect,outline, inPack || selected ? 1 : .68f,7);
        Tile(new(x+border,y+border,66-2*border,66-2*border),
            selected ? Active : hover || trail ? Steel : inPack ? Well : Ink,1,6);
        if (slot < PlayerInventory.HotbarSize)
        {
            Label((slot+1).ToString(),x+7,y+7,selected ? Mint : Muted);
            if (selected) Box(x+22,y+63,22,3,Mint);
        }
        ItemStack shown = bag[slot];
        if (trail && _dropAmounts[slot] > 0)
            shown = new(bag.Carried.Block, shown.Count + _dropAmounts[slot]);
        DrawStack(shown,x+33,y+32,21);
    }

    private void DrawBackpack()
    {
        var bag = _world.Inventory;
        bool holding = !bag.Carried.IsEmpty;
        int pending = 0;
        if (_trail.Count > 1)
            pending = bag.PlanDistribution(_trail, _dragButton == Silk.NET.Input.MouseButton.Right, _dropAmounts);
        else Array.Clear(_dropAmounts);
        int used = 0;
        for (int i = PlayerInventory.HotbarSize; i < PlayerInventory.SlotCount; i++)
            if (!bag[i].IsEmpty) used++;
        Box(0,0,1280,720,Deep,.58f);
        Tile(new(64,71,1152,595),Deep,.55f,19);
        Tile(new(64,62,1152,595),Ink,1,19);
        Box(761,89,2,506,Steel);
        Box(96,146,642,2,Steel);
        Box(790,146,394,2,Steel);

        // Small stitched pack pictogram, with a handle, flap and clasp.
        Box(107,88,16,6,Mint);
        Box(111,91,8,4,Ink);
        Tile(new(96,94,38,31),Mint,1,5);
        Box(100,105,30,4,Ink);
        Box(111,103,8,10,Active);
        Box(104,116,22,3,Active);
        Label("BACKPACK",150,96,Paper,3);
        Label($"{used} / 27",319,94,used==27 ? Amber : Muted);
        for (int i=0;i<27;i++) Box(319+5*i,116,4,5,i<used ? Mint : Line);
        if (!_gridOpen)
        {
            Button(Sort,SortId,"SORT",!holding && used>0);
            Button(Stow,StowId,"STOW ALL",!holding && HasHotbarItems());
        }
        else Label("PLAN MODE",603,100,Amber);
        Label("HOTBAR",96,411,Mint);
        Label(_gridOpen ? "1-9  PICK BLOCK" : "HOVER + 1-9  SWAP",534,411,Muted);
        Box(193,417,319,2,Steel);
        for (int i=0;i<PlayerInventory.SlotCount;i++) DrawSlot(i,SlotRect(i),true);

        Tile(new(96,536,642,59),Deep);
        ItemStack focus = holding ? bag.Carried : IsSlot(_hover) ? bag[_hover] : bag[bag.SelectedSlot];
        if (_notice != null) Label(ModLoader.Short(_notice,49),115,558,Amber);
        else if (_gridOpen) Label("PLAN ONLY / ITEMS ARE SPENT WHEN YOU MAKE",115,558,Muted);
        else if (!holding && _hover == SortId) Label("MERGE AND SORT BACKPACK ONLY",115,558,Muted);
        else if (!holding && _hover == StowId) Label("MOVE HOTBAR STACKS TO BACKPACK",115,558,Muted);
        else if (!focus.IsEmpty)
        {
            Cube(focus.Block,128,565,21);
            Label(BlockCatalog.Get(focus.Block).Name,165,558,Paper);
            string quantity = pending > 0 ? $"LEFT {focus.Count-pending}" :
                $"{(holding ? "HELD" : "STACK")} {focus.Count}";
            Label(quantity,335,558,holding ? Amber : Muted);
            int count = bag.GetCount(focus.Block) + (holding ? focus.Count : 0);
            Label($"TOTAL {count}",571,558,Mint);
        }
        else Label("LEFT CLICK TO COLLECT BLOCKS IN THE WORLD",115,558,Muted);

        if (_crate != null) DrawStorage(_crate);
        else if (_gridOpen) DrawGrid();
        else DrawWorkshop();
        Box(96,610,1088,2,Steel);
        if (_crate != null)
        {
            Label("CLICK STACK TO TRANSFER",96,626,Mint);
            Label("EMPTY BEFORE BREAKING",524,626,Amber);
            Label("E / ESC   CLOSE",1000,626,Paper);
        }
        else if (_gridOpen)
        {
            Label("CLICK STACK  PICK",96,626,Mint);
            Label("LEFT  PAINT    RIGHT  ERASE",383,626,Paper);
            Label("TAB  BACK TO RECIPES",925,626,Muted);
        }
        else if (holding)
        {
            Label("LEFT DRAG  DIVIDE",96,626,Mint);
            Label("RIGHT DRAG  ONE EACH",411,626,Paper);
            Label("E / ESC  RETURN ITEMS AND CLOSE",807,626,Muted);
            int x = Math.Clamp((int)_pointer.X + 20,34,1246);
            int y = Math.Clamp((int)_pointer.Y - 16,34,683);
            Tile(new(x-28,y-28,58,59),Deep,.80f,10);
            DrawStack(bag.Carried,x,y,25);
        }
        else
        {
            Label("LEFT  MOVE",96,626,Paper);
            Label("RIGHT  SPLIT",288,626,Paper);
            Label("SHIFT CLICK  TRANSFER",520,626,Mint);
            Label("DOUBLE CLICK  GATHER",943,626,Muted);
        }
    }

    private void DrawWorkshop()
    {
        var bag = _world.Inventory;
        _recipe=Math.Clamp(_recipe,0,Recipe.Book.Count-1);
        Button(GridTab,GridTabId,"GRID TAB",true);
        int pages=Math.Max(1,(Recipe.Book.Count+RecipesPerPage-1)/RecipesPerPage);
        int page=RecipePageStart/RecipesPerPage;
        Label($"{page+1}/{pages}",926,100,Muted);
        Button(PrevRecipe,PrevRecipeId,"<",page>0);
        Button(NextRecipe,NextRecipeId,">",page+1<pages);
        Button(Close,CloseId,"ESC",true);
        Recipe selected = Recipe.Book[_recipe];
        CraftPreview preview = default;
        int count=Math.Min(RecipesPerPage,Recipe.Book.Count-RecipePageStart);
        for (int i = 0; i < RecipesPerPage; i++)
        {
            Region r = RecipeRect(i);
            int index=RecipePageStart+i;
            if(i>=count){Tile(r,Line,.45f);continue;}
            Recipe recipe = Recipe.Book[index];
            var plan = bag.Preview(recipe);
            bool chosen = index == _recipe;
            if (chosen) preview = plan;
            Tile(r, chosen ? Mint : _hover == FirstRecipe+i ? Paper : Line);
            Tile(new(r.X+2,r.Y+2,r.W-4,r.H-4),chosen ? Active : Well);
            Cube(recipe.Output,r.X+22,r.Y+29,18);
            if (plan.Batches > 0) Box(r.X+14,r.Y+53,17,4,Mint);
        }

        Tile(new(790,248,394,80),Steel);
        Cube(selected.Output,838,288,32);
        string name = $"{selected.DisplayName??BlockCatalog.Get(selected.Output).Name} +{selected.Yield}";
        Label(ModLoader.Short(name,23),886,265,Paper,name.Length > 16 ? 2 : 3);
        string info = selected.SourceModId == null ? $"OWNED {bag.GetCount(selected.Output)}" :
            $"{BlockCatalog.Get(selected.Output).Name}  /  {ModLoader.Short(selected.SourceModId,12)}";
        Label(ModLoader.Short(info,24),886,298,Muted);
        Label("MATERIALS",790,351,Muted);
        Label("HAVE / NEED",1052,351,Muted);
        for (int i=0; i<selected.Costs.Length; i++)
        {
            Ingredient cost = selected.Costs[i];
            int owned = bag.GetCount(cost.Block);
            int y = 388 + i*30;
            Cube(cost.Block,807,y,13);
            Label(ModLoader.Short(BlockCatalog.Get(cost.Block).Name,8),838,y-7,Paper);
            var color = owned >= cost.Quantity ? Mint : Amber;
            Box(940,y-3,91,5,Steel);
            Box(940,y-3,91*Math.Min(owned,cost.Quantity)/cost.Quantity,5,color);
            Label($"{owned,4} / {cost.Quantity}",1070,y-7,color);
        }
        Button(Make,MakeId,"MAKE [ENTER]",preview.CanMakeOne);
        Button(MakeAll,MakeAllId,$"ALL +{preview.Batches*selected.Yield}",preview.Batches>0);
        string status = !bag.Carried.IsEmpty ? "PLACE HELD STACK FIRST" :
            !preview.HasMaterials ? "NEED MATERIALS" :
            preview.Batches == 0 ? "NEED SPACE" :
            !preview.CanMakeOne ? "USE ALL TO FREE A SLOT" : "SHIFT + ENTER   MAKE ALL";
        Label(status,790,578,preview.Batches > 0 ? Mint : Amber);
    }
}
