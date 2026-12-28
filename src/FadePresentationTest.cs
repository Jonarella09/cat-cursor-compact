using System.Runtime.InteropServices;

internal sealed partial class Overlay
{
    // Observe only our test HWND, so unrelated desktop activity cannot affect the result.
    sealed class FadeProbe : NativeWindow,IDisposable
    {
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(nint hwnd,ref Point point);
        internal bool Activated,Reordered;
        internal int Transitions;
        internal FadeProbe(nint hwnd)=>AssignHandle(hwnd);
        protected override void WndProc(ref Message m){
            if(m.Msg==7||m.Msg==6&&(m.WParam&0xffff)!=0)Activated=true;
            if(m.Msg==0x46){ // WM_WINDOWPOSCHANGING, flags follow two HWNDs and four ints.
                int flags=Marshal.ReadInt32(m.LParam,2*IntPtr.Size+16);
                if((flags&0xc0)!=0){
                    Transitions++;
                    if((flags&4)==0)Reordered=true;
                }
            }
            base.WndProc(ref m);
        }
        public void Dispose()=>ReleaseHandle();
    }

    internal static int FadePresentationTest(){
        if(!Environment.UserInteractive||Screen.AllScreens.Length==0||Screen.AllScreens.Any(s=>s.Bounds.Height<180)){
            Console.WriteLine("SKIP fade presentation. No usable interactive display.");
            return 0;
        }
        // Never start input or timers. Put even the full layered crop beyond all monitors.
        var desktop=SystemInformation.VirtualScreen;
        Point p=new(desktop.Left-512,desktop.Top+90);
        using var app=new Overlay();
        var target=app.surface=new Surface(1);
        var cat=app.Cat;
        void Check(bool ok,string detail){
            if(!ok)throw new InvalidOperationException($"{app.Engine} at {cat.IdleSeconds:F2}s: {detail}");
        }
        void Visibility(bool show){
            Check(app.Shown==show&&FadeProbe.IsWindowVisible(app.Handle)==(show&&!app.Composing),"layered visibility");
            if(app.compositor is { } host)Check(FadeProbe.IsWindowVisible(host.Handle)==show,"composition visibility");
        }
        void Frame(double idle){
            cat.IdleSeconds=idle;
            cat.Render(target.Pixels,1d/60,p.X,p.Y,1,false,false,false,0);
            bool show=idle<21;
            Check(show?cat.Opacity>0:cat.Opacity==0,"unexpected opacity");
            var before=target.Placement;
            int uploads=app.compositor?.Uploads??0;
            bool waking=show&&!app.Shown;
            // A different destination exposes a redundant transparent submission on either path.
            app.Present(target,show?p:new Point(p.X-256,p.Y));
            Visibility(show);
            if(!show)Check(target.Placement==before&&target.PresentedSize.IsEmpty,"submitted a hidden frame");
            if(app.compositor is { } host){
                if(!show||waking)Check(host.Uploads==uploads+(waking?1:0),"unexpected upload count");
                if(show)Check(!target.PresentedSize.IsEmpty,"missing viewport");
            }else if(show){
                Point origin=default;
                Check(FadeProbe.ClientToScreen(app.Handle,ref origin)&&origin==target.Placement,"stale layered position");
            }
        }

        Visibility(false);
        Frame(0);
        app.visible=true; // Draw marks the pointer visible after the initial presentation.
        foreach(bool direct in new[]{false,true}){
            if(direct){
                app.SetComposition(true);
                Check(app.compositor?.IsDirect==true,"DirectComposition WARP unavailable");
                Visibility(false);
                Frame(22); // Switching presenters during a fade must keep both windows hidden.
                Frame(0);
            }
            using var probe=new FadeProbe(app.compositor?.Handle??app.Handle);
            Frame(19.85);
            Check(cat.Opacity<255,"expected a partially faded frame");
            Frame(21);Frame(22);Frame(0);
            Frame(21);
            // Wake into the same pose. Force the layered presenter to restore its cached position.
            if(!direct)Check(Native.SetWindowPos(app.Handle,0,p.X-256,p.Y,0,0,0x215),"hidden move failed");
            Frame(0);Frame(21);
            Check(app.visible&&cat.IdleSeconds==21,"fade reset the pointer timeline");
            Check(probe.Transitions==5&&!probe.Activated&&!probe.Reordered,"unexpected show, hide, activation or Z change");
        }
        app.SetComposition(false);
        Visibility(false);
        Frame(22);
        app.SuspendDrawing(1);
        Check(!app.visible&&cat.IdleSeconds==0&&cat.VisualKey==-1,"real suspension failed to reset a faded cat");
        Frame(0);
        app.HideCat();
        Visibility(false);
        Check(!app.Registered&&!app.Drawing&&app.PresentationFailures==0,"unexpected input, timers or fallback");
        Console.WriteLine("Layered and DirectComposition WARP fade, hidden frames, redraw, stacking, switches and suspension passed.");
        return 0;
    }
}
