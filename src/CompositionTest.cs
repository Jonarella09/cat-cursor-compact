using System.Runtime.InteropServices;
using static System.Math;

internal static class CompositionTest {
    [DllImport("user32.dll")]static extern bool GetWindowRect(nint h,out WinRect bounds);
    struct WinRect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll",ExactSpelling=true)] static extern int GetWindowLongW(nint hwnd,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern nint GetPropW(nint hwnd,string name);
    enum NotificationState { Unavailable,NotPresent,Busy,FullScreen,Presentation,Accepts,QuietTime,App }
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int SHQueryUserNotificationState(out NotificationState state);
    static NotificationState Notifications()=>SHQueryUserNotificationState(out var s)==0?s:NotificationState.Unavailable;

    // Observe only our test HWND. A brief activation can be missed by two foreground snapshots.
    sealed class ActivationProbe : NativeWindow,IDisposable {
        bool activated;
        internal ActivationProbe(nint hwnd){
            const int required=0x080800a0; // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT
            if((GetWindowLongW(hwnd,-20)&required)!=required)
                throw new InvalidOperationException("Missing overlay window styles.");
            AssignHandle(hwnd);
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==7 || (m.Msg==6&&(m.WParam&0xffff)!=0))activated=true; // WM_SETFOCUS or active WM_ACTIVATE
            base.WndProc(ref m);
        }
        internal void Check(bool visible){
            if(activated||GetForegroundWindow()==Handle)
                throw new InvalidOperationException("Overlay received focus or activation.");
            if(IsWindowVisible(Handle)!=visible)throw new InvalidOperationException("Unexpected overlay visibility.");
        }
        public void Dispose()=>ReleaseHandle();
    }

    static Rectangle HostBounds(nint hwnd){
        if(GetPropW(hwnd,"NonRudeHWND")!=1)throw new InvalidOperationException("Missing Shell full-screen opt-out.");
        if(!GetWindowRect(hwnd,out var r))throw new InvalidOperationException("Missing composition target.");
        var bounds=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        if(bounds.Width<=0||bounds.Height<=0||Screen.AllScreens.Any(s=>bounds.Height>=s.Bounds.Height))
            throw new InvalidOperationException("Expected a positive band shorter than every display.");
        return bounds;
    }

    static void CheckDesktop(CompositionHost host,Surface frame,Renderer other,Point pos){
        using var probe=new ActivationProbe(host.Handle);
        probe.Check(false);
        var bounds=HostBounds(host.Handle);
        if(GetShellWindow()==0||GetForegroundWindow()==0||Notifications()==NotificationState.NotPresent){
            Console.WriteLine("SKIP live focus, hit testing and Shell notification checks. No active desktop.");
            return;
        }
        int ix=0;
        while(ix<frame.LayerPixels.Length&&frame.LayerPixels[ix]>>24!=255)ix++;
        if(ix==frame.LayerPixels.Length)throw new Exception("No opaque body.");
        Point origin=frame.LogicalOrigin(host.Position);
        Point hit=new(origin.X+ix%frame.LayerSize.Width,origin.Y+ix/frame.LayerSize.Width);
        // Keep the empty sample inside both the host and an actual display, even at high DPI.
        var area=Rectangle.Intersect(Screen.FromPoint(hit).Bounds,bounds);
        Point empty=new(hit.X<area.Left+area.Width/2?area.Right-1:area.Left,hit.Y);
        if(!area.Contains(hit)||new Rectangle(host.Position,frame.PresentedSize).Contains(empty))
            throw new InvalidOperationException("Invalid desktop samples.");
        for(int attempt=0;attempt<3;attempt++){
            var before=WindowFromPoint(hit);var blank=WindowFromPoint(empty);var fg=GetForegroundWindow();
            // Shell eligibility detects full-screen suppression independently of the user's DND setting.
            var initial=Notifications();
            bool blocked=false,observed=false;
            void Sample(bool visible){
                probe.Check(visible);
                var state=Notifications();
                observed|=visible&&state==NotificationState.Accepts;
                blocked|=state is NotificationState.Busy or NotificationState.FullScreen or NotificationState.Presentation;
            }
            bool stable;
            try{
                host.Show();
                Sample(true);
                HostBounds(host.Handle);
                for(int i=0;i<10;i++){Application.DoEvents();Thread.Sleep(12);Sample(true);}
                var after=WindowFromPoint(hit);var behind=WindowFromPoint(empty);
                if(host.Handle==after||host.Handle==behind)throw new Exception("Composition host intercepted hit testing.");
                stable=before!=0&&before==after&&blank!=0&&blank==behind&&fg!=0&&fg==GetForegroundWindow();
                int saved=host.Uploads;
                frame.Present(0,new(pos.X+5,pos.Y-5),other,host);
                Sample(true);
                if(saved!=host.Uploads)throw new InvalidOperationException("Position change triggered an upload.");
            }finally{host.Hide();}
            Sample(false);
            Application.DoEvents();Thread.Sleep(70);
            Sample(false);
            if(!stable||fg!=GetForegroundWindow()){
                frame.Present(0,pos,other,host);
                continue;
            }
            if(initial==NotificationState.Accepts&&blocked)
                throw new InvalidOperationException("Shell reported full-screen or presentation suppression during overlay show, move or hide.");
            if(initial!=NotificationState.Accepts||!observed)
                Console.WriteLine($"SKIP notification eligibility comparison. Shell baseline {initial}, accepting while shown {observed}.");
            else Console.WriteLine("Shell remained free of full-screen notification suppression.");
            Console.WriteLine("Opaque and empty hit tests, foreground, activation and translation passed.");
            return;
        }
        throw new InvalidOperationException("Underlying desktop targets changed during each test.");
    }

    static void CheckEdges(CompositionHost host,Renderer other){
        using var probe=new ActivationProbe(host.Handle);
        foreach(var screen in Screen.AllScreens){
            var d=screen.Bounds;
            Point center=new(d.Left+d.Width/2,d.Top+d.Height/2);
            double scale=Native.GetDpiForMonitor(Native.MonitorFromPoint(center,2),0,out uint dpi,out _)==0&&dpi!=0?dpi/96d:1;
            using var frame=new Surface(scale);
            other.Reset();
            var pos=Frame(other,frame,0,center);
            frame.Present(0,pos,other,host);
            int saved=host.Uploads;
            Size offset=new(host.Position.X-pos.X,host.Position.Y-pos.Y);
            // Repeatedly cross the band in both directions, including at negative origins.
            foreach(int yy in new[]{d.Top,d.Bottom-1,center.Y,d.Top,d.Bottom-1})
            foreach(int xx in new[]{d.Left,center.X,d.Right-1}){
                Point target=new(xx,yy);
                frame.Present(0,target,other,host);
                probe.Check(false);
                var bounds=HostBounds(host.Handle);
                if(host.Position!=target+offset)throw new InvalidOperationException("Sprite shifted at a monitor edge.");
                var sprite=new Rectangle(host.Position,frame.PresentedSize);
                foreach(var display in Screen.AllScreens){
                    var onscreen=Rectangle.Intersect(sprite,display.Bounds);
                    if(onscreen.Width>0&&onscreen.Height>0&&!bounds.Contains(onscreen))
                        throw new Exception("Clipped sprite at monitor edge.");
                }
                if(saved!=host.Uploads)throw new Exception("Moving across display edges required a new upload.");
            }
            Console.WriteLine($"Monitor edge placement and non-full-screen bounds passed at {scale:F2}x.");
        }
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern unsafe bool EnumDisplaySettingsW(string name,int index,byte* data);
    static unsafe int Hertz(Screen scr){
        // DEVMODEW on x64 Windows
        byte* dm=stackalloc byte[220];new Span<byte>(dm,220).Clear();
        *(ushort*)(dm+68)=220;
        return EnumDisplaySettingsW(scr.DeviceName,-1,dm)?*(int*)(dm+184):0;
    }
    internal static (Point,double) Location(bool centered=false){
        var screen=Screen.AllScreens.OrderByDescending(Hertz).First();
        var b=screen.WorkingArea;
        Point p=new(b.Right-b.Width/2,b.Bottom-b.Height/2);
        Native.GetDpiForMonitor(Native.MonitorFromPoint(p,2),0,out uint dpi,out _);
        double scale=dpi>0?dpi/96d:1;
        Console.WriteLine($"Display {screen.Bounds.Width}x{screen.Bounds.Height}, {Hertz(screen)} Hz reported, scale {scale:F2}.");
        if(centered)return (p,scale);
        return (new(b.Right-(int)(270*scale),b.Bottom-(int)(145*scale)),scale);
    }
    internal static Point Frame(Renderer r,Surface layer,int i,Point anchor,int hz=120){
        int tick=i%(3*hz);
        double a=tick*Tau/(3*hz);
        int At(int step)=>(int)Round(step*hz/120d);
        int x=anchor.X+(int)Round((110*Sin(a)+23*Sin(4*a))*layer.Scale);
        int y=anchor.Y+(int)Round(37*Cos(2*a)*layer.Scale);
        int edges=tick==At(44)?3:tick==At(126)?12:tick==At(216)?1:tick==At(268)?2:0;
        r.IdleSeconds=0;
        r.Render(layer.Pixels,1d/hz,x,y,layer.Scale,tick>=At(216)&&tick<At(268),false,tick>=At(132)&&tick<At(180),edges,tick==At(330)?120:0,false);
        return new(x,y);
    }
    internal static int Run(bool software=false,bool direct=false){
        if(!Environment.UserInteractive||!Screen.AllScreens.Any()||Screen.AllScreens.Any(s=>s.Bounds.Height<=16||s.Bounds.Width<=0)){
            Console.WriteLine("SKIP composition checks. No interactive display.");
            return 0;
        }
        Application.EnableVisualStyles();
        var (p,scale)=Location(centered:true);
        int count=0,reads=0;
        using var baseWin=new Overlay();
        using var layeredProbe=new ActivationProbe(baseWin.Handle);
        using var host=new CompositionHost(software,direct,true);
        using var other=new Renderer();
        foreach(var coat in Coats.All){
            baseWin.Cat.SetCoat(coat);other.SetCoat(coat);
            foreach(double dpi in new[]{1d,1.25,1.5,2}){
                using var a=new Surface(dpi);
                using var b=new Surface(dpi){Regions=true};
                baseWin.Cat.Reset();other.Reset();
                for(int i=0;i<360;i++){
                    var pos=Frame(baseWin.Cat,a,i,p);
                    var pos2=Frame(other,b,i,p);
                    a.Present(baseWin.Handle,pos,baseWin.Cat);
                    b.Present(0,pos2,other,host);
                    if(a.Placement!=b.LogicalOrigin(host.Position)||!a.LayerPixels.SequenceEqual(b.LayerPixels)||
                       baseWin.Cat.Opacity!=other.Opacity||pos!=pos2)
                        throw new InvalidOperationException($"Placement or pixel difference {dpi} {i}.");
                    count++;
                    if(i%50==0||i==163){b.VerifyUpload(host);reads++;}
                    if(i%16==0)Application.DoEvents();
                }
                layeredProbe.Check(false);
                Console.WriteLine($"Coat {coat} {dpi:F2}x passed.");
            }
        }
        Console.WriteLine($"{count} frame and placement pairs, {reads} GPU checks, {host.Uploads} uploads.");
        using(var frame=new Surface(scale)){
            other.Reset();
            var pos=Frame(other,frame,0,p);
            frame.Present(0,pos,other,host);
            var p0=host.Position;
            var sz=frame.PresentedSize;
            int saved=host.Uploads;
            bool Move(Point to,float fraction)=>host.Present(0,sz,sz.Width*4,to,other.Opacity,Rectangle.Empty,fraction,0);
            Move(p0,0);
            if(Move(p0,.5f)!=direct||Move(new Point(p0.X+1,p0.Y),-.5f)==direct||host.Uploads!=saved)
                throw new InvalidOperationException("The presenter skipped a real move or submitted a duplicate.");
            Move(p0,0);
            CheckDesktop(host,frame,other,pos);
        }
        CheckEdges(host,other);
        host.Dispose();
        using(var toggle=new Overlay()){
            toggle.Failed+=s=>throw new InvalidOperationException(s);
            for(int i=0;i<6;i++){
                toggle.SetComposition(true);
                if(!toggle.Composing)throw new InvalidOperationException("Composition failed to start.");
                toggle.SetComposition(false);
                if(toggle.Composing)throw new InvalidOperationException("Layered fallback failed.");
                if((i&1)==0)Application.DoEvents();
            }
            Console.WriteLine("Passed six renderer switches and releases on the same thread.");
        }
        return 0;
    }
}
