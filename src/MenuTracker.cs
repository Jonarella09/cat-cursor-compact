using System.Runtime.InteropServices;

// Out-of-context notifications on the overlay thread. Never activate, move,
// subclass or post a message to a foreign window.
internal sealed class MenuTracker : IDisposable
{
    delegate void WinEventProc(nint hook,uint evt,nint target,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint first,uint last,nint module,WinEventProc callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd,uint command);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd,uint flags);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll",ExactSpelling=true)] static extern nint GetWindowLongPtrW(nint hwnd,int index);
    [DllImport("user32.dll",ExactSpelling=true)] static extern unsafe int GetClassNameW(nint hwnd,char* name,int max);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern nint FindWindowExW(nint parent,nint after,string className,string? title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd,out Rect bounds);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd,int attribute,out uint value,int size);
    struct Rect {internal int Left,Top,Right,Bottom;}
    enum Kind { None,Native,Xaml,Tray,Combo,Browser,Widget,Shell,Tip,Bar }
    static readonly string[] classes=["#32768","Microsoft.UI.Content.PopupWindowSiteBridge","Xaml_WindowedPopupClass",
        "TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow","ComboLBox","Chrome_WidgetWin_2",
        "MozillaDropShadowWindowClass","Chrome_WidgetWin_1","MozillaWindowClass","Windows.UI.Core.CoreWindow"];
    static unsafe Kind Identify(nint h){
        if(h==0)return Kind.None;
        char* buffer=stackalloc char[128];
        var name=new ReadOnlySpan<char>(buffer,GetClassNameW(h,buffer,128));
        return name switch{
            "#32768"=>Kind.Native,
            "Microsoft.UI.Content.PopupWindowSiteBridge" or "Xaml_WindowedPopupClass"=>Kind.Xaml,
            "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow"=>Kind.Tray,
            "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"=>Kind.Bar,
            "ComboLBox"=>Kind.Combo,
            "Chrome_WidgetWin_2" or "MozillaDropShadowWindowClass"=>Kind.Browser,
            "Chrome_WidgetWin_1" or "Chrome_WidgetWin_0" or "MozillaWindowClass" or "Qt5QWindowPopupDropShadowSaveBits" or "Qt6QWindowPopupDropShadowSaveBits"=>Kind.Widget,
            "Windows.UI.Core.CoreWindow"=>Kind.Shell,
            "tooltips_class32" or "SysShadowTooltip"=>Kind.Tip,
            _ when name.StartsWith("WindowsForms10.Window.")||name.StartsWith("HwndWrapper[")=>Kind.Widget,
            _=>Kind.None
        };
    }
    nint overlay,hook,shows,popup,hint,tip;
    readonly WinEventProc callback;
    readonly Action changed;
    bool listening,opening,dirty,native,taskbar;
    long probeUntil,closeUntil,nextScan,recent,orderDue;
    // A coarse 15.6 ms clock can report 46 ms after a real 54 ms wait. Use one
    // monotonic clock for all short probes without changing the timer period.
    static long ClockMs => System.Diagnostics.Stopwatch.GetElapsedTime(0).Ticks / TimeSpan.TicksPerMillisecond;
    int retries;
    Point anchor;
    internal bool Watching=>native||popup!=0||probeUntil!=0||closeUntil!=0||dirty;
    internal MenuTracker(nint overlay,Action changed){
        this.overlay=overlay;this.changed=changed;callback=Notify;
    }
    internal void Retarget(nint hwnd){overlay=hwnd;if(popup!=0){retries=2;orderDue=0;}}
    void Notify(nint handle,uint evt,nint target,int obj,int child,uint thread,uint time){
        if(!listening)return;
        if(handle==shows){
            if(obj!=0||child!=0||target==0||target==overlay||GetAncestor(target,2)!=target)return;
            var k=Identify(target);
            if(k==Kind.None||k==Kind.Bar)return;
            if(k==Kind.Tip){
                // A native tooltip normally raises itself. Remember it if we
                // subsequently have to restore the overlay above a menu.
                tip=target;
                if(popup==0&&!native&&Above(tip))return;
            }else{
                if(k is Kind.Widget or Kind.Shell or Kind.Browser or Kind.Xaml &&
                    !Watching&&ClockMs>recent)return;
                hint=target;
            }
        }else if(handle==hook){if(evt is 4 or 6)opening=true;}
        else return;
        dirty=true;changed();
    }
    static bool Near(Rect r,Point p)=>p.X>=r.Left-48&&p.X<=r.Right+48&&p.Y>=r.Top-48&&p.Y<=r.Bottom+48;
    static uint ProcessOf(nint h){ForegroundWatch.GetWindowThreadProcessId(h,out uint id);return id;}
    static bool Visible(nint h)=>IsWindowVisible(h)&&(DwmGetWindowAttribute(h,14,out uint value,4)!=0||value==0);
    bool Match(nint h,Point p,bool system,bool existing){
        if(h==0||h==overlay||!IsWindowVisible(h)||!GetWindowRect(h,out var r))return false;
        int w=r.Right-r.Left,b=r.Bottom-r.Top;
        if(w<=0||b<=0)return false;
        var k=Identify(h);
        if(k is Kind.None or Kind.Tip or Kind.Bar)return false;
        if(!existing&&!(system&&k==Kind.Native)&&!Near(r,anchor)&&!Near(r,p))return false;
        if(k is Kind.Xaml && (w<38||b<36))return false;
        if(k is Kind.Widget or Kind.Browser or Kind.Shell){
            long style=GetWindowLongPtrW(h,-16),ex=GetWindowLongPtrW(h,-20);
            if((style&0xc1c00000L)!=0x80000000L||w<48||b<38||(ex&0x20)!=0)return false;
            if(k==Kind.Shell){
                if(!existing&&!taskbar||w>1150||b>1850)return false;
            }else{
                if(k==Kind.Widget&&((ex&0x08000088)==0&&GetWindow(h,4)==0||w>1500))return false;
                uint pid=ProcessOf(h);
                if(pid==0||pid!=Environment.ProcessId&&pid!=ProcessOf(GetForegroundWindow()))return false;
            }
        }
        return Visible(h);
    }
    nint Find(Point p,bool system){
        nint under=GetAncestor(WindowFromPoint(p),2);
        if(Match(under,p,system,false))return under;
        foreach(string name in classes){
            if(!taskbar&&name=="Windows.UI.Core.CoreWindow")continue;
            nint h=0;
            int max=name=="Windows.UI.Core.CoreWindow"?96:16;
            for(int i=0;i<max;i++){
                h=FindWindowExW(0,h,name,null);
                if(h==0)break;
                if(Match(h,p,system,false))return h;
            }
        }
        return 0;
    }
    bool Above(nint other){
        nint h=overlay;
        for(int i=0;i<48;i++){
            h=GetWindow(h,3);
            if(h==0)break;
            if(h==other)return true;
        }
        return false;
    }
    void Raise(){
        nint after=-1;
        if(tip!=0){
            if(Identify(tip)==Kind.Tip&&Visible(tip)&&(GetWindowLongPtrW(tip,-20)&8)!=0)after=tip;
            else tip=0;
        }
        Native.SetWindowPos(overlay,after,0,0,0,0,0x213);
    }
    bool pressedOnBar;
    internal void ContextDown(Point p,nint root=0){
        anchor=p;recent=ClockMs+900;
        pressedOnBar=Identify(root!=0?root:GetAncestor(WindowFromPoint(p),2)) is Kind.Bar or Kind.Tray;
    }
    internal bool Active(Point p,bool nativeMenu,bool rightReleased,bool leftPressed){
        if(!listening){
            listening=true;
            hook=SetWinEventHook(4,7,0,callback,0,0,0);
            shows=SetWinEventHook(0x8002,0x8002,0,callback,0,0,0);
        }
        if(!Watching&&!nativeMenu&&!rightReleased&&!leftPressed)return false;
        long now=ClockMs;
        bool input=leftPressed||rightReleased;
        if(input){
            anchor=p;recent=now+900;
            taskbar=rightReleased&&(pressedOnBar||Identify(GetAncestor(WindowFromPoint(p),2)) is Kind.Bar or Kind.Tray);
            pressedOnBar=false;
            // Plain taskbar left clicks rely on the overflow SHOW event.
            // Avoid scanning every shell host each time an app is activated.
            if(rightReleased||shows==0)probeUntil=recent;
            if(!Watching&&!nativeMenu)return false;
        }
        if(!dirty&&!input&&nativeMenu==native&&now<nextScan)return native||popup!=0||now<closeUntil;
        bool signal=opening,notified=dirty;
        opening=dirty=false;
        if(signal||nativeMenu&&!native||hint!=0){
            if(now>recent)anchor=p;
            probeUntil=Math.Max(probeUntil,now+400);
        }
        if(now>=probeUntil)probeUntil=0;
        if(now>=closeUntil)closeUntil=0;
        bool wasOpen=popup!=0||native;
        if(notified&&!wasOpen&&tip!=0&&hint==0&&!signal&&Visible(tip)&&(GetWindowLongPtrW(tip,-20)&8)!=0)Raise();
        nint found=0;
        if(hint!=0&&Match(hint,p,nativeMenu,false))found=hint;
        hint=0;
        if(found==0&&popup!=0&&Match(popup,p,nativeMenu,true))found=popup;
        if(found==0&&(wasOpen||nativeMenu||probeUntil!=0||closeUntil!=0))found=Find(p,nativeMenu);
        if(found!=0||nativeMenu){
            closeUntil=probeUntil=0;
            if(!wasOpen||found!=popup||signal){
                Raise();retries=3;orderDue=now+48;
            }else if(notified&&tip!=0)Raise();
            else if(retries>0&&now>=orderDue&&found!=0){
                if(Above(found))Raise();
                orderDue=now+(--retries==2?110:230);
            }
        }else if(wasOpen)closeUntil=now+150;
        popup=found;native=nativeMenu;
        nextScan=now+(found!=0?retries==3?48:80:probeUntil!=0?48:80);
        return native||popup!=0||closeUntil!=0;
    }
    internal void Reset(){
        listening=false;
        if(hook!=0)UnhookWinEvent(hook);
        if(shows!=0)UnhookWinEvent(shows);
        hook=shows=popup=hint=tip=0;
        opening=dirty=native=taskbar=pressedOnBar=false;
        probeUntil=closeUntil=nextScan=recent=0;
    }
    public void Dispose(){Reset();GC.KeepAlive(callback);}
}
