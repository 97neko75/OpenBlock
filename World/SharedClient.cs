using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Threading.Channels;

namespace OpenBlock.World;

// Protocol 2 is a creative building room. Inventory and solo saves never enter the room.
internal sealed class SharedClient : IDisposable
{
    internal const int Protocol = 0x4F420002;
    internal const int Limit = 50000;
    internal static readonly BlockType[] Palette = [BlockType.Grass,BlockType.Boards,BlockType.Stone,
        BlockType.Lantern,BlockType.Slate,BlockType.Log,BlockType.Mosaic,BlockType.Adobe,BlockType.Leaves];
    private readonly TcpClient _socket;
    private readonly BinaryReader _reader;
    private readonly BinaryWriter _writer;
    private readonly Channel<BlockChange> _requests=Channel.CreateBounded<BlockChange>(32);
    private readonly Channel<BlockChange> _changes=Channel.CreateBounded<BlockChange>(4096);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _sync = new();
    private Vector3 _eye;
    private double _days;
    internal double Days => Volatile.Read(ref _days);
    private void ReadTime()
    {
        double days=_reader.ReadDouble();
        if (!double.IsFinite(days) || days<0 || days>100000000) throw new InvalidDataException("Room clock");
        Volatile.Write(ref _days,days);
    }
    private volatile Vector3[] _others=[];
    internal Vector3[] Others => _others;
    internal volatile bool Disconnected;
    internal VoxelWorld World { get; }

    internal SharedClient(IPEndPoint endpoint)
    {
        _socket=new(endpoint.AddressFamily) { NoDelay=true, ReceiveTimeout=10000, SendTimeout=10000 };
        try
        {
            _socket.ConnectAsync(endpoint).WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
            _reader=new(_socket.GetStream());
            _writer=new(_socket.GetStream());
            if (_reader.ReadInt32()!=Protocol) throw new InvalidDataException("Incompatible room.");
            World=new(_reader.ReadInt64(),_reader.ReadInt32()){ Connection=this };
            ReadTime();
            World.Clock.Restore(Days);
            int count=_reader.ReadInt32();
            if ((uint)count>Limit) throw new InvalidDataException("Snapshot size.");
            for(int i=0;i<count;i++) World.RestoreChange(ReadChange(_reader));
            foreach(var b in Palette) World.Inventory.TryAdd(b,64);
            _ = Task.Run(Pump);
        }
        catch { _socket.Dispose(); throw; }
    }

    internal static bool Valid(Vector3 p) => Math.Abs(p.X)<=2048 && Math.Abs(p.Z)<=2048 && p.Y is >=0 and <=400;
    internal static BlockChange ReadChange(BinaryReader input)
    {
        var b=new BlockChange(input.ReadInt32(),input.ReadInt32(),input.ReadInt32(),(BlockType)input.ReadByte());
        if (b.X is <-2048 or >2048 || b.Z is <-2048 or >2048 || b.Y is <1 or >=VoxelChunk.Height ||
            (b.Block!=BlockType.Air && !Palette.Contains(b.Block))) throw new InvalidDataException("Invalid room edit.");
        return b;
    }

    internal static void WriteChange(BinaryWriter writer,BlockChange b)
    {
        writer.Write(b.X); writer.Write(b.Y); writer.Write(b.Z); writer.Write((byte)b.Block);
    }

    internal void Position(Vector3 p) { lock (_sync) _eye=p; }
    internal bool Request(BlockChange edit) => !Disconnected &&
        edit.Y is >=1 and <VoxelChunk.Height && edit.X is >=-2048 and <=2048 && edit.Z is >=-2048 and <=2048 &&
        (edit.Block==BlockType.Air || Palette.Contains(edit.Block)) && _requests.Writer.TryWrite(edit);
    internal bool Take(out BlockChange edit) => _changes.Reader.TryRead(out edit);

    private async Task Pump()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                Vector3 eye;
                lock (_sync) eye=_eye;
                _writer.Write(eye.X); _writer.Write(eye.Y); _writer.Write(eye.Z);
                bool editing=_requests.Reader.TryRead(out var edit);
                _writer.Write(editing);
                if (editing) WriteChange(_writer,edit);
                _writer.Flush();
                ReadTime();
                int n=_reader.ReadInt32();
                if ((uint)n>1024) throw new InvalidDataException();
                for(int i=0;i<n;i++) await _changes.Writer.WriteAsync(ReadChange(_reader),_stop.Token);
                int players=_reader.ReadByte();
                if (players>15) throw new InvalidDataException();
                var others=new Vector3[players];
                for(int i=0;i<players;i++)
                {
                    others[i]=new(_reader.ReadSingle(),_reader.ReadSingle(),_reader.ReadSingle());
                    if (!Valid(others[i])) throw new InvalidDataException();
                }
                _others=others;
                await Task.Delay(50,_stop.Token);
            }
        }
        catch (Exception ex) { if (!_stop.IsCancellationRequested) Console.Error.WriteLine(ex.Message); }
        finally { Disconnected=true; _socket.Dispose(); }
    }

    public void Dispose() { _stop.Cancel(); _socket.Dispose(); }
}
