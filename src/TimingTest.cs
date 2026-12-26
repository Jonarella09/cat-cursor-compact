using System.Diagnostics;
using System.Runtime.InteropServices;
using static System.Math;

// Exercise the worker-to-window handoff and layered uploads. Never register for live
// input or make the diagnostic window visible. Render a controlled 3-second arc.
internal sealed class TimingTest:NativeWindow,IDisposable {
    const int Pulse=0x8000+58;
    readonly Surface s=new(1);
    readonly Renderer r=new();
    readonly PrecisionBell bell;
    int hz,step;
    long start,due;
    long[] stamps=[];
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    TimingTest(){
        CreateHandle(new CreateParams{Style=unchecked((int)0x80000000),ExStyle=0x080800A0,Width=1,Height=1});
        nint target=Handle;
        bell=PrecisionBell.TryStart(()=>Native.PostMessageW(target,Pulse,0,0))??throw new Exception("High resolution wake unavailable");
    }
    protected override void WndProc(ref Message m){
        if(m.Msg!=Pulse){base.WndProc(ref m);return;}
        long now=Stopwatch.GetTimestamp();
        if(now<due){if(!bell.Arm(due))throw new Exception("Timer failed");return;}
        if(step>=stamps.Length)throw new Exception("Unexpected pulse at rest");
        stamps[step]=now;
        double t=(double)step/hz;
        var p=new Point((int)Round(600+260*Sin(4*t)),(int)Round(500+110*Cos(3*t)));
        r.Render(s.Pixels,1.0/hz,p.X,p.Y,1,false,false,false,step==hz?3:step==2*hz?12:0);
        s.Present(Handle,p,r);
        step++;
        if(step<stamps.Length){
            long period=Stopwatch.Frequency/hz;
            due=now-due>=period?now+period:Max(due+period,now+period/2);
            if(!bell.Arm(due))throw new Exception("Timer failed");
        }else{
            bell.Cancel();
            Application.ExitThread();
        }
    }
    internal static int Run(){
        Application.EnableVisualStyles();
        foreach(int rate in new[]{60,72,120,144}){
            using var t=new TimingTest{hz=rate,step=0,stamps=new long[rate*3]};
            t.r.FastSteering=rate>=120;
            using var timeout=new System.Windows.Forms.Timer{Interval=8000};
            timeout.Tick+=(_,_)=>Application.ExitThread();
            timeout.Start();
            t.start=Stopwatch.GetTimestamp();t.due=t.start+Stopwatch.Frequency/rate;
            if(!t.bell.Arm(t.due))throw new Exception("Cannot arm timer");
            Application.Run();timeout.Stop();
            if(t.step!=t.stamps.Length||IsWindowVisible(t.Handle))throw new Exception("Timing check failed");
            var gaps=t.stamps.Zip(t.stamps.Skip(1),(a,b)=>(b-a)*1000d/Stopwatch.Frequency).Order().ToArray();
            Console.WriteLine($"Target {rate}, {t.step} hidden draws, achieved {(t.step-1)*Stopwatch.Frequency/(double)(t.stamps[^1]-t.stamps[0]):F2} Hz, gap p50 {gaps[gaps.Length/2]:F2} ms, p95 {gaps[gaps.Length*95/100]:F2} ms.");
        }
        return 0;
    }
    public void Dispose(){bell.Dispose();s.Dispose();r.Dispose();DestroyHandle();}
}
