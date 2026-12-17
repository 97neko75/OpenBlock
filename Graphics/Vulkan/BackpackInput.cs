using System.Numerics;
using OpenBlock.World;
using Silk.NET.Input;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private const int FirstRecipe = 40, MakeId = 60, MakeAllId = 61, CloseId = 62, SortId = 63, StowId = 64,
        PrevRecipeId = 65, NextRecipeId = 66, RecipesPerPage = 8;
    private static readonly Region Make = new(790, 511, 175, 46), MakeAll = new(977, 511, 207, 46),
        Close = new(1116, 89, 68, 34), Sort = new(501, 89, 96, 36), Stow = new(608, 89, 130, 36),
        PrevRecipe = new(1030,89,34,34), NextRecipe = new(1072,89,34,34);
    private int RecipePageStart=>Math.Clamp(_recipe,0,Recipe.Book.Count-1)/RecipesPerPage*RecipesPerPage;
    private void TurnPage(int direction)
    {
        int next = RecipePageStart + direction * RecipesPerPage;
        if ((uint)next < Recipe.Book.Count) ChooseRecipe(next);
    }
    private static bool IsSlot(int id) => (uint)id < PlayerInventory.SlotCount;
    private static Region SlotRect(int i)
    {
        int x = 96 + i % PlayerInventory.HotbarSize * 72;
        int y = i < PlayerInventory.HotbarSize ? 449 : 174 + (i / PlayerInventory.HotbarSize - 1) * 72;
        return new(x, y, 66, 66);
    }
    private static Region RecipeRect(int i) => new(790 + 50 * i, 174, 45, 59);

    private int _hover = -1, _dragStart = -1, _lastPickup = -1;
    private long _pickupTime;
    private Vector2 _pointer;
    private MouseButton? _dragButton;
    private bool _directDrag;
    private readonly List<int> _trail = new(PlayerInventory.SlotCount);

    private int Hit(Vector2 point)
    {
        for (int i = 0; i < PlayerInventory.SlotCount; i++)
            if (SlotRect(i).Contains(point)) return i;
        if (_crate != null)
        {
            for (int i=0; i<_crate.Length; i++)
                if (CrateRect(i).Contains(point)) return FirstCrateSlot+i;
            if (Match.Contains(point)) return MatchId;
        }
        else
        {
            if (GridTab.Contains(point)) return GridTabId;
            if (_gridOpen) return GridHit(point);
            int count=Math.Min(RecipesPerPage,Recipe.Book.Count-RecipePageStart);
            for(int i=0;i<count;i++)if(RecipeRect(i).Contains(point))return FirstRecipe+i;
            if(PrevRecipe.Contains(point))return PrevRecipeId;
            if(NextRecipe.Contains(point))return NextRecipeId;
        }
        if (Sort.Contains(point)) return SortId;
        if (Stow.Contains(point)) return StowId;
        if (Make.Contains(point)) return MakeId;
        if (MakeAll.Contains(point)) return MakeAllId;
        return Close.Contains(point) ? CloseId : -1;
    }

    private void ToggleBackpack()
    {
        CancelActions();
        _packOpen = !_packOpen;
        if (_packOpen)
        {
            ReleaseCursor();
            TrackPackPointer(_mouse.Position);
        }
        else
        {
            EndPackGesture();
            _crate = null;
            _gridOpen = false;
            CaptureCursor();
        }
        Notify(null);
    }

    private void InventoryChanged(string? message = null)
    {
        _dirty = true;
        Notify(message);
    }

    private bool HasHotbarItems()
    {
        for (int i=0; i<PlayerInventory.HotbarSize; i++)
            if (!_world.Inventory[i].IsEmpty) return true;
        return false;
    }

    private void ResetDrag()
    {
        _dragButton = null;
        _dragStart = -1;
        _trail.Clear();
    }

    private void EndPackGesture()
    {
        ResetDrag();
        _lastPickup = _hover = -1;
        _world.Inventory.ReturnCarried();
        UpdateOverlayVertices();
    }

    private void TrackPackPointer(Vector2 point)
    {
        var size = _window.Size;
        if (size.X <= 0 || size.Y <= 0) return;
        point *= new Vector2(1280f / size.X, 720f / size.Y);
        point = Vector2.Clamp(point, new(-1), new(1280, 720));
        int id = Hit(point);
        if (_dragButton != null && !_directDrag)
        {
            // Fill gaps between input events even when the mouse crosses several slots.
            int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(_pointer, point) / 16));
            for (int i = 1; i <= steps; i++)
            {
                int slot = Hit(Vector2.Lerp(_pointer, point, (float)i / steps));
                if (_trail.Count < _world.Inventory.Carried.Count &&
                    _world.Inventory.CanDistributeTo(slot) && !_trail.Contains(slot))
                    _trail.Add(slot);
            }
        }
        if (id != _hover || !_world.Inventory.Carried.IsEmpty) UpdateOverlayVertices();
        _pointer = point;
        _hover = id;
    }

    private void PackMouseDown(Vector2 point, MouseButton button)
    {
        if (_dragButton != null || button is not (MouseButton.Left or MouseButton.Right)) return;
        TrackPackPointer(point);
        var bag = _world.Inventory;
        int id = _hover;
        bool right = button == MouseButton.Right;
        if (_crate != null) { StorageClick(id,right); return; }
        if (id == GridTabId) { ToggleGrid(); return; }
        if (_gridOpen) { GridClick(id,right); return; }
        bool gather = !right && id == _lastPickup && Environment.TickCount64 - _pickupTime <= 320;
        _lastPickup = -1;
        if (!IsSlot(id))
        {
            if (right) return;
            if (id == CloseId) ToggleBackpack();
            else if (id == MakeId || id == MakeAllId) Craft(id == MakeAllId || ShiftDown);
            else if (id == SortId || id == StowId)
            {
                if (!bag.Carried.IsEmpty) { Notify("PLACE HELD STACK FIRST"); return; }
                if (id == SortId) bag.SortBackpack();
                else bag.StowHotbar();
                InventoryChanged(id == StowId && HasHotbarItems() ? "BACKPACK FULL" : null);
            }
            else if (id == PrevRecipeId) TurnPage(-1);
            else if (id == NextRecipeId) TurnPage(1);
            else if (id >= FirstRecipe) ChooseRecipe(RecipePageStart+id-FirstRecipe);
            return;
        }

        if (gather && !bag.Carried.IsEmpty)
        {
            bag.Gather();
            InventoryChanged();
            return;
        }
        if (ShiftDown && bag.Carried.IsEmpty)
        {
            if (bag.QuickMove(id)) InventoryChanged();
            else if (!bag[id].IsEmpty) Notify("NO SPACE");
            return;
        }
        _directDrag = bag.Carried.IsEmpty;
        if (_directDrag)
        {
            if (!bag.Take(id, right)) return;
            if (!right) { _lastPickup = id; _pickupTime = Environment.TickCount64; }
            InventoryChanged();
        }
        else if (bag.CanDistributeTo(id)) _trail.Add(id);
        _dragStart = id;
        _dragButton = button;
        UpdateOverlayVertices();
    }

    private void PackMouseUp(Vector2 point, MouseButton button)
    {
        if (_dragButton != button) return;
        TrackPackPointer(point);
        var bag = _world.Inventory;
        bool single = button == MouseButton.Right;
        if (!_directDrag && _trail.Count > 1)
        {
            bag.Distribute(_trail, single);
            InventoryChanged();
        }
        else if (IsSlot(_hover) && (!_directDrag || _hover != _dragStart))
        {
            _lastPickup = -1;
            if (bag.DropInto(_hover, single)) InventoryChanged();
            else Notify("NO SPACE");
        }
        ResetDrag();
        UpdateOverlayVertices();
    }
}
