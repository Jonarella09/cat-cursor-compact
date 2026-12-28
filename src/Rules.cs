using System.Text.Json;
using System.Runtime.InteropServices;

internal sealed record AppRule(string Id, string Name, string Exe)
{
    internal AppEntry AsEntry() => new(Id, Name, Exe, "", "", "", false, false, false);
}

// Store only explicitly selected apps. Never persist window titles, paths or activity history.
internal sealed class Rules
{
    public bool HideFullscreen { get; set; }
    public List<AppRule> Hidden { get; set; } = new();
    public List<AppProfileRule> Profiles { get; set; } = new();
    internal bool Any => HideFullscreen || Hidden.Count!=0 || Profiles.Count!=0;
    internal AppProfile ProfileFor(string id)=>Profiles.Find(p=>string.Equals(p.App.Id,id,StringComparison.OrdinalIgnoreCase))?.Settings??default;
    internal void SetProfile(AppEntry app,AppProfile settings)
    {
        if(!settings.Valid)throw new InvalidDataException("Choose a supported cat size and frame limit.");
        Profiles.RemoveAll(p=>string.Equals(p.App.Id,app.Id,StringComparison.OrdinalIgnoreCase));
        if(settings!=default)Profiles.Add(new(new(app.Id,app.Name,app.Exe),settings));
    }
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
        if(rules.Profiles==null || rules.Profiles.Any(p=>p?.App==null || !p.Settings.Valid ||
            string.IsNullOrWhiteSpace(p.App.Id) || p.App.Id.Length<=4 ||
            !(p.App.Id.StartsWith("exe:",StringComparison.OrdinalIgnoreCase)||p.App.Id.StartsWith("app:",StringComparison.OrdinalIgnoreCase)) ||
            p.App.Id.AsSpan(4).IndexOfAny('\\','/',':')>=0 || p.App.Name==null || p.App.Exe==null ||
            p.App.Exe.AsSpan().IndexOfAny('\\','/',':')>=0))
            throw new InvalidDataException("Invalid app profile.");
        rules.Profiles=rules.Profiles.Where(x=>x.Settings!=default).DistinctBy(x=>x.App.Id,StringComparer.OrdinalIgnoreCase).ToList();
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
        => new AppProfileIndex(this).Resolve(id,exeId,"",full).Hidden;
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
    internal static bool ForegroundFullscreen(){
        nint hwnd=GetForegroundWindow();
        return hwnd!=0&&Fullscreen(hwnd);
    }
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
    readonly Action<bool,AppProfile> onChange;
    [DllImport("user32.dll",ExactSpelling=true)] static extern unsafe int GetClassNameW(nint window,char* buffer,int count);
    internal static bool MenuClass(ReadOnlySpan<char> name)=>name is "#32768" or "ComboLBox" or
        "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or
        "TopLevelWindowForOverflowXamlIsland" or "Microsoft.UI.Content.PopupWindowSiteBridge" or "Xaml_WindowedPopupClass";
    internal static unsafe bool Transient(nint window,uint pid)
    {
        if(pid==Environment.ProcessId)return true;
        char* buffer=stackalloc char[128];
        return MenuClass(new ReadOnlySpan<char>(buffer,GetClassNameW(window,buffer,128)));
    }
    internal const string SettingsExe="exe:catcursorcompact.exe";
    nint hook, lastWindow;
    uint lastProcess;
    bool suspended;
    int retries;
    string id="", exe="", host="";
    AppProfileIndex rules=new(new Rules());
    AppProfileMatch match;
    nint appWindow;
    uint appProcess;
    int identityRetries;
    internal AppProfile Profile {get;private set;}
    internal bool Blocked {get; private set;}
    internal ForegroundWatch(nint handle,Action<bool> changed):this(handle,(hidden,_)=>changed(hidden)){}
    internal ForegroundWatch(nint handle,Action<bool,AppProfile> changed)
    {
        hwnd=handle; onChange=changed;
        callback=(_,_,_,_,_,_,_)=>Native.PostMessageW(hwnd,Changed,0,0);
        fallback.Tick+=(_,_)=>Check();
    }
    bool observeWalk;
    internal void ObserveWalk(bool value){
        if(observeWalk==value)return;
        observeWalk=value;
        if(suspended||rules.Any)return;
        if(value)Start();else Stop();
    }
    internal void SetRules(Rules next)
    {
        rules=new(next);
        if(!rules.Any){
            Stop();id=exe=host="";lastWindow=appWindow=0;match=default;
            Set(false,default);
            if(observeWalk&&!suspended)Start();
            return;
        }
        if(!suspended)Start();
    }
    void Start()
    {
        lastWindow=0;
        if(hook==0)hook=SetWinEventHook(3,3,0,callback,0,0,0); // EVENT_SYSTEM_FOREGROUND
        Check(true);
    }
    internal void Suspend(bool value)
    {
        if(suspended==value)return;
        suspended=value;retries=0;
        if(value)Stop();else if(rules.Any||observeWalk)Start();
    }
    void Set(bool value,AppProfile profile)
    {
        if(Blocked==value&&Profile==profile)return;
        Blocked=value;Profile=profile;
        onChange(value,profile);
    }
    void ScheduleFallback(int interval)
    {
        if(fallback.Interval!=interval)fallback.Interval=interval;
        if(!fallback.Enabled)fallback.Start();
    }
    internal static bool LostOwner(nint cached,uint expected,nint current)=>
        cached!=0&&cached!=current&&
        (GetWindowThreadProcessId(cached,out uint owner)==0||owner!=expected);

    internal void Check(bool refresh=false)
    {
        if(suspended)return;
        if(!rules.Any){
            if(hook==0&&observeWalk){
                // Only when Windows declines the foreground hook.
                var foreground=GetForegroundWindow();
                if(foreground!=0&&foreground!=lastWindow){
                    if(lastWindow!=0)Native.PostMessageW(hwnd,Changed,0,0);
                    lastWindow=foreground;
                }
                ScheduleFallback(800);
            }
            return;
        }
        nint window=GetForegroundWindow();
        uint pid=0;
        bool valid=window!=0 && GetWindowThreadProcessId(window,out pid)!=0 && pid!=0;
        // A null HWND is normal in the middle of a switch. Preserve the last decision.
        if(!valid){
            retries=Math.Min(6,retries+1);
            ScheduleFallback(retries<6?100:1500);
            return;
        }
        retries=0;
        bool changed=window!=lastWindow||lastProcess!=pid;
        bool rematch=refresh||changed||identityRetries>0;
        if(changed)identityRetries=0;
        // Cache the last external identity while the tray or profile editor has focus.
        // Reevaluate it on reload so edits take effect before returning to the app.
        if(changed||identityRetries>0){
            lastWindow=window;lastProcess=pid;
            bool transient=Transient(window,pid);
            string nextExe="",nextHost="",nextId="";
            if(!transient&&rules.HasApps){
                nextId=AppCatalog.GetId(pid,out nextExe);
                transient=nextExe==SettingsExe;
                if(nextExe=="exe:applicationframehost.exe"){
                    nextHost=nextExe;
                    uint child=AppCatalog.PackagedChild(window,pid);
                    if(child!=0)nextId=AppCatalog.GetId(child,out nextExe);
                }
            }
            if(!transient){
                bool unresolved=rules.HasApps&&(nextId==""||nextHost!=""&&nextExe==nextHost);
                identityRetries=!unresolved?0:changed?3:Math.Max(0,identityRetries-1);
                appWindow=window;appProcess=pid;
                id=nextId;exe=nextExe;host=nextHost;
            }else identityRetries=0;
        }
        if(changed&&hook==0&&observeWalk&&!refresh)Native.PostMessageW(hwnd,Changed,0,0);
        // A cached app can exit while our editor keeps focus and the match stays unchanged.
        if(LostOwner(appWindow,appProcess,window)){
            appWindow=0;appProcess=0;id=exe=host="";rematch=true;
        }
        if(rematch)match=rules.Match(id,exe,host);
        // F11 can change the bounds without changing the HWND. Check only the active rule.
        ScheduleFallback(hook==0?350:match.WatchFullscreen?800:3200);
        if(!rematch&&!match.WatchFullscreen)return;
        var decision=match.Resolve(match.WatchFullscreen&&appWindow!=0&&Fullscreen(appWindow));
        Set(decision.Hidden,decision.Profile);
    }
    void Stop()
    {
        fallback.Stop();
        if(hook!=0)UnhookWinEvent(hook);
        hook=0;
    }
    public void Dispose(){Stop();fallback.Dispose();GC.KeepAlive(callback);}
}
