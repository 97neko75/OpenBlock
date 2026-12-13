using Silk.NET.Maths;
using Silk.NET.Input;
using Silk.NET.Windowing;
using OpenBlock.World;
using OpenBlock.Graphics.Vulkan;

namespace OpenBlock.Graphics;

public static class OpenBlockGame
{
    public static void Run(VoxelWorld world)
    {
        Window.PrioritizeSdl();

        WindowOptions options = WindowOptions.DefaultVulkan;
        options.Title = "OpenBlock";
        options.Size = new Vector2D<int>(1280, 720);
        options.WindowBorder = WindowBorder.Fixed;
        options.VSync = true;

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
        Console.WriteLine("Blocks: left click breaks and collects; right click places from your stack. Hold to repeat. Wheel or 1-9, 0, -, = selects a stack.");
        Console.WriteLine("F1 toggles HUD. E opens the workshop. Choose with arrows or 1-4. Enter makes one batch, Shift+Enter makes all.");
        Console.WriteLine("Middle click selects the targeted material. F5 saves. Changes autosave every 30 seconds.");
        Console.WriteLine("Each stack holds up to 64 blocks. New worlds start with a small supply; the hotbar shows current counts.");
        Console.WriteLine("Press Esc to release the mouse; click the window to capture it again.");

        using var renderer = new VulkanVoxelRenderer(window, world, input.Keyboards[0], input.Mice[0]);
        window.Update += renderer.Update;
        window.Render += renderer.Render;
        window.Run();
    }
}
