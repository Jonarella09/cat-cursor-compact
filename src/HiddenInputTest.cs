using System.Diagnostics;

internal sealed partial class Overlay
{
    // Exercise the real gate, scheduling flags and renderer without registering
    // mouse input, sampling keys or activating an on-screen overlay.
    internal static int HiddenInputTest()
    {
        static void Check(bool ok,string detail){
            if(!ok)throw new InvalidOperationException(detail);
        }
        bool shown=false;
        int queries=0;
        bool Query(){queries++;return shown;}
        long hz=Stopwatch.Frequency;
        ReturnProbe probe=default;
        Check(probe.Accept(1,Query)&&queries==0,"Startup or typing wake blocked");
        Check(probe.Suspend(hz)==32,"Missing transition checks");
        for(int i=0;i<8000;i++){
            Check(!probe.Accept(hz+i*hz/8000,Query),"Hidden packet reached the button reader");
        }
        Check(queries is >=45 and <=50,"Unexpected first-second probe cadence: "+queries);
        Check(probe.Suspend(2*hz)==350,"Sustained hidden cursor polled too often");
        int before=queries;
        for(int i=0;i<8000;i++)
            Check(!probe.Accept(2*hz+i*hz/8000,Query),"Hidden input leaked");
        Check(queries-before is >=29 and <=30,"Sustained game overhead");
        int steady=queries-before;
        long now=3*hz;
        probe.Suspend(now);
        shown=true;
        var state=new MouseState();
        // Single tap 20 ms after the last packet, before the normal 33 ms probe.
        now+=hz/50;
        if(probe.Accept(now,Query)){
            state.Raw(1,now);state.Wheel(120,true);
        }
        if(probe.Accept(now+1,Query))state.Raw(2,now+1);
        Check(state.Sample(now+2,false,false,false,false)==3&&state.TakeWheel()==120&&state.Horizontal,
            "Lost a returning click or wheel");
        state.Reset();
        Check(state.Sample(now+3,false,true,false,false)==0&&!state.Left,"Resumed a hidden drag");
        Console.WriteLine($"Hidden game: {steady} queries for 8000 packets after transition. Sparse tap and wheel passed.");

        using var window=new Overlay(testWindow:true);
        using var target=new Surface(1);
        var cat=window.Cat;
        try{
            window.registered=true; // Simulate an enabled window, never call RegisterRawInputDevices.
            window.Options=new(Typing:true);
            window.visible=true;
            window.SyncTypingProbe();
            Check(window.typingProbe.Enabled,"Typing timer didn't start");
            window.typing=true;
            window.HideCat(true);
            window.SyncTypingProbe();
            Check(window.typing&&!window.typingProbe.Enabled,"A reapplied profile woke typing");
            window.typing=false;
            window.MarkVisible();
            Check(window.typingProbe.Enabled,"Typing timer didn't resume");
            foreach(var (dx,dy) in new[]{(1,0),(0,-1),(-1,0),(0,1)}){
                cat.Reset();
                for(int i=0;i<380;i++)cat.Render(target.Pixels,1d/144,560+dx*(i/2),380+dy*(i/2),1,false,false,false,0);
                int beforeHide=cat.TestHeading;
                Check(beforeHide!=56,"Direction did not leave startup pose");
                window.visible=true;
                window.SuspendDrawing(now);
                Check(!window.typingProbe.Enabled&&!window.visible,"Hidden timer kept running");
                window.SuspendDrawing(now+hz/20);
                cat.Render(target.Pixels,1d/144,560+190*dx,380+190*dy,1,false,false,false,0);
                Check(cat.TestHeading==beforeHide&&cat.State==0&&cat.Opacity==255,"Player entry changed direction");
                window.MarkVisible();
                cat.Render(target.Pixels,1d/144,650,450,1,true,false,false,1);
                cat.Render(target.Pixels,1d/144,700,450,1,true,false,false,0);
                Check(cat.State==5,"Expected a test drag");
                beforeHide=cat.TestHeading;
                window.HideCat(true);
                cat.Render(target.Pixels,1d/144,-1050,-200,1,false,false,false,0);
                Check(cat.TestHeading==beforeHide&&cat.State==0,"Stale grip or direction on wake");
            }
            window.HideCat();
            cat.Render(target.Pixels,1d/144,0,0,1,false,false,false,0);
            Check(cat.TestHeading==56,"Explicit reset lost the initial pose");
        }finally{window.registered=false;}
        Console.WriteLine("Typing timer and four slow entry directions passed. No stale drag on reappearance.");
        // Keep one active drag while changing size, pixel density and coordinates.
        // The compositor stays hidden. Read back the uploaded pixels for every step.
        using var host=new CompositionHost(software:true,direct:true,verify:true);
        using var moving=new Renderer();
        moving.SetCoat(Coat.Snowdrop);moving.UseReach=true;moving.MotionHz=144;
        moving.Sizes=new(91,58);
        using(var initial=new Surface(1)){
            moving.Render(initial.Pixels,1d/144,480,330,1,true,false,false,1);
            moving.Render(initial.Pixels,1d/144,520,330,1,true,false,false,0);
            Check(moving.State==5,"Missing drag before display switch");
        }
        int count=0;
        foreach(double dpi in new[]{1.0,1.25,1.5,2,1.75,1.5,1.25,1}){
            using var s=new Surface(dpi);
            for(int i=0;i<8;i++){
                var p=new Point((count/8%2==0?2350:-550)+i*2,335-i);
                moving.Render(s.Pixels,1d/144,p.X,p.Y,dpi,true,false,false,0);
                Check(moving.State==5&&moving.Opacity==255,"Display change interrupted the drag");
                s.Present(0,p,moving,host);
                s.VerifyUpload(host);
                count++;
            }
        }
        Console.WriteLine($"Verified {count} hidden software-presenter readbacks across synthetic 100–200% DPI switches.");
        return 0;
    }
}
internal sealed partial class Renderer {
    internal int TestHeading=>heading;
}
