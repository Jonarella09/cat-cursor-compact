using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Shared by all seven patterns. One run ID describes a body part, an independent
// eye mask, six ternary zones and Tora’s two-bit mask. Color never enters the file, so studio
// palettes remain fully editable. Only the selected pose is read.
internal sealed class CoatMap : IDisposable
{
    readonly int Count;
    const int Palette=512,N=Renderer.Size;
    readonly int[] offsets,codes=new int[Palette],lut=new int[Palette];
    readonly byte[] packed=new byte[8192];
    readonly ushort[] runs=new ushort[N*N];
    readonly SafeFileHandle file;
    readonly int used;
    internal static CoatMap? Open(bool fine=false){
        try{return new CoatMap(fine);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or InvalidDataException){return null;}
    }
    CoatMap(bool fine){
        Count=fine?FineBank.Total:85824;offsets=new int[Count+1];
        file=File.OpenHandle(Path.Combine(AppContext.BaseDirectory,fine?"FineMap.bin":"CoatMap.bin"),FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try{
            Span<byte> header=stackalloc byte[16];Read(0,header);
            used=BitConverter.ToInt32(header[8..]);
            if(!header[..4].SequenceEqual("FUR3"u8)||BitConverter.ToInt32(header[4..])!=Count||
               used<1||used>=Palette||BitConverter.ToInt32(header[12..])>packed.Length)throw new InvalidDataException();
            Read(16,MemoryMarshal.AsBytes(codes.AsSpan()));
            Read(16+Palette*4,MemoryMarshal.AsBytes(offsets.AsSpan()));
            if(offsets[0]!=16+4*(Palette+Count+1)||offsets[^1]!=RandomAccess.GetLength(file))throw new InvalidDataException();
            for(int i=0;i<Count;i++)if((uint)(offsets[i+1]-offsets[i])>packed.Length)throw new InvalidDataException();
            for(int i=1;i<=used;i++)if((uint)codes[i]>=49152||(codes[i]&8191)>=729*9)throw new InvalidDataException();
        }catch{file.Dispose();throw;}
    }
    void Read(int at,Span<byte> span){
        while(!span.IsEmpty){
            int n=RandomAccess.Read(file,span,at);
            if(n<=0)throw new EndOfStreamException();
            span=span[n..];at+=n;
        }
    }
    internal void Set(Pattern p,BrushMap? brush){
        bool simple=p.MapOnly;
        int scale=p.Base switch{Coat.Tuxedo=>243,Coat.Calico=>81,Coat.SealPoint=>27,Coat.Cow=>9,Coat.Marmalade=>3,Coat.Tortie=>1,_=>0};
        for(int i=1;i<=used;i++){
            int k=codes[i],v=k&8191,part=v/729;
            bool head=(part==6)^((k&8192)!=0);
            int ink=p.Base==Coat.Tora?p.Ink[k>>14]:scale==0?1<<26:p.Ink[v/scale%3];
            if(simple&&brush!.Base(part)>=0)ink=brush.Base(part);
            lut[i]=ink|(head?1<<24:0)|(!simple&&brush!=null&&brush.Touches(part)?1<<25:0);
        }
    }
    internal bool Expand(int index,int[] colors){
        int start=offsets[index];
        var src=packed.AsSpan(0,offsets[index+1]-start);
        if(src.IsEmpty)return false;
        Read(start,src);
        if(!BrotliDecoder.TryDecompress(src,MemoryMarshal.AsBytes(runs.AsSpan()),out int n)||(n&1)!=0)return false;
        Array.Fill(colors,-1);
        int i=0;
        foreach(ushort op in runs.AsSpan(0,n/2)){
            if(op>=32768){i+=op&32767;if(i>colors.Length)return false;continue;}
            int id=op>>6,len=(op&63)+1;
            if(id==0||id>used||len>colors.Length-i)return false;
            int color=lut[id];
            if(len==1)colors[i]=color;
            else if(len==2)colors[i]=colors[i+1]=color;
            else colors.AsSpan(i,len).Fill(color);
            i+=len;
        }
        return true;
    }
    public void Dispose()=>file.Dispose();
}
