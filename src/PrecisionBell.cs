using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Optional high-refresh fallback. All state and presentation remain on the UI
// thread. A single sleeping worker posts only when a one-shot deadline expires.
internal sealed class PrecisionBell:IDisposable
{
    const uint SynchronizeModify=0x00100002;
    [DllImport("kernel32.dll")]static extern SafeWaitHandle CreateWaitableTimerExW(nint sa,nint name,uint flags,uint access);
    [DllImport("kernel32.dll")]static extern bool SetWaitableTimer(SafeWaitHandle handle,ref long delay,int period,nint callback,nint data,bool resume);
    [DllImport("kernel32.dll")]static extern bool CancelWaitableTimer(SafeWaitHandle handle);
    sealed class ClockHandle:WaitHandle
    {
        internal ClockHandle(SafeWaitHandle timer){SafeWaitHandle=timer;}
    }
    readonly ClockHandle timer;
    readonly ManualResetEvent stop=new(false);
    readonly Thread worker;
    readonly Func<bool> post;
    volatile bool failed;
    bool disposed;
    PrecisionBell(SafeWaitHandle h,Func<bool> post)
    {
        this.post=post;
        timer=new(h);
        worker=new Thread(Wait){IsBackground=true,Name="Cat high refresh"};
        worker.Start();
    }
    internal static PrecisionBell? TryStart(Func<bool> post)
    {
        var h=CreateWaitableTimerExW(0,0,2,SynchronizeModify);
        if(!h.IsInvalid)return new(h,post);
        h.Dispose();
        return null;
    }
    void Wait()
    {
        WaitHandle[] events=[stop,timer];
        while(WaitHandle.WaitAny(events)==1){
            if(!post()){failed=true;return;}
        }
    }
    internal bool Arm(long when)
    {
        if(disposed||failed)return false;
        long ticks=Math.Max(0,when-Stopwatch.GetTimestamp());
        long delay=-Math.Max(1,(ticks*10_000_000+Stopwatch.Frequency-1)/Stopwatch.Frequency);
        return SetWaitableTimer(timer.SafeWaitHandle,ref delay,0,0,0,false);
    }
    internal void Cancel(){if(!disposed)CancelWaitableTimer(timer.SafeWaitHandle);}
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        stop.Set();
        worker.Join();
        stop.Dispose();
        timer.Dispose();
    }
}
