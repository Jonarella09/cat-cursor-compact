using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using static System.Math;

// GZE1 contains exact, composited local changes from the source rig. Head,
// ears, eyes and tail are solved together, including overlaps at profile angles.
// Only the selected coat's offsets, palette and a reusable read buffer are resident.
internal sealed class Gaze : IDisposable
{
    const int Poses=3136, Choices=12, N=180;
    readonly Packed.Info? file; readonly CoatSource source;
    readonly byte[] metadata=new byte[Poses*6];
    readonly uint[] palette=[];
    readonly byte[] packed=[];
    int last=-1;
    double head,tail,priorAngle;
    int chosen;
    bool tracked,enabled=true;
    internal bool Enabled {
        get=>enabled;
        set{enabled=value;if(!value)Reset();}
    }
    internal bool Generated=>file==null;
    internal bool Settling=>chosen!=0;

    internal Gaze(bool orange,CoatSource coat)
    {
        var path=Path.Combine(AppContext.BaseDirectory,orange?"OrangeGaze.frames":"Gaze.frames");
        source=coat;if(!File.Exists(path)){
        using var stream=File.OpenRead(Path.Combine(AppContext.BaseDirectory,"Draw","gaze.bin"));
        using var read=new System.IO.Compression.DeflateStream(stream,System.IO.Compression.CompressionMode.Decompress);
        byte[] data=new byte[Poses*20];
        read.ReadExactly(data);
        if(read.ReadByte()!=-1)throw new InvalidDataException("Trailing metadata");
        for(int i=0;i<Poses;i++)data.AsSpan(((orange?Poses:0)+i)*10,6).CopyTo(metadata.AsSpan(i*6));
     return;}file=Packed.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try{
            Span<byte> header=stackalloc byte[16];
            Read(0,header);
            int colors=BitConverter.ToInt32(header[12..]);
            if(!header[..4].SequenceEqual("GZE1"u8)||BitConverter.ToInt32(header[4..])!=Poses||
                BitConverter.ToInt32(header[8..])!=Choices||colors is <1 or >65536)
                throw new InvalidDataException("Invalid motion patch header.");
            palette=new uint[colors];
            if(file.count!=Poses*Choices)throw new InvalidDataException("Record count");
            int start=16+(file.count+1)*4;
            Read(start,metadata);start+=metadata.Length;
            Read(start,MemoryMarshal.AsBytes(palette.AsSpan()));
            Coats.Recolor(palette,coat);
            if(file.prefix!=start+colors*4)
                throw new InvalidDataException("Incomplete motion patches.");
            int max=0;
            for(int i=1;i<(file.count+1);i++){
                int size=file.Size(i-1);
                if(size is <0 or >65536)throw new InvalidDataException("Invalid patch length.");
                max=Max(max,size);
            }
            packed=new byte[max];
        }catch{file.Dispose();throw;}
    }

    void Read(int position,Span<byte> dst)
    {
        while(!dst.IsEmpty){
            int n=Packed.Read(file!,dst,position);
            if(n<=0)throw new EndOfStreamException();
            dst=dst[n..];position+=n;
        }
    }
    internal void Reset(){tracked=false;head=tail=0;chosen=0;}

    // Six combinations per side. A gaze starts slightly before the ears turn,
    // the tail follows the angular motion and takes longer to settle.
    static ReadOnlySpan<double> Heads=>[0,.40,.76,1,.62,.24,0,-.40,-.76,-1,-.62,-.24,0];
    static ReadOnlySpan<double> Tails=>[0,0,.32,.72,1,.70,.38,0,-.32,-.72,-1,-.70,-.38];

    internal int Choose(int key,double dt,double tx,double tz,double vx,double vz,double angle,bool moving)
    {
        if(!enabled||(uint)key>=Poses){Reset();return 0;}
        if(!moving&&chosen==0){Reset();return 0;}
        dt=Clamp(dt,.0001,.05);
        double delta=tracked?angle-priorAngle:0;
        if(delta>PI)delta-=Tau;else if(delta< -PI)delta+=Tau;
        priorAngle=angle;tracked=true;
        double turn=Clamp(delta/(dt*9),-1,1);
        double desired=0;
        if(moving){
            // Lead the body along the projected ground plane. Bound the lead
            // during a fast reversal so the eyes follow the established turn.
            double speed=Sqrt(vx*vx+vz*vz);
            double look=Min(.070,68/Max(1,speed));
            double x=tx+vx*look,z=tz+vz*look;
            var (sn,cs)=SinCos(angle);
            double side=x*cs-z*sn,forward=x*sn+z*cs;
            double target=Clamp(1.60*side/Max(50,Abs(forward)),-1,1);
            if(forward<0&&Abs(turn)>.12)target=CopySign(1,turn);
            if(speed<55)target*=speed/55;
            desired=Clamp(.84*target+.38*turn,-1,1);
        }
        head+=(desired-head)*(1-Exp(-dt/.043));
        tail+=((.76*turn+.24*head)-tail)*(1-Exp(-dt/.083));
        int mask=metadata[key*6]|(metadata[key*6+1]<<8);
        int best=0;
        double score=head*head+tail*tail;
        // Hysteresis across adjacent combinations. The mask rules out any pose
        // whose original full silhouette would extend outside this base image.
        for(int i=1;i<=Choices;i++){
            if((mask&(1<<(i-1)))!=0)continue;
            double a=head-Heads[i],b=tail-Tails[i];
            double d=a*a+b*b+(chosen==i?-.016:.012);
            if(d<score){score=d;best=i;}
        }
        return chosen=best;
    }

    internal bool Available(int key,int variant)
        =>(uint)key<Poses&&(uint)(variant-1)<Choices&&
          ((metadata[6*key]|(metadata[6*key+1]<<8))&(1<<(variant-1)))==0;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    internal void Apply(int key,int variant,Span<uint> pixels,ref Rectangle bounds)
    {
        if(variant==0||!enabled)return;
        if(!Available(key,variant))throw new ArgumentOutOfRangeException(nameof(variant));
        int id=key*Choices+variant-1;
        if(file==null){DrawWorker.Get(17,id,source,pixels,out _,out _,out _);}else{var bytes=packed.AsSpan(0,file.Size(id));
        if(last!=id){file.Record(id,bytes);last=id;}
        int p=0;
        for(int i=0;i<bytes.Length;){
            int op=bytes[i++];
            if(op<192)pixels[p++]=palette[op];
            else if(op<223)pixels[p++]=palette[((op-192)<<8)|bytes[i++]];
            else if(op==223){pixels[p++]=palette[BitConverter.ToUInt16(bytes[i..])];i+=2;}
            else if(op<250)p+=op-223;
            else if(op==250)p+=bytes[i++];
            else if(op==251){p+=BitConverter.ToUInt16(bytes[i..]);i+=2;}
            else{
                int n=bytes[i++];pixels.Slice(p,n).Fill(palette[op-252]);p+=n;
            }
        }
        }var box=metadata.AsSpan(6*key+2,4);
        var merged=Rectangle.Union(bounds,new(box[0],box[1],box[2],box[3]));
        if(merged.Width is <1 or >171||merged.Height is <1 or >149||merged.Right>N||merged.Bottom>N)
            throw new InvalidDataException("Invalid motion patch bounds.");
        bounds=merged;
    }

    public void Dispose()=>file?.Dispose();
}
