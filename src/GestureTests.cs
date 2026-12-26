using System.Diagnostics;
using static System.Math;

// Synthetic input and a private DIB only. Never attach to the physical mouse,
// change the cursor or display the overlay in this test.
internal static class GestureTests
{
    internal static int Run()
    {
        using var r=new Renderer();
        using var layer=new Surface(1);
        const int hz=120;
        const double dt=1d/hz;
        var mouse=new MouseState();
        long now=Stopwatch.Frequency;
        string coat="";
        void Check(bool pass,string message){
            if(!pass)throw new InvalidOperationException($"{coat} | {message} | key {r.FrameKey}, state {r.State}, zoom {r.Zoom:F3}, idle {r.IdleSeconds:F3}s");
        }
        bool Tick(int x=500,int y=400,bool menu=false,int raw=0,bool down=false,bool moving=false,
            int wheel=0,double idle=0,double elapsed=dt,bool horizontal=false){
            now+=(long)Round(elapsed*Stopwatch.Frequency);
            if(raw!=0||moving)mouse.Raw(raw,now);
            int flags=mouse.Sample(now,false,down,(raw&4)!=0,moving);
            mouse.Wheel(wheel,horizontal);
            r.IdleSeconds=idle;
            return r.Render(layer.Pixels,Min(.05,elapsed),x,y,layer.Scale,mouse.Left,mouse.Right,menu,flags,mouse.TakeWheel(),mouse.Horizontal);
        }
        void Start(){r.Reset();mouse.Reset();Tick();}
        int ExtraPhase()=>r.FrameKey>=Atlas.Extra&&r.FrameKey<Atlas.Brake?(r.FrameKey-Atlas.Extra)%128:-1;
        int StrideHeading()=>r.FrameKey switch{
            >=64 and <1856=>(r.FrameKey-64)/28,
            >=1856 and <3136=>(r.FrameKey-1856)/20,
            _=>-1
        };
        int Impacts(bool twice){
            Start();
            int count=0;
            bool previous=false;
            for(int i=0;i<hz;i++){
                // Poll first sees the press. Raw down follows as the target gains focus.
                // Raw up arrives while polling still reports a held button.
                if(i==7&&twice){mouse.Raw(1,now);mouse.Raw(2,now);}
                Tick(raw:i switch{1=>1,3=>2,_=>0},down:i<=3&&i!=1);
                bool impact=r.State==3&&(r.FrameKey-3136)%26==10;
                if(impact&&!previous)count++;
                previous=impact;
            }
            return count;
        }
        int Roll(int amount,int dx,int dy,bool horizontal=false){
            Start();
            for(int i=1;i<=hz;i++)Tick(500+dx*i,400+dy*i);
            int x=500+dx*hz,y=400+dy*hz;
            for(int i=0;i<hz;i++)Tick(x,y);
            var poses=new HashSet<int>();
            int last=-1,direction=0;
            for(int i=0;i<2*hz;i++){
                Tick(x,y,wheel:i==0?amount:0,idle:i*dt,horizontal:horizontal);
                int p=ExtraPhase();
                if(p<102)continue;
                int facing=(r.FrameKey-Atlas.Extra)/128;
                Check(facing==(dy>0?0:dy<0?16:dx>0?8:24),$"Unexpected heading {facing} after motion {dx},{dy}");
                poses.Add(p);
                if(last!=-1)direction+=(p-last+39)%26-13;
                last=p;
            }
            Check(poses.Count>=12&&ExtraPhase()<96,$"Wheel {amount} should roll and settle");
            return Sign(direction);
        }
        void TurnWhileRolling(){
            Start();
            for(int i=1;i<=hz;i++)Tick(500,400+4*i);
            int previous=-1;bool away=false,reversed=false;
            for(int i=0;i<180;i++){
                int y=880-5*Max(0,i-25);
                Tick(500,y,wheel:i%5==0?(i<120?120:-120):0);
                int f=ExtraPhase();
                if(f<102)continue;
                int h=(r.FrameKey-Atlas.Extra)/128;
                if(h==16)away=true;
                if(previous>=0){
                    int delta=(f-previous+39)%26-13;
                    if(i<120)Check(delta<=0,"Turning reversed an ongoing roll");
                    else if(delta>0)reversed=true;
                }
                previous=f;
            }
            Check(away&&reversed,"Must turn away and respond to a wheel reversal");
        }
        Trick StrokeTest(int length,int ticks,int count){
            var reader=new StrokeReader();
            double t=0;
            int x=100;
            reader.Sample(new(x,200),t,1);
            for(int i=0;i<count;i++){
                int from=x;
                for(int j=1;j<=ticks;j++){
                    x=from+(i%2==0?1:-1)*length*j/ticks;
                    reader.Sample(new(x,200),t+=dt,1);
                }
            }
            return reader.Sample(new(x,200),t+.11,1);
        }
        void CheckActions(){
            Start();Tick(raw:16);
            Check(r.State==8&&r.FrameKey>=Atlas.Action,"Missing two-paw response");
            Tick(raw:32);
            int contacts=0;bool previous=false;
            for(int i=0;i<100;i++){
                Tick(idle:i*dt);
                bool impact=r.State==8&&(r.FrameKey-Atlas.Action)%128==12;
                if(impact&&!previous)contacts++;
                previous=impact;
            }
            Check(contacts==1&&r.State==0,"Middle-click should hit once then release");
            Start();Tick(idle:9);Tick(x:501);
            Check(r.State==9,"A tiny nudge should trigger a stretch");
            for(int i=0;i<350;i++)Tick(x:501,idle:i*dt);
            Check(!r.Playing,"Stretch did not end");
            Start();Tick(idle:9);Tick(x:501);Tick(x:600);
            Check(!r.Playing,"Wake-up must release on a fast move");
            foreach(var (kind,state,n) in new[]{(Trick.Purr,10,80),(Trick.Spin,11,112)}){
                Start();r.RequestTrick(kind);
                var frames=new HashSet<int>();
                for(int i=0;i<480;i++){
                    Tick();
                    if(r.State==state)frames.Add(r.FrameKey);
                }
                Check(!r.Playing&&frames.Count==n,$"Expected {n} {kind} frames, observed {frames.Count}");
                r.RequestTrick(kind);Tick();Tick(raw:1,down:true);
                Check(!r.Playing&&r.State==3,"A click should interrupt a trick immediately");
            }
            Check(StrokeTest(80,24,3)==Trick.Purr,"Gentle strokes missed");
            Check(StrokeTest(110,9,4)==Trick.Spin,"Hard shake missed");
            Check(StrokeTest(5,10,6)==Trick.None&&StrokeTest(70,25,2)==Trick.None,"False trigger on small motion");
            Console.WriteLine("  Middle button, slow wake, interrupted wake, 80 heart and 112 tumble poses, click interruption, stroke patterns passed.");
        }
        int[] initial=new int[Renderer.Size*Renderer.Size];
        foreach(bool orange in new[]{false,true}){
            coat=orange?"Orange":"Black";
            r.SetOrange(orange);
            Start();
            int[] rendered=new int[initial.Length];
            System.Runtime.InteropServices.Marshal.Copy(layer.Pixels,rendered,0,rendered.Length);
            if(!orange)initial=rendered;
            else Check(!initial.AsSpan().SequenceEqual(rendered),"Coat change left the image untouched");
            Console.WriteLine($"{coat} | synthetic input at {hz} Hz");
            Check(Impacts(false)==1,"One focus click should hit once");
            Check(Impacts(true)==2,"Two fast clicks should hit twice");
            Start();
            Tick(raw:1,down:true);
            for(int i=1;i<=hz;i++){
                Tick(x:500+8*i,moving:true);
                Check(r.State==5,"Lost grip during move/size with unavailable button poll");
            }
            Tick(x:1460,raw:2,moving:true);
            Check(r.State!=5,"Raw release must exit grip");
            Console.WriteLine("  One focus click, two fast clicks and a held window drag passed.");

            Start();
            Tick(raw:4);
            Check(r.State==4,"Missing secondary paw");
            for(int i=0;i<hz;i++){
                Tick(raw:i==0?8:0,idle:i*dt);
                Check(r.Zoom==1,"A secondary click alone caused a shrink");
            }
            bool left=false,right=false;
            for(int i=0;i<3*hz;i++){
                Tick(x:500+(i<180?-2*i:2*i-720),menu:true);
                if(i>hz/2)Check(Abs(r.Zoom-.58)<.01,"Menu changed size");
                int h=StrideHeading();
                left|=i<180&&h>=40&&h<=56;
                right|=i>180&&h>=8&&h<=24;
            }
            Check(left&&right,"Expected left and right moving poses in a menu");
            for(int i=0;i<=220;i++)Tick(x:498,menu:true,idle:i*.1,elapsed:.1);
            Check(r.Opacity==255&&Abs(r.Zoom-.58)<.01,"An open menu should stay compact and visible");
            for(int i=0;i<hz;i++)Tick();
            Check(r.Zoom==1,"Menu did not release");
            Start();
            int heading=r.FrameKey;
            for(int i=0;i<2*hz;i++){
                double a=Tau*i/30;
                int radius=i<hz?3:5;
                Tick(x:500+(int)Round(radius*Cos(a)),y:400+(int)Round(radius*Sin(a)));
                Check(r.FrameKey==heading,"Heading changed in a tiny circle");
            }
            Console.WriteLine("  No false shrink, compact menu with reversal, 22s stationary hold, release and 3/5 px circles passed.");
            Start();
            for(int i=0;i<=hz;i++)Tick(x:500+6*i);
            var brake=new HashSet<int>();
            for(int i=0;i<hz;i++){
                Tick(x:1220,idle:i*dt);
                if(r.FrameKey>=Atlas.Brake&&r.FrameKey<Atlas.Brake+3072)brake.Add(r.FrameKey);
            }
            Check(brake.Count>=4,$"Expected gradual braking, observed {brake.Count} intermediate poses");
            Console.WriteLine($"  Running stop used {brake.Count} intermediate braking poses.");
            for(int h=0;h<32;h++)
                Check(Renderer.VerticalSense(h)==(Cos(h*Tau/32)>.001?-1:1),$"Wrong mapping for roll heading {h}");
            foreach(int sign in new[]{1,-1}){
                Check(Roll(sign*120,0,4)==-sign,"Facing down should invert the vertical roll");
                Check(Roll(sign*120,0,-4)==sign,"Facing up should preserve the vertical roll");
                Check(Roll(sign*120,4,0)==sign&&Roll(sign*120,-4,0)==sign,"Profiles should keep their original mapping");
                Check(Roll(sign*120,0,4,true)==sign,"Horizontal wheel should stay unchanged");
            }
            TurnWhileRolling();
            CheckActions();
            Console.WriteLine("  32 headings, both wheel signs, front/back, profiles, horizontal wheel, mid-roll turn and wheel reversal passed.");

            Start();
            var stand=new HashSet<int>();
            var lie=new HashSet<int>();
            var sleep=new HashSet<int>();
            bool faded=false,stopped=false;
            // Follow the renderer's actual requested wakeups, including the low-rate idle clock.
            double gap=dt;
            for(double t=0;t<=21.5;t+=gap){
                bool active=Tick(idle:t,elapsed:gap);
                int p=ExtraPhase();
                int smooth=r.FrameKey>=Atlas.Idle&&r.FrameKey<Atlas.Action?(r.FrameKey-Atlas.Idle)%312:-1;
                if(t>=.4&&t<4.4&&smooth is >=0 and <240)stand.Add(smooth);
                if(t>=4.4&&t<=6.5&&p is >=32 and <80)lie.Add(p);
                if(t>=7&&t<=19&&smooth is >=240 and <312)sleep.Add(smooth);
                faded|=r.Opacity is >0 and <255;
                if(!active&&r.NextWakeMs==0){
                    Check(r.Opacity==0&&t>=19,"Idle clock stopped too early");
                    stopped=true;break;
                }
                gap=active?dt:Clamp(r.NextWakeMs,1,1000)/1000d;
            }
            Check(stand.Count==240&&stand.Contains(75),$"Expected 240 idle poses, observed {stand.Count}");
            Check(lie.Count>=46&&sleep.Count==72,"Expected animated lie-down and sleep");
            Check(faded&&stopped&&!Tick(idle:22)&&r.Opacity==0&&r.NextWakeMs==0,"Expected fade then no animation wakeups");
            Tick(x:501);
            Check(r.Opacity>0,"One pixel did not wake the cat");
            Console.WriteLine($"  Idle blink ({stand.Count} poses), lie-down ({lie.Count}), sleep ({sleep.Count}), fade, clock stop and wake passed.");
        }
        return 0;
    }
}
