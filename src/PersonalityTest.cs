internal static class PersonalityTest
{
    static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    internal static int Run(){
        Require(PersonalityOptions.Unpack(0)==new PersonalityOptions()&&new PersonalityOptions().Pack==0,"Classic default");
        Require(PersonalityOptions.Unpack(-1)==new PersonalityOptions(),"Corrupt preference");
        for(int i=0;i<PersonalityOptions.Names.Length;i++)
            for(int n=0;n<=100;n++){
                var choice=new PersonalityOptions(i,n%2==0,n,100-n,n);
                Require(PersonalityOptions.Unpack(choice.Pack)==choice,"Slider settings");
            }
        Require(PersonalityOptions.Unpack(8)==new PersonalityOptions(Companion:true),"Legacy companion settings");
        Require(PersonalityOptions.Unpack(11<<25)==new PersonalityOptions()&&
            PersonalityOptions.Unpack(1<<30)==new PersonalityOptions(),"Invalid route or reserved bit");
        foreach(var area in Enum.GetValues<RoamArea>())
            foreach(bool pause in new[]{true,false}){
                var value=new PersonalityOptions(6,true,100,77,23,area,pause);
                Require(value.Pack+1>0&&PersonalityOptions.Unpack(value.Pack)==value,"Walk preferences");
            }
        var fast=new PersonalityOptions(1).Traits;var slow=new PersonalityOptions(2).Traits;
        var motion=new PersonalityMotion();
        motion.Step(fast,0,false,true);
        double tail=motion.TailTime(2);
        for(int i=1;i<=1800;i++)motion.Step(fast,i/60d,true,true);
        Require(motion.Stamina<.5,"Fatigue");
        motion.Step(slow,30.02,false,true);
        Require(motion.Traits.Energy>slow.Energy&&motion.Traits.Energy<fast.Energy,"Smooth transition");
        motion.Step(slow,83,true,true);
        Require(motion.Stamina>.95&&motion.Greeting(83,false)==0&&motion.Greeting(83.1,true)==1&&motion.Greeting(83.2,true)==0,"One greeting after rest");
        motion.Step(slow,83.3,false,true);
        Require(motion.TailTime(2)<tail&&motion.Glance(1.5)!=0,"Idle variation");
        motion.Step(slow,144,true,false);
        Require(motion.Greeting(144,true)==0,"No greeting during interruption");
        var clock=new SurpriseClock{Enabled=false};clock.Greet(1);
        Require(clock.Tick(1,true,false)==0,"Disabled greeting");
        CheckWalks(fast);
        Overlay.CheckWalkInterruptions();
        Console.WriteLine("Personality, 11 walk choices at six scales, recall, interruptions and settings passed.");
        return 0;
    }

    static void CheckWalks(Temperament fast){
        var walk=new CompanionWalk();
        var routes=Enum.GetValues<RoamArea>();
        foreach(double scale in new[]{.75,1,1.25,1.5,2,4})
        foreach(var route in routes){
            Rectangle area=new(-1920,-140,1920,1040);
            Point start=new(-1100,380);
            Require(walk.Start(start,area,scale,1.15,fast,false,0,route,1),"Walk refused");
            int x=(int)Math.Ceiling(145*(scale*1.15)),y=(int)Math.Ceiling(102*(scale*1.15));
            var safe=Rectangle.Inflate(area,-x,-y);
            int spins=0,moving=0;double rest=0;
            Point end=start;
            for(int i=0;i<1800;i++){
                end=walk.Sample(i/60d,start,out rest,out var trick,out var travel);
                Require(safe.Contains(end),"Off safe area");
                if(trick==Trick.Spin)spins++;
                if(travel&&end!=start)moving++;
            }
            Require(spins==1&&moving>100&&rest>15,"Walk, play and settle");
            int right=safe.Right-1,bottom=safe.Bottom-1;
            int midX=safe.Left+(safe.Width-1)/2,midY=safe.Top+(safe.Height-1)/2;
            Require(route switch{
                RoamArea.NearCorner=>end.Y==bottom&&end.X>safe.Left,
                RoamArea.TopLeft=>end==safe.Location,
                RoamArea.TopRight=>end==new Point(right,safe.Top),
                RoamArea.BottomLeft=>end==new Point(safe.Left,bottom),
                RoamArea.BottomRight=>end==new Point(right,bottom),
                RoamArea.Left=>end==new Point(safe.Left,midY),
                RoamArea.Right=>end==new Point(right,midY),
                RoamArea.Top=>end==new Point(midX,safe.Top),
                RoamArea.Taskbar=>end.X==midX&&end.Y<bottom,
                RoamArea.Bottom=>end==new Point(midX,bottom),
                RoamArea.Random=>walk.Route!=RoamArea.Random,
                _=>false
            },"Wrong destination");
            Point recall=new(-720,320);
            walk.Sample(30,recall,out _,out _,out _);
            Require(walk.Sample(30.25,recall,out _,out _,out _)==recall&&!walk.Active,"Recall");
        }
        Rectangle work=new(-950,-990,900,800);
        Point p=new(-540,-650);
        foreach(var route in routes){
            foreach(var tiny in new[]{Rectangle.Empty,new Rectangle(-550,-660,12,12),new Rectangle(-900,-660,850,25)})
                Require(!walk.Start(p,tiny,1,1,fast,false,0,route)&&!walk.Active,"Work area too small");
            Require(!walk.Start(new(-951,-650),work,1,1,fast,false,0,route),"Started over reserved area");
            // Just one pixel of safe space at 100%. No arc may leave it.
            Rectangle tight=new(-685,-752,291,205);
            Require(walk.Start(p,tight,1,1,fast,false,0,route),"Single safe point");
            for(int i=0;i<600;i++)
                Require(walk.Sample(i/60d,p,out _,out _,out _)==p,"Walk left tiny work area");
        }
        Rectangle monitor=new(-1000,-990,950,800);
        Require(walk.Start(p,work,1,1,fast,true,0,RoamArea.Taskbar,1,monitor),"Docked taskbar");
        Require(walk.Sample(2.5,p,out _,out _,out _)==p&&
            walk.Sample(25,p,out _,out _,out _).X==work.Left+145+40,"Wake delay and left taskbar clearance");
        for(int i=0;i<64;i++){
            var last=walk.Route;
            Require(walk.Start(p,work,1,1,fast,false,0,RoamArea.Random)&&walk.Route!=last&&
                walk.Route!=RoamArea.Random&&walk.Route!=RoamArea.NearCorner,"Random route repeated");
        }
    }
}

// Exercise the same cancellation paths as the overlay, with an unregistered,
// never-presented window and synthetic coordinates. No input or focus changes.
internal sealed partial class Overlay
{
    internal static void CheckWalkInterruptions(){
        using var app=new Overlay();
        using var target=new Surface(1);
        app.Behavior=new(Companion:true);
        Point p=new(460,370);
        void Begin(){
            app.monitor=1;app.last=p;app.activity=1;app.Cat.IdleSeconds=8;
            if(!app.walk.Start(p,new(0,0,1200,800),1,1,app.Behavior.Traits,false,0,RoamArea.Top,1))
                throw new Exception("Walk fixture could not start");
        }
        void Check(string cause){
            if(app.CompanionActive)throw new Exception("Walk continued during "+cause);
        }
        void Frame(string cause){
            app.RenderBehavior(8*System.Diagnostics.Stopwatch.Frequency,1d/60,p,target,0,0,false,out _,out var center);
            if(center!=p)throw new Exception("Lost pointer on "+cause);
            Check(cause);
        }
        Begin();app.previousMenu=true;Frame("menu");app.previousMenu=false;
        Begin();app.monitor=2;Frame("same-DPI display change");
        Begin();app.quiet=true;Frame("reduced motion");app.quiet=false;
        Begin();app.Precision=true;Frame("precision");app.Precision=false;
        Begin();app.typing=true;app.HideCat();Check("typing");app.typing=false;
        Begin();app.CancelWalk();Check("work area or foreground change");
        Begin();app.Pause(true);Check("pause");
    }
}
