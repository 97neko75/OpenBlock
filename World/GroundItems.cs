using System.Numerics;
using System.Text.Json.Serialization;

namespace OpenBlock.World;

internal readonly record struct GroundItem(ItemStack Stack, float X, float Y, float Z,
    float Vx, float Vy, float Vz, float Cooldown)
{
    [JsonIgnore] internal Vector3 Center => new(X,Y,Z);
    [JsonIgnore] internal bool Valid => Stack.Count is >= 1 and <= PlayerInventory.MaximumStackSize &&
        PlayerInventory.Stackable(Stack.Block) && Math.Abs(X) <= 4100000 && Math.Abs(Z) <= 4100000 &&
        Y is >= 0 and <= VoxelChunk.Height + 20 && Math.Abs(Vx) <= 8 && Math.Abs(Vz) <= 8 && Math.Abs(Vy) <= 20 && Cooldown is >= 0 and <= 2;
}

public sealed partial class PlayerInventory
{
    internal ItemStack TakeDrop(int slot, bool whole)
    {
        if (!Carried.IsEmpty || (uint)slot >= SlotCount || _slots[slot].IsEmpty) return default;
        var stack = _slots[slot];
        int count = whole ? stack.Count : 1;
        _slots[slot] = stack.Remove(count);
        return new(stack.Block,count);
    }

    internal int PickUp(ItemStack stack) =>
        !Carried.IsEmpty ? 0 : stack.Count - Insert(_slots,stack.Block,stack.Count);
}

public sealed partial class VoxelWorld
{
    internal const int MaxDrops = 512;
    internal List<GroundItem> Drops { get; } = new();
    private float _mergeDelay;
    private const float Half = .14f;

    private BlockType At(Vector3 p) => GetBlock((int)MathF.Floor(p.X),(int)MathF.Floor(p.Y),(int)MathF.Floor(p.Z));

    private bool Blocked(Vector3 p)
    {
        if (p.Y < Half) return true;
        for (int x=(int)MathF.Floor(p.X-Half); x<=(int)MathF.Floor(p.X+Half); x++)
        for (int z=(int)MathF.Floor(p.Z-Half); z<=(int)MathF.Floor(p.Z+Half); z++)
        for (int y=(int)MathF.Floor(p.Y-Half); y<=(int)MathF.Floor(p.Y+Half); y++)
            if (BlockCatalog.Get(GetBlock(x,y,z)).IsOpaque) return true;
        return false;
    }

    internal bool Throw(int slot, bool whole, Vector3 eye, Vector3 forward)
    {
        var p = eye - Vector3.UnitY*.20f;
        if (Drops.Count >= MaxDrops || Blocked(p) || MathF.Abs(p.X)>4000000 || MathF.Abs(p.Z)>4000000) return false;
        var stack = Inventory.TakeDrop(slot,whole);
        if (stack.IsEmpty) return false;
        var speed = forward*4f + Vector3.UnitY*1.65f;
        Drops.Add(new(stack,p.X,p.Y,p.Z,speed.X,speed.Y,speed.Z,1.1f));
        return true;
    }

    private bool ClearLine(Vector3 a, Vector3 b)
    {
        int n = (int)MathF.Ceiling(Vector3.Distance(a,b)*8);
        for (int i=1;i<n;i++)
            if (BlockCatalog.Get(At(Vector3.Lerp(a,b,(float)i/n))).IsOpaque) return false;
        return true;
    }

    // Move in substeps, limiting each axis to less than one voxel even on a slow frame.
    internal int AdvanceDrops(Vector3 eye, float elapsed)
    {
        if (Drops.Count == 0 || elapsed <= 0) return 0;
        int picked = 0;
        int steps = Math.Max(1,(int)MathF.Ceiling(elapsed*60));
        float dt = elapsed/steps;
        _mergeDelay -= elapsed;
        bool merge = _mergeDelay <= 0;
        if (merge) _mergeDelay = .35f;
        for (int i = Drops.Count-1; i >= 0; i--)
        {
            var drop = Drops[i];
            if (Math.Abs(eye.X-drop.X)>32 || Math.Abs(eye.Z-drop.Z)>32) continue;
            Vector3 p = drop.Center;
            // A player may have built directly over a resting stack.
            while (p.Y < VoxelChunk.Height+1 && Blocked(p)) p.Y += .25f;
            float vx=drop.Vx, vy=drop.Vy, vz=drop.Vz;
            for (int step=0;step<steps;step++)
            {
                bool wet = At(p) is BlockType.Water or BlockType.Flow;
                vy = wet ? Math.Min(1.6f, Math.Max(-2,vy)+9*dt) : Math.Max(-18,vy-18*dt);
                var next = p with { X=p.X+vx*dt };
                if (vx != 0 && Blocked(next)) vx=0; else p=next;
                next = p with { Z=p.Z+vz*dt };
                if (vz != 0 && Blocked(next)) vz=0; else p=next;
                next = p with { Y=p.Y+vy*dt };
                bool resting = Blocked(next);
                if (resting)
                {
                    float y = vy < 0 ? MathF.Floor(next.Y-Half)+1+Half+.001f : MathF.Floor(next.Y+Half)-Half-.001f;
                    p.Y = Math.Max(Half,y);
                    vy = 0;
                }
                else p=next;
                float friction = MathF.Exp(-dt * (resting ? 12f : wet ? 4f : .9f));
                vx *= friction; vz *= friction;
                if (Math.Abs(vx)<.01f) vx=0;
                if (Math.Abs(vz)<.01f) vz=0;
            }
            float wait = Math.Max(0,drop.Cooldown-elapsed);
            var stack = drop.Stack;
            var nearest = eye with { Y = Math.Clamp(p.Y,eye.Y-PlayerMovement.EyeHeight,eye.Y) };
            if (wait == 0 && Vector3.DistanceSquared(nearest,p)<1.35f*1.35f && ClearLine(nearest,p))
            {
                int n = Inventory.PickUp(stack);
                picked += n;
                stack = stack.Remove(n);
            }
            if (merge && wait==0 && !stack.IsEmpty)
            {
                for (int j=0;j<i && !stack.IsEmpty;j++)
                {
                    var other = Drops[j];
                    if (other.Cooldown>0 || other.Stack.Block!=stack.Block || other.Stack.Count==64 ||
                        Vector3.DistanceSquared(other.Center,p)>.36f || !ClearLine(other.Center,p)) continue;
                    int n = Math.Min(stack.Count,other.Stack.RoomFor(stack.Block));
                    Drops[j] = other with { Stack=new(stack.Block,other.Stack.Count+n) };
                    stack = stack.Remove(n);
                }
            }
            if (stack.IsEmpty) Drops.RemoveAt(i);
            else Drops[i] = new(stack,p.X,p.Y,p.Z,vx,vy,vz,wait);
        }
        return picked;
    }
}
