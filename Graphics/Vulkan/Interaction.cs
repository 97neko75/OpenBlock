using OpenBlock.World;
using Silk.NET.Input;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private static readonly Key[] SlotKeys =
    [
        Key.Number1, Key.Number2, Key.Number3, Key.Number4, Key.Number5, Key.Number6,
        Key.Number7, Key.Number8, Key.Number9, Key.Number0, Key.Minus, Key.Equal
    ];
    private bool _workshop, _dirty;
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
        if (key == Key.F1 && !_workshop) { _hideHud = !_hideHud; UpdateOverlayVertices(); return; }
        if (key == Key.F5) { SaveNow(); return; }
        if (key == Key.E || (_workshop && key == Key.Escape))
        {
            ToggleWorkshop();
            return;
        }
        if (key == Key.Escape) { CancelActions(); ReleaseCursor(); return; }

        int slot = Array.IndexOf(SlotKeys, key);
        if (!_workshop)
        {
            if (_cursorCaptured && slot >= 0) Select(slot);
            return;
        }
        if ((uint)slot < Recipe.Book.Count) ChooseRecipe(slot);
        if (key == Key.Up) ChooseRecipe(_recipe - 1);
        if (key == Key.Down) ChooseRecipe(_recipe + 1);
        if (key != Key.Enter) return;
        Craft(keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight));
    }

    private void ToggleWorkshop()
    {
        _hover = -1;
        _workshop = !_workshop;
        CancelActions();
        if (_workshop) ReleaseCursor();
        else CaptureCursor();
        Notify(null);
    }

    private void Craft(bool all)
    {
        Recipe recipe = Recipe.Book[_recipe];
        int made = _world.Inventory.Craft(_recipe, all);
        if (made > 0)
        {
            _dirty = true;
            Notify($"+{made} {recipe.Output}");
        }
        else Notify(_world.Inventory.GetCount(recipe.Output) + recipe.Yield > PlayerInventory.MaximumStackSize
            ? "OUTPUT FULL" : "NEED MATERIALS");
    }

    private void OnScroll(IMouse mouse, ScrollWheel wheel)
    {
        if (wheel.Y == 0) return;
        int step = -Math.Sign(wheel.Y);
        if (_workshop) ChooseRecipe(_recipe + step);
        else if (_cursorCaptured)
            Select((_world.Inventory.SelectedSlot + PlayerInventory.SlotCount + step) % PlayerInventory.SlotCount);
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
        CancelActions();
        ReleaseCursor();
    }

    private void OnMouseDown(IMouse mouse, MouseButton button)
    {
        if (_workshop)
        {
            if (button != MouseButton.Left) return;
            int hitId = Hit(mouse.Position);
            if (hitId == 12) ToggleWorkshop();
            else if (hitId is 10 or 11) Craft(hitId == 11);
            else if (hitId >= 0) ChooseRecipe(hitId);
            return;
        }
        if (!_cursorCaptured) { CaptureCursor(); return; }
        if (button == MouseButton.Middle && TryRaycast(6f, out BlockHit hit))
        {
            BlockType target = _world.GetBlock(hit.X, hit.Y, hit.Z);
            for (int i = 0; i < PlayerInventory.SlotCount; i++)
                if (PlayerInventory.GetBlockType(i) == target) Select(i);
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
