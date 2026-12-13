using System.Numerics;
using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private const int HudCapacity = 65536;
    private static Vector3 Rgb(int hex) =>
        new Vector3(hex >> 16, (hex >> 8) & 255, hex & 255) / 255f;

    private static readonly Vector3 Ink = Rgb(0x101e2b), Deep = Rgb(0x091621),
        Paper = Rgb(0xf5f4df), Mint = Rgb(0x63ebc9), Amber = Rgb(0xffbe79),
        Muted = Rgb(0xa7bfca), Steel = Rgb(0x243b4c), Active = Rgb(0x165047);

    // Each column stores seven pixels, starting at the top.
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ+-=/[]";
    private static readonly byte[][] Font =
    [
        [62,81,73,69,62],[0,66,127,64,0],[98,81,73,73,70],[34,65,73,73,54],
        [24,20,18,127,16],[39,69,69,69,57],[62,73,73,73,48],[1,113,9,5,3],
        [54,73,73,73,54],[6,73,73,73,62],
        [126,9,9,9,126],[127,73,73,73,54],[62,65,65,65,34],[127,65,65,34,28],
        [127,73,73,73,65],[127,9,9,9,1],[62,65,73,73,122],[127,8,8,8,127],
        [0,65,127,65,0],[32,64,65,63,1],[127,8,20,34,65],[127,64,64,64,64],
        [127,2,12,2,127],[127,4,8,16,127],[62,65,65,65,62],[127,9,9,9,6],
        [62,65,81,33,94],[127,9,25,41,70],[38,73,73,73,50],[1,1,127,1,1],
        [63,64,64,64,63],[31,32,64,32,31],[63,64,56,64,63],[99,20,8,20,99],
        [3,4,120,4,3],[97,81,73,69,67],[8,8,62,8,8],[8,8,8,8,8],
        [20,20,20,20,20],[96,16,8,4,3],[0,127,65,65,0],[0,65,65,127,0]
    ];

    private readonly record struct Region(int X, int Y, int W, int H)
    {
        public bool Contains(Vector2 p) => p.X >= X && p.X < X + W && p.Y >= Y && p.Y < Y + H;
    }
    private static Region Row(int i) => new(247, 192 + i * 82, 269, 74);
    private static readonly Region Make = new(553, 460, 215, 48),
        MakeAll = new(780, 460, 250, 48), Close = new(965, 114, 65, 34);
    private bool _hideHud;
    private int _hover = -1;
    private int Hit(Vector2 point)
    {
        var size = _window.Size;
        if (size.X <= 0 || size.Y <= 0) return -1;
        point *= new Vector2(1280f / size.X, 720f / size.Y);
        for (int i = 0; i < Recipe.Book.Count; i++)
            if (Row(i).Contains(point)) return i;
        return Make.Contains(point) ? 10 : MakeAll.Contains(point) ? 11 : Close.Contains(point) ? 12 : -1;
    }

    private OverlayVertex[] BuildHud()
    {
        if (_hideHud && !_workshop) return [];
        var data = new List<OverlayVertex>(_workshop ? 24576 : 6144);
        PlayerInventory bag = _world.Inventory;

        void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Vector3 color, float opacity, float surface = 0)
        {
            OverlayVertex Point(Vector2 p, float u, float v) =>
                new(new Vector2(p.X / 640f - 1, p.Y / 360f - 1), color, new(u,v,surface,opacity));
            var first = Point(a,0,1);
            var third = Point(c,1,0);
            data.Add(first); data.Add(Point(b,1,1)); data.Add(third);
            data.Add(first); data.Add(third); data.Add(Point(d,0,0));
        }
        void Box(int x, int y, int w, int h, Vector3 color, float alpha = 1)
        {
            if (w > 0 && h > 0) Quad(new(x,y), new(x+w,y), new(x+w,y+h), new(x,y+h), color, alpha);
        }
        void Tile(Region r, Vector3 color, float alpha = 1, int bevel = 6)
        {
            int x = r.X, y = r.Y, w = r.W, h = r.H;
            Box(x+bevel,y,w-2*bevel,h,color,alpha);
            Quad(new(x,y+bevel),new(x+bevel,y),new(x+bevel,y+h),new(x,y+h-bevel),color,alpha);
            Quad(new(x+w-bevel,y),new(x+w,y+bevel),new(x+w,y+h-bevel),new(x+w-bevel,y+h),color,alpha);
        }
        void Label(string text, int x, int y, Vector3 tint, int scale = 2)
        {
            foreach (char letter in text.ToUpperInvariant())
            {
                int index = Alphabet.IndexOf(letter);
                if (index >= 0)
                {
                    for (int col = 0; col < 5; col++)
                    {
                        int mask = Font[index][col];
                        for (int row = 0; row < 7;)
                        {
                            if ((mask & (1 << row)) == 0) { row++; continue; }
                            int begin = row++;
                            while (row < 7 && (mask & (1 << row)) != 0) row++;
                            Box(x+col*scale,y+begin*scale,scale,(row-begin)*scale,tint);
                        }
                    }
                }
                x += scale*6;
            }
        }
        void Cube(BlockType block, int x, int y, int r, float alpha = 1)
        {
            Vector2 mid = new(x,y);
            Vector2 a = new(-r,-r*.5f), b = new(r,-r*.5f), down = new(0,r);
            float side = BlockCatalog.Surface(block,false);
            Quad(mid+a+b,mid+b,mid,mid+a,BlockCatalog.ColorFor(block,true,1),alpha,BlockCatalog.Surface(block,true));
            Quad(mid+a,mid,mid+down,mid+a+down,BlockCatalog.ColorFor(block,false,.91f),alpha,side);
            Quad(mid,mid+b,mid+b+down,mid+down,BlockCatalog.ColorFor(block,false,.69f),alpha,side);
        }
        void Button(Region rect, int id, string title, bool enabled)
        {
            bool hot = id == _hover;
            Vector3 fill = !enabled ? Steel : hot ? Paper : id == 10 ? Mint : Active;
            Tile(rect,fill);
            Label(title,rect.X+(rect.W-title.Length*12)/2,rect.Y+(rect.H-14)/2,
                !enabled ? Muted : hot || id == 10 ? Deep : Mint);
        }

        if (_workshop)
        {
            Box(0,0,1280,720,Deep,.55f);
            Tile(new(221,99,838,456),Deep,.45f,16);
            Tile(new(221,91,838,456),Ink,1,16);
            Tile(new(247,114,34,34),Mint);
            Box(255,128,18,5,Deep);
            Box(262,121,4,19,Deep);
            Label("Workshop",296,121,Paper,3);
            Button(Close,12,"ESC",true);
            Box(247,165,783,1,Steel);
            for (int i=0; i<Recipe.Book.Count; i++)
            {
                Recipe recipe = Recipe.Book[i];
                Region row = Row(i);
                bool chosen = _recipe == i;
                int y = row.Y;
                Tile(row,chosen ? Active : _hover==i ? Steel : Deep);
                if (chosen) Box(247,y+13,4,48,Mint);
                Label($"{i+1}",262,y+30,chosen ? Mint : Muted);
                Cube(recipe.Output,314,y+37,23);
                Label(recipe.Output.ToString(),355,y+16,Paper);
                int available = bag.AvailableBatches(recipe);
                Label(available>0 ? $"{available} READY" : "UNAVAILABLE",355,y+43,
                    available>0 ? Mint : Muted);
            }

            Recipe selected = Recipe.Book[_recipe];
            int batches = bag.AvailableBatches(selected);
            Tile(new(553,192,477,94),Steel);
            Cube(selected.Output,608,239,38);
            Label($"{selected.Output}  +{selected.Yield}",669,211,Paper,3);
            Label($"Stored  {bag.GetCount(selected.Output)} / {PlayerInventory.MaximumStackSize}",669,250,Muted);
            Label("Materials",555,307,Muted);
            Label("Have / Need",890,307,Muted);
            for (int i=0; i<selected.Costs.Length; i++)
            {
                Ingredient cost = selected.Costs[i];
                int owned = bag.GetCount(cost.Block);
                int y = 350+i*38;
                Cube(cost.Block,571,y,14);
                Label(cost.Block.ToString(),600,y-7,Paper);
                Box(733,y-2,129,5,Steel);
                var color = owned>=cost.Quantity ? Mint : Amber;
                Box(733,y-2,129*Math.Min(owned,cost.Quantity)/cost.Quantity,5,color);
                Label($"{owned,2} / {cost.Quantity}",922,y-7,color);
            }
            Button(Make,10,"Make   [Enter]",batches>0);
            Button(MakeAll,11,$"Make all  +{batches*selected.Yield}",batches>0);
            bool full = bag.GetCount(selected.Output)+selected.Yield>PlayerInventory.MaximumStackSize;
            Label(batches>0 ? "Shift + Enter   Make all" : full ? "Output full" : "Need materials",
                555,520,batches>0 ? Muted : Amber);
        }
        else
        {
            for (int i=0; i<2; i++)
            {
                int r=2-i;
                Vector3 color=i==0 ? Deep : Paper;
                foreach (int d in new[] {-11,4})
                {
                    Box(640+d,360-r,7,2*r,color);
                    Box(640-r,360+d,2*r,7,color);
                }
            }
            Box(639,359,2,2,Mint);
            Tile(new(22,22,263,40),Ink,.89f);
            Box(37,38,8,8,Mint);
            Label(_isFlying ? "Fly" : "Walk",55,35,Paper);
            Box(118,32,1,20,Muted,.5f);
            Tile(new(134,29,26,26),Steel,1,4);
            Label("E",142,35,Mint);
            Label("Workshop",172,35,Paper);
        }
        string caption = _notice ?? $"{SelectedBlock}   {bag.SelectedCount} / {PlayerInventory.MaximumStackSize}";
        int half = caption.Length*6+17;
        Tile(new(640-half,563,2*half,32),Ink,.94f);
        Label(caption,641-caption.Length*6,572,_notice==null ? Paper : Amber);

        // Group the four crafted materials separately from natural resources.
        for (int i=0; i<PlayerInventory.SlotCount; i++)
        {
            int count=bag.GetCount(i);
            bool chosen=bag.SelectedSlot==i;
            int x=228+i*68+(i>=8 ? 12 : 0);
            int y=chosen ? 603 : 611;
            if (chosen) Tile(new(x-2,y-2,68,94),Mint);
            Tile(new(x,y,64,90),chosen ? Active : Ink,chosen ? 1 : .91f);
            Label("1234567890-="[i].ToString(),x+6,y+7,chosen ? Mint : Muted);
            Cube(PlayerInventory.GetBlockType(i),x+34,y+39,chosen ? 23 : 20,count>0 || chosen ? 1 : .47f);
            string digits=count.ToString();
            Label(digits,x+33-6*digits.Length,y+65,count>0 ? Paper : Muted);
            Box(x+7,y+83,50,3,Deep);
            Box(x+7,y+83,(count*50+PlayerInventory.MaximumStackSize-1)/PlayerInventory.MaximumStackSize,3,chosen ? Mint : Muted);
        }
        if (data.Count>HudCapacity) throw new InvalidOperationException("HUD too large.");
        return data.ToArray();
    }
}
