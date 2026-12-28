using static System.Math;

// Extra actions use only the same cached rig poses as walking. Their motion clock
// runs while visible, the long idle timeline is driven by elapsed wall time.
internal sealed partial class Renderer
{
    internal double IdleSeconds;
    internal bool FadeAfterNap=true;
    internal byte Opacity {get;private set;}=255;
    internal double NextWakeSeconds {get;private set;}
    internal int NextWakeMs=>NextWakeSeconds<=0?0:Max(1,(int)Ceiling(1000*NextWakeSeconds));
    internal bool LegacyIdle; // Hidden comparison test only
    internal Coat Skin {get;private set;}
    internal bool Orange=>Coats.Tabby(Bank.Source.Id);
    int Heading32=>((heading+1)>>1)&31;
    int ExtraKey(int index)=>Atlas.Extra+Heading32*128+index;
    double rollTuck,rollPhase,rollTime,lay;
    int direction,verticalSense;
    // The displayed roll has 32 headings. 0 points down-screen toward the
    // viewer, 16 points away. The two exact profiles keep their old mapping.
    internal static int VerticalSense(int h)=>h is <8 or >24 ? -1 : 1;
    // Keep the last stride for a short follow-through when motion ends.
    double strength,runBlend,lastStride,runStride;
    int strideKind;
    bool releasing;
    internal void SetOrange(bool orange)=>SetCoat(orange?Coat.OrangeTabby:Coat.Black);
    internal void SetCoat(Coat coat,Pattern? draft=null)
    {
        if(Skin==coat&&coat!=Coat.Custom)return;
        // Open the replacement before disturbing the active coat. The three
        // lazy files also have palettes, even when two coats use the same rig.
        var replacement=new Atlas(coat,draft);
        replacement.Face.Enabled=Bank.Face.Enabled;
        DropCarryBank();doze?.Dispose();doze=null;
        reachFile?.Dispose();reachFile=null;
        Bank.Dispose();Bank=replacement;
        MotionReadAhead.Switching(Bank);
        Skin=coat;previousPixels=0;
    }

    void ResetGestures()
    {
        direction=strideKind=0;
        rollTuck=rollPhase=rollTime=lay=0;
        strength=runBlend=lastStride=runStride=0;
        releasing=false;
        Opacity=255;
        NextWakeSeconds=0;
        ClearActions();
        ResetSeat();
        Bank.Face.Reset();Variant=0;
    }

    // A wheel burst winds the kitten up only once. It finishes on the seam
    // and unwinds, irrespective of how many wheel packets the device sends.
    bool Roll(double dt,int wheel,bool horizontal,out int key)
    {
        key=0;
        if(wheel!=0){
            // Pick the interpretation once per tumble. A turn while scrolling
            // must not reverse the roll, but reversing the wheel still can.
            if(rollTuck==0)verticalSense=VerticalSense(Heading32);
            direction=Sign(wheel)*(horizontal?1:verticalSense);
            rollTime=.16;
        }
        if(rollTime<=0&&rollTuck<=0)return false;
        rollTime=Max(0,rollTime-dt);
        if(rollTime>0&&rollTuck<1)rollTuck=Min(1,rollTuck+dt/.09);
        else if(rollTuck>=1&&(rollTime>0||rollPhase>0)){
            double phase=rollPhase+direction*dt/.49;
            if(rollTime==0&&(phase>=1||phase<=0))rollPhase=0;
            else rollPhase=phase-Floor(phase);
        }
        else rollTuck=Max(0,rollTuck-dt/.105);
        if(rollTuck==0)return false;
        key=ExtraKey(rollTuck>=1?102+Index(rollPhase,26):96+Min(5,(int)(rollTuck*6)));
        return true;
    }

    // Index the real timeline instead of adding a rounded millisecond interval.
    // One deliberately late tick skips ahead without shifting the rest of the loop.
    int TimedPose(double seconds,double hz,int count)
    {
        double elapsed=seconds*hz;
        double frame=Floor(elapsed+1e-7);
        NextWakeSeconds=Max(.0001,(frame+1-elapsed)/hz);
        return (int)(frame%count);
    }

    int Rest(bool menu,double dt)
    {
        // The seated loop winds down at its seam. Recent scrolling buys two
        // extra loops for reading. Input, menus and a system wait take priority.
        double extra=AutoRest&&AfterScroll?8:0;
        double toBed=IdleSeconds-12.78-extra;
        bool bedtime=AutoRest&&!menu&&!Loading&&toBed>=0;
        if(!bedtime&&!menu&&SeatFrame(dt,out int seated))return seated;
        // Animate a single idle cycle before sitting down. The slow paths use
        // sparse wakeups. No animation timer runs once the fade is complete.
        double t=Max(0,IdleSeconds-.4);
        if(!menu&&FadeAfterNap&&t>=19.9+extra){
            Opacity=0;lay=0;NextWakeSeconds=0;
            return FrameKey<0?heading:FrameKey;
        }
        if(IdleSeconds<.4){
            if(IdleSeconds>=.07&&!LegacyIdle&&!Bank.Fine.StoredBreathing(Heading32))DrawWorker.PrimeIdle(Heading32,Bank.Source);
            NextWakeSeconds=.4-IdleSeconds;return heading;
        }
        int first=Atlas.Idle+Heading32*312;
        if(t<4||menu){
            if(LegacyIdle)return ExtraKey(TimedPose(t,8,32));
            int baseIdle=first+TimedPose(t,60,240);
            Detail(FineBank.Tail+Heading32*576+Index(t/4,576));return baseIdle;
        }
        if(bedtime){
            if(toBed<.43){
                lay=0;State=14;
                Detail(DreamKey(60+PhaseSample(toBed/.43,63)));
                return DozeStart+Heading32*24+PhaseSample(toBed/.43,23);
            }
            t=4+19*2.1/47+toBed-.43;
        }
        if(t<6.1){
            lay=(t-4)/2.1;
            Detail(DreamKey(124+PhaseSample(lay,303)));
            return ExtraKey(32+PhaseSample(lay,47));
        }
        lay=1;
        State=7;
        int key=first+240+TimedPose(t-6.1,20,72);
        double fade=IdleSeconds-19.4-extra;
        if(FadeAfterNap&&fade>=0){
            if(!Bank.Fine.StoresLand&&fade>=.58&&fade<.87){
                // At 20 Hz the last visible logical sleep index precedes the fade boundary.
                int logical=(int)Floor((t-6.1+.9-fade-1d/Max(1,MotionHz))*20+1e-7);
                NextPose.Fade(Heading32*312+240+((logical%72+72)%72),Bank.Source);
            }
            Opacity=(byte)Round(255*(1-Ease(0,.9,fade)));
            TimedPose(fade,40,36);
        }
        Detail(DreamKey(428+Index((t-6.1)/3.6,520)));
        return key;
    }

}
