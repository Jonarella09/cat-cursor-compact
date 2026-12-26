using System.Diagnostics;
using System.Runtime.InteropServices;
using static System.Math;
internal static class Diagnostics {
    [DllImport("user32.dll")]static extern nint WindowFromPoint(Point p);
    [DllImport("user32.dll")]static extern nint GetForegroundWindow();
    [DllImport("kernel32.dll",SetLastError=true)] static extern nint CreateWaitableTimerExW(nint a,nint name,int flags,int access);
    [DllImport("kernel32.dll")]static extern bool SetWaitableTimer(nint h,ref long t,int p,nint completion,nint arg,bool resume);
    [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(nint h,uint timeout);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(nint h);
    static double Us(long t)=>t*1e6/Stopwatch.Frequency;
    internal static void Check(Renderer r){
        var pixels=new uint[Renderer.Size*Renderer.Size];
        int changed=0;
        foreach(bool orange in new[]{false,true}){
            r.SetOrange(orange);
            for(int i=0;i<Atlas.Total;i++){
                r.Bank.Expand(i,pixels,out int dx,out int dy);
                if(Abs(dx)>65||Abs(dy)>88||Array.TrueForAll(pixels,p=>p==0))throw new InvalidDataException();
                if(dx!=0||dy!=-36)changed++;
            }
        }
        r.SetOrange(false);
        Console.WriteLine($"Decoded {2*Atlas.Total} images across both coats. Offset compensation on {changed}.");
        using var layer=new Surface(1);
        bool active=false;
        for(int j=0;j<120;j++)active=r.Render(layer.Pixels,1.0/120,100,100,1,false,false,false,0);
        if(active)throw new Exception("Idle failure");
        r.Render(layer.Pixels,1.0/120,100,100,1,true,false,false,1);
        if(r.State!=3)throw new Exception("Primary failure");
        r.Render(layer.Pixels,1.0/120,151,110,1,true,false,false,0);
        if(r.State!=5)throw new Exception("Drag failure");
        using(var other=new Surface(1.5)){
            r.Render(other.Pixels,1.0/120,152,110,1.5,true,false,false,0);
            if(r.State!=5)throw new Exception("Mixed-DPI drag failure");
        }
        r.Render(layer.Pixels,1.0/120,151,110,1,false,false,false,2);
        r.Render(layer.Pixels,1.0/120,151,110,1,false,true,false,4);
        if(r.State!=4)throw new Exception("Secondary failure");
        for(int j=0;j<130;j++)active=r.Render(layer.Pixels,1.0/120,151,110,1,false,false,true,j==0?8:0);
        if(active||r.Zoom>.59)throw new Exception("Menu failure");
        for(int j=0;j<160;j++)active=r.Render(layer.Pixels,1.0/120,151,110,1,false,false,false,0);
        if(active||r.State!=0||r.Zoom!=1)throw new Exception("Recovery failure");
        r.Reset();
        Console.WriteLine("Idle, primary, drag, release, secondary, compact menu and recovery passed.");
    }
    static Point Trace(Renderer r,Surface layer,int i,double dt,int cx=562,int cy=363){
        int j=i%360;
        int x=cx+(int)Round(206*Sin(i/92.0)+53*Sin(i/21.0)),y=cy+(int)Round(91*Cos(i/57.0));
        int flags=j switch {44=>3,127=>12,216=>1,268=>2,_=>0};
        r.Render(layer.Pixels,dt,x,y,layer.Scale,j>=216&&j<268,false,false,flags);return new(x,y);
    }
    internal static void Compare(Overlay window){
        var r=window.Cat;r.Reset();
        using var layer=new Surface(1);
        int n=1800,warm=720;
        long[] draw=new long[n],full=new long[n];
        int changes=0,misses=0,hits=0;
        for(int i=0;i<n+warm;i++){
            if(i==warm){changes=r.FrameChanges;misses=r.Bank.Misses;hits=r.Bank.Hits;}
            long a=Stopwatch.GetTimestamp();
            var p=Trace(r,layer,i,1.0/120);
            long b=Stopwatch.GetTimestamp();
            layer.Present(window.Handle,p,r);
            if(i>=warm){full[i-warm]=Stopwatch.GetTimestamp()-a;draw[i-warm]=b-a;}
        }
        Array.Sort(draw);Array.Sort(full);
        Console.WriteLine($"1800 matching trajectory samples at 120 Hz. Draw p50/p95 {Us(draw[n/2]):F2}/{Us(draw[1710]):F2} us. With hidden submission {Us(full[n/2]):F2}/{Us(full[1710]):F2} us. Changes {r.FrameChanges-changes}, cache hits {r.Bank.Hits-hits}, uncached {r.Bank.Misses-misses}.");
    }
    // Brief visible test only. No global input registration and no mouse or keyboard simulation.
    internal static unsafe int Probe(){
        using var overlay=new Overlay();
        var r=overlay.Cat;
        var bounds=Screen.PrimaryScreen!.WorkingArea;
        int cx=bounds.Left+bounds.Width/2,cy=bounds.Top+bounds.Height/2;
        Native.GetDpiForMonitor(Native.MonitorFromPoint(new Point(cx,cy),2),0,out uint dpi,out _);
        using var layer=new Surface(dpi>0?dpi/96.0:1);
        var p=Trace(r,layer,0,1.0/120,cx,cy);
        layer.Present(overlay.Handle,p,r);
        uint* image=(uint*)layer.Pixels;
        int k=0;
        for(int i=0;i<Renderer.Size*Renderer.Size;++i)if(image[i]==0xff060606||image[i]>0xff000000 && image[i]<0xff303030){k=i;break;}
        if(k==0)throw new Exception("No opaque pixel");
        var spot=new Point(p.X+r.OffsetX+(int)Round((k%Renderer.Size-Renderer.Size/2)*layer.Scale),p.Y+r.OffsetY+(int)Round((k/Renderer.Size-Renderer.Size/2)*layer.Scale));
        var prior=WindowFromPoint(spot);var foreground=GetForegroundWindow();
        if(!Native.SetWindowPos(overlay.Handle,-1,0,0,0,0,0x53))throw new System.ComponentModel.Win32Exception();
        Application.DoEvents();
        var after=WindowFromPoint(spot);
        Console.WriteLine($"Visible test at {layer.Width}px. Original target retained={prior==after&&prior!=0}. Overlay not hit={after!=overlay.Handle}. Focus retained={foreground==GetForegroundWindow()}.");
        if(prior!=after||after==overlay.Handle||prior==0)return 2;
        var timer=CreateWaitableTimerExW(0,0,2,0x1F0003);
        if(timer==0)throw new System.ComponentModel.Win32Exception();
        using var proc=Process.GetCurrentProcess();
        try{
            int pass=0;
            Console.WriteLine("First block is warmup. Three samples each at 60 and 120 Hz follow.");
            foreach(int rate in new[]{120,60,120,120,60,60,120,0}){
                int count=rate==0?3:rate*3;
                if(rate==0){
                    for(int j=0;j<120;j++)r.Render(layer.Pixels,1.0/120,cx,cy,layer.Scale,false,false,false,0);
                    layer.Present(overlay.Handle,new(cx,cy),r);
                }
                var times=new long[count];
                var cpu=proc.TotalProcessorTime;
                long start=Stopwatch.GetTimestamp();
                for(int f=0;f<count;f++){
                    long due=start+Stopwatch.Frequency*(f+1)/Max(1,rate);
                    long duration=-(due-Stopwatch.GetTimestamp())*10000000/Stopwatch.Frequency;
                    if(duration<0){if(!SetWaitableTimer(timer,ref duration,0,0,0,false))throw new Exception("Timer failure"); WaitForSingleObject(timer,1200);}
                    Application.DoEvents();
                    if(rate==0)continue;
                    long tick=Stopwatch.GetTimestamp();
                    int index=f*120/rate;
                    int j=index%360;
                    int x=cx+(int)Round(206*Sin(index/92.0)+53*Sin(index/21.0)),y=cy+(int)Round(91*Cos(index/57.0));
                    int flags=j switch {44=>3,126=>12,216=>1,268=>2,_=>0};
                    r.Render(layer.Pixels,1.0/rate,x,y,layer.Scale,j>=216&&j<268,false,false,flags);
                    var point=new Point(x,y);
                    layer.Present(overlay.Handle,point,r);
                    times[f]=Stopwatch.GetTimestamp()-tick;
                }
                double elapsed=Us(Stopwatch.GetTimestamp()-start)*1e-6;
                double used=(proc.TotalProcessorTime-cpu).TotalMilliseconds;
                proc.Refresh();Array.Sort(times);
                Console.Write($"Pass {pass++}: ");
                Console.WriteLine($"Scripted {rate} Hz for {elapsed:F2}s | CPU {used:F1}ms ({.1*used/elapsed:F2}% of one logical CPU) | p50/p95 {Us(times[count/2]):F2}/{Us(times[count*95/100]):F2} us | private {proc.PrivateMemorySize64/1048576.0:F1} MiB | working set {proc.WorkingSet64/1048576.0:F1} MiB");
            }
        }finally{Native.ShowWindow(overlay.Handle,0);CloseHandle(timer);}
        return 0;
    }
}
