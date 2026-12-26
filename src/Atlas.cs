using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

// CAT2: one exact palette for the entire atlas. A 16-bit word either selects a
// single BGRA color, or repeats one of the 128 common colors 2 to 257 times.
// Bounded storage, no general-purpose decompressor or allocations per pose.
internal sealed class Atlas : IDisposable
{
    internal const int Extra=7488,Brake=Extra+4096,Shift=Brake+3072,Idle=Shift+1280,
        Action=Idle+32*312,Purr=Action+32*128,Spin=Purr+16*80,Book=Spin+16*112,Total=Book+32*312;
    readonly PoseFile motion, idle, stops, shifts, actions, purr, spin;
    readonly PoseFile? purr2;
    readonly IdleFile rest,book;
    internal readonly Gaze Face;
    internal readonly FineBank Fine;
    internal readonly FurSurface? Fur;
    internal int Hits=>motion.Hits+idle.Hits+stops.Hits+shifts.Hits+rest.Hits+actions.Hits+purr.Hits+spin.Hits+book.Hits+(purr2?.Hits??0);
    internal int Misses=>motion.Misses+idle.Misses+stops.Misses+shifts.Misses+rest.Misses+actions.Misses+purr.Misses+spin.Misses+book.Misses+(purr2?.Misses??0);
    internal Rectangle Bounds {get;set;}

    public Atlas(bool orange=false):this(orange?Coat.OrangeTabby:Coat.Black){}
    internal readonly CoatSource Source;
    internal readonly Pattern? Draft;
    internal Atlas(Coat requested,Pattern? design=null)
    {
        if(requested==Coat.Custom)Draft=design??Pattern.Load();
        CoatSource coat=new(requested);
        if(Draft is {BuiltIn:true} basic){
            var original=Pattern.Default(basic.Base);
            coat=new(basic.Base,basic.Ink.AsSpan().SequenceEqual(original.Ink)?null:basic);
        }
        Source=coat;
        bool orange=Coats.Tabby(coat.Id);
        string prefix=orange?"Orange":"";
        try{
            motion=new(orange?"Orange":"Cat",Extra,32,coat);
            idle=new(prefix+"Extra",4096,12,coat);
            stops=new(prefix+"Brake",3072,12,coat);
            shifts=new(prefix+"Shift",1280,10,coat);
            rest=new(prefix+"Idle",coat);
            actions=new(prefix+"Action",4096,6,coat);
            purr=new(prefix+"Purr",orange?640:1280,4,coat);
            if(orange)purr2=new("OrangePurr2",640,4,coat);
            spin=new(prefix+"Spin",1792,4,coat);
            book=new(prefix+"Read",coat);
            Face=new Gaze(orange,coat);Fine=new FineBank(coat);
            if(Coats.Patterned(requested)&&(design!=null||Draft is not {BuiltIn:true,Marks.Length:0}))
                Fur=new FurSurface(requested,Draft,design!=null);
        }catch{Dispose();throw;}
    }
    internal bool Supports(Pattern p)=>!p.BuiltIn?Coats.Patterned(Source.Id):
        Draft!=null&&Source.Id==p.Base&&Draft.Ink.AsSpan().SequenceEqual(p.Ink);
    internal void Seated(int heading,Span<uint> target,int phase=46)
    {
        int key=FineBank.Sit+(((heading+1)/2)&31)*576+phase;
        Span<uint> output=Fur==null?target:Fur.Source;
        Fine.Draw(key,-1,output,out int x,out int y,out var box);
        Bounds=box;
        Fur?.Paint(key,0,x,y,box,target);
    }
    internal void Expand(int key,Span<uint> dst,out int x,out int y,int previous=-1)
    {
        if(Fur==null){Decode(key,dst,out x,out y,previous);return;}
        Decode(key,Fur.Source,out x,out y,previous);
        Fur.Paint(key,0,x,y,Bounds,dst);
    }
    internal void Decode(int key,Span<uint> dst,out int x,out int y,int previous=-1)
    {
        PoseFile source;
        if(key>=Book){
            book.Expand(key-Book,dst,out x,out y,previous-Book);
            Bounds=book.Bounds;
            return;
        }
        if(key>=Spin){source=spin;key-=Spin;}
        else if(key>=Purr+640&&purr2!=null){source=purr2;key-=Purr+640;}
        else if(key>=Purr){source=purr;key-=Purr;}
        else if(key>=Action){source=actions;key-=Action;}
        else if(key>=Idle){
            rest.Expand(key-Idle,dst,out x,out y,previous-Idle);
            Bounds=rest.Bounds;
            return;
        }
        else if(key>=Shift){source=shifts;key-=Shift;}
        else if(key>=Brake){source=stops;key-=Brake;}
        else if(key>=Extra){source=idle;key-=Extra;}
        else source=motion;
        source.Expand(key,dst,out x,out y);
        Bounds=source.Bounds;
    }
    public void Dispose(){
        motion?.Dispose();idle?.Dispose();stops?.Dispose();shifts?.Dispose();
        rest?.Dispose();actions?.Dispose();purr?.Dispose();purr2?.Dispose();spin?.Dispose();book?.Dispose();Fine?.Dispose();Face?.Dispose();Fur?.Dispose();
    }
}

internal sealed class PoseFile : IDisposable
{
    readonly int Capacity;
    readonly SafeFileHandle file;
    readonly int[] offsets;
    readonly int[] keys;
    readonly byte[] hot;
    readonly uint[] palette;
    int next;
    public int Misses, Hits;
    internal Rectangle Bounds {get; private set;}

    public PoseFile(string name,int count,int slots,CoatSource coat)
    {
        offsets=new int[count+1];
        keys=new int[slots];
        file=File.OpenHandle(Path.Combine(AppContext.BaseDirectory,name+".frames"),FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try {
            Span<byte> header=stackalloc byte[16];
            Read(0,header);
            if(!header[..4].SequenceEqual("CAT2"u8)||BitConverter.ToInt32(header[4..])!=Renderer.Size||BitConverter.ToInt32(header[8..])!=count)
                throw new InvalidDataException("Unexpected CAT2 header in "+name);
            int colors=BitConverter.ToInt32(header[12..]);
            if(colors is <128 or >32768)throw new InvalidDataException("Invalid color table.");
            palette=new uint[colors];
            Read(16,MemoryMarshal.AsBytes(offsets.AsSpan()));
            Read(16+4*offsets.Length,MemoryMarshal.AsBytes(palette.AsSpan()));
            Coats.Recolor(palette,coat);
            if(offsets[0]!=16+4*(offsets.Length+colors)||offsets[^1]!=RandomAccess.GetLength(file))
                throw new InvalidDataException("Incomplete frame data.");
            for(int i=0;i<count;++i){
                int length=offsets[i+1]-offsets[i];
                if(length is <10 or >12288||(length&1)!=0)throw new InvalidDataException("Invalid frame length.");
                Capacity=Math.Max(Capacity,length);
            }
            hot=new byte[slots*Capacity];
            Array.Fill(keys,-1);
        } catch { file.Dispose();throw; }
    }

    void Read(int at,Span<byte> dst)
    {
        while(!dst.IsEmpty){
            int n=RandomAccess.Read(file,dst,at);
            if(n<=0)throw new EndOfStreamException();
            dst=dst[n..];at+=n;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public void Expand(int key,Span<uint> dst,out int x,out int y)
    {
        if((uint)key>=offsets.Length-1)throw new InvalidDataException();
        int slot=Array.IndexOf(keys,key);
        int length=offsets[key+1]-offsets[key];
        if(slot<0){
            Misses++;
            slot=next;if(++next==keys.Length)next=0;
            keys[slot]=-1;
            Read(offsets[key],hot.AsSpan(Capacity*slot,length));
            keys[slot]=key;
        } else Hits++;
        ReadOnlySpan<byte> src=hot.AsSpan(Capacity*slot,length);
        x=BitConverter.ToInt16(src);
        y=BitConverter.ToInt16(src[2..]);
        var box=new Rectangle(src[4],src[5],src[6],src[7]);
        if(box.Width is <1 or >171||box.Height is <1 or >149||box.Right>Renderer.Size||box.Bottom>Renderer.Size)
            throw new InvalidDataException("Invalid frame bounds.");
        Bounds=box;
        int p=0;
        var lut=palette;
        foreach(int code in MemoryMarshal.Cast<byte,ushort>(src[8..])){
            if(code<0x8000){
                dst[p++]=lut[code];
            }else{
                int count=(code&255)+2;
                dst.Slice(p,count).Fill(lut[(code>>8)&127]);
                p+=count;
            }
        }
        if(p!=dst.Length)throw new InvalidDataException("Incomplete image.");
    }
    public void Dispose()=>file.Dispose();
}

