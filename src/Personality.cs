using System.Diagnostics;
using static System.Math;

internal readonly record struct PersonalityOptions(int Style=0,bool Companion=false,int Energy=50,int Curiosity=50,int Affection=50,
    RoamArea Area=RoamArea.NearCorner,bool PauseInFullscreen=true)
{
    internal static readonly string[] Names=["Classic","Playful","Sleepy","Curious","Elegant","Chaotic","Custom"];
    public PersonalityOptions():this(0,false,50,50,50){}
    // XOR the sliders with their neutral setting so a missing preference is Classic.
    internal int Pack=>Style|(Companion?8:0)|((Energy^50)<<4)|((Curiosity^50)<<11)|((Affection^50)<<18)
        |((int)Area<<25)|(PauseInFullscreen?0:1<<29);
    internal static PersonalityOptions Unpack(int bits){
        int style=bits&7,e=((bits>>4)&127)^50,c=((bits>>11)&127)^50,a=((bits>>18)&127)^50;
        int area=(bits>>25)&15;
        if(style>=Names.Length||e>100||c>100||a>100||area>(int)RoamArea.Random||(uint)bits>=1u<<30)return new();
        return new(style,(bits&8)!=0,e,c,a,(RoamArea)area,(bits&(1<<29))==0);
    }
    internal Temperament Traits=>Style switch{
        1=>new(.85,.60,.95),
        2=>new(.08,.13,.70),
        3=>new(.56,.99,.38),
        4=>new(.38,.36,.60),
        5=>new(.99,.94,.17),
        6=>new(Energy*.01,Curiosity*.01,Affection*.01),
        _=>new(.50,.50,.50)
    };
}

internal readonly record struct Temperament(double Energy,double Curiosity,double Affection)
{
    internal Temperament Toward(Temperament b,double u)=>new(
        Energy+(b.Energy-Energy)*u,Curiosity+(b.Curiosity-Curiosity)*u,Affection+(b.Affection-Affection)*u);
}

// Use real elapsed seconds for recovery, including long sleeps with no frames.
// Freeze the tail tempo at each stop so the playhead never jumps as energy changes.
internal sealed class PersonalityMotion
{
    double previous,activeAt,greetUntil,tempo=1;
    bool started,stopped;
    int side=1;
    internal Temperament Traits {get;private set;}
    internal double Stamina {get;private set;}=1;
    internal void Reset(){started=stopped=false;Stamina=tempo=1;greetUntil=0;}
    internal void Step(Temperament target,double now,bool moved,bool allowed){
        if(!started){started=true;Traits=target;previous=activeAt=now;}
        double dt=Max(0,now-previous);previous=now;
        Traits=Traits.Toward(target,1-Exp(-dt/.32));
        bool running=moved&&dt<.22;
        Stamina=running?Stamina*Exp(-dt/32):1-(1-Stamina)*Exp(-dt/15);
        if(!allowed||moved){
            if(allowed&&now-activeAt>=45)greetUntil=now+1.5;
            if(!allowed)greetUntil=0;
            activeAt=now;stopped=false;
        }else if(!stopped){
            stopped=true;side=-side;
            tempo=.63+.99*Traits.Energy*(.60+.40*Stamina);
        }
    }
    internal int Greeting(double now,bool free){
        if(!free||now>=greetUntil)return 0;
        greetUntil=0;
        return Traits.Affection>=.5?1:2;
    }
    internal double TailTime(double idle){
        if(idle<=.4)return idle;
        // Keep the sit, stretch, reading and fade clips at their authored speeds.
        double length=4/tempo;
        return idle<.4+length?.4+(idle-.4)*tempo:idle+4-length;
    }
    internal double Glance(double age){
        // Complete the gesture before the sitting transition, even at full energy.
        double span=Min(2.8,4/tempo-.18);
        if(age>=span+.5)return 0;
        double u=Clamp((age-.5)/span,0,1);
        double pulse=Sin(PI*u);
        return side*Traits.Curiosity*(.4+.42*Stamina)*pulse*pulse*
            Sin(Tau*u*(1+.85*Traits.Energy));
    }
}

internal sealed partial class Renderer
{
    // Keep the feet in the same pose bank. A small continuous lean and
    // sub-heading turn preserve the tail playhead and never steer the pointer.
    double glance,lean;
    internal void LookAround(double delta)=>glance=delta;
}

internal sealed partial class Overlay
{
    readonly PersonalityMotion personality=new();
    readonly CompanionWalk walk=new();
    PersonalityOptions behavior=new();
    internal PersonalityOptions Behavior {
        get=>behavior;
        set{
            var normalized=PersonalityOptions.Unpack(value.Pack);
            if(behavior==normalized)return;
            if(walk.Active||attemptedAt!=0||normalized.Style==0)ResetBehavior();
            behavior=normalized;RefreshAppearance();
        }
    }
    bool CompanionActive=>walk.Active;
    long attemptedAt;
    internal void CancelWalk(){
        if(!walk.Active&&attemptedAt==0)return;
        ResetBehavior();
        RefreshAppearance();
    }
    void ResetBehavior(){
        attemptedAt=0;
        personality.Reset();
        Cat.LookAround(0);
        if(walk.Active){walk.Stop();Cat.Reset();}
    }
    // A denied outing should cost just one check per idle period, even while
    // the cat animates. The existing app rules still take priority over walks.
    void StartWalk(Point p,double scale,double seconds){
        attemptedAt=activity;
        if(behavior.PauseInFullscreen&&ForegroundWatch.ForegroundFullscreen())return;
        var screen=Screen.FromPoint(p);
        if(walk.Start(p,screen.WorkingArea,scale,Cat.Zoom,personality.Traits,Cat.State==7,seconds,
            behavior.Area,monitor,screen.Bounds)&&Cat.State==7)Cat.RequestTrick(Trick.Wake);
    }
    bool RenderBehavior(long now,double dt,Point p,Surface target,int flags,int wheel,bool free,out int eventKind,out Point center){
        center=p;
        double idle=Cat.IdleSeconds;
        bool available=!quiet&&!Precision;
        bool styled=available&&behavior.Style!=0;
        bool roaming=available&&behavior.Companion;
        bool blocked=Cat.TypingNow||previousMenu||left||right||flags!=0||wheel!=0||Cat.Loading;
        if(styled||roaming){
            double seconds=now/(double)Stopwatch.Frequency;
            personality.Step(behavior.Traits,seconds,p!=last,!blocked);
            if(roaming&&!walk.Active&&!blocked&&idle>=7&&attemptedAt!=activity&&!Cat.Playing&&Cat.Opacity==255)
                StartWalk(p,target.Scale,seconds);
            if(styled&&!walk.Active&&!blocked){
                int greet=personality.Greeting(seconds,free);
                if(greet!=0)Surprises.Greet(greet);
                Cat.IdleSeconds=personality.TailTime(idle);
            }
            Cat.LookAround(styled&&!walk.Active&&free&&Cat.State==0&&idle is >.5 and <3.3?
                personality.Glance(idle):0);
        }else if(behavior.Style!=0)ResetBehavior();
        bool travel=false;
        if(walk.Active){
            if(walk.Interrupted(monitor,target.Scale,roaming,blocked)||(idle==0&&p==last)||(Cat.Opacity==0&&p!=last)){
                walk.Stop();Cat.Reset();activity=now;
            }else{
                center=walk.Sample(now/(double)Stopwatch.Frequency,p,out double rest,out Trick trick,out travel);
                if(trick!=Trick.None)Cat.RequestTrick(trick);
                Cat.IdleSeconds=rest;
                if(!walk.Active)activity=now;
            }
            if(!walk.Active)attemptedAt=0;
            free=false;
        }
        eventKind=Surprises.Tick(now,free&&!quiet,Cat.State==0&&idle is >.35 and <2.0,
            styled?personality.Traits:null);
        if(eventKind==3)Cat.RequestTrick(Trick.Purr);
        bool animate=Cat.Render(target.Pixels,dt,center.X,center.Y,target.Scale,left,right,previousMenu,flags,wheel,mouse.Horizontal);
        return animate||travel;
    }
}
