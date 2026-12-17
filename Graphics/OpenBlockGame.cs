using Silk.NET.Maths;
using Silk.NET.Input;
using Silk.NET.Windowing;
using OpenBlock.World;
using OpenBlock.Graphics.Vulkan;
using OpenBlock.Mods;

namespace OpenBlock.Graphics;

public static class OpenBlockGame
{
    public static void Run(VoxelWorld world) => Run(world,true);

    public static void Run(VoxelWorld world, bool enableMods)
    {
        GameSettings.Load();
        Content.Load(Path.Combine(AppContext.BaseDirectory,"data"));
        Chimes.Prepare();
        if (OperatingSystem.IsWindows()) Window.PrioritizeSdl();
        else Window.PrioritizeGlfw();

        WindowOptions options = WindowOptions.DefaultVulkan;
        options.Title = "OpenBlock";
        options.Size = new Vector2D<int>(1280, 720);
        options.WindowBorder = WindowBorder.Fixed;
        options.VSync = GameSettings.Current.VSync;

        using IWindow window = Window.Create(options);
        window.Initialize();

        if (window.VkSurface is null)
        {
            throw new NotSupportedException("The selected window backend cannot create a Vulkan surface.");
        }

        using IInputContext input = window.CreateInput();
        if (input.Keyboards.Count == 0 || input.Mice.Count == 0)
        {
            throw new NotSupportedException("OpenBlock needs a keyboard and mouse for camera controls.");
        }

        Console.WriteLine("Controls: WASD move, mouse look, F toggles Fly/Walk. Fly: Space/Ctrl rise or descend; Walk: Space jumps/swims.");
        Console.WriteLine("Shift moves faster. Walking mode has gravity and block collision.");
        Console.WriteLine("Hold Space to surface, then keep holding it and swim toward a low bank to jump out. Tap Space again at the surface to jump in place.");
        Console.WriteLine("Left click collects. Right click places. Wheel or 1-9 selects a hotbar slot. F1 toggles HUD. F3 shows coordinates.");
        Console.WriteLine("E opens your backpack and workshop. Left click moves stacks. Right click splits or places one. Shift+click transfers.");
        Console.WriteLine("Hover a slot and press 1-9 to swap. Click a recipe or use the wheel. Enter makes one batch, Shift+Enter makes all.");
        Console.WriteLine("B cycles building modes. Z undoes the latest batch. Right click a crate to open it. Shift+right click builds against it.");
        Console.WriteLine("Make a nursery in recipe 8. P checks or harvests it. Shift+P toggles automatic harvest into a neighboring crate.");
        Console.WriteLine("Q scans nearby lumen. G selects lumen. L selects lanterns. Aim at a placed lantern and press R to mark home or T to rest.");
        Console.WriteLine("M opens a surface map. Left click to mark a destination, right click to clear. Press M or Esc to return.");
        Console.WriteLine("Middle click selects the targeted material. F5 saves. Changes autosave every 30 seconds.");
        Console.WriteLine("9 hotbar slots and 27 backpack slots. Up to 64 per stack. Gather materials to start.");
        Console.WriteLine("Press Esc to release the mouse; click the window to capture it again.");
        Console.WriteLine("Mods load from Mods/*.dll or Mods/<mod-id>/mod.json; F6-F12 are available for mod key bindings.");

        using var mods = new ModLoader();
        using var renderer = new VulkanVoxelRenderer(window, world, input.Keyboards[0], input.Mice[0], mods);
        Console.WriteLine("Hold C in walk mode to slow down and stay on ledges while building.");
        Console.WriteLine("Press / for available commands. E then Tab opens the 3x3 planning grid.");
        Console.WriteLine("X drops one item. Ctrl+X drops the stack. Walk near a dropped stack to collect it.");
        Console.WriteLine("Use /mode survival to walk with health and hunger. H eats fruit or bread. /pet calls a mote. Right-click switches.");
        renderer.LoadMods(enableMods);
        window.Update += renderer.Update;
        window.Render += renderer.Render;
        try { window.Run(); }
        finally { mods.Dispose(); }
    }
}
