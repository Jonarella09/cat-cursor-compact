using Microsoft.Win32.SafeHandles;
using System.Numerics;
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

    internal void PrepareFade()=>rest.PrepareStored();
    public Atlas(bool orange=false):this(orange?Coat.OrangeTabby:Coat.Black){}
    internal readonly CoatSource Source;
    internal readonly Pattern? Draft;
    internal Atlas(Coat requested,Pattern? design=null)
    {
        if(requested==Coat.Custom)Draft=design??Pattern.Load();
        CoatSource coat=new(requested);
        if(Draft is {BuiltIn:true} basic){
            var original=Pattern.Default(basic.Base);
            coat=new(basic.Base,basic.Ink.AsSpan().SequenceEqual(original.Ink)?null:basic,
                design!=null||basic.Marks.Length!=0);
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
            Face=new Gaze(orange,coat);Fine=new FineBank(coat,orange?motion.Anchor:null);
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
        Fine?.Dispose();motion?.Dispose();idle?.Dispose();stops?.Dispose();shifts?.Dispose();
        rest?.Dispose();actions?.Dispose();purr?.Dispose();purr2?.Dispose();spin?.Dispose();book?.Dispose();Face?.Dispose();Fur?.Dispose();
    }
}

internal sealed class StoredPose : IDisposable
{
    readonly int Capacity;
    readonly Packed.Info file;
    readonly bool borrowed;
    readonly int[] keys;
    readonly byte[] hot;
    readonly uint[] palette;
    int next;
    public int Misses, Hits;
    internal Rectangle Bounds {get; private set;}

    // Atlas keeps the Orange motion bank alive until Fine is disposed.
    // CAT2 uses one record per block, so Packed.Info.Record never mutates
    // its multi-record cache here. Each reader keeps its own pose slots.
    internal StoredPose(StoredPose anchor,int slots)
    {
        if(anchor.file.step!=1||anchor.file.count!=Atlas.Extra)
            throw new InvalidDataException("Unexpected motion anchor");
        borrowed=true;
        file=anchor.file;
        palette=anchor.palette;
        Capacity=anchor.Capacity;
        keys=new int[slots];
        Array.Fill(keys,-1);
        hot=new byte[slots*Capacity];
    }

    public StoredPose(string name,int count,int slots,CoatSource coat)
    {
        
        keys=new int[slots];
        file=Packed.OpenHandle(Path.Combine(AppContext.BaseDirectory,name+".frames"),FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try {
            Span<byte> header=stackalloc byte[16];
            Read(0,header);
            if(!header[..4].SequenceEqual("CAT2"u8)||BitConverter.ToInt32(header[4..])!=Renderer.Size||BitConverter.ToInt32(header[8..])!=count)
                throw new InvalidDataException("Unexpected CAT2 header in "+name);
            int colors=BitConverter.ToInt32(header[12..]);
            if(colors is <128 or >32768)throw new InvalidDataException("Invalid color table.");
            palette=new uint[colors];
            if(file.count!=count)throw new InvalidDataException("Record count");
            Read(16+4*(file.count+1),MemoryMarshal.AsBytes(palette.AsSpan()));
            Coats.Recolor(palette,coat);
            if(file.prefix!=16+4*((file.count+1)+colors))
                throw new InvalidDataException("Incomplete frame data.");
            for(int i=0;i<count;++i){
                int length=file.Size(i);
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
            int n=Packed.Read(file,dst,at);
            if(n<=0)throw new EndOfStreamException();
            dst=dst[n..];at+=n;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public void Expand(int key,Span<uint> dst,out int x,out int y)
    {
        if((uint)key>=(file.count+1)-1)throw new InvalidDataException();
        int slot=Array.IndexOf(keys,key);
        int length=file.Size(key);
        if(slot<0){
            Misses++;
            slot=next;if(++next==keys.Length)next=0;
            keys[slot]=-1;
            file.Record(key,hot.AsSpan(Capacity*slot,length));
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
            // The high bit selects one literal or a run of 2..257 pixels.
            // Combining the fields avoids an unpredictable branch per token.
            int mask=-(code>>15);
            int index=(code&~mask)|((code>>8)&mask&127);
            int count=1+(((code&255)+1)&mask);
            uint color=lut[index];
            // CAT2 covers the entire image in order. Later tokens overwrite
            // padding on short runs. Only use a full vector when it fits.
            if(count<=Vector<uint>.Count&&p<=dst.Length-Vector<uint>.Count)
                new Vector<uint>(color).StoreUnsafe(ref dst[p]);
            else
                dst.Slice(p,count).Fill(color);
            p+=count;
        }
        if(p!=dst.Length)throw new InvalidDataException("Incomplete image.");
    }
    public void Dispose(){if(!borrowed)file.Dispose();}
}

internal sealed class PoseFile:IDisposable {
    readonly StoredPose? stored,scroll;
    StoredPose? gesture;
    bool checkedGesture;
    readonly string? gestureName;
    readonly int gestureSlots;
    internal StoredPose? Anchor=>stored;
    readonly int bank,offset,count;
    readonly CoatSource coat;
    int misses,hits;
    internal int Misses=>stored?.Misses??(misses+(gesture?.Misses??0));
    internal int Hits=>stored?.Hits??(hits+(gesture?.Hits??0));
    internal Rectangle Bounds {get;private set;}
    public PoseFile(string name,int count,int slots,CoatSource coat){
        this.coat=coat;this.count=count;
        if(((name=="Orange"||name=="Cat")&&File.Exists(Path.Combine(AppContext.BaseDirectory,name+".frames")))||((name is "Carry" or "Shift" or "Doze" or "OrangeCarry" or "OrangeShift" or "OrangeDoze")&&File.Exists(Path.Combine(AppContext.BaseDirectory,name+".frames")))){stored=new StoredPose(name,count,slots,coat);return;}
        string kind=name.StartsWith("Orange",StringComparison.Ordinal)?name[6..]:name;
        offset=kind=="Purr2"?640:0;
        if(name is "OrangeAction" or "OrangePurr" or "OrangePurr2" or "OrangeSpin"){
            gestureName=name;gestureSlots=slots;
        }
        if(kind=="Extra"&&File.Exists(Path.Combine(AppContext.BaseDirectory,name+".frames")))scroll=new StoredPose(name,count,slots,coat);
        bank=kind switch{"" or "Cat"=>15,"Extra"=>5,"Brake"=>6,"Shift"=>7,"Action"=>9,"Purr" or "Purr2"=>10,"Spin"=>11,"Carry"=>13,"Doze"=>14,_=>throw new InvalidDataException(name)};
    }
    public void Expand(int key,Span<uint> dst,out int x,out int y){
        if(scroll!=null&&key%128>=96){scroll.Expand(key,dst,out x,out y);Bounds=scroll.Bounds;return;}
        if(stored!=null){stored.Expand(key,dst,out x,out y);Bounds=stored.Bounds;return;}
        if((uint)key>=count)throw new ArgumentOutOfRangeException(nameof(key));
        // All phases and all headings share one lossless bank. Never wait
        // for speculative rendering at the boundary of an opening clip.
        if(gestureName!=null){
            try{
                if(!checkedGesture){
                    if(File.Exists(Path.Combine(AppContext.BaseDirectory,gestureName+".frames")))
                        gesture=new StoredPose(gestureName,count,gestureSlots,coat);
                    checkedGesture=true;
                }
                if(gesture!=null){
                    gesture.Expand(key,dst,out x,out y);Bounds=gesture.Bounds;return;
                }
            }catch(Exception e)when(IdleFile.Unavailable(e)){
                System.Diagnostics.Trace.WriteLine(e);
                gesture?.Dispose();gesture=null;checkedGesture=true;
            }
        }
        int before=DrawWorker.Hits;
        DrawWorker.Get(bank,offset+key,coat,dst,out x,out y,out var box);Bounds=box;
        if(DrawWorker.Hits!=before)hits++;else misses++;
    }
    public void Dispose(){stored?.Dispose();scroll?.Dispose();gesture?.Dispose();}
}
