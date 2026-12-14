namespace OpenBlock.World;

internal enum BuildMode { Single, Path, Floor, Wall, Frame, Cabin }

internal static class Building
{
    internal static int Layout(BuildMode mode, BlockPosition start, int dx, int dz, Span<BlockPosition> output)
    {
        if (mode==BuildMode.Cabin) return Cabin.Layout(start,dx,dz,output);
        int count = 0;
        int width = mode switch { BuildMode.Floor => 3, BuildMode.Wall or BuildMode.Frame => 5, _ => 1 };
        int rows = mode switch { BuildMode.Path => 5, BuildMode.Floor or BuildMode.Wall => 3,
            BuildMode.Frame => 4, _ => 1 };
        bool upright = mode is BuildMode.Wall or BuildMode.Frame;
        for (int row=0;row<rows;row++)
        for (int col=-width/2;col<=width/2;col++)
        {
            if (mode == BuildMode.Frame && row < rows-1 && Math.Abs(col) != width/2) continue;
            int forward = upright ? 0 : row;
            output[count++] = new(start.X+dx*forward-dz*col, start.Y+(upright?row:0), start.Z+dz*forward+dx*col);
        }
        return count;
    }

    internal static bool Place(VoxelWorld world, ReadOnlySpan<BlockPosition> cells)
    {
        var bag = world.Inventory;
        var type = bag.SelectedBlock;
        if (cells.IsEmpty || type is BlockType.Air or BlockType.Crate or BlockType.Nursery) return false;
        for (int i=0;i<cells.Length;i++)
        {
            var p = cells[i];
            if ((uint)p.Y >= VoxelChunk.Height || world.GetBlock(p.X,p.Y,p.Z)!=BlockType.Air ||
                cells[..i].Contains(p)) return false;
        }
        if (!bag.SpendSelectedMaterial(cells.Length)) return false;
        foreach (var p in cells) world.SetBlock(p.X,p.Y,p.Z,type);
        return true;
    }
}
