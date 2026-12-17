using System.Numerics;
using OpenBlock.World;

// Synthetic pools straddle the boundary between chunks -1 and 0.
const int waterline = 50;
int passed = 0;
foreach (int fps in new[] { 10, 30, 60, 144 })
{
    foreach (int depth in new[] { 1, 5 })
    {
        foreach (int height in new[] { 0, 1, 2 })
            CheckBank(fps, depth, height, 6);
        CheckBank(fps, depth, 1, 2);
        CheckBank(fps, depth, 1, 3);
        CheckRoundTrip(fps, depth);
    }
    CheckFloat(fps);
    foreach (var dir in new[]{Vector3.UnitX,-Vector3.UnitX,Vector3.UnitZ,-Vector3.UnitZ,
                              Vector3.UnitX+Vector3.UnitZ,-Vector3.UnitX-Vector3.UnitZ})
        CheckEdge(fps,dir);
}
Console.WriteLine($"Passed {passed} movement scenarios.");

void CheckEdge(int fps, Vector3 direction)
{
    var world = new VoxelWorld(9701);
    world.SetBlock(-1,waterline-1,-1,BlockType.Stone);
    var body = new PlayerMovement(world);
    Vector3 start = new(-.5f, waterline + PlayerMovement.EyeHeight, -.5f);
    Vector3 eye = start;
    for (int i=0;i<fps*2;i++)
        body.Move(ref eye,direction,false,true,1f/fps,careful:true);
    if (Math.Abs(Feet(eye))>.002f || Vector3.Distance(eye,start)<.7f || body.Collides(eye))
        throw new Exception($"Edge guard failed at {fps} fps, {direction}, {eye}");
    Vector3 takeoff=eye;
    for (int i=0;i<fps;i++)
        body.Move(ref eye,direction,false,false,1f/fps);
    if (Feet(eye)>-1) throw new Exception("Guard stuck after key release");
    eye=takeoff;
    body.Reset();
    for (int i=0;i<fps;i++)
        body.Move(ref eye,direction,i==0,false,1f/fps,careful:true);
    if (Feet(eye)>-1 || Vector3.Distance(eye,takeoff)<2) throw new Exception("Jump from ledge blocked");
    passed++;
}

static PlayerMovement Pool(int depth, int height, int roof)
{
    var world = new VoxelWorld(9701);
    for (int x = -5; x < 6; x++)
    for (int z = -1; z < 2; z++)
    for (int y = waterline - depth - 1; y < VoxelChunk.Height; y++)
    {
        bool solid = y < waterline - depth || (x >= 0 && y < waterline + height) || y == waterline + roof;
        world.SetBlock(x, y, z, solid ? BlockType.Stone :
            y < waterline ? BlockType.Water : BlockType.Air);
    }
    return new PlayerMovement(world);
}

static float Feet(Vector3 eye) => eye.Y - PlayerMovement.EyeHeight - waterline;

void CheckBank(int fps, int depth, int height, int roof)
{
    string name = $"{fps} fps, depth {depth}, bank {height}, roof {roof}";
    var body = Pool(depth, height, roof);
    Vector3 eye = new(-2.5f, waterline + Math.Min(roof - .5f, 5f), .5f);
    bool entered = false, crossed = false;
    float peak = float.NegativeInfinity;
    for (int i = 0; i < fps * 5; i++)
    {
        bool swim = i >= fps;
        body.Move(ref eye, swim ? Vector3.UnitX : Vector3.Zero, swim, false, 1f / fps);
        if (body.Collides(eye)) throw new Exception($"Clipped a solid block, {name}");
        entered |= Feet(eye) < -.8f;
        if (swim) peak = MathF.Max(peak, Feet(eye));
        if (eye.X > .5f) { crossed = true; break; }
    }
    bool reachable = height <= 1 && roof - height >= 2;
    if (!entered || crossed != reachable || (!reachable && peak > 0))
        throw new Exception($"Unexpected shore result, {name}, peak {peak}, X {eye.X}");
    passed++;
}

void CheckFloat(int fps)
{
    var body = Pool(5, 1, 6);
    Vector3 eye = new(-2.5f, waterline - 2f, .5f);
    for (int i = 0; i < 3 * fps; i++)
    {
        body.Move(ref eye, Vector3.Zero, true, false, 1f / fps);
        if (i >= fps * 2 && (Feet(eye) < -.6f || Feet(eye) > -.5f))
            throw new Exception($"Unstable float at {fps} fps");
    }
    body.Move(ref eye, Vector3.Zero, false, false, 1f / fps);
    float peak = -1;
    for (int i = 0; i < fps; i++)
    {
        body.Move(ref eye, Vector3.Zero, i == 0, false, 1f / fps);
        peak = MathF.Max(peak, Feet(eye));
    }
    if (peak < 1 || peak >= 1.5f) throw new Exception($"Surface jump at {fps} fps peaked at {peak}");
    passed++;
}

void CheckRoundTrip(int fps, int depth)
{
    var body = Pool(depth, 1, 6);
    Vector3 eye = new(.6f, waterline + 1 + PlayerMovement.EyeHeight, .5f);
    bool entered = false;
    for (int i = 0; i < fps * 6; i++)
    {
        Vector3 direction = entered ? Vector3.UnitX : eye.X > -2 ? -Vector3.UnitX : Vector3.Zero;
        body.Move(ref eye, direction, i == 0 || entered, false, 1f / fps);
        if (body.Collides(eye)) throw new Exception($"Round trip collision at {fps} fps");
        entered |= Feet(eye) < -.8f;
        if (entered && eye.X > .6f) break;
    }
    if (!entered || eye.X <= .6f) throw new Exception($"Round trip failed at {fps} fps, depth {depth}");
    for (int i = 0; i < fps; i++) body.Move(ref eye, Vector3.Zero, false, false, 1f / fps);
    if (MathF.Abs(Feet(eye)-1f) > .002f) throw new Exception("Did not land on the bank");
    passed++;
}
