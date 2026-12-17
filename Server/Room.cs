using System.Net;
using System.Net.Sockets;
using System.Numerics;
using OpenBlock.World;

internal sealed class Room(VoxelWorld world, IPEndPoint endpoint, bool persist)
{
    private readonly TcpListener _listener=new(endpoint);
    private readonly Dictionary<int,Vector3> _players=[];
    private readonly BlockChange[] _events = new BlockChange[8192];
    private long _sequence;
    private readonly object _gate=new();
    private bool _dirty;
    private readonly double _epoch=world.Clock.Days;
    private readonly System.Diagnostics.Stopwatch _elapsed=System.Diagnostics.Stopwatch.StartNew();
    private double Days => _epoch + _elapsed.Elapsed.TotalSeconds / WorldClock.SecondsPerDay;
    private int _id;
    internal IPEndPoint Address => (IPEndPoint)_listener.LocalEndpoint;

    internal async Task Run(CancellationToken stop)
    {
        _listener.Start(16);
        Console.WriteLine($"OpenBlock.Server {Address} / seed {world.Seed}");
        var sessions=new List<Task>();
        using var timer=new Timer(_=>Save(),null,TimeSpan.FromSeconds(15),TimeSpan.FromSeconds(15));
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var socket=await _listener.AcceptTcpClientAsync(stop);
                sessions.RemoveAll(s=>s.IsCompleted);
                if (sessions.Count>=16) {socket.Dispose();continue;}
                int id=++_id;
                sessions.Add(Task.Run(()=>Serve(socket,id,stop)));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            _listener.Stop();
            await Task.WhenAll(sessions);
            Save();
        }
    }

    private void Save()
    {
        lock (_gate)
        {
            if (!persist || !_dirty) return;
            world.Clock.Restore(Days);
            try { WorldSaveStore.Save(world); _dirty=false; }
            catch (Exception error) { Console.Error.WriteLine("Save failed: "+error.Message); }
        }
    }

    private void Serve(TcpClient client,int id,CancellationToken stop)
    {
        using var connection=client;
        using var registration=stop.Register(client.Dispose);
        try
        {
            client.NoDelay=true;
            client.ReceiveTimeout=15000;
            client.SendTimeout=10000;
            using var output=new BinaryWriter(new BufferedStream(client.GetStream(),8192));
            using var input=new BinaryReader(client.GetStream());
            long cursor;
            BlockChange[] snapshot;
            lock (_gate) { snapshot=world.BlockChanges.ToArray(); cursor=_sequence; }
            output.Write(SharedClient.Protocol);
            output.Write(world.Seed);
            output.Write(world.GenerationVersion);
            output.Write(Days);
            output.Write(snapshot.Length);
            foreach (var edit in snapshot) SharedClient.WriteChange(output,edit);
            output.Flush();
            while (!stop.IsCancellationRequested)
            {
                Vector3 eye=new(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                if (!SharedClient.Valid(eye)) break;
                BlockChange? edit=input.ReadBoolean()?SharedClient.ReadChange(input):null;
                BlockChange[] changes;
                Vector3[] others;
                lock (_gate)
                {
                    _players[id]=eye;
                    _dirty=true;
                    if (edit is {} b) Apply(eye,b);
                    // A lagging guest must reconnect for a fresh snapshot rather than miss edits.
                    if (_sequence - cursor > _events.Length)
                        throw new InvalidDataException("Snapshot expired");
                    int n=(int)Math.Min(1024,_sequence-cursor);
                    changes=new BlockChange[n];
                    for (int i=0;i<n;i++) changes[i]=_events[(cursor+i)%_events.Length];
                    cursor+=n;
                    others=_players.Where(p=>p.Key!=id).Select(p=>p.Value).ToArray();
                }
                output.Write(Days);
                output.Write(changes.Length);
                foreach (var b in changes) SharedClient.WriteChange(output,b);
                output.Write((byte)others.Length);
                foreach(var p in others){output.Write(p.X);output.Write(p.Y);output.Write(p.Z);}
                output.Flush();
                Thread.Sleep(10);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ObjectDisposedException or SocketException)
        { if (!stop.IsCancellationRequested) Console.WriteLine($"Guest {id} left."); }
        finally { lock(_gate) _players.Remove(id); }
    }

    private int _total=world.BlockChanges.Count;
    internal void Apply(Vector3 eye, BlockChange change)
    {
        var (x,y,z,block)=change;
        if (Vector3.DistanceSquared(eye,new(x+.5f,y+.5f,z+.5f))>49) return;
        bool existed=world.HasEdit(x,y,z);
        if (!existed && _total>=SharedClient.Limit) return;
        BlockType previous=world.GetBlock(x,y,z);
        if (previous==BlockType.Bedrock || (block==BlockType.Air)==(previous==BlockType.Air)) return;
        if (!world.SetBlock(x,y,z,block)) return;
        _events[_sequence++ % _events.Length]=change;
        if (!existed) _total++;
        else if (!world.HasEdit(x,y,z)) _total--;
        _dirty=true;
        if (world.LoadedChunkCount>128) world.UnloadChunksOutside(ChunkPosition.FromWorld(x,z),2);
    }
}
