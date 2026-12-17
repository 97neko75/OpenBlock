using OpenBlock.World;
using OpenBlock.Mods;
using System.Numerics;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private const int GridTabId=110, CopyId=111, ResetId=112, MatchNextId=113, FirstCell=120;
    private static readonly Region GridTab = new(790,89,118,34), CopyPlan = new(790,452,184,41),
        ResetPlan = new(986,452,198,41), Matches = new(1024,330,160,36);
    private readonly WorkshopGrid _grid = new();
    private bool _gridOpen;
    private int _bookRevision;
    private BlockType _brush;
    private static Region Cell(int i) => new(790+i%3*71,168+i/3*71,66,66);

    private void ToggleGrid()
    {
        if (!_world.Inventory.Carried.IsEmpty) { Notify("PLACE HELD STACK FIRST"); return; }
        _gridOpen = !_gridOpen;
        _lastPickup = -1;
        if (_gridOpen)
        {
            _brush = SelectedBlock;
            _grid.Clear();
            if (!_grid.Fill(Recipe.Book[_recipe])) Notify("LARGE RECIPE / USE LIST");
            else Notify(null);
        }
        else Notify(null);
        _hover = Hit(_pointer);
    }

    private bool ResolveGrid()
    {
        if ((uint)_recipe < Recipe.Book.Count && _grid.Matches(Recipe.Book[_recipe])) return true;
        for (int i=0; i<Recipe.Book.Count; i++)
            if (_grid.Matches(Recipe.Book[i])) { _recipe = i; return true; }
        return false;
    }

    private void CycleMatch(int direction)
    {
        int n = Recipe.Book.Count;
        for (int i=1;i<=n;i++)
        {
            int other=(_recipe+direction*i+n)%n;
            if (_grid.Matches(Recipe.Book[other])) { ChooseRecipe(other); return; }
        }
    }

    private void ClearGrid()
    {
        _grid.Clear();
        Notify(null);
    }

    private static int GridHit(Vector2 point)
    {
        for (int i=0;i<9;i++) if (Cell(i).Contains(point)) return FirstCell+i;
        if (CopyPlan.Contains(point)) return CopyId;
        if (ResetPlan.Contains(point)) return ResetId;
        if (Matches.Contains(point)) return MatchNextId;
        if (Make.Contains(point)) return MakeId;
        if (MakeAll.Contains(point)) return MakeAllId;
        return Close.Contains(point) ? CloseId : -1;
    }

    private void GridClick(int id,bool right)
    {
        if (IsSlot(id))
        {
            if (!_world.Inventory[id].IsEmpty) _brush = _world.Inventory[id].Block;
        }
        else if (id >= FirstCell && id < FirstCell+9)
        {
            if (!right && _brush == BlockType.Air) { Notify("PICK A STACK ON THE LEFT"); return; }
            _grid.Set(id-FirstCell,right ? BlockType.Air : _brush);
            ResolveGrid();
        }
        else if (right) return;
        else if (id == CloseId) { ToggleBackpack(); return; }
        else if (id is MakeId or MakeAllId) { Craft(id == MakeAllId || ShiftDown); return; }
        else if (id == MatchNextId) CycleMatch(1);
        else if (id == ResetId) ClearGrid();
        else if (id == CopyId && !_grid.Fill(Recipe.Book[_recipe])) { Notify("LARGE RECIPE / USE LIST"); return; }
        Notify(null);
    }

    private void DrawGrid()
    {
        Button(GridTab,GridTabId,"LIST TAB",true);
        Label("3 X 3",949,98,Mint);
        Button(Close,CloseId,"ESC",true);
        var bag = _world.Inventory;
        for (int i=0;i<9;i++)
        {
            var r = Cell(i);
            Tile(r,_hover == FirstCell+i ? Paper : Line);
            Tile(new(r.X+2,r.Y+2,62,62),Well);
            if (_grid[i] == BlockType.Air) continue;
            int used=0;
            for(int j=0;j<=i;j++) if(_grid[j]==_grid[i]) used++;
            bool have=bag.GetCount(_grid[i]) >= used;
            Cube(_grid[i],r.X+33,r.Y+31,20,have ? 1 : .45f);
            Box(r.X+20,r.Y+56,26,3,have ? Mint : Amber);
        }
        bool match = ResolveGrid();
        var recipe = Recipe.Book[_recipe];
        CraftPreview plan = match ? bag.Preview(recipe) : default;
        Tile(new(1024,168,160,151),Deep);
        Label("OUTPUT",1068,182,Muted);
        if (match)
        {
            Cube(recipe.Output,1104,244,34);
            Label(ModLoader.Short($"{BlockCatalog.Get(recipe.Output).Name} +{recipe.Yield}",12),1032,292,Paper);
        }
        else Label("NO MATCH",1055,233,Amber);
        int matches = Recipe.Book.Count(_grid.Matches);
        Button(Matches,MatchNextId,matches>1 ? "NEXT MATCH" : $"{matches} MATCH",matches>1);
        if (_brush != BlockType.Air) Cube(_brush,810,414,16);
        Label(_brush == BlockType.Air ? "PICK STACK" : $"{BlockCatalog.Get(_brush).Name} X{bag.GetCount(_brush)}",836,407,Mint);
        Label($"{_grid.Used}/9",1125,407,Muted);
        Button(CopyPlan,CopyId,"REFILL",recipe.Costs.Sum(c=>c.Quantity)<=9);
        Button(ResetPlan,ResetId,"CLEAR",_grid.Used>0);
        Button(Make,MakeId,"MAKE [ENTER]",plan.CanMakeOne);
        Button(MakeAll,MakeAllId,$"ALL +{plan.Batches*recipe.Yield}",plan.Batches>0);
        string text=!match ? "DRAW A RECIPE" : !plan.HasMaterials ? "NEED MATERIALS" :
            plan.Batches==0 ? "NEED SPACE" : ModLoader.Short(recipe.DisplayName ?? BlockCatalog.Get(recipe.Output).Name,31);
        Label(text,790,578,plan.Batches>0 ? Mint : Amber);
    }
}
