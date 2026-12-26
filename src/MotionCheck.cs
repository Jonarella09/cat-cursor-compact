using static System.Math;

// Offline paths, scale 1. A private surface receives the same poses the app
// normally submits to Windows. No window, mouse registration or input injection.
internal static class MotionCheck
{
    static int Heading(int key)=>key switch {
        >=0 and <64 => key,
        >=64 and <1856 => (key-64)/28,
        >=1856 and <3136 => (key-1856)/20,
        >=Atlas.Brake and <Atlas.Shift => 2*((key-Atlas.Brake)/96),
        >=Atlas.Shift and <Atlas.Idle => 2*((key-Atlas.Shift)/40),
        _ => -1
    };
    static int Distance(int a,int b)=>Abs(((a-b+96)&63)-32);
    public static int Run(){
        Console.WriteLine("Synthetic motion at 100% scale. Times represent animation time. Offset measurements remove each baked pose's anchor correction.");
        using var r=new Renderer();
        using var layer=new Surface(1);
        var image=new uint[Renderer.Size*Renderer.Size];
        foreach(bool orange in new[]{false,true}){
            r.SetOrange(orange);
            using var anchors=new Atlas(orange);
            foreach(int hz in new[]{120,144}){
                string title=$"{(orange?"Tabby":"Black")} {hz} Hz";
                double dt=1d/hz;
                void Require(bool ok,string reason){
                    if(!ok)throw new InvalidOperationException($"{title} {reason}, pose {r.FrameKey}, state {r.State}");
                }
                bool Tick(int x=500,int y=400,bool held=false,int edges=0){
                    r.IdleSeconds=0;
                    return r.Render(layer.Pixels,dt,x,y,1,held,false,false,edges);
                }
                void Start(){r.Reset();Tick();}
                int RootY(){
                    anchors.Expand(r.FrameKey,image,out _,out int dy);
                    return r.OffsetY-dy;
                }
                Start();
                int initial=r.FrameKey,first=-1;
                var steps=new HashSet<int>();
                for(int i=0;i<hz/2;i++){
                    Tick(501);
                    if(r.FrameKey!=initial){
                        if(first<0)first=i;
                        steps.Add(r.FrameKey);
                    }
                }
                Require(first>=0&&steps.Count>0,"1 px nudge never moved a paw");
                Require(r.State==0&&r.FrameKey==initial,"Nudge did not settle");
                int jitter=0;
                foreach(int radius in new[]{3,5}){
                    Start();
                    for(int i=0;i<hz*2;i++){
                        double a=Tau*i*4/hz;
                        Tick(500+(int)Round(radius*Cos(a)),400+(int)Round(radius*Sin(a)));
                        int h=Heading(r.FrameKey);
                        if(h>=0&&Distance(initial,h)>1)jitter++;
                    }
                }
                Require(jitter==0,"Precision circles turned the body");
                Console.WriteLine($"{title} | 1 px nudge first pose at {1000*first*dt:F1} ms, {steps.Count} non-rest poses. 3/5 px circles produced {jitter} unintended heading changes.");

                Start();
                for(int i=1;i<=hz;i++)Tick(500+(int)Round(i*360*dt));
                for(int i=0;i<hz;i++)Tick(860);
                int facing=Heading(r.FrameKey),y0=RootY(),peak=0,enter=-1,turned=-1;
                Require(facing>=0&&Distance(facing,16)<=2,"Rightward setup failed");
                for(int i=1;i<=(int)Ceiling((80d/60+.3)*hz);i++){
                    int travel=Min(80,(int)Round(i*dt*60));
                    Tick(860-travel);
                    int side=Abs(RootY()-y0),h=Heading(r.FrameKey);
                    peak=Max(peak,side);
                    if(side>1&&enter<0)enter=travel;
                    if(h>=0&&Distance(h,facing)>8&&turned<0)turned=travel;
                }
                Console.WriteLine($"  Approach at 60 px/s | first >1 px sideways at {enter} px, peak {peak} px, first >45 degree turn at {turned} px (-1 means absent). Site replay reported {(hz==120?11:10)}, 18.8 and 24 px respectively.");

                Start();
                int walk=-1,run=-1,brake=-1,rest=-1;
                for(int i=1;i<=hz;i++){
                    Tick(500+(int)Round(400*Pow(i*dt,2)));
                    if(walk<0&&r.State==1)walk=i;
                    if(run<0&&r.State==2)run=i;
                }
                Require(run>0,"Acceleration did not reach a run");
                var braking=new HashSet<int>();
                for(int i=1;i<=hz;i++){
                    bool active=Tick(900);
                    if(r.FrameKey>=Atlas.Brake&&r.FrameKey<Atlas.Shift){
                        if(brake<0)brake=i;
                        braking.Add(r.FrameKey);
                    }
                    if(rest<0&&!active&&r.State==0)rest=i;
                }
                Require(rest>=0&&r.State==0,"Run failed to settle");
                Console.WriteLine($"  Acceleration | walk {walk*dt*1000:F1} ms, run {run*dt*1000:F1} ms. Stop | first brake {brake*dt*1000:F1} ms, {braking.Count} poses, settled {rest*dt*1000:F1} ms.");

                foreach(int speed in new[]{30,180,950}){
                    Start();Tick(500,400,true,1);
                    var phases=new HashSet<int>();
                    int previous=-1,changes=0;
                    for(int i=1;i<=hz*2;i++){
                        int x=500+(int)Round(speed*i*dt);
                        Tick(x,400,true);
                        if(i<=hz/2)continue;
                        Require(r.State==5,"Lost drag while held");
                        int k=r.FrameKey-Atlas.Total;
                        if(k>=0&&k<64*28&&k%28<20){
                            if(previous>=0&&previous!=k%28)changes++;
                            previous=k%28;phases.Add(previous);
                        }
                    }
                    Require(phases.Count>1,"Moving grip stayed frozen");
                    int end=500+2*speed;
                    Tick(end,400,false,2);
                    Require(r.State!=5,"Release left grip active");
                    Tick(end,400,true,1);
                    Require(r.State==3,"Click did not interrupt release");
                    Tick(end,400,false,2);
                    Console.WriteLine($"  Drag {speed} px/s | {phases.Count} rear-leg phases, {changes} phase changes in 1.5 s, immediate release and click response passed.");
                }
            }
        }
        return 0;
    }
}
