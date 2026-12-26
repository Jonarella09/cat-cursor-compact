using System.Diagnostics;
using System.Runtime.InteropServices;
using static System.Math;

// Timed interleaved pairs on the same path. Neither HWND is shown, no device is
// registered and the test never changes the OS pointer or global preferences.
internal static class TurnTest
{
    [DllImport("kernel32.dll")]static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")]static extern bool QueryThreadCycleTime(nint thread,out ulong cycles);
    static ulong Cycles()=>QueryThreadCycleTime(GetCurrentThread(),out ulong c)?c:throw new InvalidOperationException();

    internal static int Run(){
        const int n=960, passes=4;
        const double dt=1.0/120;
        using var overlay=new Overlay();
        var cat=overlay.Cat;
        using var surface=new Surface(1);
        var expected=new (int pose,int x,int y)[n];
        Point[] path=new Point[n];
        for(int i=0;i<n;i++){
            double t=i*dt;
            path[i]=new Point((int)Round(620+156*Sin(t*3.3)+34*Cos(t*8.5)),
                              (int)Round(390+83*Cos(t*4.4)+19*Sin(t*7.7)));
        }
        Console.WriteLine("Hidden turn study at 120 Hz. Four paired 960-frame passes per coat. Same movement and hotspot with reactive motion off/on.");
        foreach(bool orange in new[]{false,true}){
            cat.SetOrange(orange);
            long[][] times=[new long[n*passes],new long[n*passes]];
            long[][] all=[new long[n*passes],new long[n*passes]];
            ulong[] cycles=new ulong[2];
            int[] changes=new int[2];
            int leads=0,lag=0,neutral=0;
            long allocation=0;
            for(int j=-1;j<passes;j++){
                for(int k=0;k<2;k++){
                    int mode=j<0?k:(j&1)^k;
                    cat.Bank.Face.Enabled=mode==1;
                    cat.Reset();
                    int before=cat.FrameChanges;
                    long startAllocation=GC.GetAllocatedBytesForCurrentThread();
                    ulong start=Cycles();
                    for(int i=0;i<n;i++){
                        Point p=path[i];
                        long a=Stopwatch.GetTimestamp();
                        cat.Render(surface.Pixels,dt,p.X,p.Y,1,false,false,false,0);
                        long b=Stopwatch.GetTimestamp();
                        surface.Present(overlay.Handle,p,cat);
                        long c=Stopwatch.GetTimestamp();
                        if(j<0&&mode==0)expected[i]=(cat.FrameKey,cat.OffsetX,cat.OffsetY);
                        if(expected[i]!=(cat.FrameKey,cat.OffsetX,cat.OffsetY))
                            throw new InvalidOperationException($"Reactive variant displaced the body at {i}.");
                        if(mode==0&&(cat.Variant&15)!=0)throw new InvalidOperationException("Expression off failed.");
                        if(j<0)continue;
                        if(mode==1){
                            if((cat.Variant&15)==0)neutral++;
                            else if(((cat.Variant&15)-1)%6<=2)leads++;
                            else lag++;
                        }
                        times[mode][n*j+i]=b-a;
                        all[mode][n*j+i]=c-a;
                    }
                    if(j<0)continue;
                    cycles[mode]+=Cycles()-start;
                    allocation+=GC.GetAllocatedBytesForCurrentThread()-startAllocation;
                    changes[mode]+=cat.FrameChanges-before;
                }
            }
            if(leads==0||lag==0)throw new InvalidOperationException("Missing gaze or tail response.");
            Console.WriteLine($"{(orange?"Orange":"Black")} | head lead {leads}, tail following {lag}, neutral or other clip {neutral}, allocated {allocation} B.");
            static string Stats(long[] ticks){
                Array.Sort(ticks);
                double Us(double v)=>v*1e6/Stopwatch.Frequency;
                return $"{Us(ticks[ticks.Length/2]):F2}/{Us(ticks[(int)(ticks.Length*.95)]):F2}";
            }
            for(int m=0;m<2;m++)
                Console.WriteLine($"  {(m==0?"Off":"On ")} | render p50/p95 {Stats(times[m])} us | including submission {Stats(all[m])} us | {cycles[m]/1e6:F1} Mcycles total | {changes[m]} image changes.");
            cat.Reset();
            for(int i=0;i<240;i++){
                var p=path[^1];cat.IdleSeconds=i*dt;
                cat.Render(surface.Pixels,dt,p.X,p.Y,1,false,false,false,0);
            }
            if((cat.Variant&15)!=0||cat.Bank.Face.Settling)throw new InvalidOperationException("Expression did not settle.");
        }
        return 0;
    }
}
