using static System.Math;

internal sealed partial class Renderer
{
    double backTravel,backOff,lift;
    int slipSide;
    bool weightMoving;
    struct Sense {
        double filtered,held,rate;
        internal double Update(double input,double dt){
            double step=dt*.25,alpha=Blend(step,.030);
            for(int i=0;i<4;i++){
                filtered+=(input-filtered)*alpha;
                rate+=((filtered-held)*300-17*rate)*step;
                held+=rate*step;
            }
            return held-filtered;
        }
    }
    Sense horizontal,depthSense;
    void ResetWeight(){
        backTravel=backOff=lift=0;slipSide=0;weightMoving=false;horizontal=depthSense=default;
    }
    // Backing the pointer into the cat at reading speed should make room for
    // the target. Hold a single side for the maneuver. Quick reversals still turn.
    double Avoid(double dt,bool open){
        backOff=0;
        if(!open){backTravel=0;slipSide=0;return 0;}
        var (sn,cs)=SinCos(angle);
        double forward=vx*sn+vz*cs,side=vx*cs-vz*sn;
        double v=Sqrt(vx*vx+.296*vz*vz);
        if(forward>=-4||v>=133){
            backTravel=Max(0,backTravel-(40+Max(0,forward))*dt);
            if(backTravel==0)slipSide=0;
            return 0;
        }
        backTravel=Min(60,backTravel-forward*dt*Sqrt(sn*sn+.296*cs*cs));
        if(slipSide==0)slipSide=Abs(side)>.3*v?-Sign(side):sn>0?1:-1;
        double amount=Ease(0,6,backTravel)*(1-Ease(95,132,v));
        backOff=.85*amount*Ease(4,25,-forward);
        return Min(430,-5.5*amount*forward)*dt*slipSide;
    }
    // The rig already contains gait-specific spine stretch and foot contacts.
    // Apply a small inertial offset only on acceleration, braking and turning.
    void Inertia(double dt,bool free,double dx,double dz,double sn,double cs,ref double x,ref double y){
        if(!free||quiet>.45){
            ResetWeight();
            return;
        }
        double a=horizontal.Update(Clamp(dx/(DrawScale*dt),-1350,1350),dt);
        double b=depthSense.Update(Clamp(dz/(DrawScale*dt),-2000,2000),dt);
        double f=2.45*Tanh((a*sn+b*cs)/260),s=1.6*Tanh((a*cs-b*sn)/260);
        double h=2.85*Ease(9,15,Abs(angVel));
        lift+=(h-lift)*Blend(dt,h>lift?.03:.058);
        double amount=1-Ease(.28,.45,quiet);
        x+=(sn*f+cs*s)*amount;
        y+=((cs*f-sn*s)*Depth-lift+.17*Abs(f))*amount;
        weightMoving=quiet<.4&&(Abs(f)+Abs(s)+lift>.14);
    }
}


