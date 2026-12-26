using System.Diagnostics;
// Only --dot --verify-start opts in. The short check never stores coordinates, keystrokes,
// process names or window titles. Normal launch does not run this timer.
internal static class StartupCheck
{
    internal static System.Windows.Forms.Timer Begin(Overlay w,OptionalDot dot){
        var timer=new System.Windows.Forms.Timer{Interval=3000};
        long start=Stopwatch.GetTimestamp();
        timer.Tick+=(_,_)=>{
            double elapsed=Stopwatch.GetElapsedTime(start).TotalSeconds;
            try{
                string line=FormattableString.Invariant($"{BuildInfo.Product} | {Environment.ProcessId} | {elapsed:F1} s | {w.MaxRate} Hz cap | {w.EffectiveRate:F3} Hz | sync {w.SyncMonitor} | display clock {w.PhaseLocked} | coat {w.Cat.Skin} | stride {w.Cat.UseReach} | dot {dot.Active} | {w.Engine} | registered {w.Registered} | shown {w.Shown} | opacity {w.Cat.Opacity} | draws {w.Draws} | movements {w.PositionChanges} | menu entries {w.MenuVisits} | size {w.PresentedSize} | fallback errors {w.PresentationFailures}");
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"Startup check.txt"),line+Environment.NewLine);
            }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){timer.Stop();return;}
            if(elapsed>=120)timer.Stop();else timer.Interval=15000;
        };
        timer.Start();return timer;
    }
}
