using System.Diagnostics;
using System.Runtime.InteropServices;

// Private Preview 13. Direct banks stay independent from the on-demand engine.
internal static class DrawWorker{
    static readonly object gate=new();
    static volatile Runtime11? instance;
    static volatile bool closing;
    static int scheduled;
    // Geometry and the dark rig need this engine on practically every move.
    // Recreating it on wake spends hundreds of milliseconds on the first frame.
    static volatile bool retain;
    internal static void UseCoat(Atlas bank){
        bool was=retain;
        retain=bank.Fur!=null||!Coats.Tabby(bank.Source.Id);
        if(was&&!retain)ScheduleRetirement();
    }
    // Scheduling from the UI must never wait for an active V8 frame.
    // Lock order is gate then lifetime. Interrupt only takes lifetime.
    static readonly object lifetime=new();
    static long touched,requested;
    static int primeEpoch;
    static System.Threading.Timer? retirement;
    static long quietTicks=>Stopwatch.Frequency*15;
    // Once the pointer stops, the first breathing poses have a 400 ms lead-in.
    // Only prime a previously cold engine. The direct movement path never waits.
    internal static void PrimeIdle(int heading,CoatSource coat){
        int serial=Volatile.Read(ref primeEpoch);
        if(instance!=null||closing||Interlocked.CompareExchange(ref scheduled,1,0)!=0)return;
        ThreadPool.QueueUserWorkItem(state=>{
            try{
                var buffer=new uint[32400];
                for(int i=0;i<5;i++){
                    lock(gate){
                        if(closing||serial!=Volatile.Read(ref primeEpoch)||(i==0&&instance!=null))return;
                        RenderOne(3,heading*576+i,coat,buffer,out _,out _,out _);
                    }
                }
            }catch(Exception ex){Debug.WriteLine(ex);}
            finally{Volatile.Write(ref scheduled,0);}
        });
    }
    internal static void ScheduleRetirement(){
        NextPose.Reset(false);
        Interlocked.Increment(ref primeEpoch);
        lock(lifetime){
            if(closing)return;
            requested=Stopwatch.GetTimestamp();
            (retirement??=new System.Threading.Timer(Retire)).Change(15050,Timeout.Infinite);
        }
    }
    // Detach under lifetime, but keep native disposal outside the UI timer lock.
    // Only a gate owner can retire the engine or release the scratch pages.
    static void Release(bool idle){
        Runtime11? old;
        lock(lifetime){
            if(idle){
                if(closing||(instance==null&&scratch==null))return;
                long remaining=quietTicks-(Stopwatch.GetTimestamp()-Math.Max(requested,touched));
                if(remaining>0){
                    retirement!.Change((int)(remaining*1000/Stopwatch.Frequency)+50,Timeout.Infinite);
                    return;
                }
            }
            // Keep the active geometry engine ready, but release frame
            // pages even after an app exclusion, session lock or pause.
            if(idle&&retain){scratch?.pool.OnHidden();return;}
            old=instance;instance=null;
        }
        try{old?.Dispose();}catch(Exception ex){Debug.WriteLine(ex);}
        finally{scratch?.Dispose();scratch=null;}
    }
    static void Retire(object? state){lock(gate)Release(true);}
    static Runtime11 Engine=>instance??=new Runtime11();
    internal static object Access=>gate;
    internal static void AbortPending(){
        lock(lifetime){
            try{instance?.Interrupt();}catch(Exception ex){Debug.WriteLine(ex);}
        }
    }
    sealed class Scratch:IDisposable{
        internal readonly byte[] incoming=new byte[8+180*180*4];
        internal readonly Dictionary<uint,uint> colors=new(8192);
        internal readonly uint[] unique=new uint[32400],mapped=new uint[32400];
        internal readonly FramePool pool=new(cycles:true);
        internal CoatSource? last;
        public void Dispose()=>pool.Dispose();
    }
    static Scratch? scratch;
    static readonly int[] length=[948,168,384,576,576,128,96,40,312,128,80,112,312,28,24,0,40];
    internal static int Generated,Hits;
    // All work and memory now count against the app process.
    internal static double Cpu=>0;
    internal static double Memory=>0;
    internal static void Hide(){
        ScheduleRetirement();
        lock(gate)scratch?.pool.OnHidden();
    }
    internal static void Close(){
        lock(lifetime){
            if(closing)return;
            closing=true;retirement?.Dispose();retirement=null;
        }
        NextPose.Reset(true);
        // A cold prime runs on the thread pool, outside NextPose's join.
        if(!Monitor.TryEnter(gate,1500)){
            AbortPending();
            if(!Monitor.TryEnter(gate,1000)){
                // Never dispose a native renderer from under an active call.
                ThreadPool.QueueUserWorkItem(_=>{lock(gate)Release(false);});
                return;
            }
        }
        try{Release(false);}finally{Monitor.Exit(gate);}
    }
    internal static int GeometryRequests;
    internal static void Geometry(bool fine,int index,Span<byte> row){
        if(row.Length!=1408||(uint)index>=(uint)(fine?FineBank.Total:85824))throw new ArgumentException("Wrong rig key or dimension");
        lock(gate){
            if(closing)throw new ObjectDisposedException(nameof(DrawWorker));
            touched=Stopwatch.GetTimestamp();Engine.Geometry(fine,index,row);
            GeometryRequests++;
        }
    }
    static void Project(Span<uint> src,CoatSource coat){
        if((coat.Id==Coat.Black||coat.Id==Coat.OrangeTabby)&&coat.Draft==null&&!coat.TrackFur)return;
        var colors=scratch!.colors;var unique=scratch.unique;var mapped=scratch.mapped;
        int n=0;
        foreach(uint pixel in src){
            if(pixel!=0&&colors.TryAdd(pixel,0))unique[n++]=pixel;
        }
        if(n>0){
            unique.AsSpan(0,n).CopyTo(mapped);
            Coats.Recolor(mapped.AsSpan(0,n),coat);
            for(int i=0;i<n;i++)colors[unique[i]]=mapped[i];
        }
        for(int i=0;i<src.Length;i++){uint p=src[i];if(p!=0)src[i]=colors[p];}
        if(colors.Count>32768)colors.Clear();
    }
    internal static void Get(int bank,int key,CoatSource coat,Span<uint> target,out int x,out int y,out Rectangle bounds)=>NextPose.Get(bank,key,coat,target,out x,out y,out bounds);
    internal static void RenderOne(int bank,int key,CoatSource coat,Span<uint> target,out int x,out int y,out Rectangle bounds){
        lock(gate){
            if(closing)throw new ObjectDisposedException(nameof(DrawWorker));
            touched=Stopwatch.GetTimestamp();var s=scratch??=new Scratch();var pool=s.pool;var incoming=s.incoming;
            if(s.last!=coat){pool.Reset();s.colors.Clear();s.last=coat;}
            int tag=(bank<<16)|key;
            if(pool.TryRestore(tag,0,target,out x,out y,out bounds)){Hits++;return;}
            int step=bank==15?1:bank==17?12:length[bank];
            int h=key/step,phase=key%step+(bank==17?1:0);
            if(bank==15){
                h=key switch{<64=>0,<1856=>1,<3136=>2,<4800=>3,<6464=>4,_=>5};
                phase=key-(h switch{0=>0,1=>64,2=>1856,3=>3136,4=>4800,_=>6464});
            }
            Engine.Frame(bank,Coats.Tabby(coat.Id)?1:0,h,phase,incoming);
            var bytes=incoming.AsSpan();
            x=BitConverter.ToInt16(bytes);y=BitConverter.ToInt16(bytes[2..]);
            bounds=new Rectangle(bytes[4],bytes[5],bytes[6],bytes[7]);
            if(bounds.Width<1||bounds.Height<1||bounds.Right>180||bounds.Bottom>180)throw new InvalidDataException("Invalid generated bounds.");
            var rgba=MemoryMarshal.Cast<byte,uint>(bytes[8..]);
            Project(rgba,coat);rgba.CopyTo(target);
            pool.Store(tag,0,rgba,x,y,bounds);Generated++;
        }
    }
}
