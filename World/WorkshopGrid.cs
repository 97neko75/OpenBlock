namespace OpenBlock.World;

// A plan holds silhouettes only. The normal inventory transaction pays once at craft time.
internal sealed class WorkshopGrid
{
    private readonly BlockType[] cells = new BlockType[9];
    public BlockType this[int i] => cells[i];
    public int Used => cells.Count(c => c != BlockType.Air);
    public void Clear() => Array.Clear(cells);

    public bool Set(int index, BlockType material)
    {
        if ((uint)index >= 9 || !Materials.Known(material) || material == BlockType.Bedrock) return false;
        cells[index] = material;
        return true;
    }

    public bool Fill(Recipe recipe)
    {
        if (recipe.Costs.Sum(c => c.Quantity) > 9) return false;
        Clear();
        if (recipe.Pattern != null) recipe.Pattern.CopyTo(cells, 0);
        else
        {
            int index = 0;
            foreach (var cost in recipe.Costs)
                for (int n=0; n<cost.Quantity; n++) cells[index++] = cost.Block;
        }
        return true;
    }

    public bool Matches(Recipe recipe)
    {
        if (recipe.Pattern is { } pattern)
        {
            // Compare relative offsets, permitting translations but never a wrapping row.
            int first = Array.FindIndex(cells, IsMaterial);
            int start = Array.FindIndex(pattern, IsMaterial);
            if (first < 0 || start < 0 || Used != pattern.Count(IsMaterial)) return false;
            int dx = first % 3 - start % 3, dy = first / 3 - start / 3;
            for (int i=0; i<9; i++)
            {
                if (pattern[i] == BlockType.Air) continue;
                int x=i%3+dx, y=i/3+dy;
                if ((uint)x >= 3 || (uint)y >= 3 || cells[x+3*y] != pattern[i]) return false;
            }
            return true;
        }
        int remaining = Used;
        foreach (var cost in recipe.Costs)
        {
            int count = 0;
            foreach (var material in cells) if (material == cost.Block) count++;
            if (count != cost.Quantity) return false;
            remaining -= count;
        }
        return remaining == 0;
    }

    private static bool IsMaterial(BlockType type) => type != BlockType.Air;
}
