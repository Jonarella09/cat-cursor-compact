using System.Diagnostics;
using static System.Math;
using static Native;

// A private stage in the editor process. The virtual point is passed to a
// second renderer only. It never goes to the desktop mouse or to RAWINPUT.
internal sealed class StudioPlayground : NativeWindow,IDisposable
{
    const int TickMessage=0x8000+120;
    readonly Form editor;
    Renderer? cat;
    Surface? layer;
    CompositionHost? host;
    PrecisionBell? bell;
    System.Windows.Forms.Timer? backup;
    Pattern? pending;
    Rectangle bounds;
    long previous,due,lastEdit,frames;
    double t;
    bool shown,disposed;
    SurpriseArt? accent;
    internal StudioPlayground(Form owner){editor=owner;}
    internal void ShowPreview(bool enabled,Pattern p){
        if(!enabled){Stop();return;}
        if(disposed)return;
        if(cat!=null){Change(p);return;}
        try{
            bounds=Screen.FromControl(editor).WorkingArea;
            double scale=editor.DeviceDpi/96d;
            layer=new Surface(scale);
            cat=new Renderer{UseReach=true,AutoRest=false,FadeAfterNap=false,MotionHz=90};
            cat.SetCoat(Coat.Custom,p);
            CreateHandle(new CreateParams{Caption="Coat Studio preview",Style=unchecked((int)0x80000000),
                ExStyle=0x080800A8,Width=1,Height=1});
            try{host=new CompositionHost(true,true);}catch(Exception){host=null;}
            nint h=Handle;
            bell=PrecisionBell.TryStart(()=>PostMessageW(h,TickMessage,0,0));
            previous=due=Stopwatch.GetTimestamp();t=0;Draw();
        }catch(Exception){Stop();throw;}
    }
    internal void Change(Pattern p){if(cat!=null)pending=p;}
    static double Curve(double t)=>t*t*t*(10+t*(6*t-15));
    // Position, duration, arc lift and the interlude at each stop. Keeping
    // the walk clock continuous lets the paws land before each new trick.
    readonly record struct Beat(double End,double X,double Y,double Arc=0,int Act=0);
    static readonly Beat[] route=[
        new(1.95,.98,.25,19),new(2.48,.98,.25),new(3.32,.98,.25,0,1),
        new(5.54,.19,.58,23),new(6.11,.19,.58),new(8.92,.19,.58,0,10),
        new(10.42,.5,.12,11),new(11,.5,.12),new(11.87,.5,.12,0,2),
        new(12.86,.95,.48,15),new(13.41,.95,.48),new(14.45,.95,.48,0,6),
        new(16.38,.07,.2,24),new(16.98,.07,.2),new(20.84,.07,.2,0,11),
        new(22.39,.56,.67,14),new(22.97,.56,.67),new(23.93,.56,.67,0,3),
        new(25.72,.88,.36,12),new(26.24,.88,.36),
        new(34.32,.88,.36,0,7),new(37.34,.88,.36,0,9),
        new(39.48,.08,.28,17),new(40.12,.08,.28)
    ];
    static void Step(Renderer r,Surface s,Rectangle work,double time,double dt){
        double period=route[^1].End,clock=time%period;
        int i=0;while(i<route.Length-1&&clock>=route[i].End)i++;
        var a=route[(i+route.Length-1)%route.Length];var b=route[i];
        double begin=i==0?0:a.End,local=clock-begin,u=Curve(local/(b.End-begin));
        double scale=s.Scale, w=Min(365,Max(40,work.Width/scale-280));
        var center=new Point(work.Right-(int)Round(scale*(126+w*(1-a.X-(b.X-a.X)*u))),
            work.Bottom-(int)Round(scale*(60+78*(a.Y+(b.Y-a.Y)*u)+b.Arc*Sin(PI*u))));
        bool onset=local<dt;
        int tap=0,wheel=0;
        if(onset)switch(b.Act){
            case 1:tap=3;break;case 2:tap=12;break;case 3:tap=16;break;
            case 6:wheel=120;break;case 9:r.RequestTrick(Trick.Wake);break;
            case 10:r.RequestTrick(Trick.Purr);break;case 11:r.RequestTrick(Trick.Spin);break;
        }
        r.IdleSeconds=b.Act==7?local:0;
        r.Render(s.Pixels,dt,center.X,center.Y,scale,false,false,false,tap,wheel);
        Center=center;
    }
    // The stage lives on the editor's UI thread and there is one per process.
    static Point Center;
    void Draw(){
        if(cat==null||layer==null)return;
        long now=Stopwatch.GetTimestamp();
        double dt=Clamp((now-previous)/(double)Stopwatch.Frequency,.0001,.05);previous=now;t+=dt;
        if(pending!=null&&now-lastEdit>Stopwatch.Frequency/12){
            if(cat.Bank.Supports(pending))cat.Bank.Fur!.Set(pending);else cat.SetCoat(Coat.Custom,pending);
            cat.RefreshPaint();layer.InvalidatePresenter();pending=null;lastEdit=now;
        }
        Step(cat,layer,bounds,t,dt);
        double position=t%route[^1].End;
        int kind=position is >=3.5 and <5.15?1:position is >=14.6 and <16.25?2:0;
        if(kind!=0)(accent??=new()).Begin(layer,cat,kind,position-(kind==1?3.5:14.6));
        try{layer.Present(Handle,Center,cat,host);}
        catch(Exception)when(host!=null){host.Dispose();host=null;shown=false;layer.Present(Handle,Center,cat);}
        finally{if(kind!=0)accent!.End(layer,cat);}
        if(!shown){
            if(host!=null)host.Show();else SetWindowPos(Handle,-1,0,0,0,0,0x53);
            shown=true;
        }
        frames++;
        int fps=cat.State==7?48:90;
        long delta=Stopwatch.Frequency/fps;due=Max(due+delta,now+delta/3);
        if(bell?.Arm(due)!=true&&backup==null){
            backup=new(){Interval=16};backup.Tick+=(_,_)=>Tick();backup.Start();
        }
    }
    void Tick(){try{Draw();}catch(Exception){Stop();if(editor is CoatStudio studio&&!studio.IsDisposed)studio.PreviewOff();}}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x8000+117){m.Result=(nint)frames;return;}
        if(m.Msg==TickMessage){Tick();return;}
        if(m.Msg==0x84){m.Result=-1;return;}
        if(m.Msg==0x7e&&cat!=null)bounds=Screen.FromControl(editor).WorkingArea;
        base.WndProc(ref m);
    }
    void Stop(){
        bell?.Dispose();bell=null;backup?.Dispose();backup=null;
        host?.Dispose();host=null;shown=false;
        if(Handle!=0)DestroyHandle();
        cat?.Dispose();cat=null;layer?.Dispose();layer=null;pending=null;
    }
    public void Dispose(){disposed=true;Stop();}
    internal static int Check(){
        using var r=new Renderer{UseReach=true,FadeAfterNap=false};
        using var s=new Surface(1);
        r.SetCoat(Coat.Calico);
        var states=new HashSet<int>();var area=Screen.PrimaryScreen!.WorkingArea;
        int changes=0;Point last=default;
        for(int i=1;i<=4200;i++){
            if(i==843){r.Bank.Fur!.Set(Pattern.Default(Coat.Tuxedo));r.RefreshPaint();}
            Step(r,s,area,i/90d,1d/90);states.Add(r.State);
            if(!area.Contains(Center))throw new Exception("Preview off screen");
            if(last!=Center)changes++;last=Center;
        }
        Console.WriteLine("Preview states "+string.Join(", ",states.Order())+" / "+changes+" moves");
        foreach(int key in new[]{1,2,3,4,6,7,8,9,10,11})if(!states.Contains(key))throw new Exception("Missing state "+key);
        return 0;
    }
}
internal sealed partial class Renderer
{
    internal void RefreshPaint(){previousPixels=0;VisualKey=-1;}
}

