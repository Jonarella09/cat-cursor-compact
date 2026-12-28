using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;

// V7 motion block reader. Read only bounded records from the private packaged files.
internal static class Packed {
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport("poseunpack.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern unsafe int expand_block(byte* src,int len,byte* dst,int cap,byte* dict,int dictLen,long id);
    static long serial;
    internal static void Decode(ReadOnlySpan<byte> compressed,Span<byte> dest) => Decode(compressed,dest,null);
    internal static unsafe void Decode(ReadOnlySpan<byte> src,Span<byte> dest,Info? info) {
        byte[]? dict=info?.dict;
        fixed(byte* p=src,q=dest,d=dict)
            if(expand_block(p,src.Length,q,dest.Length,d,dict?.Length??0,info?.id??0)!=dest.Length)
                throw new InvalidDataException("Decoded block length");
    }
    [ThreadStatic] static byte[]? input;
    static void Exact(SafeFileHandle f,Span<byte> b,long off) {
        while(!b.IsEmpty){int n=MotionReadAhead.Read(f,b,off);if(n<=0)throw new EndOfStreamException();b=b[n..];off+=n;}
    }
    internal static Info OpenHandle(string name,FileMode mode,FileAccess access,FileShare share,FileOptions options){
        var file=File.OpenHandle(name,mode,access,share,options);
        try{var bank=new Info(file);bank.map=BankMap.Open(file,name);return bank;}catch{file.Dispose();throw;}
    }
    internal static int Read(Info file,Span<byte> dest,int at) {
        if(at<0||at>file.prefix-dest.Length)throw new InvalidDataException("header");
        Exact(file.f,dest,20+at);
        return dest.Length;
    }
    internal sealed class Info:IDisposable {
        internal readonly SafeFileHandle f;
        readonly int[] packed;
        readonly ushort[] ends;
        internal readonly int prefix,count,step;
        internal readonly byte[]? dict;
        internal readonly long id;
        int group=-1;
        byte[]? partial;
        internal BankMap? map;
        public void Dispose(){map?.Dispose();f.Dispose();}
        internal Info(SafeFileHandle file){
            f=file;
            Span<byte> h=stackalloc byte[36];
            Exact(f,h,0);
            step=BitConverter.ToInt32(h[4..]);
            int blocks=BitConverter.ToInt32(h[8..]);
            prefix=BitConverter.ToInt32(h[12..]);
            int length=BitConverter.ToInt32(h[16..]);
            bool split=h[..4].SequenceEqual("IDS3"u8),usesDictionary=h[..4].SequenceEqual("PPD1"u8);
            if(!split&&!usesDictionary&&!h[..4].SequenceEqual("PPK1"u8))throw new InvalidDataException("magic");
            bool gaze=h[20..24].SequenceEqual("GZE1"u8);
            bool reach=h[20..24].SequenceEqual("RCH1"u8);
            if(!split&&!gaze&&!reach&&!h[20..24].SequenceEqual("CAT2"u8))throw new InvalidDataException("Unknown motion bank");
            int header=reach?12:16;
            count=gaze?checked(BitConverter.ToInt32(h[24..])*BitConverter.ToInt32(h[28..])):BitConverter.ToInt32(h[(reach?24:28)..]);
            if(count<=0||count>500000||step!=(gaze?6:split?12:1)||count%step!=0||blocks!=count/step||
               prefix<header+4*(count+1)||prefix>1048576||length<prefix||
               split!=h[20..24].SequenceEqual("IDL1"u8))throw new InvalidDataException("layout");
            packed=new int[blocks+1];
            Exact(f,MemoryMarshal.AsBytes(packed.AsSpan()),20+prefix);
            int payload=20+prefix+4*(blocks+1);
            if(usesDictionary){
                Exact(f,h[..4],payload);
                int size=BitConverter.ToInt32(h);
                if(size<1||size>8192)throw new InvalidDataException("dictionary");
                dict=new byte[size];Exact(f,dict,payload+4);
                id=Interlocked.Increment(ref serial);payload+=4+size;
            }
            if((packed[0]&int.MaxValue)!=payload||packed[^1]!=RandomAccess.GetLength(f))throw new InvalidDataException("size");
            ends=new ushort[count];
            Span<int> table=stackalloc int[1024];
            int start=prefix,prev=prefix;
            for(int j=0;j<=count;j+=table.Length){
                int n=Math.Min(table.Length,count+1-j);
                Exact(f,MemoryMarshal.AsBytes(table[..n]),20+header+4*j);
                for(int k=0;k<n;k++){
                    int i=j+k,off=table[k];
                    if(off<prev||off>length||i==0&&off!=prefix)throw new InvalidDataException("offset");
                    if(i==0)continue;
                    ends[i-1]=checked((ushort)(off-start));
                    prev=off;
                    if(i%step==0){
                        int block=i/step-1;
                        int bytes=(packed[block+1]&int.MaxValue)-(packed[block]&int.MaxValue);
                        if(bytes<0||bytes>65536||packed[block]<0&&(bytes!=off-start||split))throw new InvalidDataException("invalid block");
                        start=off;
                    }
                }
            }
            if(prev!=length)throw new InvalidDataException("end");
        }
        internal int End(int key)=>ends[key];
        internal int Size(int key)=>ends[key]-(key%step==0?0:ends[key-1]);
        ReadOnlySpan<byte> Fetch(int b){
            int p=packed[b]&int.MaxValue,n=(packed[b+1]&int.MaxValue)-p;
            var chunk=(input??=new byte[65536]).AsSpan(0,n);
            if(map!=null)map.Copy(p,chunk);else Exact(f,chunk,p);return chunk;
        }
        // Decode directly from a bounded read-only view when available.
        // Normal file handles use the same scratch-buffer path on remote drives.
        void DecodeBlock(int b,Span<byte> dst){
            if(map==null){Decode(Fetch(b),dst,this);return;}
            int p=packed[b]&int.MaxValue;
            map.Decode(p,(packed[b+1]&int.MaxValue)-p,dst,this);
        }
        internal void Record(int key,Span<byte> dest){
            if(Size(key)!=dest.Length)throw new InvalidDataException("record size");
            if(dest.IsEmpty)return;
            int b=key/step;
            int from=ends[key]-dest.Length;
            if(packed[b]<0){int pos=(packed[b]&int.MaxValue)+from;if(map!=null)map.Copy(pos,dest);else Exact(f,dest,pos);return;}
            if(step==1){DecodeBlock(b,dest);return;}
            if(b!=group){
                group=-1;
                int n=ends[(b+1)*step-1];
                partial??=new byte[65536];
                DecodeBlock(b,partial.AsSpan(0,n));
                group=b;
            }
            partial!.AsSpan(from,dest.Length).CopyTo(dest);
        }
        internal int Idle(int key,Span<byte> dest){
            var block=Fetch(key/step);
            int n=BitConverter.ToUInt16(block);
            var tail=block[(2+n)..];
            int size=ends[key+step-1]+2-tail.Length;
            if(size<2||size+tail.Length>dest.Length)throw new InvalidDataException("patch bytes");
            Decode(block.Slice(2,n),dest[..size],this);
            if(BitConverter.ToUInt16(dest)!=size)throw new InvalidDataException("patch split");
            tail.CopyTo(dest[size..]);return size;
        }
    }
}
