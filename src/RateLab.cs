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
    readonly Point center;
    readonly Renderer? cat;
    readonly Surface? layer;
    readonly CompositionHost? view;
    readonly PrecisionBell bell;
    readonly MonitorClock clock=new();
    int locked;
    long target,period,from,to,alloc;
    int frame,poses,uploads;
    ulong threadStart,processStart,threadCycles,processCycles;
    TimeSpan cpu,spent;
    string? error;
    int late;
    internal RateLab(string setting,int hz){
        mode=setting; rate=hz; n=hz*6;warm=hz*3;period=Stopwatch.Frequency/rate;
        starts=new long[n];ends=new long[n];
        var (p,s)=CompositionTest.Location();center=p;
        clock.Sampling=mode switch{"classic"=>0,"midpoint"=>1,_=>2};
        clock.Select(Native.MonitorFromPoint(center,2),hz,hz==144);
        period=clock.Period;
        CreateHandle(new CreateParams{Caption="Cat motion comparison",Style=unchecked((int)0x80000000),ExStyle=0x080800A8,Width=1,Height=1});
        nint h=Handle;bell=PrecisionBell.TryStart(()=>Native.PostMessageW(h,Pulse,0,0))??throw new InvalidOperationException();
        if(mode!="native"){
            cat=new Renderer();layer=new Surface(s);
            if(mode!="layered")view=new CompositionHost(mode is "warp" or "direct" or "midpoint" or "classic",mode is "direct" or "dx" or "midpoint" or "classic");
            layer.Regions=mode!="composed";
        }
    }
    void StartMeasure(){
        self.Refresh();poses=cat?.FrameChanges??0;uploads=view?.Uploads??0;
        cpu=self.TotalProcessorTime;
        processStart=Cycles(self.Handle,false);threadStart=Cycles(GetCurrentThread(),true);
        alloc=GC.GetAllocatedBytesForCurrentThread();
        from=Stopwatch.GetTimestamp();
    }
    void EndMeasure(){
        to=Stopwatch.GetTimestamp();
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
                    starts[index]=Stopwatch.GetTimestamp();
                    if(clock.Locked)locked++;
                    if(now-target>=period)late++;
                }
                var point=CompositionTest.Frame(cat!,layer!,frame,center,rate);
                layer!.Present(Handle,point,cat!,view);
                if(frame==0){
                    if(view!=null)view.Show();
                    else if(!Native.SetWindowPos(Handle,-1,0,0,0,0,0x53))throw new Exception("show failed");
                }
                if(index>=0)ends[index]=Stopwatch.GetTimestamp();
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
        using var timer=new System.Windows.Forms.Timer{Interval=15000};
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
            mode,rate=active?rate:0,from,to,sec,frames=active?n:0,poses,uploads,late,locked,monitorHz=clock.DisplayHz,clockHz=clock.Hz,
            hz=active?(n-1)*1000d/(us*(ends[^1]-ends[0])/1000):0,
            p50_us=work[n/2],p95_us=work[n*95/100],p99_us=work[n*99/100],
            gap50_ms=gaps[gaps.Length/2],gap95_ms=gaps[gaps.Length*95/100],gap99_ms=gaps[gaps.Length*99/100],max_ms=gaps[^1],
            longGaps=gaps.Count(x=>x>1500d/rate), threadMcps=threadCycles/1e6/sec, processMcps=processCycles/1e6/sec,
            machineCpu=spent.TotalSeconds*100/sec/Environment.ProcessorCount,
            privateMiB=self.PrivateMemorySize64/1048576d,alloc
        };
    }
    internal static int Run(string mode,string path,int hz=120){
        if(mode is not ("native" or "layered" or "composed" or "region" or "warp" or "direct" or "dx" or "midpoint" or "classic")||hz is not (120 or 144))throw new ArgumentException();
        using var output=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        Application.EnableVisualStyles();
        using var lab=new RateLab(mode,hz);
        lab.Measure();
        JsonSerializer.Serialize(output,lab.Results());return 0;
    }
    public void Dispose(){
        bell.Dispose();view?.Dispose();layer?.Dispose();cat?.Dispose();self.Dispose();
        if(Handle!=0){Native.ShowWindow(Handle,0);DestroyHandle();}
    }
}
