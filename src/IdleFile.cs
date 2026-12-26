using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

// IDL1 stores exact BGRA colors, sparse replacement runs and 12-frame checkpoints.
// A seek needs at most one read and 12 short patches. For consecutive poses,
// patch the persistent source DIB directly to avoid a full 129600-byte copy.
internal sealed class IdleFile : IDisposable
{
    const int Side=180, Checkpoint=12;
    readonly int Count;
    readonly SafeFileHandle file;
    readonly int[] offsets;
    readonly uint[] palette;
    readonly byte[] packed;
    int first=-1,last=-1;
    internal int Hits,Misses;
    internal Rectangle Bounds {get;private set;}

    internal IdleFile(string name,CoatSource coat,int count=32*312,byte[]? workspace=null)
    {
        Count=count;offsets=new int[Count+1];packed=workspace??new byte[65536];
        file=File.OpenHandle(Path.Combine(AppContext.BaseDirectory,name+".frames"),
            FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try{
            Span<byte> h=stackalloc byte[16];
            Read(0,h);
            if(!h[..4].SequenceEqual("IDL1"u8)||BitConverter.ToInt32(h[4..])!=Side||
                BitConverter.ToInt32(h[8..])!=Count)throw new InvalidDataException("Invalid IDL1 header.");
            int colors=BitConverter.ToInt32(h[12..]);
            if(colors is <200 or >65536)throw new InvalidDataException("Invalid idle palette.");
            palette=new uint[colors];
            Read(16,MemoryMarshal.AsBytes(offsets.AsSpan()));
            if(offsets[0]!=16+4*(offsets.Length+colors)||offsets[^1]!=RandomAccess.GetLength(file))
                throw new InvalidDataException("Incomplete idle bank.");
            for(int i=0;i<Count;i++){
                if(offsets[i+1]<=offsets[i]||offsets[i+1]-offsets[i]<8)
                    throw new InvalidDataException("Invalid idle pose.");
                if(i%Checkpoint==0&&offsets[i+Checkpoint]-offsets[i]>packed.Length)
                    throw new InvalidDataException("Oversized idle block.");
            }
            Read(16+4*offsets.Length,MemoryMarshal.AsBytes(palette.AsSpan()));
            Coats.Recolor(palette,coat);
        }catch{file.Dispose();throw;}
    }

    void Read(int at,Span<byte> dest)
    {
        while(!dest.IsEmpty){
            int n=RandomAccess.Read(file,dest,at);
            if(n<=0)throw new EndOfStreamException();
            at+=n;dest=dest[n..];
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    void Apply(ReadOnlySpan<byte> patch,Span<uint> dst)
    {
        int p=0;
        var lut=palette;
        for(int i=0;i<patch.Length;){
            int code=patch[i++];
            if(code<200)dst[p++]=lut[code];
            else if(code<232)dst[p++]=lut[((code-200)<<8)|patch[i++]];
            else if(code<248)p+=code-231;
            else if(code==248)p+=patch[i++];
            else if(code==249){p+=BitConverter.ToUInt16(patch[i..]);i+=2;}
            else if(code==250){dst[p++]=lut[BitConverter.ToUInt16(patch[i..])];i+=2;}
            else{
                int n=patch[i++];
                dst.Slice(p,n).Fill(lut[code-251]);
                p+=n;
            }
        }
        if((uint)p>dst.Length)throw new InvalidDataException("Invalid idle patch.");
    }

    internal void Expand(int key,Span<uint> dst,out int x,out int y,int previous=-1)
    {
        if((uint)key>=Count)throw new InvalidDataException("Invalid idle index.");
        int group=key-key%Checkpoint;
        if(group!=first){
            Misses++;
            Read(offsets[group],packed.AsSpan(0,offsets[group+Checkpoint]-offsets[group]));
            first=group;last=-1;
        }else Hits++;
        // A press, walk, replaced surface or coat switch invalidates the canvas
        // even when the requested pose belongs to the last cached block.
        if(previous!=last||last<first||last>key){
            dst.Clear();
            last=first-1;
        }
        int at=offsets[first];
        while(last<key){
            int k=last+1;
            Apply(packed.AsSpan(offsets[k]-at+8,offsets[k+1]-offsets[k]-8),dst);
            last=k;
        }
        var h=packed.AsSpan(offsets[key]-at,8);
        x=BitConverter.ToInt16(h);
        y=BitConverter.ToInt16(h[2..]);
        var bounds=new Rectangle(h[4],h[5],h[6],h[7]);
        if(bounds.Width is <1 or >171||bounds.Height is <1 or >149||bounds.Right>Side||bounds.Bottom>Side)
            throw new InvalidDataException("Invalid idle bounds.");
        Bounds=bounds;
    }
    internal void Invalidate(){first=last=-1;}
    public void Dispose()=>file.Dispose();
}
