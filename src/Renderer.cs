using static System.Math;

internal sealed partial class Renderer : IDisposable
{
    public const int Size=180;
    const int InitialHeading=56;
    internal const int InitialIdleHeading=((InitialHeading+1)>>1)&31;
    const double Depth=.374606593415912, DrawScale=1.16, Reach=41.8*DrawScale;
    const double RestReach=Reach+10, Step=Tau/64;
    public int OffsetX {get;private set;}
    public int OffsetY {get;private set;}
    public int FrameKey {get;private set;}=-1;
    public int Variant {get;private set;}
    public double Zoom {get;private set;}=1;
    internal bool SampleMenuSize;
    internal CursorSizes Sizes {get;set;}=CursorSizes.Default;
    public int State {get;private set;}
    public int FrameChanges {get;private set;}
    public Atlas Bank {get;private set;}=new();

    double rootX,rootY,angle,angVel,goal,phase,speed,vx,vz,quiet,runTime;
    double pawPhase,dragTime,gripWeight,menuEase,lastScale;
    internal double FacingX=>headSin;
    double headSin,headCos,steerX,steerY,lookX,lookY,stepWindow,intentX,intentY;
    bool correcting;
    internal bool FastSteering=true;
    bool initialized,grip,wasL,wasR,wasMenu,settled,reversing;
    int heading,turn,prevX,prevY,gait,holdX,holdY,dx,dy;
    // One active tap and at most three pending taps. Preserve the order of each side.
    readonly record struct Tap(int Side,int X,int Y);
    Tap paw,next,second,third;
    nint previousPixels;

    static double Blend(double dt,double tau)=>1-Exp(-dt/tau);
    static double Wrap(double a)=>a>PI?a-Tau:a< -PI?a+Tau:a;
    static double Ease(double a,double b,double x)
    {
        double u=Clamp((x-a)/(b-a),0,1);
        return u*u*(3-2*u);
    }
    static int Map(int h,int first,int count,int k)=>first*64+h*count+k;
    static int Index(double phase,int count)=>(int)(phase*count+.5)%count;
    int resumeHeading=-1;
    // Retain only the last displayed direction across a hidden system cursor.
    // Never replay a held gesture or move from the old screen position.
    internal void HidePointer(){
        int direction=initialized?heading:resumeHeading;
        Reset();
        resumeHeading=direction;
    }
    public void Reset(){lean=glance=TapAmount=TapTime=0;resumeHeading=-1;stage=0;holdReach=0;initialized=settled=false;previousPixels=0;VisualKey=FrameKey=-1;IdleSeconds=0;ResetGestures();}

    void Press(Tap tap)
    {
        if(paw.Side==0){paw=tap;pawPhase=0;}
        else if(next.Side==0)next=tap;
        else if(second.Side==0)second=tap;
        else third=tap;
    }

    void AdvanceTap(double dt)
    {
        if(paw.Side==0)return;
        double t=pawPhase+dt/(paw.Side==8?.52:.42)*(paw.Side==8||pawPhase<.4?1:1.25)*(next.Side!=0?1.7:1);
        // Always show the authored impact, even if the presentation clock skips frames.
        pawPhase=pawPhase<.4&&t>=.4?.4:t;
        if(pawPhase>=1||next.Side!=0&&pawPhase>.48){
            paw=next;next=second;second=third;third=default;
            pawPhase=.10;
        }
    }

    void Steer(double dt,double x,double z,bool moving)
    {
        double v=Sqrt(vx*vx+vz*vz);
        if(moving){
            // Keep the same side of a U-turn even as the pointer crosses behind the cat.
            double dot=x*vx+z*vz;
            if(v>110&&dot< -8*v)reversing=true;
            else if(v<70||dot>1.30*Reach*v)reversing=false;
            double lead=Min(.045+.07*Ease(150,420,v),1.6*Reach/Max(1,v));
            if(FastSteering)lead*=2;
            x+=vx*lead;z+=vz*lead;
            if(reversing)goal=Atan2(vx,vz);
            else if(x*x+z*z>120)goal=Atan2(x,z);
        }
        double error=Wrap(goal-angle);
        if(Abs(error)>2.6&&turn==0)turn=angle>0?-1:1;
        if(Abs(error)>2.4&&turn!=0&&Sign(error)!=turn)error+=turn*Tau;
        else turn=Abs(error)>.6?Sign(error):0;
        // At 120 Hz spread ordinary turns across more headings. Keep the rapid
        // response for a reversal and the original tuning for lower frame rates.
        const double omega=26;
        double limit=!FastSteering||Abs(error)>1.5||reversing?17:12;
        // Spinning across a front/back pose moves the extremities furthest.
        // At high refresh prioritize one heading step there. Near a side
        // view foreshortening allows the normal reversal speed.
        if(FastSteering)limit=Min(limit,Step*Max(120,1/dt)+6*Ease(.35,.85,Abs(headSin)));
        double decay=Exp(-omega*dt),c=(omega*error-angVel)*dt;
        angle=Wrap(angle+Clamp(error-(error+c)*decay,-limit*dt,limit*dt));
        angVel=Clamp((angVel+omega*c)*decay,-limit,limit);
        // Small hysteresis prevents alternating between the two neighboring renders.
        if(Abs(Wrap(angle-heading*Step))>.58*Step){
            heading=((int)Round(angle/Step)+64)&63;
            (headSin,headCos)=SinCos(heading*Step);
        }
    }

    // Match the four paws on a gait change. Each index minimizes the reference rig's
    // sum of squared stride and twice squared height differences at the baked phases.
    static ReadOnlySpan<byte> WalkToRun=>[2,2,3,13,13,13,13,13,13,13,14,14,15,2,2,2,3,3,3,3,3,13,13,13,14,14,14,2];
    static ReadOnlySpan<byte> RunToWalk=>[14,15,16,17,18,18,19,19,5,6,6,6,7,8,9,10,11,12,26,27];
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public unsafe bool Render(nint pixels,double dtSeconds,int screenX,int screenY,double dpiScale,
        bool leftDown,bool rightDown,bool menu,int edges,int wheel=0,bool horizontal=false)
    {
        int x=screenX,y=screenY;
        double dt=Clamp(dtSeconds,.0001,settled?1.0/60:.05),scale=dpiScale;
        if(!initialized||Abs(lastScale-scale)>.0001||Abs((double)x-prevX)+Abs((double)y-prevY)>1900*scale){
            if(!initialized){
                if(resumeHeading>=0){
                    heading=resumeHeading;resumeHeading=-1;angle=goal=Wrap(heading*Step);
                }else{heading=InitialHeading;angle=goal=(InitialHeading-64)*Step;}
                (headSin,headCos)=SinCos(angle);
                grip=wasL=wasR=wasMenu=false;paw=next=second=third=default;
                menuEase=gripWeight=dragTime=0;Zoom=Sizes.Normal*.01;
                ResetGestures();
            }
            initialized=true;settled=reversing=false;lastScale=scale;
            lookX=steerX=prevX=x;lookY=steerY=prevY=y;stepWindow=intentX=intentY=0;correcting=false;
            rootX=x-headSin*RestReach*scale*Zoom;rootY=y-headCos*RestReach*Depth*scale*Zoom;
            vx=vz=angVel=speed=quiet=phase=runTime=0;gait=turn=0;ResetFootwork();if(!grip)ResetCarry();ResetWeight();
        }
        bool moved=x!=prevX||y!=prevY;
        bool nudge=moved&&Abs(x-(double)prevX)+Abs(y-(double)prevY)<=12*scale;
        bool changed=moved||edges!=0||leftDown!=wasL||rightDown!=wasR||menu!=wasMenu||wheel!=0;
        if(changed)IdleSeconds=0;
        if(settled&&!changed&&!Loading&&!ReadingMode&&previousPixels==pixels&&NextWakeMs==0&&Opacity==0&&FadeAfterNap&&IdleSeconds>=20.3)return false;
        NextWakeSeconds=0;
        Opacity=255;
        if(settled&&dtSeconds>=.05){
            lookX=steerX=prevX;lookY=steerY=prevY;
            correcting=false;intentX=intentY=0;
        }
        quiet=changed?0:quiet+dt;
        AdvanceTap(dt);
        if((edges&1)!=0||!wasL&&leftDown){
            holdX=x;holdY=y;grip=false;
            Press(new(3,x,y));
        }
        if(((edges&4)!=0||!wasR&&rightDown)&&!grip)Press(new(4,x,y));
        if((edges&16)!=0&&!grip)Press(new(8,x,y));
        if(leftDown&&!grip&&!menu&&Max(Abs((double)x-holdX),Abs((double)y-holdY))>4*scale){
            grip=true;dragTime=0;paw=next=second=third=default;
        }
        if(!leftDown||menu)grip=false;
        AdvanceCarry(dt,x,y,scale,menu||leftDown||rightDown||paw.Side!=0||wheel!=0||edges!=0&&edges!=2||Playing,dtSeconds);
        wasL=leftDown;wasR=rightDown;wasMenu=menu;
        bool compact=menu||SampleMenuSize;
        if(TypingNow)menu=false; // Stay small over text, but allow the seated animation.
        menuEase+=((compact?1:0)-menuEase)*Blend(dt,.06);
        if(Abs(menuEase-(compact?1:0))<.006)menuEase=compact?1:0;
        Zoom=Sizes.Normal*.01+(Sizes.Menu-Sizes.Normal)*.01*menuEase;
        double s=scale*Zoom;

        // Everything except final placement is in the cat's projected ground plane.
        // A small trailing radius is applied to steering alone. Tiny corrections in a
        // text field should move the cat without making it spin around the pointer.
        double ux=(x-steerX)/scale,uy=(y-steerY)/scale;
        double travel=ux*ux+uy*uy;
        double pan=travel>9?1-3/Sqrt(travel):0;
        steerX+=ux*pan*scale;steerY+=uy*pan*scale;
        double dv=Blend(dt,.028);
        vx+=(Clamp(ux*pan/dt,-4400,4400)-vx)*dv;
        vz+=(Clamp(uy*pan/dt,-4400,4400)/Depth-vz)*dv;
        TrackFeet(dt,(x-prevX)/scale,(y-prevY)/scale);
        prevX=x;prevY=y;
        double tx=(x-rootX)/s,tz=(y-rootY)/(s*Depth);
        // Keep a wider steering radius during precise work and open it once a
        // stroke gets going. Repeated short backtracking strokes suppress turning
        // until the steering point travels 32 DIPs in a consistent direction. Neither
        // the native hotspot nor the click coordinates use this filter.
        double rx=(x-lookX)/scale,ry=(y-lookY)/scale;
        double drift=rx*rx+ry*ry;
        double slack=stepWindow>0&&!correcting?4:9;
        bool advancing=moved&&drift>slack*slack;
        if(advancing){
            double ratio=slack*scale/Sqrt(drift);
            double mx=x-rx*ratio,my=y-ry*ratio;
            double ax=(mx-lookX)/scale,ay=(my-lookY)/scale;
            if(ax*intentX+ay*intentY<-.001){
                correcting=intentX*intentX+intentY*intentY<1024;
                intentX=intentY=0;
            }
            lookX=mx;lookY=my;
            intentX+=ax;intentY+=ay;
            double dist2=intentX*intentX+intentY*intentY;
            if(dist2>=1024){
                correcting=false;
                if(dist2>1600){double shrink=40/Sqrt(dist2);intentX*=shrink;intentY*=shrink;}
            }
            advancing=!correcting;
        }
        stepWindow=advancing?.072:stepWindow-dt;
        // The loading spinner sits on the forehead. Ease to a front three-quarter
        // view only while still, leaving all steering on active input alone.
        if(Loading&&!menu&&!moved&&!leftDown&&!rightDown&&!Playing&&IdleSeconds>.09&&stepWindow<=0&&Abs(goal)>PI*.3)
            goal=CopySign(PI*.19,goal);
        bool free=!menu&&!leftDown&&!rightDown&&!grip&&!Playing&&paw.Side==0&&gripWeight==0&&rollTuck==0;
        double slip=Avoid(dt,free&&(stepWindow>0||smallStep&&drift>9));
        Steer(dt,tx,tz,advancing&&pan>0);
        var (sn,cs)=SinCos(angle);
        double ex=tx-(RestReach+menuEase*8)*sn;
        double ez=tz-(RestReach+menuEase*8)*cs;
        double distance=Sqrt(ex*ex+ez*ez);
        double follow=Blend(dt,grip?.021:tx*tx+tz*tz>RestReach*RestReach?.026:.057);
        double weight=Max(follow*(1-backOff),1-39/Max(1,distance));
        double mxRoot=ex*weight+cs*slip,mzRoot=ez*weight-sn*slip;
        rootX+=mxRoot*s;rootY+=mzRoot*s*Depth;
        StepFeet(dt,mxRoot/DrawScale,mzRoot/DrawScale,sn,cs,stepWindow<=0);

        double px=(rootX-x)/s,py=(rootY-y)/s;
        Inertia(dt,free,mxRoot,mzRoot,sn,cs,ref px,ref py);
        int key;
        fine=-1;
        if(grip||paw.Side!=0||leftDown||rightDown){
            strength=lay=rollTuck=rollPhase=rollTime=0;
        }
        bool interrupt=leftDown||rightDown||grip||paw.Side!=0||edges!=0||wheel!=0||menu;
        AdvanceAction(x,y,scale,Clamp(dtSeconds,0,.1),interrupt,nudge);
        if(interrupt||Playing||rollTuck>0||gait!=0||strength>0)ResetSeat();
        if(changed&&lay>0)releasing=true;
        if(grip||gripWeight>0){
            State=grip?5:0;key=CarryFrame();
        }else if(paw.Side!=0){
            State=paw.Side;
            key=State==8?Atlas.Action+Heading32*128+(int)Round(pawPhase*31)
                        :Map(heading,State==3?49:75,26,(int)Round(pawPhase*25));
        }else if(!leftDown&&!rightDown&&Roll(dt,wheel,horizontal,out key)){
            State=6;strength=lay=0;
        }else if(Playing){
            key=ActionFrame();
        }else if(releasing&&lay>0){
            lay=Max(0,lay-dt/.18);
            State=0;key=ExtraKey(32+(int)Round(lay*47));fine=DreamKey(124+PhaseSample(lay,303));
        }else if(gait!=0||strength>0){
            State=gait;
            key=Stride(dt);
        }else{
            State=0;releasing=false;
            key=leftDown||rightDown?heading:Rest(menu,Clamp(dtSeconds,.0001,.075));
        }
        // Anchor the chosen paw to the click at contact, then release smoothly. Use the
        // baked heading here so the limb and anchor share the same quantization.
        if(paw.Side!=0||gripWeight>0){
            double cross=0,aimX=-carryLoad*headSin,aimY=-carryLoad*headCos*Depth,amount=gripWeight;
            if(paw.Side!=0){
                cross=(paw.Side==8?0:paw.Side==3?5:-5)*DrawScale;
                amount=Ease(.10,.4,pawPhase)*(1-Ease(.56,.88,pawPhase));
                if(Abs((double)paw.X-x)+Abs((double)paw.Y-y)<20*s){
                    aimX=(paw.X-x)/s;aimY=(paw.Y-y)/s;
                }
            }
            double ax=aimX-(Reach*headSin+cross*headCos)-px;
            double ay=aimY-(Reach*headCos-cross*headSin)*Depth-py;
            double reach=amount*Min(1,30/Max(1,Sqrt(ax*ax+ay*ay)));
            px+=reach*ax;py+=reach*ay;
        }
#if CAT_LAB
        if(studyFrame>=0)key=studyFrame<28?Map(heading,1,28,studyFrame):Map(heading,29,20,studyFrame-28);
#endif
        var face=Bank.Face;
        int variant=face.Choose(key,dt,tx,tz,vx,vz,angle,moved||stepWindow>0);
        int level=ReachLevel(key,variant,dt);
        int compositeVariant=variant|(level<<4);
        if(variant==0&&level==0&&key>=64&&key<1856&&gait==1&&strength==1&&runBlend==0)
            fine=FineBank.Walk+heading*168+Index(lastStride,168);
        int logical=key;
        if(fine>=0&&variant==0&&level==0)key=fine;
        if(key!=VisualKey||previousPixels!=pixels||compositeVariant!=Variant){
            var target=new Span<uint>((void*)pixels,Size*Size);
            var surface=Bank.Fur;
            var pool=surface==null?null:surface.Pool??=new FramePool(Skin==Coat.Custom);
            if(pool!=null&&pool.TryRestore(key,compositeVariant,target,out dx,out dy,out var cachedBounds)){
                Bank.Bounds=cachedBounds;
            }else{
                Span<uint> output=surface==null?target:surface.Source;
                bool combined=variant!=0&&face.Generated;
                bool fullReach=level!=0&&!Orange;
                if(fullReach){DrawWorker.Get(16,(key-1856)*2+level-1,Bank.Source,output,out dx,out dy,out var reachBox);Bank.Bounds=reachBox;}
                else if(combined){DrawWorker.Get(17,key*12+variant-1,Bank.Source,output,out dx,out dy,out var gazeBox);Bank.Bounds=gazeBox;}
                else if(key>=FineBank.Start){
                    Bank.Fine.Draw(key,previousPixels==pixels&&pool?.Skipped!=true?VisualKey:-1,output,out dx,out dy,out var boxFine);
                    Bank.Bounds=boxFine;
                }else if(key>=DozeStart)ExpandDoze(key,output);
                else if(key>=Atlas.Total)ExpandCarry(key,output);
                else Bank.Decode(key,output,out dx,out dy,previousPixels==pixels&&pool?.Skipped!=true?VisualKey:-1);
                if(variant!=0&&!combined){
                    var box=Bank.Bounds;
                    face.Apply(key,variant,output,ref box);
                    Bank.Bounds=box;
                }
                if(level!=0&&!fullReach)ApplyReach(key,level,output);
                if(surface!=null)surface.Paint(key,compositeVariant,dx,dy,Bank.Bounds,target);
                if(pool!=null){
                    // A restored frame did not advance the idle/read material canvas.
                    pool.Skipped=false;pool.Store(key,compositeVariant,target,dx,dy,Bank.Bounds);
                }
            }
            previousPixels=pixels;VisualKey=key;Variant=compositeVariant;FrameChanges++;
        }
        if(Opacity==0&&NextWakeSeconds==0){Bank.Fur?.Pool?.OnHidden();DrawWorker.Hide();}
        if(VisualKey>=FineBank.Land&&VisualKey<FineBank.Tail&&!Bank.Fine.StoresLand){
            int prediction=PredictLanding(1.0/Max(1,MotionHz));
            if(prediction>=FineBank.Land&&prediction<FineBank.Tail&&prediction!=VisualKey)NextPose.Land(prediction-FineBank.Land,Bank.Source);
        }
        FrameKey=logical;
        if(TypingNow||TapAmount>0){
            TapTime+=dt;
            if(State!=12||!free)TapAmount=0;
            else TapAmount=Clamp(TapAmount+(TypingNow&&seat>.68?dt/.14:-dt/.13),0,1);
            if(TapAmount==0)TapTime=0;
        }
        if(lean!=0||glance!=0){
            double wanted=free&&State==0&&!Loading&&!Playing&&IdleSeconds>=.4?glance:0;
            lean+=(wanted-lean)*Blend(dt,.033);
            if(Abs(lean)<.0001&&wanted==0)lean=0;
            px-=lean*4.6*cs;
            py+=lean*4.6*sn*Depth;
        }
        ProjectHeading(free,logical);
        OffsetX=(int)Round((px+dx)*s);
        OffsetY=(int)Round((py+dy)*s);
        settled=!CarryActive&&!weightMoving&&!(samples==1&&stillFor<.020)&&!face.Settling&&paw.Side==0&&strength==0&&rollTuck==0&&!(releasing&&lay>0)&&menuEase==(compact?1:0)&&gripWeight==(grip?1:0)
            &&gait==0&&distance*s<.35&&Abs(angVel)<.08&&Abs(Wrap(goal-angle))<.006;
        if(settled){
            vx=vz=speed=angVel=stepWindow=0;goal=angle;reversing=false;
            if(NextWakeSeconds==0&&!leftDown&&!rightDown&&Opacity!=0)NextWakeSeconds=.1;
        }
        FractionX=FractionY=0;
        if(lean!=0&&free){
            double k=Ease(0,.04,Abs(lean));
            FractionX=(float)(k*((px+dx)*s-OffsetX));FractionY=(float)(k*((py+dy)*s-OffsetY));
        }else if(free&&!settled&&gait!=2&&speed<170&&Abs(angVel)<3){
            double k=(1-Ease(90,170,speed))*(1-Ease(.14,.29,quiet));
            FractionX=(float)(k*((px+dx)*s-OffsetX));FractionY=(float)(k*((py+dy)*s-OffsetY));
        }
        return !settled;
    }
    public void Dispose(){reachFile?.Dispose();DropCarryBank();doze?.Dispose();Bank.Dispose();}
}
