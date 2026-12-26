using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

// Disposable local acceleration data. The editable JSON stays authoritative.
// Variable-length runs encode a transparent gap, length (1..32) and pigment ID.
// A changing design never reuses another design's brush decisions.
internal sealed class PaintPlan : IDisposable
{
    const int Count=85824+FineBank.Total, Header=4+32+(Count+1)*4, Limit=128*1024*1024;
    internal static string Location=>Path.Combine(AppContext.BaseDirectory,"My cat.paint");
    static byte[] Signature(Pattern p)=>SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(p));
    static int[] Pigments(Pattern p)=>p.Marks.Where(m=>m.Color>=0).Select(m=>m.Color).Distinct().ToArray();
    readonly SafeFileHandle file;
    readonly int[] offsets=new int[Count+1];
    readonly byte[] packed=new byte[5*8192];
    readonly uint[] runs=new uint[8192];
    readonly int bits;
    readonly int[] palette;
    static void Read(SafeFileHandle f,int start,Span<byte> dest){
        while(dest.Length>0){
            int n=RandomAccess.Read(f,dest,start);
            if(n==0)throw new EndOfStreamException();
            dest=dest[n..];start+=n;
        }
    }
    internal PaintPlan(Pattern p){
        palette=Pigments(p);bits=BitOperations.Log2((uint)Math.Max(1,palette.Length-1))+1;
        file=File.OpenHandle(Location,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,FileOptions.RandomAccess);
        try{
            Span<byte> h=stackalloc byte[36];Read(file,0,h);
            if(!h[..4].SequenceEqual("CPF6"u8)||!h[4..].SequenceEqual(Signature(p)))throw new InvalidDataException();
            Read(file,36,MemoryMarshal.AsBytes(offsets.AsSpan()));
            if(offsets[0]!=Header||offsets[^1]!=RandomAccess.GetLength(file)||offsets[^1]>Limit)throw new InvalidDataException();
            for(int j=1;j<=Count;j++)if((uint)(offsets[j]-offsets[j-1])>packed.Length)throw new InvalidDataException();
        }catch{file.Dispose();throw;}
    }
    internal bool Apply(int index,int[] colors){
        int pos=offsets[index],n=offsets[index+1]-pos;
        if(n==0)return true;
        var data=packed.AsSpan(0,n);
        try{Read(file,pos,data);}catch(IOException){return false;}
        int cursor=0,count=0;
        uint mask=(1u<<bits)-1;
        for(int i=0;i<n;){
            if(count==runs.Length)return false;
            uint code=data[i++];
            if(code>=128){
                code&=127;int shift=7;
                while(true){
                    if(i==n||shift>28)return false;
                    uint v=data[i++];if(shift==28&&v>15)return false;
                    code|=(v&127)<<shift;if(v<128)break;
                    shift+=7;
                }
            }
            int pigment=(int)(code&mask);code>>=bits;
            int start=cursor+(int)(code>>5),len=(int)(code&31)+1;
            if(start+len>colors.Length||pigment>=palette.Length)return false;
            runs[count++]=(uint)(start|((len-1)<<15)|(pigment<<20));cursor=start+len;
        }
        foreach(uint v in runs.AsSpan(0,count)){
            int start=(int)(v&32767),end=start+(int)(v>>15&31)+1,color=palette[v>>20];
            for(int i=start;i<end;i++)colors[i]=(colors[i]&0x1000000)|color;
        }
        return true;
    }
    public void Dispose()=>file.Dispose();

    internal static bool Build(Pattern pattern){
        var signature=Signature(pattern);
        var origins=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"CoatOrigins.bin"));
        if(origins.Length!=2*Count)return false;
        var ids=new Dictionary<int,int>();
        foreach(int color in Pigments(pattern))ids.Add(color,ids.Count);
        if(ids.Count==0)return false;
        string temp=Location+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using var surface=new FurSurface(Coat.Calico);
            surface.Set(pattern);
            var offsets=new int[Count+1];
            var scratch=new uint[8192];var packed=new byte[5*8192];
            int bits=BitOperations.Log2((uint)Math.Max(1,ids.Count-1))+1;
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,262144)){
                output.Position=Header;
                int tooLarge=0;
                bool sparse=false;
                for(int index=0;index<Count;index++){
                    if((index&2047)==0&&!Signature(Pattern.Load()).AsSpan().SequenceEqual(signature))return false;
                    offsets[index]=(int)output.Position;
                    // Keep a byte for each remaining fallback. Once 8192 consecutive
                    // projected poses don't fit in the last 2 KiB, the remainder
                    // of a dense coat is cheaper to paint live than to keep compiling.
                    if(tooLarge>=8192&&!sparse&&Limit-output.Position-(Count-index)<=2048){
                        while(index<Count){
                            int length=Math.Min(Count-index,packed.Length);
                            for(int i=0;i<length;i++)offsets[index+i]=(int)output.Position+i;
                            packed.AsSpan(0,length).Fill(128);
                            output.Write(packed.AsSpan(0,length));index+=length;
                        }
                        break;
                    }

                    int n=surface.BrushRuns(index,(sbyte)origins[2*index],(sbyte)origins[2*index+1],ids,scratch);
                    int last=0,used=0;
                    for(int k=0;k<n;k++){
                        uint run=scratch[k],start=run&32767,len=run>>15&31;
                        uint code=((((start-(uint)last)<<5)|len)<<bits)|(run>>20);
                        last=(int)(start+len+1);
                        while(code>=128){packed[used++]=(byte)(code|128);code>>=7;}
                        packed[used++]=(byte)code;
                    }
                    // A lone continuation byte is reserved for the live 3D fallback.
                    if(n==0)sparse=true;
                    if(n<0||output.Position+used+(Count-index)>Limit){
                        if(n>0)tooLarge++;
                        packed[0]=128;used=1;
                    }else tooLarge=0;
                    if(used!=0)output.Write(packed.AsSpan(0,used));
                }
                offsets[Count]=(int)output.Position;output.Position=0;output.Write("CPF6"u8);
                output.Write(signature);output.Write(MemoryMarshal.AsBytes(offsets.AsSpan()));
                output.Flush(true);
            }
            if(!Signature(Pattern.Load()).AsSpan().SequenceEqual(signature))return false;
            File.Move(temp,Location,true);return true;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }

    internal static int Finish(nint target,uint pid){
        try{
            using var process=Process.GetCurrentProcess();
            process.PriorityClass=ProcessPriorityClass.BelowNormal;
            var p=Pattern.Load();
            if(p.Marks.Length==0||p.MapOnly)return 0;
            if(File.Exists(Location)){
                try{using var ready=new PaintPlan(p);return 0;}
                catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException){}
            }
            if(Build(p)&&target!=0&&ForegroundWatch.GetWindowThreadProcessId(target,out var owner)!=0&&owner==pid)
                Native.PostMessageW(target,Overlay.PlanReady,0,0);
            return 0;
        }catch(Exception){return 1;} // Optional. Live 3D painting remains available.
    }
    internal static void Start(nint parent,uint pid){
        try{
            var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
            start.ArgumentList.Add("--finish-coat");start.ArgumentList.Add(parent.ToString());start.ArgumentList.Add(pid.ToString());
            Process.Start(start)?.Dispose();
        }catch(Exception e)when(e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException){}
    }
}
internal sealed partial class FurSurface
{
    internal bool HasPlan=>plan!=null;
    internal void OpenPlan(){
        if(brushes==null||simpleFill||!File.Exists(PaintPlan.Location))return;
        try{var next=new PaintPlan(pattern);plan?.Dispose();plan=next;}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or InvalidDataException){}
    }
    internal int BrushRuns(int index,int dx,int dy,Dictionary<int,int> ids,Span<uint> runs){
        int key=index,variant=0;
        if(index>=Poses)key=Count+index-Poses;
        else if(index>=Count+3136*12){int k=index-Count-3136*12;key=1856+k/2;variant=(k%2+1)<<4;}
        else if(index>=Count){key=(index-Count)/12;variant=(index-Count)%12+1;}
        if(!ExpandRegions(key,index))return -1;
        Project(key,variant,dx,dy);
        int count=0,previous=-2,run=0,last=-1;
        int i=0;
        while(i<Size){
            int touched=pattern.BuiltIn?(1<<26)|(1<<25):1<<25;
            int off=colors.AsSpan(i).IndexOfAnyInRange(touched,int.MaxValue);
            if(off<0)break;
            i+=off;
            while(i<Size&&colors[i]>=touched){
                int c=pattern.BuiltIn?-1:colors[i]&0xffffff;
                int part=Coordinate(i,i%N,i/N,out Vector3 point);
                int result=pattern.BuiltIn&&part==6&&ModelView.EyeArea(point)?c:brushes!.Lookup(part,point,c);
                if(result!=c){
                    if(result==last&&previous+1==i&&run<32){run++;runs[count-1]+=1<<15;}
                    else{
                        if(count==runs.Length)return -1;
                        runs[count++]=(uint)i|((uint)ids[result]<<20);
                        run=1;last=result;
                    }
                    previous=i;
                }
                i++;
            }
        }
        return count;
    }
}

