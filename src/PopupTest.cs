using System.ComponentModel;
using System.Runtime.InteropServices;

// --popup-test. Only this process's fixtures change visibility or Z order.
// No mouse input, focus changes, menu capture, or interaction with Explorer.
internal static class PopupTest
{
    delegate nint Procedure(nint hwnd,uint message,nint wp,nint lp);
    static readonly Procedure proc=DefWindowProcW;
    static readonly nint module=GetModuleHandleW(null);

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct WindowClass
    {
        public uint Style;
        public nint Proc;
        public int Extra,WindowExtra;
        public nint Module,Icon,Cursor,Brush,Menu;
        public string Name;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]static extern ushort RegisterClassW(ref WindowClass wc);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern bool UnregisterClassW(string name,nint instance);
    [DllImport("user32.dll",ExactSpelling=true)]static extern nint DefWindowProcW(nint h,uint m,nint wp,nint lp);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern nint CreateWindowExW(uint ex,string name,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetLayeredWindowAttributes(nint h,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")]static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll")]static extern nint GetWindow(nint h,uint code);
    [DllImport("user32.dll")]static extern nint GetForegroundWindow();
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern nint GetPropW(nint hwnd,string name);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(nint hwnd);

    sealed class Fixture : IDisposable
    {
        readonly string name;
        internal readonly nint Handle;
        readonly bool topmost;
        internal Fixture(string name,Point at,int width=180,int height=200,uint style=0x80000000,bool topmost=true)
        {
            this.name=name;
            this.topmost=topmost;
            WindowClass wc=new(){Name=name,Module=module,Proc=Marshal.GetFunctionPointerForDelegate(proc)};
            if(RegisterClassW(ref wc)==0)throw new Win32Exception();
            try{
                // Match the overlay's nonactivating, transparent, layered tool window.
                Handle=CreateWindowExW(topmost?0x08080088u:0x08080080u,name,"",style,at.X,at.Y,width,height,0,0,module,0);
                if(Handle==0||!SetLayeredWindowAttributes(Handle,0,0,2))throw new Win32Exception();
            }catch{Dispose();throw;}
        }
        internal void Show()
        {
            if(!Native.SetWindowPos(Handle,topmost?-1:0,0,0,0,0,0x253))throw new Win32Exception();
        }
        internal void Hide()=>Native.HideOverlay(Handle);
        internal bool Above(Fixture lower)
        {
            // Walk toward higher siblings. Stop even if other windows are reordered.
            nint h=lower.Handle;
            for(int i=0;i<256;i++){
                h=GetWindow(h,3); // GW_HWNDPREV
                if(h==0)return false;
                if(h==Handle)return true;
            }
            return false;
        }
        public void Dispose()
        {
            if(Handle!=0)DestroyWindow(Handle);
            UnregisterClassW(name,module);
        }
    }

    internal static int Run()
    {
        try{
            Rectangle desktop=SystemInformation.VirtualScreen;
            Point anchor=new(desktop.Left-2048,desktop.Top-2048);
            using var cat=new Fixture("CatCursor22.PopupTest.Overlay",anchor);
            using var site=new Fixture("Microsoft.UI.Content.PopupWindowSiteBridge",anchor);
            using var xaml=new Fixture("Xaml_WindowedPopupClass",anchor);
            using var classic=new Fixture("CatCursor22.PopupTest.Classic",anchor);
            using var tracker=new MenuTracker(cat.Handle,()=>{});
            int passed=0;
            void Check(bool result,string label)
            {
                nint fg=GetForegroundWindow();
                if(fg==cat.Handle||fg==site.Handle||fg==xaml.Handle||fg==classic.Handle)
                    throw new InvalidOperationException("A fixture took focus.");
                if(!result)throw new InvalidOperationException(label);
                passed++;
            }
            // No event pump. All opens and closes have to survive missed notifications.
            cat.Show();
            Check(!tracker.Active(anchor,false,true,false),"A right click over hidden hosts should stay full size.");
            site.Show();
            Check(site.Above(cat),"Set up the first obstructing popup.");
            Thread.Sleep(54);
            Check(tracker.Active(anchor,false,false,false),"Detect the delayed site bridge.");
            Check(cat.Above(site),"Raise the click-through overlay above the site bridge.");
            site.Hide();site.Show();
            Thread.Sleep(96);
            Check(site.Above(cat)&&tracker.Active(anchor,false,false,false)&&cat.Above(site),"Recover after a late popup raise.");
            // The old 520 ms shrink and the new 850 ms right-up probe both expire here.
            nint before=GetForegroundWindow();
            Thread.Sleep(925);
            bool held=tracker.Active(new Point(anchor.X+300,anchor.Y+300),false,false,false);
            if(!held&&before!=GetForegroundWindow())
                throw new InvalidOperationException("Foreground changed during the hold check. Repeat when stable.");
            Check(held,"Stay compact away from the popup beyond the initial probe.");
            site.Hide();
            xaml.Show();
            Check(xaml.Above(cat),"Set up the XAML host.");
            Check(tracker.Active(anchor,false,false,true)&&cat.Above(xaml),"Track and raise above XAML.");
            xaml.Hide();
            Check(tracker.Active(anchor,false,false,true),"Hold size in the Show more options gap.");
            Thread.Sleep(46);
            // Simulate GUI_INMENUMODE, never start a real modal menu loop.
            classic.Show();
            Check(classic.Above(cat),"Set up the classic proxy.");
            Check(tracker.Active(anchor,true,false,false)&&cat.Above(classic),"Compact and raise on native menu state.");
            classic.Hide();
            Check(tracker.Active(anchor,false,false,false),"Bridge a missed native close.");
            Thread.Sleep(205);
            Check(!tracker.Active(anchor,false,false,false)&&!tracker.Watching,"Release on close without events.");
            tracker.Reset();
            Check(!tracker.Watching,"Reset after closing.");
            foreach(string name in new[]{"Chrome_WidgetWin_2","Chrome_WidgetWin_1","MozillaDropShadowWindowClass","MozillaWindowClass","TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow","ComboLBox"}){
                using var popup=new Fixture(name,anchor);
                bool tray=name.Contains("Overflow");
                tracker.Active(anchor,false,!tray,tray);
                popup.Show();
                Thread.Sleep(68);Application.DoEvents();
                Check(tracker.Active(anchor,false,false,false)&&cat.Above(popup),"Open "+name);
                Check(GetForegroundWindow()!=popup.Handle,"Focus "+name);
                popup.Hide();Thread.Sleep(100);tracker.Active(anchor,false,false,false);
                Thread.Sleep(175);Check(!tracker.Active(anchor,false,false,false),"Close "+name);
                tracker.Reset();
            }
            foreach(string name in new[]{"Chrome_WidgetWin_1","MozillaWindowClass","tooltips_class32","Chrome_WidgetWin_2"}){
                using var ordinary=new Fixture(name,anchor,180,name.EndsWith("_2")?26:120,
                    name.EndsWith("_2")||name.StartsWith("tooltip")?0x80000000u:0x00cf0000);
                ordinary.Show();
                Check(!tracker.Active(anchor,false,true,false),"False menu "+name);
                tracker.Reset();
            }
            using(var bar=new Fixture("Shell_TrayWnd",anchor))
            using(var jump=new Fixture("Windows.UI.Core.CoreWindow",anchor)){
                tracker.ContextDown(anchor,bar.Handle);
                jump.Show();
                Check(tracker.Active(anchor,false,true,false),"Detect jump list at taskbar");
                Check(cat.Above(jump),"Raise above jump list");
                jump.Hide();tracker.Reset();
            }
            using(var tip=new Fixture("tooltips_class32",anchor,180,28)){
                tracker.Active(anchor,false,false,false);
                tip.Show();cat.Show();Thread.Sleep(60);Application.DoEvents();
                Check(!tracker.Active(anchor,false,false,false)&&tip.Above(cat),"Yield to tooltip without shrinking");
                tip.Hide();tracker.Reset();
            }
            tracker.Reset();
            // Keep the two ordinary test windows off screen. Simulate the
            // pointer vanishing and reappearing without sending input.
            using(var back=new Fixture("CatCursor.Test.Back",anchor,topmost:false))
            using(var front=new Fixture("CatCursor.Test.Front",anchor,topmost:false)){
                back.Show();front.Show();
                Check(front.Above(back),"Set up ordinary window order");
                for(int pass=0;pass<2;pass++){
                    using var host=new CompositionHost(true,true);
                    Check(!IsWindowVisible(host.Handle)&&GetPropW(host.Handle,"NonRudeHWND")==1,"Shell opt-out before first show");
                    for(int i=0;i<60;i++){
                        host.Show();
                        Check(IsWindowVisible(host.Handle)&&GetForegroundWindow()!=host.Handle&&front.Above(back),"Show without stealing focus or reordering windows");
                        host.Hide();
                        Check(!IsWindowVisible(host.Handle)&&GetPropW(host.Handle,"NonRudeHWND")==1&&front.Above(back),"Hide without disturbing the desktop");
                    }
                }
            }
            tracker.Active(anchor,false,false,false);
            var sw=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<1000000;i++)if(tracker.Active(anchor,false,false,false))throw new Exception("Unexpected idle menu");
            Console.WriteLine($"Idle tracker {sw.Elapsed.TotalMilliseconds:F2} ms per million calls");
            Console.WriteLine($"Popup test passed {passed} checks. Real offscreen HWNDs, both XAML class fixtures, Z order, missed events, hold, gap, close and no fixture focus. Classic menu flag simulated. No Explorer interaction.");
            return 0;
        }catch(Exception ex){
            Console.Error.WriteLine("Popup test failed: "+ex);
            return 1;
        }
    }
}
