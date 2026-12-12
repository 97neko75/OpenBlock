# OpenBlock

OpenBlock is a .NET voxel sandbox prototype using Silk.NET, SDL windowing, and Vulkan rendering.

## Current milestone

- Opens a 1280 × 720 Vulkan window by default
- Renders a 3 × 3 area of generated voxel chunks with a perspective camera and depth buffer
- Generates seeded terrain from grass, dirt, stone, bedrock, and water blocks
- Builds visible block faces into a GPU vertex buffer
- Provides a free-fly camera with mouse look and keyboard movement
- Supports basic block breaking and placement
- Draws a centered crosshair and a color hotbar for the selected block
- Includes a console map mode for checking seeds and chunks

The camera starts at the same overview angle as the first scene. The loaded area is currently a fixed 3 × 3 chunk region, so flying beyond it reveals the sky.
World edits are saved when the window closes. Each seed has its own save file under `bin/Debug/net10.0/cseed` or `bin/Release/net10.0/cseed` beside the active build configuration.

## Camera controls

- `W`, `A`, `S`, `D`: fly horizontally
- Mouse: look around
- `Space` / `Ctrl`: rise or descend
- `Shift`: move faster
- `Esc`: release the mouse; click the window to capture it again

## Block interaction

- Aim at a block with the centered crosshair
- Left click: break the targeted block; bedrock cannot be broken
- Right click: place the selected block against the targeted block
- `1` / `2` / `3` / `4`: select grass, dirt, stone, or water
- The highlighted hotbar slot shows the selected block

## Run

Install the .NET 10 SDK and a Vulkan-capable graphics driver. From this directory, run:

```powershell
dotnet run
```

Build and run the optimized Release configuration with:

```powershell
dotnet build OpenBlock.csproj -c Release
dotnet run --project OpenBlock.csproj -c Release
```

To create a self-contained Windows x64 release folder with .NET and package dependencies bundled into one executable, run:

```powershell
dotnet publish OpenBlock.csproj -p:PublishProfile=Windows-x64
```

The published app is placed in `bin/Release/net10.0/publish/win-x64`. Keep the `Graphics/Shaders` folder beside `OpenBlock.exe`.

The window closes when you close it. Choose a seed with:

```powershell
dotnet run -- --seed 12345
```

Print the top-down console map instead of opening the window:

```powershell
dotnet run -- --map --seed 12345
```
