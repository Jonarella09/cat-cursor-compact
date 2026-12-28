using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static Native;
using UiTimer = System.Windows.Forms.Timer;

internal sealed partial class Overlay : NativeWindow, IDisposable
{
    const int PaintNext=0x8000+57, Deadline=0x8000+58;
    PrecisionBell? bell;
    bool pulse, attempted, resting;
    long pulseDue;
    readonly UiTimer frames=new(){Interval=15};
    readonly UiTimer visibility=new(){Interval=1000};
    internal readonly Renderer Cat=new();
    internal readonly SurpriseClock Surprises=new();
    SurpriseArt? accents;
    ClickPulse? click;
    internal Func<long,long,long>? PointerCommand;
    internal void SetPointerFeedback(OptionalDot dot){
        click=dot.Active&&dot.Look.Pulse?new ClickPulse(dot.Rgb,dot.Look):null;
    }
    internal void PreviewAccent(int kind){
        if(!Enabled||!visible)return;
        Surprises.TryNow(kind);RefreshAppearance();
    }
    readonly MouseState mouse=new();
    readonly MenuTracker menus;
    Surface? surface;
    CompositionHost? compositor;
    internal bool Composing=>compositor!=null;
    internal string Engine=>compositor==null?"Layered":compositor.IsDirect?"DirectComposition":"Windows.UI.Composition";
    internal event Action<string>? Failed;
    internal void SetComposition(bool enable){
        if(enable==Composing)return;
        CompositionHost? next=null;
        if(enable){
            try{next=new CompositionHost(true,true);}
            catch(Exception){
                try{next=new CompositionHost(true);}
                catch(Exception e){PresentationFailures++;Failed?.Invoke(e.Message);return;}
            }
        }
        if(Shown)HideOverlay(compositor?.Handle??Handle);
        Shown=false;
        compositor?.Dispose();compositor=next;
        menus.Retarget(compositor?.Handle??Handle);
        surface?.InvalidatePresenter();
        Queue();
    }
    nint monitor;
    Point last;
    // The system pointer can stay visible while the cat is fully faded.
    // Keep input, typing detection and the idle timeline alive until a real suspension.
    bool visible, registered, sessionRegistered, paused, queued, previousMenu, inPopup, left, right;
    int maxRate=120;
    readonly MonitorClock clock=new();
    internal double EffectiveRate=>clock.Hz;
    internal int Sampling {get=>clock.Sampling;set{clock.Sampling=Math.Clamp(value,0,2);Sync(SyncMonitor);}}
    internal bool PhaseLocked=>clock.Locked;
    internal bool SyncMonitor {get;private set;}=true;
    internal void Sync(bool value){SyncMonitor=value;monitor=0;nextFrame=0;Queue();}
    internal int MaxRate {
        get=>maxRate;
        set {maxRate=value;monitor=0;nextFrame=0;Cat.FastSteering=value>=120;Queue();}
    }
    internal void ReloadCursors(){busy.Refresh();if(compactTools)LoadTools();}
    internal bool ScrollRoll=true;
    internal bool BusyAnimation=true;
    readonly BusyGate busy=new();
    long previewUntil;
    internal void PreviewBusy(){
        if(!Enabled||!visible)return;
        previewUntil=Stopwatch.GetTimestamp()+4*Stopwatch.Frequency;
        RefreshAppearance();
    }
    readonly StrokeReader strokes=new();
    internal bool ShakeTricks;
    internal void Play(Trick trick){
        if(!Enabled||!visible)return;
        Cat.RequestTrick(trick);RefreshAppearance();
    }
    long activity;
    ScrollIntent readingScroll;
    internal int MenuVisits {get;private set;}
    internal bool IsCompact=>previousMenu;
    internal int PresentationFailures{get;private set;}
    internal Size PresentedSize=>surface?.PresentedSize??Size.Empty;
    internal void RefreshAppearance(){activity=0;Queue();}
    internal void ResizeCat(CursorSizes next,bool committing=true){
        if(Cat.Sizes.Large!=next.Large)monitor=0;
        Cat.Sizes=next;
        if(committing)surface?.SetViewportBudget(Math.Max(next.Normal,next.Menu));
        RefreshAppearance();
    }
    internal Func<int,int,int>? SettingsCommand;
    internal const int SettingsMessage=0x8000+89;
    internal const int StudioSaved=0x8000+66,PlanReady=0x8000+67;
    internal event Action? ReloadCoat,ReloadRules, ForegroundChanged, SessionChanged;
    // A reconnect does not unlock the desktop. Keep independent bits so
    // out-of-order RDP, console and lock notifications cannot resume early.
    int sessionState;
    bool locked=>sessionState!=0;
    internal bool IsLocked=>locked;
    internal static int SessionTransition(int state,int change)=>change switch {
        1 or 3=>state&~2, 2 or 4=>state|2,
        7=>state|1, 8=>state&~1, _=>state
    };
    internal bool Registered=>registered;
    internal bool Drawing=>frames.Enabled||pulse;
    internal bool Shown {get;private set;}
    internal int Draws{get;private set;}
    internal int PositionChanges{get;private set;}
    long previous, lastMove, nextFrame;
    ReturnProbe hiddenProbe;
    bool Enabled => registered&&!paused&&!locked;

    internal Overlay(bool testWindow=false)
    {
        // WS_POPUP and WS_EX_LAYERED | TRANSPARENT | NOACTIVATE | TOOLWINDOW | TOPMOST.
        CreateHandle(new CreateParams{Caption=testWindow?"Cat Cursor internal check":"Cat Cursor overlay",Style=unchecked((int)0x80000000),ExStyle=0x080800A8,Width=1,Height=1});
        menus=new MenuTracker(Handle,Queue);
        busy.Refresh();
        frames.Tick+=(_,_)=>{if(Enabled&&!queued)Draw(false);};
        typingProbe.Tick+=(_,_)=>DetectTyping();
        visibility.Tick+=(_,_)=>CheckPointer();
    }

    internal void Start(bool active=true)
    {
        sessionRegistered=WTSRegisterSessionNotification(Handle,0);
        Pause(!active);
    }

    internal void Pause(bool value,bool preserveFacing=false)
    {
        paused=value;
        SetActive(!paused&&!locked,preserveFacing&&!locked);
    }

    void SetActive(bool value,bool preserveFacing=false)
    {
        if(!value) {
            if(registered){MotionReadAhead.Stop();Mouse(0);}
            registered=false;
            SyncTypingProbe();
            HideCat(preserveFacing);
            visibility.Stop();
            return;
        }
        if(!registered&&!Mouse(Handle)) throw new Win32Exception();
        registered=true;
        MotionReadAhead.Arm(Cat.Bank);
        SyncTypingProbe();
        visibility.Start();
        Queue();
    }
    void HideCat(bool keepDirection=false)
    {
        if(Shown)HideOverlay(compositor?.Handle??Handle);
        Shown=visible=false;EndTaps();Cat.TypingNow=false;
        typingProbe.Stop();
        click?.Reset();ResetBehavior();Surprises.Cancel();surface?.ResetHiddenViewport();
        if(keepDirection)Cat.HidePointer();else Cat.Reset();
        Cat.Bank.Fur?.Pool?.OnHidden();
        DrawWorker.ScheduleRetirement();
        busy.Clear();previewUntil=0;Cat.Loading=false;
        strokes.Reset();
        frames.Stop();
        CancelPulse();
        mouse.Reset();
        menus.Reset();
        activity=0;readingScroll=default;Cat.AfterScroll=false;
        left=right=previousMenu=inPopup=false;
        lastMove=previous=nextFrame=0;hiddenProbe=default;
    }
    void MarkVisible(){
        hiddenProbe=default;
        visible=true;
        if(hideTyping)typingProbe.Start();
    }
    void Queue()
    {
        if(Enabled&&!queued) queued=PostMessageW(Handle,PaintNext,0,0);
    }
    void CancelPulse()
    {
        if(!pulse)return;
        pulse=false;
        bell!.Cancel();
    }
    void Schedule(bool animate,long restAt=0)
    {
        resting=restAt>0;
        if(resting||animate){
            if(!attempted){
                attempted=true;
                nint target=Handle;
                bell=PrecisionBell.TryStart(()=>PostMessageW(target,Deadline,0,0));
            }
            pulseDue=resting?restAt:nextFrame;
            if(bell?.Arm(pulseDue)==true){
                pulse=true;
                if(frames.Enabled)frames.Stop();
                return;
            }
        }
        CancelPulse();
        if(frames.Enabled!=animate)frames.Enabled=animate;
    }

    protected override void WndProc(ref Message m)
    {
        switch(m.Msg){
            case 0x0312 when hotkeys:
                mouseAt=unchecked((uint)Environment.TickCount);
                if((int)m.WParam==PrecisionKey)SetPrecision(!Precision);
                else if((int)m.WParam==PauseKey)HotPause?.Invoke();
                return;
            case 0x0218:
                if(SystemInformation.PowerStatus.PowerLineStatus==PowerLineStatus.Offline)MotionReadAhead.Stop();
                if(Options.Battery)ApplyOptions(Options,Profile);
                break;
            case DotLook.Message:
                m.Result=(nint)(PointerCommand?.Invoke((long)m.WParam,(long)m.LParam)??0);return;
            case EditorChanged:SelectEditor();return;
            case EditArrived:ModernChange(m.WParam,(int)m.LParam);return;
            case SettingsMessage:
                m.Result=SettingsCommand?.Invoke((int)m.WParam,(int)m.LParam)??0;return;
            case PlanReady:
                if(Cat.Skin==Coat.Custom)Cat.Bank.Fur?.OpenPlan();return;
            case StudioSaved:
                ReloadCoat?.Invoke();return;
            case ForegroundWatch.Reload:
                ReloadRules?.Invoke();
                return;
            case ForegroundWatch.Changed:
                CancelWalk();ForegroundChanged?.Invoke();RefreshEditor();
                if(!visible)Queue();
                return;
            case PaintNext:
                queued=false;
                if(Enabled) Draw(true);
                return;
            case Deadline:
                // Ignore already-consumed or rearmed notifications. Clock rounding
                // may wake a few microseconds early. Re-arm for the remaining delay.
                if(Enabled&&pulse&&!queued){
                    pulse=false;
                    if(Stopwatch.GetTimestamp()<pulseDue)Schedule(!resting,resting?pulseDue:0);
                    else Draw(true);
                }
                return;
            case 0x00FF when Enabled: // WM_INPUT
                long now=Stopwatch.GetTimestamp();
                // Some high-polling devices send no-op packets while stationary.
                // Leave active typing alone until a button, wheel or pixel actually changes.
                if(tapUntil==0&&!typing)mouseAt=unchecked((uint)Environment.TickCount);
                else if(!visible||!GetCursorPos(out var moment)||moment!=last){
                    mouseAt=unchecked((uint)Environment.TickCount);typing=false;EndTaps();
                }
                // A hidden game cursor may still send thousands of packets per second.
                // Probe before parsing or posting. Keep the packet that establishes visibility.
                if(visible||hiddenProbe.Accept(now,static ()=>CursorPosition(out _,out _))){
                    int bits=Buttons(m.LParam,out int wheel,out bool horizontal);
                    if(bits!=0||wheel!=0){mouseAt=unchecked((uint)Environment.TickCount);typing=false;EndTaps();}
                    mouse.Raw(bits,now);
                    if((bits&2)!=0)RefreshEditor();
                    if(wheel!=0){
                        // Ctrl+wheel and reduced motion still interrupt an idle walk.
                        CancelWalk();activity=now;
                        if(readingScroll.Observe(GetAsyncKeyState(0x11)<0,ScrollRoll&&!quiet))
                            mouse.Wheel(wheel,horizontal);
                    }
                    lastMove=now;
                    if(bits!=0||wheel!=0||now>=nextFrame&&(resting||!pulse||now-nextFrame>=Stopwatch.Frequency/1000))Queue();
                    // A raw movement can arrive just before the movement deadline,
                    // while the next idle pose is still several hundred ms away.
                    else if(resting&&!queued)Schedule(true);
                    // Keep the final movement if a lone sample arrived before its deadline.
                    else if(!queued&&!Drawing)Schedule(true);
                }
                // RIM_INPUTSINK needs no DefWindowProc cleanup. Still pass foreground
                // RIM_INPUT to the base window procedure as required by Windows.
                if(m.WParam==1){m.Result=0;return;}
                break;
            case 0x001A: // WM_SETTINGCHANGE, including cursor scheme changes.
            case 0x031A: // WM_THEMECHANGED
                CancelWalk();ReloadCursors();
                Queue();
                break;
            case 0x02E0: // WM_DPICHANGED
            case 0x007E: // WM_DISPLAYCHANGE
                CancelWalk();monitor=0;
                Queue();
                break;
            case 0x02B1 when sessionRegistered: // WM_WTSSESSION_CHANGE
                bool wasInactive=locked;
                sessionState=SessionTransition(sessionState,(int)m.WParam);
                if(wasInactive!=locked){
                    monitor=0;
                    if(SessionChanged!=null)SessionChanged.Invoke();
                    else SetActive(!paused&&!locked);
                }
                break;
            case 0x007B: // A keyboard context menu must never open on the artwork.
                return;
        }
        base.WndProc(ref m);
    }

    // A player can hide its pointer for one event while changing controls. Watch
    // briefly at high cadence, then throttle sustained input from hidden games.
    struct ReturnProbe
    {
        long due,quickUntil,lastPacket;
        internal int Suspend(long now)
        {
            if(due==0)quickUntil=now+Stopwatch.Frequency/5;
            bool quick=now<quickUntil;
            due=now+Stopwatch.Frequency/(quick?120:30);
            return quick?32:350;
        }
        internal bool Accept(long now,Func<bool> shown)
        {
            if(due==0)return true;
            // Always inspect the first packet after silence. A lone tap or wheel
            // may have no follow-up message to wake us at the next deadline.
            bool continuous=lastPacket!=0&&now-lastPacket<Stopwatch.Frequency/60;
            lastPacket=now;
            if(continuous&&now<due)return false;
            if(shown()){this=default;return true;}
            due=now+Stopwatch.Frequency/(now<quickUntil?120:30);
            return false;
        }
    }

    static unsafe bool CursorPosition(out Point point,out nint cursor)
    {
        CursorInfo info=new(){Size=(uint)sizeof(CursorInfo)};
        bool shown=GetCursorInfo(ref info)&&info.Flags==1&&info.Handle!=0;
        point=info.Position;
        cursor=info.Handle;
        return shown;
    }

    void CheckPointer()
    {
        // At early sign-in the session notification service can still be starting.
        if(!sessionRegistered)sessionRegistered=WTSRegisterSessionNotification(Handle,0);
        // One status check per second at rest. Detect pointer/menu changes made without
        // RAWMOUSE and release a held gesture even if the device has disconnected.
        if(!Enabled||queued||typing)return;
        if(CompanionActive&&Cat.Opacity!=0&&Behavior.PauseInFullscreen&&ForegroundWatch.ForegroundFullscreen())CancelWalk();
        // A failed PostMessage (e.g. full queue) must never stall settling.
        if(pulse&&Stopwatch.GetTimestamp()-pulseDue>Stopwatch.Frequency/10){CancelPulse();Queue();return;}
        if(Drawing)return;
        if(!PointerForDrawing(out var p,out var cursor)){SuspendDrawing(Stopwatch.GetTimestamp());return;}
        hiddenProbe=default;
        if(!quiet&&BusyAnimation&&busy.Matches(cursor)!=busy.Active){Queue();return;}
        if(!visible||p!=last||previousMenu!=(menus.Active(p,(GuiFlags()&0x1c)!=0,false,false)||(compactTools&&toolCursors!=null&&Array.IndexOf(toolCursors,cursor)>=0))){Queue();return;}
        if(left||right){
            bool swapped=GetSystemMetrics(23)!=0;
            if(left!=(GetAsyncKeyState(swapped?2:1)<0)||right!=(GetAsyncKeyState(swapped?1:2)<0))Queue();
        }else if(Cat.NextWakeMs>0)Queue();
        else if(!menus.Watching&&visibility.Interval!=1000)visibility.Interval=1000;
    }

    void SuspendDrawing(long now)
    {
        if(visible)HideCat(true);
        else {mouse.Reset();readingScroll=default;}
        int interval=hiddenProbe.Suspend(now);
        if(visibility.Interval!=interval)visibility.Interval=interval;
    }

    void EnsureScale(Point p)
    {
        nint display=MonitorFromPoint(p,2);
        if(monitor==display&&surface!=null)return;
        monitor=display;
        clock.Select(display,RateFor(MaxRate,Profile,Options.Battery,powerSource),SyncMonitor);
        nextFrame=0;Cat.FastSteering=clock.Hz>=115;Cat.MotionHz=(int)Math.Round(clock.Hz);
        double scale=GetDpiForMonitor(display,0,out uint dpi,out _)==0&&dpi!=0?dpi/96.0:1;
        if(surface!=null&&surface.Large==Cat.Sizes.Large&&Math.Abs(surface.Scale-scale)<1.0/Renderer.Size)return;
        var newer=new Surface(scale,Cat.Sizes.Large,Math.Max(Cat.Sizes.Normal,Cat.Sizes.Menu));
        surface?.Dispose();
        surface=newer;
        // Render detects the scale and pixel target change. Keep an in-progress grip.
    }

    void Present(Surface target,Point center)
    {
        nint hwnd=compositor?.Handle??Handle;
        if(Cat.Opacity==0){
            if(!Shown)return;
            if(HideOverlay(hwnd)){
                Shown=false;
                target.ResetHiddenViewport();
                return;
            }
            // A failed hide must still clear the last visible pixels.
        }
        target.Present(Handle,center,Cat,compositor);
        if(Shown)return;
        // Paint before showing. Only the initial show needs HWND_TOPMOST.
        // Preserve activation, owner order and the existing Z order on wake.
        const uint show=0x253, noZOrder=4;
        if(!SetWindowPos(hwnd,visible?0:-1,0,0,0,0,visible?show|noZOrder:show))throw new Win32Exception();
        Shown=true;
    }

    void Draw(bool immediate)
    {
        long now=Stopwatch.GetTimestamp();
        if(typing)return;
        long elapsed=now-previous;
        // WM_TIMER is a fallback for settling. Allow a slightly early timer tick in the
        // absence of fresh input, avoiding a 31 ms gap on a 15.6 ms system clock.
        if(!immediate && (elapsed<Stopwatch.Frequency/70 || now<nextFrame&&lastMove>previous))return;
        if(!PointerForDrawing(out var p,out var cursor)){SuspendDrawing(now);return;}
        // Advance the planned deadline, not the late arrival time. This avoids losing
        // every third packet at 125 Hz / 60 fps. Buttons bypass the gate and reset it.
        // Drop missed periods after a stall. Never replay a burst of overdue frames.
        EnsureScale(p);
        long priorDeadline=mouse.Pending?0:nextFrame;
        Draws++;
        if(last!=p)PositionChanges++;
        double dt=previous==0?1.0/60:Math.Clamp((double)elapsed/Stopwatch.Frequency,.0001,.25);
        previous=now;
        bool swapped=GetSystemMetrics(23)!=0;
        uint gui=GuiFlags();
        int flags=mouse.Sample(now,swapped,GetAsyncKeyState(1)<0,GetAsyncKeyState(2)<0,(gui&2)!=0);
        int wheel=mouse.TakeWheel();
        Cat.AfterScroll=readingScroll.Update(now,wheel!=0,flags!=0,last!=p,Cat.AfterScroll);
        left=mouse.Left;right=mouse.Right;
        if((flags&4)!=0)menus.ContextDown(p);
        bool menu=inPopup=menus.Active(p,(gui&0x1c)!=0,(flags&8)!=0,(flags&1)!=0);
        if(compactTools&&toolCursors!=null&&Array.IndexOf(toolCursors,cursor)>=0)menu=true;
        if(menu||left||right||flags!=0||wheel!=0||last!=p)previewUntil=0;
        double waitDue=busy.Update(!quiet&&BusyAnimation&&busy.Matches(cursor),now/(double)Stopwatch.Frequency);
        bool loading=busy.Active||now<previewUntil;
        if(Cat.Loading!=loading&&(Cat.AutoRest||!Cat.ReadingMode))activity=now;
        Cat.Loading=loading;
        Cat.TypingNow=TapActive(now)&&!loading&&!inPopup&&!left&&!right&&flags==0&&wheel==0&&last==p&&!Cat.Playing;
        if(Cat.TypingNow)activity=now;
        if(activity==0||last!=p||flags!=0||left||right||menu!=previousMenu||wheel!=0)activity=now;
        if(menu&&!previousMenu)MenuVisits++;
        previousMenu=menu;
        Cat.IdleSeconds=(now-activity)/(double)Stopwatch.Frequency;
        var target=surface!;
        if(ShakeTricks&&!quiet&&!menu&&!left&&!right&&flags==0&&wheel==0&&!Cat.Playing&&Cat.State is 0 or 1 or 2){
            Trick trick=strokes.Sample(p,(double)now/Stopwatch.Frequency,target.Scale);
            if(trick!=Trick.None)Cat.RequestTrick(trick);
        }else strokes.Reset();
        bool free=!Cat.TypingNow&&!menu&&!left&&!right&&flags==0&&wheel==0&&!loading&&!Cat.Playing&&Cat.Opacity==255&&Cat.State is 0 or 1 or 2;
        bool animate=RenderBehavior(now,dt,p,target,flags,wheel,free,out int eventKind,out Point center);
        bool decorate=eventKind is 1 or 2&&Cat.Opacity==255&&Cat.State is 0 or 1 or 2;
        if(decorate){
            accents??=new SurpriseArt();
            accents.Begin(target,Cat,eventKind,Surprises.Elapsed);
            animate=true;
        }
        bool flash=false;
        if(click!=null){
            if(quiet||Precision||decorate||CompanionActive||previousMenu)click.Reset();
            else if(click.Begin(target,Cat,flags,now))flash=animate=true;
        }
        try{
            Present(target,center);
        }catch(Exception ex)when(compositor!=null){
            PresentationFailures++;
            compositor.Dispose();compositor=null;
            menus.Retarget(Handle);Shown=false;
            Present(target,center);
            Failed?.Invoke(ex.Message);
        }finally{
            if(flash)click!.End(target,Cat);
            if(decorate)accents!.End(target,Cat);
        }
        last=p;
        if(target.TapsPresented)lastTapFrame=now;
        if(!visible)MarkVisible();
        if(Cat.Playing&&!CompanionActive)activity=now;
        bool active=animate||mouse.Pending||Cat.VisualKey>=FineBank.Start&&Cat.NextWakeSeconds>0&&Cat.Opacity>0;
        long restAt=active||Cat.NextWakeSeconds<=0?0:now+(long)Math.Ceiling(Cat.NextWakeSeconds*Stopwatch.Frequency);
        if(!active&&waitDue>0){
            long gate=now+(long)Math.Ceiling(waitDue*Stopwatch.Frequency);
            if(restAt==0||gate<restAt)restAt=gate;
        }
        if(!active&&loading&&Cat.IdleSeconds<.08&&restAt!=0)
            restAt=Math.Min(restAt,activity+Stopwatch.Frequency/12);
        // A sync sample may cross into the compositor. Finish presenting first.
        nextFrame=clock.Next(now,priorDeadline);
        Schedule(active,restAt);
        int interval=menus.Watching||previousMenu||left||right?100:1000;
        if(!pulse&&!active&&Cat.NextWakeMs>0)interval=Math.Min(interval,Cat.NextWakeMs);
        if(visibility.Interval!=interval)visibility.Interval=interval;
    }

    public void Dispose()
    {
        SetActive(false);
        menus.Dispose();
        bell?.Dispose();
        BindKeys(false);typingProbe.Dispose();modern?.Dispose();
        frames.Dispose();
        visibility.Dispose();
        if(sessionRegistered)WTSUnRegisterSessionNotification(Handle);
        sessionRegistered=false;
        compositor?.Dispose();compositor=null;
        if(Handle!=0)DestroyHandle();
        surface?.Dispose();
        Cat.Dispose();
    }
}
