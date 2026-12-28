// A virtual RIG1 stream. The caller sees the same header, offsets, random
// seeks and little-endian half-float words as the precomputed animation.
internal static class RigReader
{
    const int Header=16, Stride=1408;
    internal sealed class StreamRef : IDisposable
    {
        internal readonly bool Fine;
        internal readonly byte[] HeaderBytes=new byte[Header];
        internal readonly byte[] Row=new byte[Stride];
        internal int Cached=-1;
        internal readonly int Count;
        internal StreamRef(bool fine){
            Fine=fine; Count=fine?FineBank.Total:FineBank.Start+3136*12+1280*2;
            "RIG1"u8.CopyTo(HeaderBytes);
            BitConverter.TryWriteBytes(HeaderBytes.AsSpan(4),Stride);
            BitConverter.TryWriteBytes(HeaderBytes.AsSpan(8),fine?Count:FineBank.Start);
            BitConverter.TryWriteBytes(HeaderBytes.AsSpan(12),Count);
        }
        public void Dispose(){}
    }
    internal static StreamRef OpenHandle(string path,FileMode mode,FileAccess access,FileShare share, FileOptions options){
        if(mode!=FileMode.Open||access!=FileAccess.Read)throw new NotSupportedException();
        return new(Path.GetFileName(path) switch{"Markings.rig"=>false,"Fine.rig"=>true,_=>throw new FileNotFoundException(path)});
    }
    internal static long GetLength(StreamRef f)=>Header+(long)Stride*f.Count;
    internal static int Read(StreamRef f,Span<byte> target,long at){
        if(at<0)throw new ArgumentOutOfRangeException(nameof(at));
        if(at>=GetLength(f)||target.Length==0)return 0;
        if(at<Header){
            int n=Math.Min(Header-(int)at,target.Length);
            f.HeaderBytes.AsSpan((int)at,n).CopyTo(target);return n;
        }
        int pos=(int)at-Header,key=pos/Stride,local=pos%Stride;
        if(f.Cached!=key){f.Cached=-1;DrawWorker.Geometry(f.Fine,key,f.Row);f.Cached=key;}
        int len=Math.Min(Stride-local,target.Length);
        f.Row.AsSpan(local,len).CopyTo(target);return len;
    }
}
