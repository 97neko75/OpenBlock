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

        Console.WriteLine("Controls: WASD move, mouse look, Space/Ctrl rise or descend, Shift moves faster.");
        Console.WriteLine("Blocks: aim at a block, left click to break, right click to place; 1-4 selects Grass, Dirt, Stone, Water.");
        Console.WriteLine("Press Esc to release the mouse; click the window to capture it again.");

        using var renderer = new VulkanVoxelRenderer(window, world, input.Keyboards[0], input.Mice[0]);
        window.Update += renderer.Update;
        window.Render += renderer.Render;
        window.Run();
    }
}
