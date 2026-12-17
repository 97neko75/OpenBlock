using System.Numerics;
using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private BlockPosition? _echo;
    private double _echoSeconds, _nextHud;
    private bool _coordinates;
    private string _lastRoute = "", _lastPosition = "";
    private int _lastMinute = -1;

    private void AdvanceExploration(double elapsed)
    {
        if (_world.Connection != null) return;
        var sim=_world.Simulation;
        sim.Advance(elapsed,_cameraPosition,_isFlying,WouldIntersectPlayer);
        var edits=sim.Drain();
        if (edits.Length>0) RefreshBatch(edits);
        UpdatePlants(elapsed);
        _dirty = true;
        _echoSeconds -= elapsed;
        if (_echoSeconds <= 0) _echo = null;
        _nextHud -= elapsed;
        if (_nextHud > 0 || _hideHud) return;
        _nextHud = .15;
        string route = Route();
        string position = Coordinates();
        int minute = _world.Clock.Minute;
        if (_lastMinute == minute && route == _lastRoute && position == _lastPosition) return;
        _lastMinute = minute;
        _lastRoute = route;
        _lastPosition = position;
        UpdateOverlayVertices();
    }

    private string Coordinates() => !_coordinates ? "" :
        $"X {MathF.Floor(_cameraPosition.X)}   Y {MathF.Floor(_cameraPosition.Y)}   Z {MathF.Floor(_cameraPosition.Z)}";

    private string Route()
    {
        if ((_echo ?? _world.Pin ?? _world.Beacon) is not { } p) return "";
        Vector3 delta = new Vector3(p.X + .5f, p.Y + .5f, p.Z + .5f) - _cameraPosition;
        float turn = MathF.IEEERemainder(MathF.Atan2(delta.Z,delta.X) - _cameraYaw, MathF.Tau);
        int angle = (int)MathF.Round(MathF.Abs(turn) * 180 / MathF.PI);
        string heading = delta.X * delta.X + delta.Z * delta.Z < 1 ? "HERE" :
            angle < 6 ? "AHEAD" : (turn > 0 ? "RIGHT " : "LEFT ") + angle;
        int dy = p.Y - (int)MathF.Floor(_cameraPosition.Y);
        string height = dy == 0 ? "LEVEL" : dy > 0 ? $"UP {dy}" : $"DOWN {-dy}";
        string label = _echo.HasValue ? "ORE" : _world.Pin.HasValue ? "PIN" : "HOME";
        return $"{label}  {MathF.Round(delta.Length())} M   {heading}   {height}";
    }

    private void Scan()
    {
        if (_echo.HasValue)
        {
            _echo = null;
            Notify("SCAN OFF");
            return;
        }
        if (_world.GenerationVersion < 3)
        {
            Notify("LEGACY WORLD / CRAFT LUMEN IN E");
            return;
        }

        // Search only nearby stone layers. The signal is transient and does not load distant chunks.
        const int radius = 24;
        int cx = (int)MathF.Floor(_cameraPosition.X);
        int cz = (int)MathF.Floor(_cameraPosition.Z);
        float best = radius * radius;
        for (int y = 3; y <= 24; y++)
        {
            float dy = y + .5f - _cameraPosition.Y;
            if (dy * dy > best) continue;
            for (int z = cz - radius; z <= cz + radius; z++)
            for (int x = cx - radius; x <= cx + radius; x++)
            {
                float dx = x + .5f - _cameraPosition.X;
                float dz = z + .5f - _cameraPosition.Z;
                float distance = dx*dx + dy*dy + dz*dz;
                if (distance > best || _world.GetBlock(x,y,z) != BlockType.Lumen) continue;
                _echo = new(x,y,z);
                best = distance;
            }
        }
        _echoSeconds = 25;
        Notify(_echo.HasValue ? "LUMEN SIGNAL / Q CANCEL" : "NO SIGNAL / GO DEEPER");
    }

    private void UseLantern(bool rest)
    {
        if (!TryRaycast(6f, out BlockHit hit) || _world.GetBlock(hit.X, hit.Y, hit.Z) != BlockType.Lantern)
        {
            Notify("AIM AT A LANTERN");
            return;
        }
        CancelActions();
        _dirty = true;
        _echo = null;
        if (rest)
        {
            _world.Clock.Rest();
            Notify("RESTED");
            return;
        }
        var mark = new BlockPosition(hit.X, hit.Y, hit.Z);
        _world.MarkLantern(_world.Beacon == mark ? null : mark);
        Notify(_world.Beacon.HasValue ? "HOME LIGHT SET" : "HOME LIGHT CLEARED");
    }
}
