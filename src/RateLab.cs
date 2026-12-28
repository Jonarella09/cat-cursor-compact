using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text.Json;

// Timed visible replay. No input registration, mouse automation or OS cursor changes.
// The test uses the same precision timer, gesture logic and animation files as the app.
internal sealed class RateLab : NativeWindow,IDisposable {
    const int Pulse=0x8000+71;
    [DllImport("kernel32.dll")]static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")]static extern bool QueryThreadCycleTime(nint h,out ulong c);
    [DllImport("kernel32.dll")]static extern bool QueryProcessCycleTime(nint h,out ulong c);
    static ulong Cycles(nint h,bool thread)=>(thread?QueryThreadCycleTime(h,out var c):QueryProcessCycleTime(h,out c))?c:throw new InvalidOperationException();
    readonly string mode;
    readonly int rate;
    readonly int warm;
    readonly int n;
    readonly Process self=Process.GetCurrentProcess();
    readonly long[] starts,ends;
    readonly long[] due,post,renderEnd;
    readonly int[] surface,keys,sent;
    readonly int duration=int.TryParse(Environment.GetEnvironmentVariable("CAT_TRACE_SECONDS"),out int seconds)?Math.Clamp(seconds,3,480):6;
    readonly Point center;
    readonly Renderer? cat;
    readonly Surface? layer;
    readonly CompositionHost? view;
    readonly PrecisionBell bell;
    readonly MonitorClock clock=new();
    int locked, resizes;
    long surfaceArea;
    Size previous;
    long target,period,from,to,alloc;
    int frame,poses,uploads;
    ulong threadStart,processStart,threadCycles,processCycles;
    TimeSpan cpu,spent;
    string? error;
    int late;
    internal RateLab(string setting,int hz){
        mode=setting; rate=hz; n=hz*duration;warm=hz*3;period=Stopwatch.Frequency/rate;
        starts=new long[n];ends=new long[n];due=new long[n];post=new long[n];renderEnd=new long[n];
        surface=new int[n];keys=new int[n];sent=new int[n];
        var (p,s)=CompositionTest.Location();center=p;
        if(route=="breath"){
            var work=Screen.FromPoint(p).WorkingArea;
            center=new Point(work.Right-(int)((setting=="midpoint"?268:119)*s),work.Bottom-(int)(119*s));
        }
        clock.Sampling=mode switch{"classic"=>0,"midpoint" or "gpu-midpoint"=>1,_=>2};
        clock.Select(Native.MonitorFromPoint(center,2),hz,hz==144);
        period=clock.Period;
        CreateHandle(new CreateParams{Caption="Cat motion comparison",Style=unchecked((int)0x80000000),ExStyle=0x080800A8,Width=1,Height=1});
        nint h=Handle;bell=PrecisionBell.TryStart(()=>Native.PostMessageW(h,Pulse,(nint)Stopwatch.GetTimestamp(),0))??throw new InvalidOperationException();
        if(mode!="native"){
            cat=new Renderer();
            if(Environment.GetEnvironmentVariable("CAT_REPLAY_SNOWDROP")=="1"){
                cat.SetCoat(route=="tortie"?Coat.Tortie:Coat.Snowdrop);cat.Sizes=new(91,58);cat.UseReach=true;
            }
            long prepareStart=Stopwatch.GetTimestamp();
            PrepareCoat.Load(cat.Bank);
            prepareUs=Stopwatch.GetElapsedTime(prepareStart).TotalMicroseconds;
            MotionReadAhead.Arm(cat.Bank);
            layer=new Surface(s,false,Math.Max(cat.Sizes.Normal,cat.Sizes.Menu));
            if(mode!="layered")view=new CompositionHost(mode is "warp" or "direct" or "midpoint" or "classic",mode is "direct" or "dx" or "midpoint" or "gpu-midpoint" or "classic");
            layer.Regions=mode!="composed";
        }
    }
    readonly string route=Environment.GetEnvironmentVariable("CAT_ROUTE")??"normal";
    static Point SelectRoute(Renderer r, Surface s, int frame, Point center, int hz, string scene){
        if(scene is "orbit" or "tortie"){
            double a=Math.Tau*frame/(hz*8.0);
            Point p=new(center.X+(int)Math.Round(144*Math.Cos(a)),center.Y+(int)Math.Round(54*Math.Sin(a)));
            r.IdleSeconds=0;r.Render(s.Pixels,1d/hz,p.X,p.Y,s.Scale,false,false,false,0);return p;
        }
        if(scene is "typepaws" or "typeseat"){
            r.AutoRest=true;r.TypingNow=scene=="typepaws";r.IdleSeconds=r.TypingNow?0:4.4+(frame/(double)hz)%8;
            r.Render(s.Pixels,1d/hz,center.X,center.Y,s.Scale,false,false,false,0);return center;
        }
        if(scene=="breath"){r.IdleSeconds=.4+frame%576/(double)hz;r.Render(s.Pixels,1d/hz,center.X,center.Y,s.Scale,false,false,false,0);return center;}
        if(scene=="resting"){r.IdleSeconds=frame/(double)hz;r.Render(s.Pixels,1d/hz,center.X,center.Y,s.Scale,false,false,false,0);return center;}
        if(scene=="normal")return CompositionTest.Frame(r,s,frame,center,hz);
        int i=scene=="step"?frame%864:frame;
        int x=center.X+(i<432?i/8:54-(i-432)/8),y=center.Y+(int)Math.Round(6*Math.Sin(.02*i));
        if(scene=="sleep"){x=center.X;y=center.Y;r.IdleSeconds=13+i/(double)hz;}else r.IdleSeconds=0;
        r.Render(s.Pixels,1d/hz,x,y,s.Scale,false,false,false,0);
        return new Point(x,y);
    }
    double prepareUs;long shownAt,startTick;double coldMax,firstUs,workerSpent;int coldLong, genAtEnd,hitsAtEnd,readyAtEnd,madeAtEnd,missAtEnd, made,ready,miss;double startGen;int generated,hits;void StartMeasure(){made=NextPose.Made;ready=NextPose.Ready;miss=NextPose.Miss;startGen=DrawWorker.Cpu;generated=DrawWorker.Generated;hits=DrawWorker.Hits;
        if(layer!=null){layer.NativeFrames=layer.DiffFrames=layer.SkippedUploads=0;layer.DamagePixels=layer.PriorPixels=0;} self.Refresh();poses=cat?.FrameChanges??0;uploads=view?.Uploads??0;
        cpu=self.TotalProcessorTime;
        processStart=Cycles(self.Handle,false);threadStart=Cycles(GetCurrentThread(),true);
        alloc=GC.GetAllocatedBytesForCurrentThread();
        from=Stopwatch.GetTimestamp();
    }
    void EndMeasure(){
        to=Stopwatch.GetTimestamp();
        madeAtEnd=NextPose.Made;readyAtEnd=NextPose.Ready;missAtEnd=NextPose.Miss;
        genAtEnd=DrawWorker.Generated;hitsAtEnd=DrawWorker.Hits;workerSpent=DrawWorker.Cpu-startGen;
        alloc=GC.GetAllocatedBytesForCurrentThread()-alloc;
        threadCycles=Cycles(GetCurrentThread(),true)-threadStart;processCycles=Cycles(self.Handle,false)-processStart;
        self.Refresh();spent=self.TotalProcessorTime-cpu;
        poses=(cat?.FrameChanges??0)-poses;uploads=(view?.Uploads??0)-uploads;
    }
    protected override void WndProc(ref Message m){
        if(m.Msg!=Pulse){base.WndProc(ref m);return;}
        try{
            long now=Stopwatch.GetTimestamp();
            if(now>=target){
                int index=frame-warm;
                if(index==0)StartMeasure();
                if(index>=0){
                    starts[index]=Stopwatch.GetTimestamp();due[index]=target;post[index]=(long)m.WParam;
                    if(clock.Locked)locked++;
                    if(now-target>=period)late++;
                }
                if(index<0)startTick=Stopwatch.GetTimestamp();var point=SelectRoute(cat!,layer!,frame,center,rate,route);
                if(index>=0)renderEnd[index]=Stopwatch.GetTimestamp();
                layer!.Present(Handle,point,cat!,view);
                if(index<0){
                    double cost=Stopwatch.GetElapsedTime(startTick).TotalMicroseconds;
                    if(cost>coldMax)coldMax=cost;
                    if(cost>1e6/rate)coldLong++;
                    if(frame==0)firstUs=cost;
                }
                if(frame==0){
                    if(view!=null)view.Show();
                    else if(!Native.SetWindowPos(Handle,-1,0,0,0,0,0x53))throw new Exception("show failed");
                    shownAt=Stopwatch.GetTimestamp();
                }
                if(index>=0){
                    ends[index]=Stopwatch.GetTimestamp();
                    var size=layer.PresentedSize;
                    surface[index]=size.Width*size.Height;keys[index]=cat!.VisualKey;sent[index]=view?.Uploads??0;surfaceArea+=surface[index];
                    if(size!=previous&&!previous.IsEmpty)resizes++;
                    previous=size;
                }
                if(++frame==n+warm){EndMeasure();Application.ExitThread();return;}
                target=clock.Next(now,target);
            }
            if(!bell.Arm(target))throw new Exception("Timer error");
        }catch(Exception e){error=e.ToString();Application.ExitThread();}
    }
    void Measure(){
        if(mode=="native"){
            Thread.Sleep(3000);
            StartMeasure();Thread.Sleep(6000);EndMeasure();
            return;
        }
        using var timer=new System.Windows.Forms.Timer{Interval=(duration+18)*1000};
        timer.Tick+=(_,_)=>Application.ExitThread();timer.Start();
        target=Stopwatch.GetTimestamp()+period;
        if(!bell.Arm(target))throw new InvalidOperationException();
        Application.Run();timer.Stop();
        if(error!=null||frame!=n+warm)throw new InvalidOperationException(error??"Timeout");
    }
    object Results(){
        bool active=mode!="native";
        double us=1e6/Stopwatch.Frequency;
        var work=ends.Zip(starts,(a,b)=>us*(a-b)).Order().ToArray();
        var gaps=ends.Skip(1).Zip(ends,(a,b)=>us*(a-b)/1000).Order().ToArray();
        double sec=(to-from)/(double)Stopwatch.Frequency;
        return new {
            mode,route,nativeFrames=layer?.NativeFrames,diffFrames=layer?.DiffFrames,skippedUploads=layer?.SkippedUploads,priorPx=layer?.PriorPixels,submittedPx=layer?.DamagePixels,inverseUsed=Inverse.NativeUses,idleNative=NativeSteps.NativeActive||Inverse.NativeUses!=0,shownAt,prepareUs,firstUs,coldMax,coldLong,lifetimeGenerated=DrawWorker.Generated,rigRequests=DrawWorker.GeometryRequests,workerCpu=100*workerSpent/sec/Environment.ProcessorCount,workerMem=DrawWorker.Memory,ahead=madeAtEnd-made,ready=readyAtEnd-ready,errors=NextPose.Errors,waits=missAtEnd-miss,hits=hitsAtEnd-hits,rendered=genAtEnd-generated,cached=hitsAtEnd-hits,readAheadBytes=MotionReadAhead.Bytes,meanSurfacePixels=active?surfaceArea/(double)n:0,resizes,
            rate=active?rate:0,from,to,sec,frames=active?n:0,poses,uploads,late,locked,monitorHz=clock.DisplayHz,clockHz=clock.Hz,
            hz=active?(n-1)*1000d/(us*(ends[^1]-ends[0])/1000):0,
            p50_us=work[n/2],p95_us=work[n*95/100],p99_us=work[n*99/100],
            gap50_ms=gaps[gaps.Length/2],gap95_ms=gaps[gaps.Length*95/100],gap99_ms=gaps[gaps.Length*99/100],max_ms=gaps[^1],
            longGaps=gaps.Count(x=>x>1500d/rate), threadMcps=threadCycles/1e6/sec, processMcps=processCycles/1e6/sec,
            machineCpu=spent.TotalSeconds*100/sec/Environment.ProcessorCount,
            privateMiB=self.PrivateMemorySize64/1048576d,alloc
        };
    }
    internal static int Run(string mode,string path,int hz=120){
        if(mode is not ("native" or "layered" or "composed" or "region" or "warp" or "direct" or "dx" or "midpoint" or "gpu-midpoint" or "classic")||hz is not (120 or 144))throw new ArgumentException();
        using var output=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        Application.EnableVisualStyles();
        using var lab=new RateLab(mode,hz);
        lab.Measure();
        JsonSerializer.Serialize(output,lab.Results());
        using var w=new StreamWriter(path+".frames.csv");
        w.WriteLine("id,due,post,start,renderEnd,end,area,key,uploads");
        for(int i=0;i<lab.n;i++)w.WriteLine($"{i},{lab.due[i]},{lab.post[i]},{lab.starts[i]},{lab.renderEnd[i]},{lab.ends[i]},{lab.surface[i]},{lab.keys[i]},{lab.sent[i]}");
        return 0;
    }
    public void Dispose(){
        bell.Dispose();view?.Dispose();layer?.Dispose();cat?.Dispose();self.Dispose();
        if(Handle!=0){Native.ShowWindow(Handle,0);DestroyHandle();}
    }
}
