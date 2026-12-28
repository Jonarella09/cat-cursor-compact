using static System.Math;
internal sealed partial class Renderer{
    internal int PredictLanding(double dt){
        if(VisualKey<FineBank.Land||VisualKey>=FineBank.Tail)return -1;
        double next=strength;
        if(gait!=0){
            bool tiny=stepWindow<=0&&smallStep&&pathLength<=9&&!cruising;
            double target=tiny?.47+.46*Ease(1,8,pathLength):1;
            next=Max(strength,Min(target,strength+dt/(tiny?.087:.100)));
        }else next-=dt/.170;
        if(next<=0||next>=1)return -1;
        int h=heading;
        {
            double a=Wrap(angle+dt*angVel);
            if(Abs(Wrap(a-h*Step))>.58*Step)h=((int)Round(a/Step)+64)&63;
        }
        return FineBank.Land+(((h+1)>>1)&31)*384+((strideKind-1)*8+Index(lastStride,8))*24+Clamp((int)Round(25*next)-1,0,23);
    }
}
