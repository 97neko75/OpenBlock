using System.Numerics;
using OpenBlock.World;
using Silk.NET.Input;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private const int MapRadius = 32, MapWidth = MapRadius * 2 + 1, CellPixels = 8;
    private static readonly Region Chart = new(188, 100, MapWidth * CellPixels, MapWidth * CellPixels);
    private static readonly Vector3 Coral = Rgb(0xff877d);
    private readonly record struct SurfaceCell(int Height, Vector3 Color);
    private SurfaceCell[,]? _survey;
    private int _mapX, _mapZ;

    private void ToggleSurvey()
    {
        CancelActions();
        if (_survey != null)
        {
            _survey = null;
            CaptureCursor();
            Notify(null);
            return;
        }

        ReleaseCursor();
        _mapX = (int)MathF.Floor(_cameraPosition.X) - MapRadius;
        _mapZ = (int)MathF.Floor(_cameraPosition.Z) - MapRadius;
        // Pausing the simulation lets us reuse one snapshot when moving the pin.
        _survey = new SurfaceCell[MapWidth, MapWidth];
        for (int z = 0; z < MapWidth; z++)
        for (int x = 0; x < MapWidth; x++)
        {
            int wx = _mapX + x, wz = _mapZ + z;
            var chunk = _world.GetChunk(ChunkPosition.FromWorld(wx, wz));
            int lx = ChunkPosition.LocalCoordinate(wx), lz = ChunkPosition.LocalCoordinate(wz);
            int y = VoxelChunk.Height - 1;
            while (y > 0 && chunk.GetBlock(lx, y, lz) == BlockType.Air) y--;
            BlockType top = chunk.GetBlock(lx, y, lz);
            int north = z == 0 ? y : _survey[x, z-1].Height;
            int west = x == 0 ? y : _survey[x-1, z].Height;
            float slope = Math.Clamp((2*y - north - west)*.095f, -.28f, .24f);
            Vector3 color = top == BlockType.Air ? Deep : BlockCatalog.ColorFor(top, true, .88f + slope);
            _survey[x, z] = new(y, Vector3.Min(color, Vector3.One));
        }
        Notify(null);
    }

    private void SurveyClick(Vector2 position, MouseButton button)
    {
        var size = _window.Size;
        if (_survey == null || size.X <= 0 || size.Y <= 0) return;
        var point = position * new Vector2(1280f/size.X, 720f/size.Y);
        if (button == MouseButton.Right)
            _world.Pin = null;
        else if (button == MouseButton.Left && Chart.Contains(point))
        {
            int x = ((int)point.X - Chart.X) / CellPixels;
            int z = ((int)point.Y - Chart.Y) / CellPixels;
            _world.Pin = new(_mapX + x, _survey[x, z].Height, _mapZ + z);
            _echo = null;
        }
        else return;
        _dirty = true;
        UpdateOverlayVertices();
    }
}
