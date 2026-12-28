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
            if(!h[..4].SequenceEqual("CPF7"u8)||!h[4..].SequenceEqual(Signature(p)))throw new InvalidDataException();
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

    // CPF6 recorded brush runs before the ear occlusion fix. A stale plan
    // falls back to live projection and the frame pool, leaving the saved coat intact.
    internal static int Finish(nint target,uint pid)=>0;
    internal static void Start(nint parent,uint pid){}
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
        // Studio checks the current native frame against the former CPF6
        // representation. Use its exact material mask and projected geometry.
        if(!projected||!pattern.BuiltIn||brushes==null)return -1;
        int count=0,previous=-2,run=0,last=-1;
        int i=0;
        while(i<Size){
            int touched=0;
            int off=colors.AsSpan(i).IndexOfAnyInRange(touched,int.MaxValue);
            if(off<0)break;
            i+=off;
            while(i<Size&&colors[i]>=touched){
                int c=-1;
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
