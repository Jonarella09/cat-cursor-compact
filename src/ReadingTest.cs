using System.Runtime.InteropServices;
using static System.Math;

// Runs without mouse input, never requests a system cursor change or a visible HWND.
internal static class ReadingTest
{
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern nint LoadCursorW(nint instance,nint name);
    internal static int Run()
    {
        int checks=0;
        void Require(bool ok,string detail){
            if(!ok)throw new InvalidOperationException(detail);
            checks++;
        }
        ScrollIntent intent=default;
        Require(!intent.Observe(false,false)&&intent.Update(100,false,false,false,false),"Silent wheel lost intent.");
        long far=100+3*System.Diagnostics.Stopwatch.Frequency;
        Require(intent.Update(far,false,false,false,true),"Reading at rest cut off.");
        Require(!intent.Update(far,false,false,true,true),"Old intent persisted during movement.");
        Require(!intent.Observe(true,true)&&!intent.Update(far,false,false,false,false),"Zoom marked as reading.");
        Require(intent.Observe(false,true)&&intent.Update(far,true,false,false,false),"Normal wheel lost intent.");
        Require(!intent.Update(far+1,false,true,false,true),"Click did not reset intent.");
        var gate=new BusyGate();
        gate.Refresh();
        Require(gate.IsAvailable&&gate.Matches(LoadCursorW(0,32514))&&gate.Matches(LoadCursorW(0,32650)),
            "Could not recognize Windows Wait and AppStarting.");
        Require(!gate.Matches(0)&&!gate.Matches(LoadCursorW(0,32512))&&!gate.Matches(LoadCursorW(0,32513)),
            "Normal Select or text incorrectly classified.");
        gate.Update(true,0);gate.Update(true,.16);gate.Update(false,.17);
        Require(!gate.Active,"Brief loading flash was not filtered.");
        gate.Update(true,.3);gate.Update(true,.48);Require(gate.Active,"Sustained busy was missed.");
        gate.Update(false,.5);gate.Update(true,.57);Require(gate.Active,"Short interruption lost the busy state.");
        gate.Update(false,.6);gate.Update(false,.73);Require(!gate.Active,"Busy failed to release.");
        Console.WriteLine("Shared Wait and AppStarting handles recognized. Arrow, text, null and short flashes excluded.");
        var saved=System.Text.Json.JsonSerializer.Deserialize<Preferences>(
            "{\"Orange\":true,\"Scroll\":false,\"Fade\":true,\"Hz\":120,\"Shake\":true}");
        Require(saved is {Orange:true,Scroll:false,Fade:true,Hz:120,Shake:true,Busy:true,Reading:false,Reactive:true},
            "2.3 appearance migration failed.");
        using var r=new Renderer();
        using var s=new Surface(1);
        const double dt=1d/120;
        bool Tick(double idle,bool busy=false,int edge=0,bool menu=false,int x=500,int y=300,double elapsed=dt){
            r.IdleSeconds=idle;r.Loading=busy;
            return r.Render(s.Pixels,elapsed,x,y,1,false,false,menu,edge);
        }
        int Phase()=>r.FrameKey>=Atlas.Book?(r.FrameKey-Atlas.Book)%312:-1;
        foreach(bool orange in new[]{false,true}){
            r.SetOrange(orange);
            r.Reset();r.ReadingMode=true;
            var seat=new HashSet<int>();var busy=new HashSet<int>();var settle=new HashSet<int>();
            double gap=dt;
            for(double time=0;time<26;time+=gap){
                bool active=Tick(time,elapsed:gap);
                int f=Phase();
                if(f>=0&&f<24)settle.Add(f);
                if(f>=24&&f<184)seat.Add(f);
                if(time>5)Require(r.State==12&&r.Opacity==255,"Reading mode fell asleep or faded.");
                gap=active?dt:r.NextWakeSeconds;
                Require(gap>0&&gap<=.401,"Unexpected reading deadline.");
            }
            Require(seat.Count==160&&settle.Count>=20,$"Sitting loop {seat.Count}/160, settle {settle.Count}/24.");
            gap=dt;
            for(double t=0;t<4;t+=gap){
                bool active=Tick(26+t,true,elapsed:gap);
                int f=Phase();
                if(f>=216)busy.Add(f);
                gap=active?dt:r.NextWakeSeconds;
                Require(gap>0&&gap<.06,"Loading timer invalid.");
            }
            Require(busy.Count==96,$"Only {busy.Count} loading poses.");
            Tick(30);Require(r.State==12,"Busy did not return to reading.");
            Tick(0,edge:3);Require(r.State==3,"Reading stole a click.");
            r.Reset();r.ReadingMode=false;
            for(int i=0;i<=120;i++)Tick(i*dt,true);
            Require(r.State==13&&Phase()>=216,"Wait from standing failed.");
            for(int i=0;i<120;i++)Tick(i*dt,false);
            Require(r.State==0&&Phase()<0,"Busy did not return to standing.");
            Tick(23);Require(r.Opacity==0,"Normal mode fade regression.");
            for(int i=0;i<=120;i++)Tick(i*dt,true);
            Require(r.State==13&&r.Opacity>0,"Wait after fade failed.");
            Tick(0,true,3);Require(r.State==3,"Busy stole a click.");
            r.Reset();r.ReadingMode=true;
            for(int i=0;i<180;i++)Tick(6+i*dt,true,menu:true);
            Require(r.Zoom<.59&&Phase()<0,"Menu should take precedence.");
            r.Reset();Tick(0);
            for(int i=1;i<=120;i++)Tick(0,y:300-i*3);
            for(int i=0;i<=150;i++)Tick(i*dt,true,y:-60);
            Require(Phase()>=216,"Busy after travel failed.");
            int facing=(r.FrameKey-Atlas.Book)/312;
            Require(facing<=6||facing>=26,"Busy face turned away from the viewer.");
            foreach(bool scroll in new[]{false,true}){
                r.Reset();r.AutoRest=true;r.ReadingMode=false;r.AfterScroll=scroll;
                int extension=scroll?8:0;
                var bridge=new HashSet<int>();
                gap=dt;
                for(double time=0;time<22+extension;time+=gap){
                    bool awake=Tick(time,elapsed:gap);
                    if(time>4.9&&time<12.75+extension)Require(r.State==12,"Automatic reading cut short");
                    if(r.State==14)bridge.Add(r.FrameKey);
                    if(time>14.6+extension&&time<19.3+extension)Require(r.State==7,"Automatic nap failed");
                    if(time>20.31+extension)Require(!awake&&r.Opacity==0&&r.NextWakeSeconds==0,"Automatic fade failed");
                    gap=awake?dt:r.NextWakeSeconds;
                    if(gap<=0)gap=.5;
                }
                Require(bridge.Count>=22,"Too few doze transition poses: "+bridge.Count);
                Tick(0,edge:3);Require(r.State==3&&r.Opacity==255,"Automatic wake and click failed");
                r.Reset();Tick(12.93+extension);Tick(0,edge:3);
                Require(r.State==3,"Dozing stole input.");
                Console.WriteLine($"  Automatic rest, scroll {scroll}, bridge {bridge.Count} poses, nap, fade and interruptions passed.");
                r.AutoRest=r.AfterScroll=false;
            }
            Console.WriteLine($"{(orange?"Orange":"Black")} 26 s seated, {seat.Count}/160 sit, {busy.Count}/96 busy. Seat, stand, fade, wake, menu, click and turn passed.");
        }
        Console.WriteLine($"Reading and loading passed {checks} checks.");
        return 0;
    }
}
