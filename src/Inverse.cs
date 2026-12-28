using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Keep the ordinary CAT2 walk. Each of its samples anchors two short paths
// in a cyclic 168-phase grid. Every stored patch moves one fine sample.
internal sealed class Inverse:IDisposable {
    const int Count=8*168, Groups=Count/6;
    readonly StoredPose walk;
    readonly SafeFileHandle file;
    readonly BankMap? map;
    readonly int[] index=new int[Groups+1];
    readonly uint[] palette;
    readonly byte[] buffer;
    readonly int part;
    int group=-1,split,extent,last=-1;
    // For consecutive playback, remember the changed pixels of the approach
    // to the next anchor. Once unpacked the compressed bytes are expendable.
    // Reusing that space makes each backward step a direct restoration.
    readonly Cursor[] saves=new Cursor[3];
    int depth,position,ax,ay;
    Rectangle anchorBox;
    [StructLayout(LayoutKind.Sequential)]
    struct Cursor{internal int A,B,Header,Position;}
    internal static int NativeUses;
    static volatile bool native=Environment.GetEnvironmentVariable("CATCURSOR_MANAGED_IDLE")!="1";
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [DllImport("idlepatch.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    static extern unsafe int idle_patch_v1(byte* codes,int codeLength,int argLength,
        uint* palette,int colors,uint* dst,int capacity,ushort* ends,int steps,
        int plain,Cursor* state,ulong* undo,Cursor* history);
    unsafe bool Replay(int start,int end,Span<uint> dst,int a,int b,bool remember,out int header) {
        Cursor cur=new(){A=a,B=b};
        header=0;
        int steps=end-start;
        ushort* ends=stackalloc ushort[3];
        for(int i=0;i<steps;i++){
            int off=4*(start+i);
            ends[i]=checked((ushort)(BitConverter.ToUInt16(buffer,off)+BitConverter.ToUInt16(buffer,off+2)));
        }
        try{
            fixed(byte* data=buffer)
            fixed(uint* colors=palette,pixels=dst)
            fixed(Cursor* saved=saves){
                if(idle_patch_v1(data,split,extent-split,colors,palette.Length,pixels,dst.Length,ends,
                    steps,remember?0:steps,&cur,(ulong*)(data+65536),saved)!=1||
                    cur.A!=BitConverter.ToUInt16(buffer,4*(end-1))||
                    cur.B!=BitConverter.ToUInt16(buffer,4*(end-1)+2))throw new InvalidDataException("Tiptoe replay");
            }
        }catch(Exception e)when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException){
            native=false;return false;
        }
        if(remember&&cur.Position<=8192){depth=steps;position=cur.Position;}
        header=cur.Header;
        return true;
    }
    void Header(int at,out int x,out int y){
        var h=buffer.AsSpan(at,8);
        x=BitConverter.ToInt16(h);y=BitConverter.ToInt16(h[2..]);
        var box=new Rectangle(h[4],h[5],h[6],h[7]);
        if(box.Width is <1 or >171||box.Height is <1 or >149||box.Right>180||box.Bottom>180)
            throw new InvalidDataException("Tiptoe bounds");
        Bounds=box;
    }
    internal int Hits,Misses;
    internal Rectangle Bounds {get;private set;}
    internal Inverse(string name,CoatSource coat,int count,byte[]? workspace=null,string? anchorRoot=null,StoredPose? anchor=null){
        if(count!=Count)throw new InvalidDataException("Tiptoe frame count");
        buffer=workspace is {Length:>=131072}?workspace:new byte[131072];
        string id=Path.GetFileName(name);
        part=id[^1]-'0';
        if((uint)part>=8 || (id!="Tiptoe"+part && id!="OrangeTiptoe"+part))throw new InvalidDataException("Tiptoe part");
        string path=Path.Combine(AppContext.BaseDirectory,name+".frames");
        file=File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try{
            Span<byte> h=stackalloc byte[12];
            Read(h,0);
            int colors=BitConverter.ToInt32(h[8..]);
            if(!h[..4].SequenceEqual("INV1"u8)||BitConverter.ToInt32(h[4..])!=part||colors is <200 or >65536)
                throw new InvalidDataException("Tiptoe header");
            palette=new uint[colors];
            Read(MemoryMarshal.AsBytes(palette.AsSpan()),12);
            Coats.Recolor(palette,coat);
            Read(MemoryMarshal.AsBytes(index.AsSpan()),12+4*colors);
            if(index[0]!=12+4*(colors+index.Length)||index[^1]!=RandomAccess.GetLength(file))
                throw new InvalidDataException("Tiptoe length");
            for(int i=0;i<Groups;i++)
                if((long)index[i+1]-index[i] is <5 or >65536)throw new InvalidDataException("Tiptoe index");
            map=BankMap.Open(file,path);
            bool orange=id.StartsWith("Orange",StringComparison.Ordinal);
            walk=orange&&anchorRoot==null&&anchor!=null
                ?new StoredPose(anchor,2)
                :new StoredPose(Path.Combine(anchorRoot??AppContext.BaseDirectory,orange?"Orange":"Cat"),Atlas.Extra,2,coat);
        }catch{map?.Dispose();file.Dispose();throw;}
    }
    void Read(Span<byte> dest,long pos){
        while(!dest.IsEmpty){
            int n=MotionReadAhead.Read(file,dest,pos);
            if(n<=0)throw new EndOfStreamException();
            pos+=n;dest=dest[n..];
        }
    }
    void Load(int anchor){
        group=-1;
        Span<byte> record=buffer.AsSpan(65536,index[anchor+1]-index[anchor]);
        if(map!=null)map.Copy(index[anchor],record);else Read(record,index[anchor]);
        split=BitConverter.ToUInt16(record);
        int n=BitConverter.ToUInt16(record[2..]);
        var args=record[(4+n)..];
        extent=split+args.Length;
        if(split<60||extent>65535)throw new InvalidDataException("Tiptoe patch");
        Packed.Decode(record.Slice(4,n),buffer.AsSpan(0,split));
        args.CopyTo(buffer.AsSpan(split));
        if(BitConverter.ToUInt16(buffer,16)!=split||BitConverter.ToUInt16(buffer,18)!=args.Length)
            throw new InvalidDataException("Tiptoe lengths");
        group=anchor;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    internal void Expand(int key,Span<uint> dst,out int x,out int y,int previous=-1){
        if((uint)key>=Count||dst.Length!=32400)throw new InvalidDataException("Tiptoe seek");
        int phase=key%168;
        int d=(phase+2)%6-2;
        int anchor=key/168*28+((phase+2)/6)%28;
        bool current=previous>=0&&previous==last;
        if(depth>0&&current&&Math.Abs(key-last)==1&&group==anchor&&Math.Abs(d)==depth-1){
            int target=saves[--depth].Position;
            var log=MemoryMarshal.Cast<byte,ulong>(buffer.AsSpan(65536,65536));
            while(position>target){
                ulong v=log[--position];
                dst[(int)(v>>32)]=(uint)v;
            }
            if(depth==0){x=ax;y=ay;Bounds=anchorBox;}
            else Header(saves[depth].Header,out x,out y);
            last=key;Hits++;return;
        }
        depth=0;
        bool cached=d!=0&&group==anchor;
        bool advance=Math.Abs(d)>1&&current&&previous==key-Math.Sign(d)&&cached;
        // Only reuse a complete anchor on the caller's current canvas.
        // Even a jump from it must replay the entire path, not just its last step.
        bool fromAnchor=current&&d!=0&&previous==anchor*6;
        last=-1;
        if(!advance&&!fromAnchor){
            walk.Expand(64+part*Groups+anchor,dst,out x,out y);
            ax=x;ay=y;anchorBox=walk.Bounds;
            if(d==0){Bounds=anchorBox;last=key;Hits++;return;}
        }
        if(!cached){Misses++;Load(anchor);}else Hits++;
        int end=d>0?d:3-d;
        int start=advance?end-1:d>0?0:3;
        var codes=buffer.AsSpan(0,split);
        var args=buffer.AsSpan(split,extent-split);
        int a=start==0?20:BitConverter.ToUInt16(codes[((start-1)*4)..]);
        int b=start==0?0:BitConverter.ToUInt16(codes[((start-1)*4+2)..]);
        bool remember=!advance&&previous>=0&&previous==key+Math.Sign(d);
        if(native&&Replay(start,end,dst,a,b,remember,out int found)){NativeUses++;
            Header(found,out x,out y);last=key;return;
        }
        int header=0;
        for(int s=start;s<end;s++){
            header=a;a+=8;
            int stop=BitConverter.ToUInt16(codes[(s*4)..]),p=0;
            while(a<stop){
                int c=codes[a++];
                if(c<200)dst[p++]=palette[c];
                else if(c<232)dst[p++]=palette[((c-200)<<8)|args[b++]];
                else if(c<248)p+=c-231;
                else if(c==248)p+=args[b++];
                else if(c==249){p+=BitConverter.ToUInt16(args[b..]);b+=2;}
                else if(c==250){dst[p++]=palette[BitConverter.ToUInt16(args[b..])];b+=2;}
                else {int n=args[b++];dst.Slice(p,n).Fill(palette[c-251]);p+=n;}
            }
            if(p>dst.Length||a!=stop||b!=BitConverter.ToUInt16(codes[(s*4+2)..]))throw new InvalidDataException("Tiptoe patch end");
        }
        Header(header,out x,out y);
        last=key;
    }
    internal void Invalidate(){group=last=-1;depth=0;}
    public void Dispose(){map?.Dispose();file.Dispose();walk.Dispose();}
}
