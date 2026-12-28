using System.Diagnostics;
using System.Runtime.InteropServices;
using static Native;

// Keep preferences separate from an app's temporary choices. Do not read keystrokes.
internal readonly record struct PointerOptions(bool Quiet=false,bool Typing=false,bool Tools=false,bool Battery=false,bool Shortcuts=false,bool NoTypingPaws=false){
    internal int Pack=>(Quiet?1:0)|(Typing?2:0)|(Tools?4:0)|(Battery?8:0)|(Shortcuts?16:0)|(NoTypingPaws?32:0);
    internal static PointerOptions Unpack(int n)=>new((n&1)!=0,(n&2)!=0,(n&4)!=0,(n&8)!=0,(n&16)!=0,(n&32)!=0);
}
internal sealed partial class Overlay {
    [StructLayout(LayoutKind.Sequential)] struct LastInput {public uint Size,Time;}
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")] static extern nint LoadCursorW(nint instance,nint name);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd,int id);
    const int PrecisionKey=601,PauseKey=602;
    internal event Action? HotPause;
    internal bool Precision {get;private set;}
    internal AppProfile Profile {get;private set;}
    internal PointerOptions Options {get;private set;}
    internal CursorSizes UserSizes {get;set;}=CursorSizes.Default;
    bool quiet,hideTyping,compactTools,hotkeys,typing;
    PowerLineStatus powerSource;
    internal static int RateFor(int rate,AppProfile app,bool save,PowerLineStatus power){
        int requested=app.FrameCap??rate;
        return save&&power==PowerLineStatus.Offline?Math.Min(requested,60):requested;
    }
    nint[]? toolCursors;
    uint mouseAt;
    readonly System.Windows.Forms.Timer typingProbe=new(){Interval=185};
    internal void SetPrecision(bool value){
        Precision=value;ApplyOptions(Options,Profile);
    }
    internal bool BindKeys(bool value){
        if(value==hotkeys)return true;
        if(value){
            if(!RegisterHotKey(Handle,PrecisionKey,0x4003,0x77))return false;
            if(!RegisterHotKey(Handle,PauseKey,0x4003,0x78)){
                UnregisterHotKey(Handle,PrecisionKey);return false;
            }
        }else{
            UnregisterHotKey(Handle,PrecisionKey);UnregisterHotKey(Handle,PauseKey);
        }
        hotkeys=value;return true;
    }
    internal static CursorSizes SizeFor(CursorSizes basic,AppProfile app,bool precision){
        int size=app.NormalSize??basic.Normal,menu=app.MenuSize??basic.Menu;
        return precision?new(Math.Min(size,24),Math.Min(menu,24)):new(size,menu);
    }
    internal void ApplyOptions(PointerOptions settings,AppProfile app){
        Options=settings;Profile=app;
        powerSource=settings.Battery?SystemInformation.PowerStatus.PowerLineStatus:PowerLineStatus.Unknown;
        quiet=app.ReducedMotion??settings.Quiet;
        compactTools=settings.Tools;
        if(compactTools)LoadTools();
        SyncTypingProbe();
        ResizeCat(SizeFor(UserSizes,Profile,Precision));
        monitor=0;nextFrame=0;
    }
    void SyncTypingProbe(){
        // The timer sleeps while the pointer is hidden. Keep the option and mouse
        // timestamp independent so reapplying a profile cannot wake a typing user.
        bool monitorInput=Enabled&&(Profile.HideWhileTyping??Options.Typing);
        WatchEdits(Enabled&&(monitorInput||(!quiet&&!Precision&&!Options.NoTypingPaws)));
        if(hideTyping==monitorInput)return;
        hideTyping=monitorInput;
        typing=false;mouseAt=unchecked((uint)Environment.TickCount);
        typingProbe.Enabled=hideTyping&&visible;
    }
    void LoadTools(){
        int[] ids=[32513,32515,32642,32643,32644,32645,32646];
        toolCursors??=new nint[ids.Length];
        for(int i=0;i<ids.Length;i++)toolCursors[i]=LoadCursorW(0,ids[i]);
    }
    // Windows exposes a session input timestamp. A newer input with no matching
    // raw mouse packet most often means typing. Never record or sample a key.
    void DetectTyping(){
        if(!Enabled||!hideTyping||typing||left||right||previousMenu||!visible)return;
        LastInput input=new(){Size=8};
        if(!GetLastInputInfo(ref input)||unchecked((int)(input.Time-mouseAt))<=0||
            unchecked((uint)Environment.TickCount-input.Time)>850)return;
        if(!CursorPosition(out var p,out _)||p!=last||!EditingContext())return;
        typing=true;HideCat(true);
    }
    internal static int TestPointerModes(){
        foreach(var (order,expected) in new[]{
            (new[]{7,4,3,8},new[]{1,3,1,0}),(new[]{2,7,8,1},new[]{2,3,2,0}),
            (new[]{7,7,1,8},new[]{1,1,1,0}),(new[]{4,4,8,3},new[]{2,2,2,0})}){
            int state=0;
            for(int i=0;i<order.Length;i++)if((state=SessionTransition(state,order[i]))!=expected[i])throw new Exception("Session resumed too soon");
        }
        int cases=0;
        foreach(int rate in new[]{30,60,72,120,144})
        foreach(int? cap in new int?[]{null,60,72,120,144})
        foreach(bool saver in new[]{false,true})
        foreach(var line in new[]{PowerLineStatus.Offline,PowerLineStatus.Online,PowerLineStatus.Unknown}){
            int actual=RateFor(rate,new AppProfile(FrameCap:cap),saver,line);
            int expected=cap??rate;
            if(line==PowerLineStatus.Offline&&saver&&expected>60)expected=60;
            if(actual!=expected)throw new Exception("Battery or profile cap leaked");
            cases++;
        }
        Console.WriteLine($"Simulated {cases} combinations of power, profile and requested rate.");
        int sequences=0;
        void CheckSession(int state,bool locked,bool disconnected,int remaining){
            if(state!=((locked?1:0)|(disconnected?2:0)))throw new Exception("Bad session transition");
            if(remaining==0){sequences++;return;}
            foreach(int change in new[]{1,2,3,4,7,8}){
                CheckSession(SessionTransition(state,change),change==7||change!=8&&locked,
                    change is 2 or 4||change is not (1 or 3)&&disconnected,remaining-1);
            }
        }
        CheckSession(0,false,false,5);
        Console.WriteLine($"Simulated {sequences} lock, unlock, console and remote-session sequences.");
        var clock=new MonitorClock();
        foreach(var screen in Screen.AllScreens.Concat(Screen.AllScreens.Reverse())){
            var p=new Point(screen.Bounds.Left+screen.Bounds.Width/2,screen.Bounds.Top+screen.Bounds.Height/2);
            nint display=Native.MonitorFromPoint(p,2);
            clock.Select(display,144,true);
            if(display==0||clock.Hz<=0||clock.Hz>145)throw new Exception("Invalid display clock");
            Native.GetDpiForMonitor(display,0,out uint dpi,out _);
            Console.WriteLine($"{screen.DeviceName} {screen.Bounds.Size}, {dpi} DPI, reported {clock.DisplayHz:F3} Hz, selected {clock.Hz:F3} Hz");
            clock.Select(display,60,true);
            if(clock.Hz>60.6)throw new Exception("Battery limit exceeded");
        }
        var sizes=new CursorSizes(100,58);
        var local=new AppProfile(NormalSize:70,MenuSize:15,FrameCap:72);
        if(SizeFor(sizes,local,true)!=new CursorSizes(24,15)||SizeFor(sizes,local,false)!=new CursorSizes(70,15)||
           SizeFor(sizes,default,false)!=sizes)throw new Exception("Profile leak");
        for(int i=0;i<=63;i++)if(PointerOptions.Unpack(i).Pack!=i)throw new Exception("Bad option");
        Console.WriteLine("Checked 64 combinations, precision sizes and global restoration.");return 0;
    }
}
