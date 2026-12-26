using System.Text.Json;
using System.Runtime.InteropServices;

internal sealed record AppRule(string Id, string Name, string Exe)
{
    internal AppEntry AsEntry() => new(Id, Name, Exe, "", "", "", false, false, false);
}

// Only the apps the user hides are persisted. No window titles, paths or activity history.
internal sealed class Rules
{
    public bool HideFullscreen { get; set; }
    public List<AppRule> Hidden { get; set; } = new();
    internal bool Any => HideFullscreen || Hidden.Count!=0;
    internal static string Location => Path.Combine(AppContext.BaseDirectory, "App rules.json");
    internal static Rules Load(string? path=null)
    {
        path ??= Location;
        if (!File.Exists(path)) return new();
        using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if (stream.Length>4_194_304) throw new InvalidDataException("App rules file is too large.");
        Rules? rules=JsonSerializer.Deserialize<Rules>(stream);
        return Validate(rules);
    }
    internal static Rules Validate(Rules? rules){
        if(rules?.Hidden==null || rules.Hidden.Any(r=>r==null || string.IsNullOrWhiteSpace(r.Id) ||
            !(r.Id.StartsWith("exe:",StringComparison.OrdinalIgnoreCase)||r.Id.StartsWith("app:",StringComparison.OrdinalIgnoreCase))
            || r.Name==null || r.Exe==null)) throw new InvalidDataException("Invalid app rules.");
        rules.Hidden=rules.Hidden.DistinctBy(x=>x.Id,StringComparer.OrdinalIgnoreCase).ToList();
        return rules;
    }
    internal void Save(string? path=null)
    {
        path ??= Location;
        var bytes=JsonSerializer.SerializeToUtf8Bytes(this,new JsonSerializerOptions{WriteIndented=true});
        if(bytes.Length>4_194_304) throw new InvalidDataException("Too many app rules.");
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllBytes(temp,bytes); File.Move(temp,path,true); }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
    internal bool Has(string id)
    {
        foreach(var r in Hidden) if(string.Equals(r.Id,id,StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    internal bool Blocks(string id,string exeId,bool full)
        => (full && HideFullscreen) || Has(id) || (id!=exeId && Has(exeId));
    internal AppRule? ExeAlias(AppEntry a)
    {
        if(a.Exe.Length==0||!a.Id.StartsWith("app:",StringComparison.OrdinalIgnoreCase))return null;
        string key="exe:"+a.Exe;
        return Hidden.Find(h=>string.Equals(h.Id,key,StringComparison.OrdinalIgnoreCase));
    }
    internal void Set(AppEntry app,bool hidden)
    {
        Hidden.RemoveAll(rule=>string.Equals(rule.Id,app.Id,StringComparison.OrdinalIgnoreCase));
        if(hidden)Hidden.Add(new(app.Id,app.Name,app.Exe));
    }
}

// A foreground event only posts to the UI thread. No hooks inside other processes.
// The fallback timer also notices borderless transitions that keep the same foreground HWND.
internal sealed class ForegroundWatch : IDisposable
{
    internal const int Changed=0x8000+60, Reload=0x8000+61;
    delegate void WinEventProc(nint hook,uint evt,nint target,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint first,uint last,nint module,WinEventProc cb,uint process,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window,out uint pid);
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint window,uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(nint monitor,ref Display info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window,out Rect rect);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint window,int attr,out Rect rect,int size);
    struct Rect {internal int Left,Top,Right,Bottom;}
    struct Display {internal int Size;internal Rect Bounds,Work;internal uint Flags;}
    static bool Fullscreen(nint window)
    {
        if(window==GetShellWindow())return false;
        var display=new Display{Size=40};
        if(!GetMonitorInfoW(MonitorFromWindow(window,2),ref display))return false;
        if(DwmGetWindowAttribute(window,9,out Rect r,16)!=0&&!GetWindowRect(window,out r))return false;
        var b=display.Bounds;
        return r.Left<=b.Left&&r.Top<=b.Top&&r.Right>=b.Right&&r.Bottom>=b.Bottom;
    }
    readonly nint hwnd;
    readonly WinEventProc callback;
    readonly System.Windows.Forms.Timer fallback=new();
    readonly Action<bool> onChange;
    nint hook, lastWindow;
    uint lastProcess;
    bool suspended;
    int retries;
    string id="", exe="", host="";
    Rules rules=new();
    internal bool Blocked {get; private set;}
    internal ForegroundWatch(nint handle,Action<bool> changed)
    {
        hwnd=handle; onChange=changed;
        callback=(_,_,_,_,_,_,_)=>Native.PostMessageW(hwnd,Changed,0,0);
        fallback.Tick+=(_,_)=>Check();
    }
    internal void SetRules(Rules next)
    {
        rules=next;
        lastWindow=0;
        if(!rules.Any){ Stop(); Set(false); return; }
        if(suspended)return;
        if(hook==0)hook=SetWinEventHook(3,3,0,callback,0,0,0); // EVENT_SYSTEM_FOREGROUND
        Check(true);
    }
    internal void Suspend(bool value)
    {
        if(suspended==value)return;
        suspended=value;retries=0;
        if(value)Stop();else SetRules(rules);
    }
    void Set(bool value)
    {
        if(Blocked==value)return;
        Blocked=value;
        onChange(value);
    }
    internal void Check(bool refresh=false)
    {
        if(suspended||!rules.Any)return;
        nint window=GetForegroundWindow();
        uint pid=0;
        bool valid=window!=0 && GetWindowThreadProcessId(window,out pid)!=0 && pid!=0;
        // A null HWND is normal in the middle of a switch. Preserve the last decision.
        retries=valid?0:Math.Min(6,retries+1);
        int interval=!valid?(retries<6?100:1500):hook==0?350:rules.HideFullscreen?800:3200;
        if(fallback.Interval!=interval)fallback.Interval=interval;
        if(!fallback.Enabled)fallback.Start();
        if(!valid)return;
        bool changed=refresh||window!=lastWindow||lastProcess!=pid;
        if(!changed&&host==""&&!rules.HideFullscreen&&id!="")return;
        if(changed||host!=""||id==""){
            id=exe=host="";
            if(rules.Hidden.Count>0){
                id=AppCatalog.GetId(pid,out exe);
                if(exe=="exe:applicationframehost.exe"){
                    host=exe;
                    uint child=AppCatalog.PackagedChild(window,pid);
                    if(child!=0)id=AppCatalog.GetId(child,out exe);
                }
            }
            lastWindow=window;lastProcess=pid;
        }
        Set((host.Length!=0&&rules.Has(host))||rules.Blocks(id,exe,rules.HideFullscreen&&Fullscreen(window)));
    }
    void Stop()
    {
        fallback.Stop();
        if(hook!=0)UnhookWinEvent(hook);
        hook=0;
    }
    public void Dispose(){Stop();fallback.Dispose();GC.KeepAlive(callback);}
}
