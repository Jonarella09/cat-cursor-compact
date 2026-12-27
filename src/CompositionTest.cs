using System.Diagnostics;
using System.Runtime.InteropServices;
using static System.Math;

internal static class CompositionTest {
    [DllImport("user32.dll")]static extern bool GetWindowRect(nint h,out WinRect bounds);
    struct WinRect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern unsafe bool EnumDisplaySettingsW(string name,int index,byte* data);
    static unsafe int Hertz(Screen scr){
        // DEVMODEW on x64 Windows
        byte* dm=stackalloc byte[220];new Span<byte>(dm,220).Clear();
        *(ushort*)(dm+68)=220;
        return EnumDisplaySettingsW(scr.DeviceName,-1,dm)?*(int*)(dm+184):0;
    }
    internal static (Point,double) Location(){
        var screen=Screen.AllScreens.OrderByDescending(Hertz).First();
        var b=screen.WorkingArea;
        Point p=new(b.Right-b.Width/2,b.Bottom-b.Height/2);
        Native.GetDpiForMonitor(Native.MonitorFromPoint(p,2),0,out uint dpi,out _);
        double scale=dpi>0?dpi/96d:1;
        Console.WriteLine($"Display {screen.Bounds.Width}x{screen.Bounds.Height}, {Hertz(screen)} Hz reported, scale {scale:F2}.");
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
        Application.EnableVisualStyles();
        var (p,scale)=Location();
        int count=0,reads=0;
        using var baseWin=new Overlay();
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
                Console.WriteLine($"Coat {coat} {dpi:F2}x passed.");
            }
        }
        Console.WriteLine($"{count} frame and placement pairs, {reads} GPU checks, {host.Uploads} uploads.");
        using(var frame=new Surface(scale)){
            other.Reset();
            var pos=Frame(other,frame,0,p);
            frame.Present(0,pos,other,host);
            int ix=0;
            while(ix<frame.LayerPixels.Length&&frame.LayerPixels[ix]>>24!=255)ix++;
            if(ix==frame.LayerPixels.Length)throw new Exception("No opaque body.");
            Point origin=frame.LogicalOrigin(host.Position);
            Point hit=new(origin.X+ix%frame.LayerSize.Width,origin.Y+ix/frame.LayerSize.Width);
            Point empty=new(hit.X-335,hit.Y-200);
            bool pass=false,same=false;
            for(int attempt=0;attempt<3&&!pass;attempt++){
                var before=WindowFromPoint(hit);var blank=WindowFromPoint(empty);var fg=GetForegroundWindow();
                host.Show();
                for(int i=0;i<10;i++){Application.DoEvents();Thread.Sleep(12);}
                var after=WindowFromPoint(hit);var behind=WindowFromPoint(empty);
                same=fg==GetForegroundWindow();
                if(host.Handle==after||host.Handle==behind)throw new Exception("Composition host intercepted hit testing.");
                pass=after==before&&before!=0&&behind==blank&&same;
                if(!pass){
                    Console.WriteLine($"Changing desktop. Opaque valid {before!=0} stable {before==after}, blank stable {blank==behind}, foreground stable {same}.");
                    host.Hide();Thread.Sleep(70);
                }
            }
            int saved=host.Uploads;
            frame.Present(0,new(pos.X+5,pos.Y-5),other,host);
            if(!pass)throw new InvalidOperationException("Underlying targets changed during each test.");
            if(saved!=host.Uploads)throw new InvalidOperationException("Position change triggered an upload.");
            host.Hide();
            // Cross both edges repeatedly. Only already-offscreen pixels may
            // lie outside the host, including on negative-origin displays.
            foreach(var screen in Screen.AllScreens){
                var d=screen.Bounds;
                foreach(int yy in new[]{d.Top,d.Bottom-1,d.Top+d.Height/2,d.Top,d.Bottom-1})
                foreach(int xx in new[]{d.Left,d.Right-1}){
                    frame.Present(0,new Point(xx,yy),other,host);
                    if(!GetWindowRect(host.Handle,out var rr))throw new Exception("Missing composition target.");
                    var bounds=Rectangle.FromLTRB(rr.Left,rr.Top,rr.Right,rr.Bottom);
                    if(Screen.AllScreens.Any(s=>bounds.Contains(s.Bounds)))throw new Exception("Overlay covers an entire display.");
                    var onscreen=Rectangle.Intersect(new Rectangle(host.Position,frame.PresentedSize),d);
                    if(onscreen.Width>0&&onscreen.Height>0&&!bounds.Contains(onscreen))throw new Exception("Clipped sprite at monitor edge.");
                    if(saved!=host.Uploads)throw new Exception("Moving across display edges required a new upload.");
                }
            }
            Console.WriteLine("Monitor edge placement and non-full-screen bounds passed.");
            Console.WriteLine($"Opaque and empty hit tests passed, foreground unchanged {same}, no upload on translation.");
        }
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
