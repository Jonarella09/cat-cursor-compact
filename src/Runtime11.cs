using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Microsoft.ClearScript.JavaScript;
using Microsoft.ClearScript.V8;

// Only instantiate on a miss in the direct banks. Never run external scripts.
// All calls (including from NextPose) are serialized by DrawWorker.Access.
internal sealed class Runtime11 : IDisposable
{
    [DllImport("Draw11.dll", CallingConvention=CallingConvention.Cdecl)]
    static extern int Draw10Fields(IntPtr data,nuint size);
    readonly V8ScriptEngine vm=new(V8ScriptEngineFlags.DisableGlobalMembers);
    readonly SkiaRenderer renderer=new();
    readonly IArrayBufferView ops,rig;
    readonly byte[] supports=File.ReadAllBytes(Asset("supports.bin")),boxes=File.ReadAllBytes(Asset("action-boxes.bin")),gaze=new byte[62720];
    static string Asset(string file)=>Path.Combine(AppContext.BaseDirectory,"Draw",file);
    readonly uint[] pixels=new uint[240*240];
    public Runtime11(){
        try{
            using var stream=new DeflateStream(File.OpenRead(Asset("gaze.bin")),CompressionMode.Decompress);
            stream.ReadExactly(gaze);
            using var file=new StreamReader(typeof(Runtime11).Assembly.GetManifestResourceStream("CatCursor.Solver")!);
            vm.Execute(file.ReadToEnd());
            if(Avx2.IsSupported&&Environment.GetEnvironmentVariable("CAT11_SCALAR")!="1"){
                vm.AddHostObject("nativeField",new Func<IArrayBuffer,bool>(Field));
                vm.Execute("globalThis.field11=function(buf){return nativeField(buf)};");
            }
            ops=(IArrayBufferView)vm.Evaluate("op11");
            rig=(IArrayBufferView)vm.Evaluate("rig11");
            if(ops.Size!=65536*8||rig.Size!=1408)throw new InvalidDataException("Invalid solver buffers");
        }catch{Dispose();throw;}
    }
    static bool Field(IArrayBuffer a)=>a.Size==2490368&&a.InvokeWithDirectAccess(p=>Draw10Fields(p,2490368)!=0);
    public void Dispose(){renderer.Dispose();vm.Dispose();}
    public void Interrupt()=>vm.Interrupt();
    public void Geometry(bool fine,int index,Span<byte> dest){
        if(Convert.ToInt32(vm.Invoke("geometry11",fine,index))!=1408)throw new InvalidDataException("Invalid rig");
        rig.ReadBytes(0,1408,dest,0);
    }
    public unsafe void Frame(int bank,int coat,int h,int k,Span<byte> target){
        int n=Convert.ToInt32(vm.Invoke("draw11",bank,coat,h,k));
        if(n<=0||n>65536)throw new InvalidDataException("Invalid path");
        ops.InvokeWithDirectAccess(ptr=>renderer.Draw(new ReadOnlySpan<double>((void*)ptr,n)).CopyTo(pixels));
        int left,top;
        if(bank==17){
            var rec=gaze.AsSpan((coat*3136+h)*10,10);
            rec[6..].CopyTo(target);rec.Slice(2,4).CopyTo(target[4..]);
            left=30+BitConverter.ToInt16(target);top=66+BitConverter.ToInt16(target[2..]);
        }else{
            int a=240,b=240,r=-1,d=-1;
            for(int i=0;i<240;i++){
                var row=pixels.AsSpan(i*240,240);
                int x=row.IndexOfAnyExcept(0u);if(x<0)continue;
                a=Math.Min(a,x);b=Math.Min(b,i);r=Math.Max(r,row.LastIndexOfAnyExcept(0u));d=i;
            }
            int x0=a,y0=b,x1=r,y1=d;
            if(bank==16){
                (x0,y0,x1,y1)=renderer.FirstBounds;
                a=Math.Min(a,x0);b=Math.Min(b,y0);r=Math.Max(r,x1);d=Math.Max(d,y1);
            }
            left=bank==12?(h>=21&&h<=28?40:30):Math.Max(x1-179,Math.Min(x0,30));
            top=bank==12?30:Math.Max(y1-179,Math.Min(y0,30));
            if(a<left||b<top||r>=left+180||d>=top+180||r<a||d<b)throw new InvalidDataException("Invalid frame crop");
            BitConverter.TryWriteBytes(target,(short)(left-30));
            BitConverter.TryWriteBytes(target[2..],(short)(top-66));
            if(bank is 3 or 4||bank==0&&k>=428)
                supports.AsSpan(((3*coat+(bank==0?0:bank-2))*32+h)*4,4).CopyTo(target[4..]);
            else if(bank is 8 or 12)
                boxes.AsSpan(4*((coat*2+(bank==12?1:0))*64+2*h+(k>=(bank==12?24:240)?1:0)),4).CopyTo(target[4..]);
            else{
                target[4]=(byte)(a-left);target[5]=(byte)(b-top);
                target[6]=(byte)(r-a+1);target[7]=(byte)(d-b+1);
            }
        }
        var dst=MemoryMarshal.Cast<byte,uint>(target[8..]);
        for(int y=0;y<180;y++){
            var row=pixels.AsSpan((y+top)*240+left,180);
            for(int x=0;x<180;x++){
                uint v=row[x];dst[y*180+x]=(v&0xff00ff00u)|((v&255)<<16)|((v>>16)&255);
            }
        }
    }
}
