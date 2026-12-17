using System.Numerics;
using System.Text.Json;

namespace OpenBlock.World;

internal sealed record GameSettings
{
    public int ViewDistance {get; init;} = 2;
    public int Workers {get; init;} = Math.Clamp(Environment.ProcessorCount-1,1,6);
    public bool VSync {get; init;} = true;
    public bool Sound {get; init;} = true;
    internal static GameSettings Current {get; private set;}=new();
    internal static void Load()
    {
        string file=Path.Combine(AppContext.BaseDirectory,"settings.json");
        try
        {
            if (!File.Exists(file))
            {
                File.WriteAllText(file,JsonSerializer.Serialize(Current,new JsonSerializerOptions { WriteIndented=true }));
                return;
            }
            var s=JsonSerializer.Deserialize<GameSettings>(File.ReadAllText(file)) ?? new();
            Current=s with {ViewDistance=Math.Clamp(s.ViewDistance,2,8),Workers=Math.Clamp(s.Workers,1,12)};
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        { Console.Error.WriteLine("Settings: "+e.Message); }
    }
}

internal static class ChunkVisibility
{
    internal static bool Visible(ChunkPosition chunk,int height,Matrix4x4 matrix)
    {
        // Vulkan clip space: -w..w in x/y and 0..w in z. Reject only a common outside plane.
        int outside=63;
        for(int i=0;i<8;i++)
        {
            var p=Vector4.Transform(new Vector4((chunk.X+(i&1))*16,(i&2)==0?0:height,
                (chunk.Z+(i>>2))*16,1),matrix);
            outside &= (p.X < -p.W?1:0) | (p.X>p.W?2:0) | (p.Y < -p.W?4:0) |
                (p.Y>p.W?8:0) | (p.Z<0?16:0) | (p.Z>p.W?32:0);
            if (outside==0) return true;
        }
        return false;
    }
}
