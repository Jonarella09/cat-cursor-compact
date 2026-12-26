using static System.Math;

internal enum Trick { None, Wake, Purr, Spin }

internal sealed partial class Renderer
{
    Trick playing,requested;
    double playTime;
    int startX,startY,actionHeading;
    internal bool Playing=>playing!=Trick.None;
    internal void RequestTrick(Trick value)=>requested=value;
    void ClearActions(){playing=requested=Trick.None;playTime=0;}

    void AdvanceAction(int x,int y,double scale,double dt,bool interrupt,bool nudge)
    {
        if(interrupt||rollTuck>0){ClearActions();return;}
        Trick start=requested;
        requested=Trick.None;
        if(!Playing&&nudge&&lay>=1){
            if(speed<180&&gait!=2)start=Trick.Wake;
        }
        if(start!=Trick.None){
            playing=start;playTime=0;
            startX=x;startY=y;
            actionHeading=start==Trick.Wake?Heading32:((heading+2)>>2)&15;
            lay=strength=0;releasing=false;
        }
        else if(Playing){
            double xDrift=(x-startX)/scale,yDrift=(y-startY)/scale;
            double limit=playing==Trick.Wake?26:36;
            playTime+=dt;
            double duration=playing switch{Trick.Wake=>2.8,Trick.Purr=>2.6,_=>3.6};
            if(xDrift*xDrift+yDrift*yDrift>limit*limit || playTime>=duration){
                // Let the original short rise take over on a fast wake.
                if(playing==Trick.Wake&&playTime<.46)lay=Max(0,1-playTime/.46);
                ClearActions();
            }
        }
    }

    int ActionFrame()
    {
        State=playing switch{Trick.Wake=>9,Trick.Purr=>10,_=>11};
        return playing switch{
            Trick.Wake=>Atlas.Action+actionHeading*128+32+TimedPose(playTime,96/2.8,96),
            Trick.Purr=>Atlas.Purr+actionHeading*80+TimedPose(playTime,80/2.6,80),
            _=>Atlas.Spin+actionHeading*112+TimedPose(playTime,112/3.6,112)
        };
    }
}

// Opt-in only. Recognize back-and-forth strokes along one dominant axis.
// Reject tiny corrections, long sweeps, circles and dissimilar stroke lengths.
// Wait for the last stroke to stop before responding so normal travel wins.
internal sealed class StrokeReader
{
    readonly record struct Stroke(double Size,double Time);
    readonly Stroke[] history=new Stroke[4];
    int count,sign,axis;
    double along,across,tip,start,last,quietUntil;
    bool ready;
    internal void Reset(){ready=false;axis=sign=count=0;}
    void Seed(Point p,double t){
        Reset();ready=true;along=tip=p.X;across=p.Y;start=last=t;
    }
    void Store(){
        double len=Abs(tip-along),dt=last-start;
        if(len<18||dt<.016||dt>.47){count=0;return;}
        for(int i=3;i>0;--i)history[i]=history[i-1];
        history[0]=new(len,dt);count=Min(4,count+1);
    }
    bool Match(int n,double scale,bool fast){
        if(count<n)return false;
        double sum=0,duration=0,shortest=double.MaxValue,longest=0;
        for(int i=0;i<n;++i){
            double d=history[i].Size/scale,t=history[i].Time;
            if(d<18||fast&&d/t<420||!fast&&(d>200||t<.06))return false;
            sum+=d;duration+=t;shortest=Min(shortest,d);longest=Max(longest,d);
        }
        if(shortest<longest*(fast?.25:.3))return false;
        double speed=sum/duration;
        return fast?duration<=1&&sum/n>=55&&speed>=1100
            :duration>=.45&&duration/n<=.36&&speed>=40&&speed<1100;
    }
    internal Trick Sample(Point p,double t,double scale)
    {
        if(t<quietUntil)return Trick.None;
        if(!ready||t-last>.55){Seed(p,t);return Trick.None;}
        if(axis==0){
            double x=p.X-along,y=p.Y-across;
            if(Max(Abs(x),Abs(y))<9*scale){start=last=t;return Trick.None;}
            axis=Abs(x)>=Abs(y)?1:2;
            if(axis==2)(along,across)=(across,along);
            tip=along;
            sign=Sign(axis==1?x:y);
        }
        double v=axis==1?p.X:p.Y,other=axis==1?p.Y:p.X;
        if(Abs(other-across)>Max(12*scale,.26*Abs(v-along))){Seed(p,t);return Trick.None;}
        double advance=(v-tip)*sign;
        if(advance>0){tip=v;last=t;}
        else if(advance< -5*scale){
            Store();along=tip;start=last;tip=v;last=t;sign=-sign;
        }else if(t-last>.095){
            Store();
            Trick result=Match(4,scale,true)?Trick.Spin:Match(3,scale,false)?Trick.Purr:Trick.None;
            Seed(p,t);
            if(result!=Trick.None)quietUntil=t+4;
            return result;
        }
        return Trick.None;
    }
}
