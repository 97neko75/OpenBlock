using System.Numerics;
using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private const int HudCapacity = 131072;
    private static Vector3 Rgb(int hex) =>
        new Vector3(hex >> 16, (hex >> 8) & 255, hex & 255) / 255f;

    private static readonly Vector3 Ink = Rgb(0x101e2b), Deep = Rgb(0x091621),
        Paper = Rgb(0xf5f4df), Mint = Rgb(0x63ebc9), Amber = Rgb(0xffbe79),
        Muted = Rgb(0xa7bfca), Steel = Rgb(0x243b4c), Active = Rgb(0x165047);

    // Each column stores seven pixels, starting at the top.
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ+-=/[]:<>._!?";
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
        [20,20,20,20,20],[96,16,8,4,3],[0,127,65,65,0],[0,65,65,127,0],
        [0,0,36,0,0],[8,20,34,65,0],[0,65,34,20,8],[0,96,96,0,0],
        [64,64,64,64,64],[0,0,95,0,0],[2,1,81,9,6]
    ];

    private readonly record struct Region(int X, int Y, int W, int H)
    {
        public bool Contains(Vector2 p) => p.X >= X && p.X < X + W && p.Y >= Y && p.Y < Y + H;
    }
    private bool _hideHud;

    private void BuildHud()
    {
        _overlayVertices.Clear();
        if (_guide) DrawGuide();
        else if (_consoleOpen) DrawCommands();
        else if (_survey != null) DrawSurvey();
        else if (_packOpen) DrawBackpack();
        else if (!_hideHud) DrawGameHud();
        if (_overlayVertices.Count > HudCapacity) throw new InvalidOperationException("HUD too large.");
    }

    private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Vector3 color, float opacity, float surface = 0)
    {
        OverlayVertex Point(Vector2 p, float u, float v) =>
            new(new Vector2(p.X / 640f - 1, p.Y / 360f - 1), color, new(u,v,surface,opacity));
        var first = Point(a,0,1);
        var third = Point(c,1,0);
        _overlayVertices.Add(first); _overlayVertices.Add(Point(b,1,1)); _overlayVertices.Add(third);
        _overlayVertices.Add(first); _overlayVertices.Add(third); _overlayVertices.Add(Point(d,0,0));
    }
    private void Box(int x, int y, int w, int h, Vector3 color, float alpha = 1)
    {
        if (w > 0 && h > 0) Quad(new(x,y), new(x+w,y), new(x+w,y+h), new(x,y+h), color, alpha);
    }
    private void Tile(Region r, Vector3 color, float alpha = 1, int bevel = 6)
    {
        int x = r.X, y = r.Y, w = r.W, h = r.H;
        Box(x+bevel,y,w-2*bevel,h,color,alpha);
        Quad(new(x,y+bevel),new(x+bevel,y),new(x+bevel,y+h),new(x,y+h-bevel),color,alpha);
        Quad(new(x+w-bevel,y),new(x+w,y+bevel),new(x+w,y+h-bevel),new(x+w-bevel,y+h),color,alpha);
    }
    private void Label(string text, int x, int y, Vector3 tint, int scale = 2)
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
    private void Cube(BlockType block, int x, int y, int r, float alpha = 1)
    {
        Vector2 mid = new(x,y);
        Vector2 a = new(-r,-r*.5f), b = new(r,-r*.5f), down = new(0,r);
        float side = BlockCatalog.Surface(block,false);
        Quad(mid+a+b,mid+b,mid,mid+a,BlockCatalog.ColorFor(block,true,1),alpha,BlockCatalog.Surface(block,true));
        Quad(mid+a,mid,mid+down,mid+a+down,BlockCatalog.ColorFor(block,false,.91f),alpha,side);
        Quad(mid,mid+b,mid+b+down,mid+down,BlockCatalog.ColorFor(block,false,.69f),alpha,side);
    }
    private void Button(Region rect, int id, string title, bool enabled)
    {
        bool hot = id == _hover;
        Vector3 fill = !enabled ? Steel : hot ? Paper : id == MakeId ? Mint : Active;
        Tile(rect,fill);
        Label(title,rect.X+(rect.W-title.Length*12)/2,rect.Y+(rect.H-14)/2,
            !enabled ? Muted : hot || id == MakeId ? Deep : Mint);
    }

    private void DrawSurvey()
    {
        if (_survey == null) return;
        Box(0,0,1280,720,Deep,.64f);
        Tile(new(163,72,954,584),Deep,.5f,18);
        Tile(new(163,64,954,584),Ink,1,18);
        Box(184,96,528,528,Steel);
        for (int z=0; z<MapWidth; z++)
        for (int x=0; x<MapWidth; x++)
        {
            Box(Chart.X+x*CellPixels,Chart.Y+z*CellPixels,
                CellPixels,CellPixels,_survey[x,z].Color);
        }
        void Marker(BlockPosition? mark, Vector3 color, string name, int y)
        {
            Tile(new(744,y,14,14),color,1,4);
            Label(name,770,y,color);
            if (mark is not { } p)
            {
                Label("-",770,y+24,Muted);
                return;
            }
            int dx=p.X-_mapX, dz=p.Z-_mapZ;
            int x=Chart.X+CellPixels/2+Math.Clamp(dx,0,MapWidth-1)*CellPixels;
            int z=Chart.Y+CellPixels/2+Math.Clamp(dz,0,MapWidth-1)*CellPixels;
            bool off=(uint)dx>=MapWidth || (uint)dz>=MapWidth;
            Tile(new(x-9,z-9,18,18),Deep,1,6);
            Tile(new(x-6,z-6,12,12),color,1,4);
            if (off) Box(x-3,z-3,6,6,Deep);
            Label($"{p.X} / {p.Y} / {p.Z}",770,y+24,Paper);
        }
        foreach (var pair in _world.Crates)
        {
            int dx=pair.Key.X-_mapX, dz=pair.Key.Z-_mapZ;
            if ((uint)dx>=MapWidth || (uint)dz>=MapWidth || !pair.Value.Any(item=>!item.IsEmpty)) continue;
            int x=Chart.X+dx*CellPixels, z=Chart.Y+dz*CellPixels;
            Box(x-2,z-2,12,12,Deep);
            Box(x,z,8,8,Amber);
            Box(x+2,z+2,4,4,Deep);
        }
        int stacks = 0;
        Vector3 violet = Rgb(0xd4a6ff);
        foreach (var item in _world.Drops)
        {
            int dx=(int)MathF.Floor(item.X)-_mapX, dz=(int)MathF.Floor(item.Z)-_mapZ;
            if ((uint)dx>=MapWidth || (uint)dz>=MapWidth) continue;
            int x=Chart.X+dx*CellPixels, z=Chart.Y+dz*CellPixels;
            Tile(new(x-1,z-1,10,10),Deep,1,4);
            Tile(new(x+1,z+1,6,6),violet,1,2);
            stacks++;
        }
        Label("FIELD MAP",744,106,Paper,3);
        Label("65 X 65    NORTH UP",744,145,Muted);
        Box(744,178,336,1,Steel);
        Marker(new((int)MathF.Floor(_cameraPosition.X),(int)MathF.Floor(_cameraPosition.Y),
            (int)MathF.Floor(_cameraPosition.Z)),Paper,"YOU   X / Y / Z",201);
        Marker(_world.Beacon,Amber,"HOME LIGHT",267);
        Marker(_world.Pin,Coral,"PIN",333);
        Marker(_echo,Mint,"ORE SIGNAL",399);
        Vector2 center=new(Chart.X+Chart.W/2,Chart.Y+Chart.H/2);
        Vector2 dir=new(MathF.Cos(_cameraYaw),MathF.Sin(_cameraYaw));
        Vector2 side=new(-dir.Y,dir.X);
        void Arrow(float r, Vector3 tint) => Quad(center+dir*r,center-dir*r*.6f+side*r*.65f,
            center-dir*r*.3f,center-dir*r*.6f-side*r*.65f,tint,1);
        Arrow(16,Deep);
        Arrow(12,Paper);
        Box(744,464,336,1,Steel);
        Label("LEFT CLICK   SET PIN",744,488,Coral);
        Label("RIGHT CLICK  CLEAR PIN",744,518,Paper);
        Label("M / ESC      RETURN",744,548,Paper);
        Label("SQUARE  STORED GOODS",744,582,Amber);
        Label($"DOT     DROPPED STACKS {stacks}",744,605,violet);
    }

    private void DrawGameHud()
    {
        DrawBuildPreview();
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
        Label(_isFlying ? "Fly" : _careful ? "Edge" : "Walk",55,35,_careful && !_isFlying ? Amber : Paper);
        Box(118,32,1,20,Muted,.5f);
        Tile(new(134,29,26,26),Steel,1,4);
        Label("E",142,35,Mint);
        Label("Backpack",172,35,Paper);
        Tile(new(22,69,320,32),Ink,.89f);
        Label("M MAP  Q ORE  / CMD  F2",32,78,Muted);
        DrawObjectives();
        DrawStatus();
        var clock = _world.Clock;
        string time = $"DAY {clock.DayNumber}   {clock.Minute / 60:D2}:{clock.Minute % 60:D2}";
        int left = 1258 - time.Length * 12 - 60;
        Tile(new(left,22,1258-left,40),Ink,.89f);
        bool day = clock.Minute is >= 360 and < 1080;
        Tile(new(left+14,33,18,18),day ? Amber : Mint,1,5);
        if (!day) Tile(new(left+20,30,15,15),Ink,1,5);
        Label(time,left+44,35,Paper);
        string route = Route();
        if (route.Length != 0)
        {
            int width = route.Length*12 + 36;
            Tile(new(640-width/2,22,width,40),Ink,.93f);
            Label(route,641-route.Length*6,35,_echo.HasValue ? Mint : _world.Pin.HasValue ? Coral : Amber);
        }
        if (_coordinates)
        {
            string coords = Coordinates();
            Tile(new(22,108,coords.Length*12+28,32),Ink,.9f);
            Label(coords,36,117,Paper);
        }
        var bag = _world.Inventory;
        if (_cursorCaptured && TryRaycast(6,out var seed) &&
            _world.Plants.TryGetValue(new(seed.X,seed.Y,seed.Z),out var plant))
        {
            int seconds=(int)Math.Clamp(Math.Ceiling((plant.Due-_world.Clock.Days)*WorldClock.SecondsPerDay),0,120);
            string status=plant.Mature ? "READY" : seconds>0 ? $"{seconds} S" : "CHECK SPACE";
            string info=$"P  {status}    SHIFT P  AUTO {(plant.Automatic?"ON":"OFF")}";
            int w=info.Length*12+32;
            Tile(new(640-w/2,526,w,38),Ink,.92f);
            Label(info,641-info.Length*6,534,Paper);
            Box(656-w/2,554,w-32,4,Steel);
            Box(656-w/2,554,(w-32)*(120-seconds)/120,4,Mint);
        }
        else if (SelectedBlock == BlockType.Lantern)
        {
            Tile(new(480,533,320,30),Ink,.88f);
            Label("R  MARK LIGHT    T  REST",497,541,Amber);
        }
        string? caption = _notice ?? (bag.SelectedCount > 0 ? BlockCatalog.Get(SelectedBlock).Name : null);
        if (caption != null)
        {
            int half = caption.Length*6+17;
            Tile(new(640-half,574,2*half,32),Ink,.94f);
            Label(caption,641-caption.Length*6,583,_notice==null ? Paper : Amber);
        }

        // Empty slots are transparent wells without item silhouettes or zero counts.
        Tile(new(313,622,654,78),Deep,.78f,11);
        for (int i=0; i<PlayerInventory.HotbarSize; i++)
        {
            bool selected = bag.SelectedSlot == i;
            DrawSlot(i, new(319 + i*72, selected ? 620 : 628, 66, 66), false);
        }
    }
}
