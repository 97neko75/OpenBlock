using OpenBlock.World;
using OpenBlock.Mods;
using Silk.NET.Input;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private static readonly Key[] SlotKeys =
    [
        Key.Number1, Key.Number2, Key.Number3, Key.Number4, Key.Number5, Key.Number6,
        Key.Number7, Key.Number8, Key.Number9
    ];
    private bool _packOpen, _dirty;
    private int _recipe;
    private string? _notice;
    private double _noticeTime, _saveTime, _repeat;
    private MouseButton? _held;
    private readonly HashSet<Key> _pressed = new();

    private void Notify(string? message)
    {
        _notice = message;
        _noticeTime = 1.6;
        UpdateOverlayVertices();
    }

    private void Select(int slot)
    {
        if (slot == _world.Inventory.SelectedSlot || !_world.Inventory.SelectSlot(slot)) return;
        _dirty = true;
        Notify(null);
    }

    private void ChooseRecipe(int index)
    {
        _recipe = (index + Recipe.Book.Count) % Recipe.Book.Count;
        Notify(null);
    }

    private void RememberView()
    {
        PlayerView view = new(_cameraPosition.X, _cameraPosition.Y, _cameraPosition.Z,
            _cameraYaw, _cameraPitch, _isFlying);
        if (_world.View == view) return;
        _world.View = view;
        _dirty = true;
    }

    private void SaveNow()
    {
        _saveTime = 0;
        try
        {
            RememberView();
            WorldSaveStore.Save(_world);
            _dirty = false;
            Notify("SAVED");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error.Message);
            Notify("SAVE FAILED");
        }
    }

    private void OnKeyUp(IKeyboard keyboard, Key key, int code) => _pressed.Remove(key);

    private void OnKeyDown(IKeyboard keyboard, Key key, int code)
    {
        if (!_pressed.Add(key)) return;
        if (key == Key.F5) { SaveNow(); return; }
        if (_survey != null)
        {
            if (key == Key.M || key == Key.Escape) ToggleSurvey();
            return;
        }
        if (key == Key.M && !_packOpen) { ToggleSurvey(); return; }
        if (key == Key.F1 && !_packOpen) { _hideHud = !_hideHud; UpdateOverlayVertices(); return; }
        if (key == Key.E || (_packOpen && key == Key.Escape)) { ToggleBackpack(); return; }
        if (key == Key.Escape) { CancelActions(); ReleaseCursor(); return; }

        int slot = Array.IndexOf(SlotKeys, key);
        if (_packOpen)
        {
            if (_dragButton != null) return;
            if (slot >= 0 && !_world.Inventory.Carried.IsEmpty)
            {
                if (_world.Inventory.DropInto(slot, false)) InventoryChanged();
                else Notify("NO SPACE");
                _lastPickup = -1;
                return;
            }
            if (slot >= 0 && IsSlot(_hover))
            {
                if (_world.Inventory.SwapWithHotbar(_hover, slot)) InventoryChanged();
                return;
            }
            if (_crate != null) return;
            if ((uint)slot < Recipe.Book.Count) ChooseRecipe(slot);
            if (key == Key.Up) ChooseRecipe(_recipe - 1);
            if (key == Key.Down) ChooseRecipe(_recipe + 1);
            if (key == Key.Enter) Craft(ShiftDown);
            return;
        }
        if (!_cursorCaptured) return;
        if (slot >= 0) Select(slot);
        if (key == Key.G) Equip(BlockType.Lumen);
        if (key == Key.L) Equip(BlockType.Lantern);
        if (key == Key.Q) Scan();
        if (key == Key.B) CycleBuild();
        if (key == Key.P) UseNursery();
        if (key == Key.Z) UndoBuild();
        if (key == Key.R || key == Key.T) UseLantern(key == Key.T);
        if (key == Key.F3) { _coordinates = !_coordinates; UpdateOverlayVertices(); }
        if (key is Key.F6 or Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11 or Key.F12)
            _mods.InvokeKey(key.ToString());
    }

    private bool ShiftDown => _keyboard.IsKeyPressed(Key.ShiftLeft) || _keyboard.IsKeyPressed(Key.ShiftRight);

    private void Equip(BlockType block)
    {
        if (block == BlockType.Air) return;
        if (_world.Inventory.Equip(block)) InventoryChanged();
        else Notify($"NO {block} IN PACK");
    }

    private void Craft(bool all)
    {
        var bag = _world.Inventory;
        if (!bag.Carried.IsEmpty) { Notify("PLACE HELD STACK FIRST"); return; }
        Recipe recipe = Recipe.Book[_recipe];
        int made = bag.Craft(_recipe, all);
        if (made > 0) InventoryChanged($"+{made} {recipe.Output}");
        else Notify(bag.Preview(recipe).HasMaterials ? "NEED SPACE" : "NEED MATERIALS");
    }

    private void OnScroll(IMouse mouse, ScrollWheel wheel)
    {
        if (wheel.Y == 0) return;
        int step = -Math.Sign(wheel.Y);
        if (_crate != null) return;
        if (_packOpen) ChooseRecipe(_recipe + step);
        else if (_cursorCaptured)
            Select((_world.Inventory.SelectedSlot + PlayerInventory.HotbarSize + step) % PlayerInventory.HotbarSize);
    }

    private void CancelActions()
    {
        _held = null;
        _pendingBreak = _pendingPlace = false;
    }

    private void OnFocusChanged(bool focused)
    {
        if (focused) return;
        _pressed.Clear();
        if (_packOpen) EndPackGesture();
        CancelActions();
        ReleaseCursor();
    }

    private void OnMouseDown(IMouse mouse, MouseButton button)
    {
        if (_survey != null)
        {
            SurveyClick(mouse.Position, button);
            return;
        }
        if (_packOpen)
        {
            PackMouseDown(mouse.Position, button);
            return;
        }
        if (!_cursorCaptured) { CaptureCursor(); return; }
        if (button == MouseButton.Middle && TryRaycast(6f, out BlockHit hit))
        {
            Equip(PlayerInventory.GetDrop(_world.GetBlock(hit.X, hit.Y, hit.Z)));
            return;
        }
        if (button is not (MouseButton.Left or MouseButton.Right)) return;
        _held = button;
        _repeat = .34;
        _pendingBreak = button == MouseButton.Left;
        _pendingPlace = button == MouseButton.Right;
    }

    private void OnMouseUp(IMouse mouse, MouseButton button)
    {
        if (_packOpen) PackMouseUp(mouse.Position, button);
        if (_held == button) _held = null;
    }

    private void UpdateActions(double elapsed)
    {
        if (_held != null && (_repeat -= elapsed) <= 0)
        {
            _pendingBreak = _held == MouseButton.Left;
            _pendingPlace = !_pendingBreak;
            _repeat = _pendingBreak ? .19 : .15;
        }
        HandlePendingBlockAction();
    }

    private void UpdateTimers(double elapsed)
    {
        if (_notice != null && (_noticeTime -= elapsed) <= 0) Notify(null);
        if (_dirty && (_saveTime += elapsed) >= 30) SaveNow();
    }
}
