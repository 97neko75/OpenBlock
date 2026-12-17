namespace OpenBlock.World;

public sealed class VoxelChunk(ChunkPosition position)
{
    public const int Size = 16;
    public const int Height = 384;
    private readonly Section?[] _sections = new Section[Height / Size];
    public ChunkPosition Position { get; } = position;
    public int UsedHeight { get; private set; }
    internal bool HasSection(int y) => _sections[y / Size] != null;
    public int AllocatedSections => _sections.Count(s => s != null);

    internal VoxelChunk Snapshot()
    {
        var copy = new VoxelChunk(Position) { UsedHeight = UsedHeight };
        for (int i=0;i<_sections.Length;i++) copy._sections[i]=_sections[i]?.Copy();
        return copy;
    }

    // A section starts at four bits per cell, promoting to direct IDs only on overflow.
    private sealed class Section
    {
        internal Section Copy()
        {
            var copy = new Section { _data=(byte[])_data.Clone(), _length=_length, Count=Count };
            _palette.CopyTo(copy._palette,0);
            return copy;
        }

        private byte[] _data = new byte[2048];
        private readonly BlockType[] _palette = new BlockType[16];
        private int _length = 1;
        public int Count { get; private set; }

        public BlockType Read(int i)
        {
            if (_data.Length == 4096) return (BlockType)_data[i];
            return _palette[(_data[i >> 1] >> ((i & 1) * 4)) & 15];
        }

        public void Write(int i, BlockType value)
        {
            BlockType old = Read(i);
            if (old == value) return;
            if (old == BlockType.Air) Count++;
            if (value == BlockType.Air) Count--;
            if (_data.Length == 2048)
            {
                int slot = Array.IndexOf(_palette, value, 0, _length);
                if (slot < 0 && _length < 16)
                {
                    slot = _length++;
                    _palette[slot] = value;
                }
                if (slot >= 0)
                {
                    int shift = (i & 1) * 4;
                    _data[i >> 1] = (byte)((_data[i >> 1] & ~(15 << shift)) | (slot << shift));
                    return;
                }
                var expanded = new byte[4096];
                for (int j=0; j<expanded.Length; j++) expanded[j]=(byte)Read(j);
                _data = expanded;
            }
            _data[i] = (byte)value;
        }
    }

    private static bool Inside(int x,int y,int z) => (uint)x<Size && (uint)y<Height && (uint)z<Size;
    private static int Index(int x,int y,int z) => ((y & 15)<<8) | (z<<4) | x;
    public BlockType GetBlock(int x,int y,int z) => Inside(x,y,z)
        ? _sections[y>>4]?.Read(Index(x,y,z)) ?? BlockType.Air : BlockType.Air;

    public void SetBlock(int x,int y,int z,BlockType type)
    {
        if (!Inside(x,y,z)) throw new ArgumentOutOfRangeException(nameof(y));
        ref Section? section = ref _sections[y>>4];
        if (section == null && type == BlockType.Air) return;
        section ??= new();
        section.Write(Index(x,y,z),type);
        if (section.Count == 0) section = null;
        if (section != null) UsedHeight=Math.Max(UsedHeight, (y | 15)+1);
        else while (UsedHeight>0 && _sections[(UsedHeight-1)>>4]==null) UsedHeight-=16;
    }

    public int CountNonAirBlocks() => _sections.Sum(s => s?.Count ?? 0);
}
