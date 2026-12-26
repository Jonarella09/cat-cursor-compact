using static System.Math;

// The front paws retain the two-paw grasp. The rear pair advances with
// signed travel even while the body is still turning. No input is modified.
internal sealed partial class Renderer
{
    PoseFile? carry;
    double carryPhase,carryRate,carryReach,carryRest,carryLoad,carryV;
    bool CarryActive=>grip&&(carryRest<.14||Abs(carryRate)>.045||Abs(carryV)>1);
    internal void DropCarryBank(){carry?.Dispose();carry=null;}

    void ResetCarry(){
        carryPhase=carryRate=carryReach=carryLoad=carryV=dragTime=gripWeight=0;
        carryRest=1;
    }
    void AdvanceCarry(double dt,int x,int y,double scale,bool cancel,double elapsed){
        if(!grip&&cancel){if(gripWeight!=0)ResetCarry();return;}
        if(!grip&&gripWeight==0)return;
        if(grip&&dragTime==0){
            carryPhase=.3;carryRest=carryRate=carryLoad=carryV=0;
        }
        carryReach=Clamp(carryReach+dt*(grip?10:-9),0,1);
        gripWeight=carryReach*carryReach*(3-2*carryReach);
        if(!grip){if(gripWeight==0)ResetCarry();return;}
        dragTime+=dt;
        double mx=(x-prevX)/scale,mz=(y-prevY)/(scale*Depth);
        double forward=mx*headSin+mz*headCos,side=(mx*headCos-mz*headSin)*.45;
        double dist=Sqrt(forward*forward+side*side);
        carryRest=dist<.001?carryRest+Max(dt,Min(elapsed,.25)):0;
        double sign=Abs(forward)>.35*dist?Sign(forward):carryRate<0?-1:1;
        double speed=dist/dt;
        double rate=sign*Min(3.55,speed/(40+17*Ease(85,240,speed)));
        carryRate+=(rate-carryRate)*Blend(dt,.026);
        carryPhase+=carryRate*dt;
        carryPhase-=Floor(carryPhase);
        // A light damped load on the reaching body. Limit to a couple of DIPs;
        // use short integration steps at all supported refresh rates.
        double force=2.1*Ease(.35,3.5,Abs(carryRate));
        int steps=Max(1,(int)Ceiling(dt*120));
        double h=dt/steps;
        for(int i=0;i<steps;i++){
            carryV+=((force-carryLoad)*675-32*carryV)*h;
            carryLoad+=carryV*h;
        }
        carryLoad=Clamp(carryLoad,-.4,2.4);
    }
    int CarryFrame(){
        int start=Atlas.Total+heading*28;
        if(gripWeight<.945)return start+20+Clamp((int)Round(gripWeight*9)-1,0,7);
        if(grip&&carryRest>.12&&Abs(carryRate)<.05)
            return Map(heading,101,16,TimedPose(carryRest-.12,16/2.8,16));
        return start+Index(carryPhase,20);
    }
    void ExpandCarry(int key,Span<uint> dst){
        carry??=new PoseFile(Orange?"OrangeCarry":"Carry",64*28,4,Bank.Source);
        carry.Expand(key-Atlas.Total,dst,out dx,out dy);
        Bank.Bounds=carry.Bounds;
    }
}
