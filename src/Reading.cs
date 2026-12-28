using System.Runtime.InteropServices;
using static System.Math;

// Compare the shared system cursor handles from the same CURSORINFO sample
// already needed for the pointer position. Never install or replace a busy pointer.
internal sealed class BusyGate
{
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern nint LoadCursorW(nint instance,nint name);
    nint wait,starting;
    double changed;
    bool raw;
    internal bool Active {get;private set;}
    internal void Refresh(){
        wait=LoadCursorW(0,32514);starting=LoadCursorW(0,32650);
    }
    internal bool Matches(nint cursor)=>cursor!=0&&(cursor==wait||cursor==starting);
    internal double Update(bool busy,double now){
        if(busy!=raw){raw=busy;changed=now;}
        if(Active==raw)return 0;
        double remaining=changed+(raw?.175:.12)-now;
        if(remaining>0)return remaining;
        Active=raw;return 0;
    }
    internal void Clear(){Active=raw=false;changed=0;}
    internal bool IsAvailable=>wait!=0&&starting!=0;
}

// Keep reading intent even when the user disables the visual roll.
internal struct ScrollIntent {
    long last;
    bool pending;
    internal bool Observe(bool zoom,bool animate){
        if(zoom)return false;
        pending=true;
        return animate;
    }
    internal bool Update(long now,bool wheel,bool buttons,bool moved,bool current){
        bool scrolled=pending||wheel;
        pending=false;
        if(buttons)last=0;
        if(scrolled)last=now;
        if(!scrolled&&!buttons&&!moved)return current;
        return last!=0&&now-last<System.Diagnostics.Stopwatch.Frequency*2;
    }
}

internal sealed partial class Renderer
{
    internal bool ReadingMode,Loading,AutoRest,AfterScroll;
    const int DozeStart=Atlas.Total+64*28;
    PoseFile? doze;
    void ExpandDoze(int key,Span<uint> dst){
        doze??=new PoseFile(Orange?"OrangeDoze":"Doze",32*24,3,Bank.Source);
        doze.Expand(key-DozeStart,dst,out dx,out dy);
        Bank.Bounds=doze.Bounds;
    }
    double seat,seatPhase;
    bool staySeated;
    void ResetSeat(){seat=seatPhase=0;staySeated=false;}

    // Book phases 0..23 sit down, 24..183 read, 184..215 anticipate a
    // wait and 216..311 show the loading loop from the original rig.
    bool SeatFrame(double dt,out int key)
    {
        key=0;
        bool loading=Loading&&IdleSeconds>=.08;
        if(IdleSeconds<.06||!ReadingMode&&!AutoRest)staySeated=false;
        bool read=TypingNow||(AutoRest||ReadingMode)&&(IdleSeconds>=4.4||staySeated);
        if(read&&!TypingNow)staySeated=true;
        if(!loading&&!read&&seat<=0)return false;

        lay=0;releasing=false;
        int first=Atlas.Book+Heading32*312;
        if(seat==1&&loading&&seatPhase>0)seat=2;
        if(seat==2&&!loading&&read&&seatPhase>0)seat=1;
        double target=loading?2:read?1:0;
        if(seat!=target){
            bool upper=seat>1||seat==1&&loading;
            double duration=loading?.18:read?.38:upper?.13:.18;
            double edge=seat<target?(upper?2:1):(upper?1:0);
            // Each segment starts and ends at the neighboring bank's seam.
            seat=seat<target?Min(edge,seat+dt/duration):Max(edge,seat-dt/duration);
            seatPhase=0;
            State=upper?13:12;
            key=first+(upper?184+(int)Round((seat-1)*31):(int)Round(seat*23));
            if(!upper)Detail(DreamKey(PhaseSample(seat,59)));
            else NextWakeSeconds=1.0/60;
            return true;
        }
        // The two loops share a tail cycle. Match its normalized phase when
        // entering or leaving a wait while already seated.
        int length=loading?96:160;
        double period=loading?3.2:4;
        if(AutoRest&&!loading&&!TypingNow)seatPhase=Max(0,IdleSeconds-4.78)/period;
        else seatPhase+=dt/period;
        seatPhase-=Floor(seatPhase);
        State=loading?13:12;
        key=first+(loading?216:24)+TimedPose(seatPhase*period,length/period,length);
        if(!loading)Detail(FineBank.Sit+Heading32*576+Index(seatPhase,576));
        return true;
    }
}
