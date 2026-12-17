using System.Numerics;

namespace OpenBlock.World;

// Positions are measured at eye level. Only the walking mode uses this controller.
internal sealed class PlayerMovement(VoxelWorld world)
{
    public const float Radius = .30f;
    public const float EyeHeight = 1.62f;
    public const float HeadClearance = .18f;
    private const float Edge = .001f;
    private const float Gravity = 24f;
    private const float SwimDepth = .55f;
    private const float ShoreClearance = 1.25f;
    private float _verticalVelocity;
    private bool _waterJump;
    private bool _jumpHeld;

    public void Reset()
    {
        _verticalVelocity = 0;
        _waterJump = _jumpHeld = false;
    }

    public void Move(ref Vector3 eye, Vector3 direction, bool jump, bool sprint, float seconds, bool careful = false)
    {
        if (direction.LengthSquared() > 0) direction = Vector3.Normalize(direction);
        // Sample water and contacts throughout a long frame, including the instant of entry.
        int steps = Math.Max(1, (int)MathF.Ceiling(seconds * 60f));
        float dt = seconds / steps;
        for (int i = 0; i < steps; i++)
        {
            float depth = WaterDepth(eye);
            if (depth <= 0 || _verticalVelocity <= 0) _waterJump = false;
            bool swimming = depth > 0 && !_waterJump;
            // Guard just the grounded step. Holding C in mid-air must not stop a fall or a swim.
            bool guard = careful && !swimming && !jump && _verticalVelocity <= 0 && Supported(eye);
            float speed = swimming ? 3f : guard ? 1.5f : sprint ? 7.5f : 4.5f;
            Vector3 delta = direction * (speed * dt);
            Vector3 requested = eye + delta;
            bool blocked = MoveHorizontally(ref eye, delta, guard);

            // Holding jump floats in open water. Kick off when pushing against a bank
            // or pressing jump again at the surface. Keep the impulse until feet clear.
            if (swimming && jump && depth <= .8f &&
                (!_jumpHeld || (blocked && _verticalVelocity >= 0 && CanReachBank(eye, requested, depth))))
            {
                _verticalVelocity = MathF.Sqrt(2 * Gravity * (depth + ShoreClearance));
                _waterJump = true;
            }

            if (swimming && !_waterJump)
            {
                _verticalVelocity = MathF.Max(_verticalVelocity, -5f);
                if (jump)
                {
                    float riseLimit = Math.Clamp((depth - SwimDepth) * 10f, 0f, 4.5f);
                    _verticalVelocity = MathF.Min(_verticalVelocity + 14f * dt, riseLimit);
                }
                else _verticalVelocity = MathF.Max(_verticalVelocity - 7f * dt, -5f);
            }
            else
            {
                if (!_waterJump && jump && _verticalVelocity <= 0 &&
                    Supported(eye))
                    _verticalVelocity = 8f;
                _verticalVelocity = MathF.Max(_verticalVelocity - Gravity * dt, -32f);
            }
            MoveVertically(ref eye, _verticalVelocity * dt);
            _jumpHeld = jump;
        }
    }

    private float WaterDepth(Vector3 eye)
    {
        int x = (int)MathF.Floor(eye.X), z = (int)MathF.Floor(eye.Z);
        float feet = eye.Y - EyeHeight;
        int y = (int)MathF.Floor(feet + Edge);
        // Only the top layer needs an exact depth. A submerged waist is always deep.
        if (world.GetBlock(x, y + 1, z) is BlockType.Water or BlockType.Flow) return y + 2 - feet;
        return world.GetBlock(x, y, z) is BlockType.Water or BlockType.Flow ? y + 1 - feet : 0;
    }

    private bool CanReachBank(Vector3 eye, Vector3 requested, float depth)
    {
        // Test free space at a level bank or one block above it. This only permits
        // a jump. Every part of the actual movement still goes through collision.
        requested.Y += depth;
        if (Collides(requested)) requested.Y += 1;
        return !Collides(requested) && !Collides(eye with { Y = requested.Y });
    }

    private bool Supported(Vector3 eye) => Collides(eye - Vector3.UnitY * .04f);

    private bool MoveHorizontally(ref Vector3 eye, Vector3 delta, bool guard)
    {
        bool blocked = false;
        if (delta.X != 0)
        {
            Vector3 next = eye with { X = eye.X + delta.X };
            if (Collides(next) || (guard && !Supported(next))) blocked = true;
            else eye = next;
        }
        if (delta.Z != 0)
        {
            Vector3 next = eye with { Z = eye.Z + delta.Z };
            if (Collides(next) || (guard && !Supported(next))) blocked = true;
            else eye = next;
        }
        return blocked;
    }

    private void MoveVertically(ref Vector3 eye, float dy)
    {
        if (dy == 0) return;
        // At 60 Hz or faster each axis travels less than one block per step.
        Vector3 next = eye with { Y = eye.Y + dy };
        if (Collides(next))
        {
            next.Y = dy < 0
                ? MathF.Floor(next.Y - EyeHeight + Edge) + 1 + EyeHeight
                : MathF.Floor(next.Y + HeadClearance - Edge) - HeadClearance;
            _verticalVelocity = 0;
        }
        eye.Y = MathF.Max(next.Y, EyeHeight + 1f);
    }

    internal bool Collides(Vector3 eye)
    {
        int minX = (int)MathF.Floor(eye.X - Radius + Edge);
        int maxX = (int)MathF.Floor(eye.X + Radius - Edge);
        int minY = (int)MathF.Floor(eye.Y - EyeHeight + Edge);
        int maxY = (int)MathF.Floor(eye.Y + HeadClearance - Edge);
        int minZ = (int)MathF.Floor(eye.Z - Radius + Edge);
        int maxZ = (int)MathF.Floor(eye.Z + Radius - Edge);
        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        for (int x = minX; x <= maxX; x++)
            if (BlockCatalog.Get(world.GetBlock(x, y, z)).IsOpaque) return true;
        return false;
    }
}
