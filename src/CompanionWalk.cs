using static System.Math;

// Stored values. Append new routes without renumbering saved preferences.
internal enum RoamArea
{
    NearCorner,TopLeft,TopRight,BottomLeft,BottomRight,Left,Right,Top,Taskbar,Bottom,Random
}

// The virtual point only goes to Render and Present. Real input still feeds
// every menu, monitor, typing, gesture and button test in the overlay.
internal sealed class CompanionWalk
{
    Point start,stop,perch,current;
    double launch,duration,recallAt,bendX,bendY;
    Trick play;
    bool played,returning;
    nint display;
    internal bool Active {get;private set;}
    internal double Scale {get;private set;}
    internal RoamArea Route {get;private set;}
    internal void Stop()=>Active=false;

    // A monitor can change without a DPI change. Never recall across a gap
    // between displays, even on a pair of identical monitors.
    internal bool Interrupted(nint monitor,double scale,bool available,bool blocked)
        =>!available||blocked||monitor!=display||scale!=Scale;

    // Work excludes the taskbar and any other reserved desktop bands.
    // Use the largest inset to follow a docked taskbar. On auto-hide displays
    // Windows may report no reserved band, so use the bottom edge.
    static RoamArea TaskbarSide(Rectangle work,Rectangle bounds){
        int top=work.Top-bounds.Top,left=work.Left-bounds.Left;
        int right=bounds.Right-work.Right,bottom=bounds.Bottom-work.Bottom;
        int widest=Max(Max(top,bottom),Max(left,right));
        return widest==bottom?RoamArea.Bottom:widest==top?RoamArea.Top:
            widest==left?RoamArea.Left:RoamArea.Right;
    }
    internal bool Start(Point origin,Rectangle work,double scale,double zoom,Temperament traits,bool asleep,double now,
        RoamArea area=RoamArea.NearCorner,nint monitor=0,Rectangle bounds=default){
        Stop();
        if(!work.Contains(origin)||scale<=0||zoom<=0)return false;
        double size=scale*zoom;
        int padX=(int)Ceiling(145*size),padY=(int)Ceiling(102*size);
        if(work.Width<=2*padX||work.Height<=2*padY)return false;
        int x0=work.Left+padX,y0=work.Top+padY,x1=work.Right-padX-1,y1=work.Bottom-padY-1;
        bool left=origin.X-work.Left<work.Width/2;
        if(area==RoamArea.Random){
            // Choose once for the entire trip. Avoid a repeat on the next outing.
            int last=(int)Route;
            int pick=Random.Shared.Next(1,(int)RoamArea.Random-(last==0?0:1));
            area=(RoamArea)(last!=0&&pick>=last?pick+1:pick);
        }
        Route=area;
        bool byTaskbar=area==RoamArea.Taskbar;
        if(byTaskbar)area=bounds.IsEmpty?RoamArea.Bottom:TaskbarSide(work,bounds);
        bool vertical=area is RoamArea.Left or RoamArea.Right;
        bool top=area is RoamArea.Top or RoamArea.TopLeft or RoamArea.TopRight;
        int stride=(int)(scale*(100+240*traits.Curiosity));
        int depth=vertical?x1-x0:y1-y0;
        double bend=Min(16*scale,depth*.25);
        bendX=vertical?(area==RoamArea.Left?bend:-bend):0;
        bendY=vertical?0:top?bend:-bend;

        if(vertical||area is RoamArea.Top or RoamArea.Bottom){
            // Travel along the selected edge, then settle near its midpoint.
            // Leave room for the pointer to reveal an auto-hidden taskbar.
            int inset=byTaskbar?Min(depth/3,(int)Ceiling(40*scale)):0;
            int lo=vertical?y0:x0,hi=vertical?y1:x1;
            int end=lo+(hi-lo)/2;
            bool first=vertical?origin.Y-work.Top<work.Height/2:left;
            int from=first?Max(lo,end-stride):Min(hi,end+stride);
            int edge=vertical?(area==RoamArea.Left?x0+inset:x1-inset):(top?y0+inset:y1-inset);
            stop=vertical?new(edge,from):new(from,edge);
            perch=vertical?new(edge,end):new(end,edge);
        }else{
            // Keep the original near-corner walk for saved settings. An explicit
            // corner instead finishes there, approaching along the same edge.
            bool classic=area==RoamArea.NearCorner;
            if(!classic)left=area is RoamArea.TopLeft or RoamArea.BottomLeft;
            stop=new(left?x0:x1,top?y0:y1);
            perch=new(left?Min(x1,x0+stride):Max(x0,x1-stride),stop.Y);
            if(!classic)(stop,perch)=(perch,stop);
        }
        start=current=origin;Active=true;Scale=scale;display=monitor;played=returning=false;
        double dx=stop.X-(double)origin.X,dy=stop.Y-(double)origin.Y;
        launch=now+(asleep?2.85:.32);
        duration=Clamp(Sqrt(dx*dx+dy*dy)/scale/(240+290*traits.Energy),.85,6);
        play=traits.Energy>.7?Trick.Spin:Trick.Purr;
        return true;
    }
    static Point Arc(Point a,Point b,double phase,double bowX=0,double bowY=0){
        double u=Clamp(phase,0,1);
        u=u*u*(3-2*u);
        double wave=bowX==0&&bowY==0?0:Sin(u*PI);
        return new((int)Round(a.X+(b.X-a.X)*u+bowX*wave),(int)Round(a.Y+(b.Y-a.Y)*u+bowY*wave));
    }
    internal Point Sample(double now,Point mouse,out double rest,out Trick trick,out bool travel){
        rest=0;trick=Trick.None;travel=true;
        if(!returning&&mouse!=start){returning=true;recallAt=now;start=current;}
        if(returning){
            double u=(now-recallAt)/.24;
            if(u>=1){Stop();travel=false;return mouse;}
            return Arc(start,mouse,u);
        }
        double t=now-launch;
        if(t<duration)return current=Arc(start,stop,t/duration);
        t-=duration;
        if(!played&&t>=.48){played=true;if(t<.78)trick=play;}
        t-=play==Trick.Spin?4.35:3.35;
        if(t<0)return current=stop;
        if(t<1.8)return current=Arc(stop,perch,t/1.8,bendX,bendY);
        // Hand the clock back to normal sit/nap/fade scheduling. A faded cat
        // costs no extra frames, even when the companion preference stays on.
        travel=false;rest=t-1.8;
        return current=perch;
    }
}
