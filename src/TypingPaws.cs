using static System.Math;
internal sealed partial class Renderer {
    internal bool TypingNow;
    internal double TapAmount,TapTime;
    internal int SeatedHeading=>Heading32;
}
internal sealed unsafe partial class Surface {
    // Deform only the seated forefeet. Restore the original pixels before
    // the delta decoder advances. This also works with painted coats.
    const int pawW=108,pawH=60;
    uint[]? pawCopy;
    internal bool TapsPresented{get;private set;}
    public void Present(nint hwnd,Point center,Renderer r,CompositionHost? host=null){
        TapsPresented=false;
        if(r.TapAmount<=0||r.State!=12){PresentCore(hwnd,center,r,host);return;}
        int x=r.AnchorX-pawW/2,y=r.AnchorY-38;
        if(x<0||y<0||x+pawW>N||y+pawH>N){PresentCore(hwnd,center,r,host);return;}
        var old=r.Bank.Bounds;
        var ptr=(uint*)source+y*N+x;
        var copy=pawCopy??=new uint[pawW*pawH];
        for(int j=0;j<pawH;j++)new Span<uint>(ptr+j*N,pawW).CopyTo(copy.AsSpan(j*pawW));
        try{
            var (sn,cs)=SinCos(r.SeatedHeading*Tau/32);
            double gain=r.TapAmount*r.TapAmount*(3-2*r.TapAmount);
            for(int side=-1;side<=1;side+=2){
                double phase=(r.TapTime*3.15+(side==1?.5:0))%1;
                double cycle=Sin(PI*phase),lift=cycle*cycle;
                double show=Clamp(.52+.6*cs-.38*side*sn,.05,1);
                double u=54+18*sn+side*10*cs,v=38+6*cs-3.8*side*sn-8;
                double shift=gain*show*lift;
                // A tapered falloff keeps the shoulder attached. Each paw
                // lifts, reaches slightly outwards, and lands on a different beat.
                double reach=Sin(r.TapTime*6.5+side)*gain*show;
                double dx=(sn*2.4+cs*side*1.6)*shift+cs*reach*2.15;
                double dy=(1.75-7.4*lift)*gain*show-sn*reach*.9;
                Bend(ptr,copy,u,v,dx,dy);
                if(phase<.46){
                    double f=phase/.46,s=Sin(PI*f)*gain;
                    double ex=u+sn*(9+f*3)+cs*side*5+dx;
                    double ey=v+9+cs*3;
                    if(cs<-.12){
                        // A seated cat hides its paws from the rear. Carry the impact
                        // out past the silhouette instead of painting on its back.
                        ex=54+side*(29+f*5);ey=34+side*sn*3;
                        Stroke(ptr,ex,ey-3-4*f,side*4,-6,s);
                        Stroke(ptr,ex+side*4,ey+1,side*6,-1,s);
                        Stroke(ptr,ex+side*2,ey+6+f*3,side*4,3,s*.85);
                    }else{
                        if(Abs(sn)>.7){ex=54+sn*(31+f*4);ey=39-5*side*sn;}
                        Stroke(ptr,ex-5-2*f,ey+3*f,-4,-5,s);
                        Stroke(ptr,ex,ey-2-3*f,0,-6,s*.86);
                        Stroke(ptr,ex+5+2*f,ey+3*f,4,-5,s);
                    }
                }
            }
            r.Bank.Bounds=Rectangle.Union(old,new Rectangle(x+3,y+2,pawW-6,pawH-4));
            NewAccent();PresentCore(hwnd,center,r,host);EnsureSnapshot();TapsPresented=true;
        }finally{
            for(int j=0;j<pawH;j++)copy.AsSpan(j*pawW,pawW).CopyTo(new Span<uint>(ptr+j*N,pawW));
            r.Bank.Bounds=old;NewAccent();
        }
    }
    static void Bend(uint* p,uint[] src,double u,double v,double dx,double dy){
        for(int j=Max(2,(int)v-21);j<=Min(pawH-2,(int)v+17);j++){
            double ty=(j-v)/(j<v?21:17);
            for(int i=(int)u-11;i<=(int)u+11;i++){
                double tx=(i-u)/11.0;
                double t=1-tx*tx-ty*ty;
                if(t<=0)continue;
                double w=t*t*(3-2*t);
                double a=i-w*dx,b=j-w*dy;
                int ix=(int)a,iy=(int)b;
                if((uint)ix>=pawW-1||(uint)iy>=pawH-1)continue;
                int k=iy*pawW+ix;uint m=(uint)((a-ix)*256);
                p[j*N+i]=Mix(Mix(src[k],src[k+1],m),Mix(src[k+pawW],src[k+pawW+1],m),(uint)((b-iy)*256));
            }
        }
    }
    static void Stroke(uint* p,double x,double y,double dx,double dy,double amount){
        double scale=1/(dx*dx+dy*dy);
        for(int j=Max(3,(int)y-9);j<=Min(pawH-4,(int)y+6);j++)
        for(int i=Max(3,(int)x-9);i<=Min(pawW-4,(int)x+9);i++){
            double u=i-x,v=j-y,k=Clamp((u*dx+v*dy)*scale,0,1);
            u-=k*dx;v-=k*dy;
            double d=Sqrt(u*u+v*v);
            if(d>=2.7)continue;
            uint ink=Mix(0xff252335,0xffffcf61,(uint)(256*Clamp(1.85-d,0,1)));
            p[j*N+i]=Mix(p[j*N+i],ink,(uint)(256*amount*Clamp(2.7-d,0,1)));
        }
    }
}
