using System.Diagnostics;
using System.Runtime.InteropServices;

// --idle-test. Compare the old and new poses under the same one-shot scheduler.
// The window has no input registration and is never shown. Timestamps mark
// completed layered-window submissions, not physical display presentations.
internal static class IdleTest
{
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("kernel32.dll")] static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(nint thread,out ulong cycles);
    static readonly long Frequency=Stopwatch.Frequency;
    static ulong Cycles()=>QueryThreadCycleTime(GetCurrentThread(),out ulong result)
        ?result:throw new InvalidOperationException("Thread cycle count unavailable.");

    sealed class Pass:NativeWindow,IDisposable
    {
        const int Pulse=0x8000+62;
        readonly Surface surface=new(1);
        readonly Renderer cat=new();
        readonly Process process=Process.GetCurrentProcess();
        readonly PrecisionBell bell;
        readonly Point point=new(520,450);
        readonly int hz;
        readonly bool orange;
        // Measure all four seconds of the detailed tail, including the initial draw.
        const int Capacity=4*144+1;
        readonly long[] completed=new long[Capacity], costs=new long[Capacity], renderCosts=new long[Capacity];
        readonly int[] poses=new int[Capacity];
        long start,end,due,previous,renderAllocation,threadAllocation;
        int frames,draws,overruns;
        ulong cycles;
        TimeSpan cpu;
        bool finished;

        internal Pass(bool orange,bool legacy)
        {
            this.orange=orange;
            hz=legacy?8:cat.MotionHz;
            CreateHandle(new CreateParams{Style=unchecked((int)0x80000000),ExStyle=0x080800A0,Width=1,Height=1});
            nint target=Handle;
            bell=PrecisionBell.TryStart(()=>Native.PostMessageW(target,Pulse,0,0))
                ??throw new InvalidOperationException("High resolution timer unavailable.");
            cat.SetOrange(orange);
            cat.LegacyIdle=legacy;
        }

        void Arm(long deadline)
        {
            due=deadline;
            if(!bell.Arm(due))throw new InvalidOperationException("Idle test timer failed.");
        }
        void Draw(double elapsed,double dt)
        {
            cat.IdleSeconds=.4+elapsed;
            cat.Render(surface.Pixels,dt,point.X,point.Y,1,false,false,false,0);
        }
        internal void Measure()
        {
            // Warm the actual clip and upload path, then reset the pose to
            // standing so the first measured sample has work to do.
            for(int i=0;i<hz*4;i++){
                Draw(i/(double)hz,1d/hz);
                surface.Present(Handle,point,cat);
            }
            cat.Reset();
            cat.LegacyIdle=hz==8;
            cat.Render(surface.Pixels,1d/hz,point.X,point.Y,1,false,false,false,0);
            surface.Present(Handle,point,cat);
            _=Cycles();
            _=process.TotalProcessorTime;
            using var timeout=new System.Windows.Forms.Timer{Interval=8000};
            timeout.Tick+=(_,_)=>Application.ExitThread();
            timeout.Start();
            Arm(Stopwatch.GetTimestamp()+Frequency/20);
            Application.Run();
            timeout.Stop();
            if(!finished||frames<2||IsWindowVisible(Handle))
                throw new InvalidOperationException("Hidden idle pacing check failed.");
            Report();
        }

        protected override void WndProc(ref Message m)
        {
            if(m.Msg!=Pulse){base.WndProc(ref m);return;}
            if(finished)return;
            long now=Stopwatch.GetTimestamp();
            if(now<due){Arm(due);return;}
            if(start==0){
                cpu=process.TotalProcessorTime;
                cycles=Cycles();
                threadAllocation=GC.GetAllocatedBytesForCurrentThread();
                start=now=Stopwatch.GetTimestamp();
                end=start+4*Frequency;
            }
            if(now>=end){
                end=now;
                threadAllocation=GC.GetAllocatedBytesForCurrentThread()-threadAllocation;
                cycles=Cycles()-cycles;
                cpu=process.TotalProcessorTime-cpu;
                finished=true;
                bell.Cancel();
                Application.ExitThread();
                return;
            }
            if(draws>=hz*4+1||draws>=costs.Length)throw new InvalidOperationException("Excess idle timer wakeups.");
            double t=(now-start)/(double)Frequency;
            double dt=previous==0?1d/hz:(now-previous)/(double)Frequency;
            previous=now;
            long allocated=GC.GetAllocatedBytesForCurrentThread();
            long a=Stopwatch.GetTimestamp();
            Draw(t,dt);
            long b=Stopwatch.GetTimestamp();
            surface.Present(Handle,point,cat);
            long c=Stopwatch.GetTimestamp();
            renderAllocation+=GC.GetAllocatedBytesForCurrentThread()-allocated;
            renderCosts[draws]=b-a;
            costs[draws++]=c-a;
            if(frames==0||cat.VisualKey!=poses[frames-1]){
                poses[frames]=cat.VisualKey;
                completed[frames++]=c;
            }
            double delay=cat.NextWakeSeconds;
            if(!(delay>0&&delay<=1))throw new InvalidOperationException("Invalid standing idle deadline.");
            // Use the pose's actual next deadline, anchored to the time sampled
            // before rendering. Never replay missed frames to fill the count.
            long next=Math.Min(end,now+(long)Math.Ceiling(delay*Frequency));
            if(c>next)overruns++;
            Arm(next);
        }

        void Report()
        {
            var gaps=new long[frames-1];
            for(int i=0;i<gaps.Length;i++)gaps[i]=completed[i+1]-completed[i];
            Array.Sort(gaps);
            Array.Sort(costs,0,draws);
            Array.Sort(renderCosts,0,draws);
            static double Ms(long ticks)=>ticks*1000d/Frequency;
            static string Stats(long[] sorted,int n)
                =>FormattableString.Invariant($"{Ms(sorted[n/2]):F3}/{Ms(sorted[(int)Math.Ceiling(n*.95)-1]):F3}/{Ms(sorted[n-1]):F3}");
            int unique=poses.Take(frames).Distinct().Count();
            double elapsed=Ms(end-start);
            double cpuPercent=cpu.TotalMilliseconds*100/(elapsed*Environment.ProcessorCount);
            Console.WriteLine(FormattableString.Invariant($"{(orange?"Orange":"Black")} {hz} Hz, {elapsed:F1} ms. Unique poses {unique}/{hz*4}, missed {hz*4-unique}, unchanged wakes {draws-frames}, submissions past deadline {overruns}."));
            Console.WriteLine($"  p50/p95/max ms. Completed update gap {Stats(gaps,gaps.Length)}, render {Stats(renderCosts,draws)}, render + submit {Stats(costs,draws)}.");
            Console.WriteLine(FormattableString.Invariant($"  Process CPU {cpu.TotalMilliseconds:F3} ms ({cpuPercent:F4}% total machine), UI thread {cycles/1e6:F2} Mcycles. Allocated bytes on UI thread {threadAllocation}, including {renderAllocation} in render + submit."));
        }
        public void Dispose(){
            bell.Dispose();
            surface.Dispose();
            cat.Dispose();
            process.Dispose();
            DestroyHandle();
        }
    }

    internal static int Run()
    {
        Application.EnableVisualStyles();
        Console.WriteLine("Four-second hidden standing-idle loops at 100% DPI with the same precision timer. Short CPU samples are coarse. No live input or display scanout.");
        foreach(var (orange,legacy) in new[]{(false,true),(false,false),(true,false),(true,true)}){
            using var pass=new Pass(orange,legacy);
            pass.Measure();
        }
        return 0;
    }
}
