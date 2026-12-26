using static System.Math;
internal sealed partial class Renderer
{
    double footX,footY,pathLength,stillFor,lowFor,travelPhase;
    int samples;
    double pace,interval;
    bool cruising;
    double StepHold=>cruising?Clamp(interval*1.18+.02,.15,.29):.15;
    bool smallStep,otherPaw;
    void ResetFootwork(){
        footX=footY=pathLength=stillFor=lowFor=travelPhase=0;
        samples=0;smallStep=otherPaw=cruising=false;interval=pace=0;
    }
    // Tiny pointer translations can move a paw without opening the steering radius.
    // Require a coherent chord, or an isolated nudge followed by a short pause.
    void TrackFeet(double dt,double dx,double dy){
        if(dx!=0||dy!=0){
            if(stillFor>=.30||stillFor>=.15&&!cruising&&pathLength>9){
                footX=footY=pathLength=0;samples=0;interval=0;
            }else if(pathLength>80&&footX*footX+footY*footY>256){
                // Keep direction and report timing across a long precision stroke.
                double k=12/pathLength;footX*=k;footY*=k;pathLength=12;samples=Max(1,(int)Round(k*samples));
            }
            if(samples>0)interval+=(Clamp(stillFor+dt,dt,.265)-interval)*(samples==1?1:.33);
            stillFor=0;
            samples++;
            pathLength+=Sqrt(dx*dx+dy*dy);footX+=dx;footY+=dy;
            double chord=footX*footX+footY*footY;
            smallStep=chord>36||samples>=2&&chord>.84*pathLength*pathLength;
        }else{
            stillFor+=dt;
            if(samples==1&&stillFor>=.020)smallStep=true;
        }
        if(stillFor>=(cruising?StepHold:pathLength>9?.135:.15)||grip||wasL||wasR||paw.Side!=0||Playing||rollTuck>0)
            smallStep=false;
    }

    void StepFeet(double dt,double x,double z,double sin,double cos,bool compact)
    {
        double forward=x*sin+z*cos,side=(x*cos-z*sin)*.45;
        speed+=(Min(2000,Sqrt(forward*forward+side*side)/dt)-speed)*Blend(dt,.045);
        double effort=speed*Sqrt(1-.4816*cos*cos);
        runTime=effort>185&&!compact&&Abs(angVel)<7&&Abs(Wrap(goal-angle))<.65?runTime+dt:0;
        lowFor=effort<9?lowFor+dt:0;
        int old=gait;
        cruising=smallStep&&samples>=3&&pathLength>=2.5&&pathLength/Max(1,samples)<=5;
        bool tiny=smallStep&&compact&&pathLength<=9&&!cruising;
        if(grip||wasL||wasR||stillFor>StepHold||compact&&!smallStep)gait=0;
        // Commit to a run until the lower release threshold is crossed. A
        // tight turn can temporarily lower forward speed without ending the run.
        else if(stillFor>.028&&gait==0&&strideKind==2&&strength>0)gait=0;
        else if(gait==2){
            if(stillFor>.065||stillFor>.028&&effort<130)gait=0;
            else if(effort<160&&Abs(angVel)<7&&Abs(Wrap(goal-angle))<.65)gait=1;
        }
        else if(Abs(angVel)<8.5&&runTime>0&&runTime>=.04+.03*(1-Ease(190,290,effort)))gait=2;
        else if(smallStep||effort>20)gait=1;
        else if(lowFor>.05)gait=0;
        if(gait==0){travelPhase=pace=0;return;}
        if(gait!=old){
            if(old==0&&strength>0&&strideKind==gait)phase=lastStride;
            else if(gait==2)phase=(old==0?13:WalkToRun[Index(phase,28)])/20.0;
            else if(old==0){
                phase=otherPaw?.875:.375;
                otherPaw=!otherPaw;
            }else phase=RunToWalk[Index(phase,20)]/28.0;
        }
        double stride=gait==2?100:40;
        // Site uses a speed-dependent stride and holds fast runs at a minimum cadence.
        double maxStretch=1.32+.48*cos*cos*cos*cos;
        double stretch=Clamp(speed/(stride*(gait==2?2.9:2.4)),1,maxStretch);
        double along=forward/(stride*stretch);
        double limit=dt*(gait==2?4.6:3.5);
        // During very fast runs spend more time in suspension than in stance.
        // At 72 samples per cycle these two ranges are the clips where all
        // paws are clear of the ground. Keep every 20-phase pose at 120+ Hz.
        if(gait==2&&FastSteering&&Abs(along)>limit&&strength>=1&&strideKind==2&&runBlend==1){
            const double contact=4.692;
            int n=(int)(phase*72);
            bool suspended=n is >=26 and <30 or >=57 and <71;
            double k=Ease(1,2,Abs(along)/(contact*dt));
            double cadence=suspended?contact+(2.7-contact)*k:contact*(1+.45*k);
            limit=Min(.04999,cadence*dt);
        }
        if(gait==2&&stillFor<=.025&&Abs(along)<1.6*dt)
            along=along<-.3*dt?along:1.6*dt;
        // Integrate the gait between sparse 1-pixel reports. A lone nudge
        // still gets the short, planted-paw response. Never extrapolate input.
        if(gait==1&&cruising&&Abs(angVel)<3){
            double sustain=Clamp(interval*1.1,.065,StepHold-.015);
            double floor=(.65+.21*Ease(4,24,speed))*(1-Ease(sustain,StepHold,stillFor));
            double cadence=along/dt;
            double intent=footX*sin+footY*cos/Depth;
            int sign=Abs(intent)>.16*pathLength?Sign(intent):Abs(pace)>.13?Sign(pace):cadence<-.08?-1:1;
            if(Abs(cadence)<floor||Sign(cadence)!=sign&&Abs(cadence)<1.45*floor)cadence=sign*floor;
            pace+=(cadence-pace)*Blend(dt,.036);
            along=pace*dt;
        }else pace=along/dt;
        travelPhase=Clamp(along,-limit,limit);
        // Only eight transition phases are available. Keep the two paws in the
        // same neighborhood for small isolated steps while the root catches up.
        phase+=tiny?travelPhase*.35:travelPhase;
        phase-=Floor(phase);
    }

    // Shift columns are independent pose pairs, not a circular gait. Match
    // the incoming silhouette once, then follow that column to its other end.
    // Tables minimize aligned alpha change and phase travel across 16 headings.
    static ReadOnlySpan<byte> WalkShift=>[7,7,7,3,3,3,4,5,5,6,6,6,0,0,0,0,1,1,1,2,2,2,7,7,7,7,7,7];
    static ReadOnlySpan<byte> RunShift=>[0,0,1,1,2,2,3,3,3,4,4,4,5,5,5,6,6,7,7,7];
    static ReadOnlySpan<byte> WalkBrake=>[0,0,1,1,1,1,2,2,2,3,3,3,3,4,4,4,5,5,5,5,6,6,6,7,7,7,7,0];
    static ReadOnlySpan<byte> RunBrake=>[0,0,1,1,2,2,2,3,3,4,4,4,5,5,6,6,7,7,7,7];
    int FullStride()=>strideKind==2?Map(heading,29,20,Index(lastStride,20)):Map(heading,1,28,Index(lastStride,28));
    double MatchBrake()=>.125*(strideKind==2?RunBrake[Index(lastStride,20)]:WalkBrake[Index(lastStride,28)]);
    int Stride(double dt)
    {
        if(gait!=0&&strength==0){
            runBlend=gait-1;strideKind=gait;lastStride=phase;
            lastStride=MatchBrake();
        }
        if(strength>=1){
            bool mid=runBlend>0&&runBlend<1;
            if(mid||gait!=0&&strideKind!=gait){
                if(!mid)runStride=.125*(strideKind==2?RunShift[Index(lastStride,20)]:WalkShift[Index(lastStride,28)]);
                bool run=gait==2||gait==0&&runBlend>=.5;
                runBlend=Clamp(runBlend+(run?1:-1)*dt/(gait==0?.050:.095),0,1);
                if(runBlend>0&&runBlend<1)
                    return Atlas.Shift+Heading32*40+Index(runStride,8)*5+Clamp((int)(runBlend*5),0,4);
                strideKind=run?2:1;
                phase=lastStride=run?runStride:RunToWalk[Index(runStride,20)]/28.0;
                return FullStride();
            }
            if(gait!=0){
                lastStride=phase;
                return FullStride();
            }
            lastStride=MatchBrake();
        }
        if(gait!=0){
            bool tiny=stepWindow<=0&&smallStep&&pathLength<=9&&!cruising;
            double target=tiny?.47+.46*Ease(1,8,pathLength):1;
            strength=Max(strength,Min(target,strength+dt/(tiny?.087:.100)));
            if(strength>=1){
                phase=lastStride;
                return FullStride();
            }
        }else strength=Max(0,strength-dt/.170);
        if(strength==0)return heading;
        int k=Clamp((int)((1-strength)*6),0,5);
        fine=FineBank.Land+Heading32*384+((strideKind-1)*8+Index(lastStride,8))*24+Clamp((int)Round(25*strength)-1,0,23);
        return Atlas.Brake+Heading32*96+(strideKind-1)*48+Index(lastStride,8)*6+k;
    }
}


