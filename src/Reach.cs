using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using static System.Math;

internal sealed partial class Renderer {
    ReachFile? reachFile;
    int stage;
    double holdReach;
    internal bool UseReach;
    int ReachLevel(int key,int gaze,double dt) {
        if(!UseReach||key is <1856 or >=3136||gaze!=0){stage=0;holdReach=0;return 0;}
        // Each authored reach tier follows the run's own heading. Changes are
        // keyed to consecutive stride samples so the paws never pop in place.
        double c=headCos;
        double amount=Clamp((speed/290-1)/(.32+.48*c*c*c*c),0,1);
        int desired=stage;
        if(amount>.82)desired=2;else if(amount<.18)desired=0;
        else if(amount>.32&&amount<.68||amount>.32&&stage==0||amount<.68&&stage==2)desired=1;
        holdReach+=dt;
        if(stillFor>.008)desired=0;
        if(desired!=stage&&(FrameKey!=key||stillFor>.008)&&holdReach>=(stillFor>.008?.012:.026)){
            holdReach=0;
            stage+=Sign(desired-stage);
        }
        return stage;
    }
    void ApplyReach(int key,int level,Span<uint> output) {
        reachFile??=new ReachFile(Orange,Bank.Source);
        var box=Bank.Bounds;
        reachFile.Apply(key,level,output,ref box);
        Bank.Bounds=box;
    }
}

internal sealed class ReachFile:IDisposable {
    const int Count=2560;
    readonly SafeFileHandle file;
    readonly int[] offsets=new int[Count+1];
    readonly uint[] palette;
    readonly byte[] hot;
    public ReachFile(bool tabby,CoatSource coat){
        file=File.OpenHandle(Path.Combine(AppContext.BaseDirectory,tabby?"OrangeReach.frames":"Reach.frames"),FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try{
            Span<byte> header=stackalloc byte[12];
            Read(0,header);
            int colors=BitConverter.ToInt32(header[8..]);
            if(!header[..4].SequenceEqual("RCH1"u8)||BitConverter.ToInt32(header[4..])!=Count||colors is <1 or >65536)
                throw new InvalidDataException("Invalid reach header");
            palette=new uint[colors];
            Read(12,MemoryMarshal.AsBytes(offsets.AsSpan()));
            Read(12+offsets.Length*4,MemoryMarshal.AsBytes(palette.AsSpan()));
            Coats.Recolor(palette,coat);
            if(offsets[0]!=12+(offsets.Length+palette.Length)*4||offsets[^1]!=RandomAccess.GetLength(file))throw new InvalidDataException("Incomplete reach data");
            int cap=0;
            for(int i=0;i<Count;i++){
                int len=offsets[i+1]-offsets[i];
                if(len is <8 or >16000||(len&3)!=0)throw new InvalidDataException("Invalid reach frame");
                cap=Max(cap,len);
            }
            hot=new byte[cap];
        }catch{file.Dispose();throw;}
    }
    void Read(int offset,Span<byte> target){
        while(!target.IsEmpty){
            int n=RandomAccess.Read(file,target,offset);
            if(n<=0)throw new EndOfStreamException();
            target=target[n..];offset+=n;
        }
    }
    public void Apply(int key,int level,Span<uint> pixels,ref Rectangle box){
        int i=(key-1856)*2+level-1;
        var bytes=hot.AsSpan(0,offsets[i+1]-offsets[i]);
        Read(offsets[i],bytes);
        var merged=Rectangle.Union(box,new Rectangle(bytes[0],bytes[1],bytes[2],bytes[3]));
        if(merged.Width is <1 or >171||merged.Height is <1 or >149||merged.Right>180||merged.Bottom>180)throw new InvalidDataException("Invalid reach bounds");
        box=merged;
        foreach(uint pair in MemoryMarshal.Cast<byte,uint>(bytes[4..]))pixels[(int)(pair&65535)]=palette[pair>>16];
    }
    public void Dispose()=>file.Dispose();
}
