using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenBlock.World;

public static partial class WorldSaveStore
{
    private const int MaxSection = 32*1024*1024;
    private const int MaxChanges = 4_000_000;
    private const int MaxRegions = 100_000;

    // OBR1: header, number of regions, metadata, then sorted 512 x 512 block regions.
    // Each independently compressed record carries its raw and packed length and SHA-256.
    private static void Pack(BinaryWriter writer,byte[] raw)
    {
        if (raw.Length>MaxSection) throw new InvalidDataException("Archive section too large.");
        using var packed=new MemoryStream();
        using (var zip=new BrotliStream(packed,CompressionLevel.Fastest,true)) zip.Write(raw);
        writer.Write(raw.Length);
        writer.Write((int)packed.Length);
        writer.Write(SHA256.HashData(raw));
        writer.Write(packed.GetBuffer(),0,(int)packed.Length);
    }

    private static byte[] Unpack(BinaryReader reader)
    {
        int size=reader.ReadInt32(), bytes=reader.ReadInt32();
        if (size is <1 or >MaxSection || bytes is <1 or >MaxSection+65536)
            throw new InvalidDataException("Invalid section size.");
        var digest=reader.ReadBytes(32);
        byte[] input=reader.ReadBytes(bytes), raw=new byte[size];
        using var decoder=new BrotliDecoder();
        if (input.Length!=bytes ||
            decoder.Decompress(input,raw,out int used,out int written)!=System.Buffers.OperationStatus.Done ||
            used!=bytes || written!=size || !SHA256.HashData(raw).SequenceEqual(digest))
            throw new InvalidDataException("Archive integrity check failed.");
        return raw;
    }

    private static void WriteNew(string path,Action<FileStream> write)
    {
        if(File.Exists(path)) throw new IOException("Destination exists. Choose a new name or move the existing save first.");
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                write(file);
                file.Flush(true);
            }
            File.Move(temporary,path,false);
        }
        finally { File.Delete(temporary); }
    }

    public static void ExportArchive(VoxelWorld world,string path)
    {
        if (world.IsPractice || world.Connection!=null) throw new InvalidOperationException("Local saves only.");
        var doc=Capture(world);
        if (doc.Changes!.Length>MaxChanges) throw new InvalidDataException("Archive change limit reached.");
        var regions=doc.Changes.GroupBy(b=>(X:b.X>>9,Z:b.Z>>9)).OrderBy(g=>g.Key).ToArray();
        if (regions.Length>MaxRegions) throw new InvalidDataException("Too many regions.");
        doc.Changes=[];
        WriteNew(path,stream=>
        {
            using var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true);
            writer.Write("OBR1"u8);
            writer.Write(regions.Length);
            Pack(writer,JsonSerializer.SerializeToUtf8Bytes(doc));
            foreach(var region in regions)
            {
                using var data=new MemoryStream();
                using var cells=new BinaryWriter(data);
                cells.Write(region.Key.X);
                cells.Write(region.Key.Z);
                foreach(var b in region)
                {
                    cells.Write((ushort)(b.X&511));
                    cells.Write((ushort)b.Y);
                    cells.Write((ushort)(b.Z&511));
                    cells.Write((byte)b.Block);
                }
                Pack(writer,data.ToArray());
            }
        });
    }

    public static VoxelWorld ReadArchive(string path)
    {
        using var reader=new BinaryReader(File.OpenRead(path));
        if (!reader.ReadBytes(4).AsSpan().SequenceEqual("OBR1"u8)) throw new InvalidDataException("Not an OBR1 file.");
        int count=reader.ReadInt32();
        if ((uint)count>MaxRegions) throw new InvalidDataException("Invalid region count.");
        var doc=JsonSerializer.Deserialize<WorldSaveDocument>(Unpack(reader));
        if(doc==null || doc.FormatVersion!=CurrentFormatVersion || doc.Changes is not { Length:0 })
            throw new InvalidDataException("Invalid archive metadata.");
        var edits=new List<BlockChange>();
        var seen=new HashSet<(int,int)>();
        for(int r=0;r<count;r++)
        {
            byte[] data=Unpack(reader);
            if (data.Length<15 || (data.Length-8)%7!=0 || edits.Count+(data.Length-8)/7>MaxChanges)
                throw new InvalidDataException("Invalid cell records.");
            using var cells=new BinaryReader(new MemoryStream(data));
            int x=cells.ReadInt32(),z=cells.ReadInt32();
            if ((x<<9>>9)!=x || (z<<9>>9)!=z || !seen.Add((x,z))) throw new InvalidDataException("Invalid region.");
            while(cells.BaseStream.Position<data.Length)
            {
                int dx=cells.ReadUInt16(),y=cells.ReadUInt16(),dz=cells.ReadUInt16();
                if (dx>511 || dz>511) throw new InvalidDataException("Invalid offset.");
                edits.Add(new((x<<9)+dx,y,(z<<9)+dz,(BlockType)cells.ReadByte()));
            }
        }
        if (reader.BaseStream.Position!=reader.BaseStream.Length) throw new InvalidDataException("Unexpected archive tail.");
        doc.Changes=edits.ToArray();
        return Decode(doc,doc.Seed,path);
    }

    internal static void ImportNew(VoxelWorld world)
    {
        string path=GetSavePath(world.Seed);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WriteNew(path,stream=>JsonSerializer.Serialize(stream,Capture(world),SerializerOptions));
    }
}
