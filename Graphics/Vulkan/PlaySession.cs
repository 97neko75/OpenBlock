using System.Numerics;
using OpenBlock.World;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer
{
    private int _drawnChunks;
    private int _frames, _fps;
    private double _sample;
    private bool _guide;
    private readonly List<BlockPosition> _peerEdits = new();

    private void SyncConnection()
    {
        if (_world.Connection is not {} peer) return;
        _world.Clock.Restore(peer.Days);
        peer.Position(_cameraPosition);
        var edits=_peerEdits;
        edits.Clear();
        for(int i=0;i<128 && peer.Take(out var change);i++)
        {
            var (x,y,z,b)=change;
            if (_world.SetBlock(x,y,z,b)) edits.Add(new(x,y,z));
        }
        if (edits.Count>0) RefreshBatch(edits.ToArray());
        if (!_isFlying && _movement.Collides(_cameraPosition)) MoveOutOfSolidBlocks();
    }

    private void DrawStatus()
    {
        var sim=_world.Simulation;
        var state=sim.State;
        if (_coordinates)
        {
            Tile(new(22,146,364,58),Ink,.92f);
            Label($"FPS {_fps}   CHUNKS {_drawnChunks}/{_meshes.Count}",34,156,Mint);
            var site=TerrainGenerator.Survey(_world,(int)MathF.Floor(_cameraPosition.X),(int)MathF.Floor(_cameraPosition.Z));
            Tile(new(22,392,364,58),Ink,.92f);
            Label($"{site.Name}   BASE Y {site.Height}",34,402,Paper);
            Tile(new(22,452,364,34),Ink,.92f);
            Label(_shift!=null ? "STREAMING" : sim.Daylight ? "SOLAR / DAY" : "SOLAR / LOW",34,462,Mint);
            Label($"PULSE {(sim.PulseHigh ? "ON" : "OFF")}   {(sim.Raining ? "RAIN" : "DRY")}",34,426,sim.PulseHigh ? Mint : Amber);
            Label($"TICK {state.Ticks}   LIVE {sim.SignalCount}",34,180,Muted);
        }
        if (_world.Connection is {} connection)
        {
            Tile(new(22,218,345,35),Ink,.94f);
            Label(connection.Disconnected ? "OFFLINE / REJOIN ROOM" :
                $"SHARED BUILD  {1+connection.Others.Length}/16",34,229,connection.Disconnected ? Coral : Mint);
            return;
        }
        if (sim.Raining)
        {
            for(int i=0;i<70;i++)
            {
                int y=(int)((i*137+state.Ticks*19)%720);
                int x=(i*311+y/7)%1280;
                Box(x,y,2,10,Muted,.36f);
            }
        }
        if (_world.IsPractice)
        {
            Tile(new(22,344,268,36),Ink,.90f);
            Label("PRACTICE / NO SAVE",38,354,Amber);
        }
        if (state.Creative)
        {
            Tile(new(22,218,277,35),Ink,.93f);
            Label("CREATIVE / PICK NAME",34,228,Mint);
        }
        if (!state.Survival) return;
        Tile(new(22,218,304,111),Ink,.93f);
        Label(_isFlying?"SURVIVAL / F TO WALK":sim.Raining?"SURVIVAL / RAIN":"SURVIVAL",35,230,Paper);
        Meter("HP",state.Health,20,255,Coral);
        Meter("FOOD",state.Food,20,280,Amber);
        Meter("AIR",state.AirSeconds,15,305,Mint);
    }

    private void Meter(string name,int value,int max,int y, Vector3 color)
    {
        Label(name,36,y,color);
        Box(101,y+3,162,8,Steel);
        Box(101,y+3,162*value/max,8,color);
        Label(value.ToString(),276,y,Paper);
    }

    private void DrawGuide()
    {
        Box(0,0,1280,720,Deep,.55f);
        Tile(new(180,91,920,545),Ink,.99f,18);
        Label("OPENBLOCK",224,132,Mint,4);
        Label("FIELD GUIDE     F2 / ESC",755,141,Muted);
        Box(224,191,832,2,Steel);
        string[] rows = _world.Connection!=null
            ? ["SHARED BUILD","1-9   UNLIMITED MATERIALS","LEFT  REMOVE       RIGHT  PLACE",
               "F     WALK OR FLY   C      EDGE WALK","F3    STATS         M      MAP",
               "THE SERVER SAVES YOUR SHARED BLOCKS","CLOSE WINDOW TO LEAVE"]
            : ["F    FLY OR WALK     C    EDGE WALK     H    EAT",
               "E    PACK    TAB    GRID    PAGE UP / DOWN    RECIPES",
               "/MODE SURVIVAL    /MODE CREATIVE    /MODE FREE",
               "PLACE SPROUT ON GRASS NEXT TO A SPRING / GET FRUIT",
               "RIGHT CLICK SWITCH   LINK WIRE TO LAMP OR MILL",
               "POWERED MILL   2 FRUIT IN SIDE CRATE BECOME BREAD",
               "/PET   SUMMON WITH 1 FRUIT AND 1 LUMEN / WAIT OR FOLLOW",
               "X    DROP     M    MAP     /LOST    FIND A DROP",
               "F3   STATS    F5   SAVE    /MODS    LIST EXTENSIONS"];
        for (int i=0;i<rows.Length;i++)
        {
            Box(225,225+i*41,5,14,i%2==0?Mint:Amber);
            Label(rows[i],249,226+i*41,Paper);
        }
    }
}
