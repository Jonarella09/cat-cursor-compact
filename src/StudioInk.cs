using System.Runtime.CompilerServices;
using V=System.Numerics.Vector3;
using static System.MathF;

internal sealed partial class ModelView
{
    // The eyes are rings on a curved head. Intersect the ray from the
    // skull center with each eye's tangent plane to get its local radius.
    static readonly V irisCenter=Iris();
    static V Iris(){
        V unit=new(Sin(.485f)*Cos(.12f),Sin(.12f),Cos(.485f)*Cos(.12f));
        return unit/(unit/new V(26,20,21.5f)).Length();
    }
    static readonly V normal=V.Normalize(irisCenter/new V(26*26,20*20,21.5f*21.5f));
    static readonly V across=V.Normalize(new(normal.Z,0,-normal.X));
    static readonly V along=V.Cross(normal,across);
    // Black and Midnight have identical fur and pupil colors. Geometry
    // remains unambiguous when the user paints across an eye.
    internal static bool EyeArea(V v){
        if(v.Z<7||Abs(v.Y-irisCenter.Y)>8)return false;
        v.X=Abs(v.X);
        float den=V.Dot(v,normal);
        if(den<1)return false;
        V pt=v*(V.Dot(irisCenter,normal)/den)-irisCenter;
        return pt.LengthSquared()<40.32f;
    }
    int Eyes(V v,int color,Pattern pattern){
        if(v.Z<7||Abs(v.Y-irisCenter.Y)>8)return color;
        v.X=Abs(v.X);
        float den=V.Dot(v,normal);
        if(den<1)return color;
        V onPlane=v*(V.Dot(irisCenter,normal)/den)-irisCenter;
        float x=V.Dot(onPlane,across),y=V.Dot(onPlane,along);
        if(pose==2){
            return Abs(x)<5.55f&&Abs(y-1.1f-.065f*x*x)<1.06f?pupil:color;
        }
        float d=x*x+y*y;
        return d<23.52f?pupil:d<40.32f?pattern.Ink[3]:color;
    }
    static bool Streak(float x,float y,float startX,float startY,float endX,float endY,float width){
        float dx=endX-startX,dy=endY-startY;
        x-=startX;y-=startY;
        float u=(x*dx+y*dy)/(dx*dx+dy*dy);
        if(u<0||u>1)return false;
        float area=x*dy-y*dx;
        return area*area<(dx*dx+dy*dy)*width*width*(4*u*(1-u));
    }
    // Stripe coordinates live on each body part. They follow the surface,
    // including surfaces newly exposed by a tilt above or below the cat.
    static bool TabbyStripe(int part,V v){
        float x=Abs(v.X),y=v.Y,z=v.Z;
        if(part==6){
            float a=Asin(Min(1,x/26))*24;
            float b=Atan2(y/20,z/21.5f)*20;
            if(b< -27)b+=Tau*20;
            return Streak(a,b,0,12.4f,0,32,1.7f)
              ||Streak(a,b,6.48f,13.6f,7.2f,30,1.5f)
              ||Streak(a,b,8.64f,37,10.08f,55,1.5f)
              ||Streak(a,b,0,35,0,59,1.7f)
              ||Streak(a,b,23.52f,.4f,36,-5,1.25f)
              ||Streak(a,b,22.56f,-8.4f,34.08f,-19,1.2f);
        }
        if(part==0){
            float angle=Atan2(x,y);
            int band=(int)Round((z+15.6f)/7.5f);
            if((uint)band>4)return false;
            float a=angle/((band&1)==0?1.5f:1.95f);
            float b=(z+15.6f-band*7.5f)/(band is 0 or 4?1.9f:2.1f);
            return a*a+b*b<1;
        }
        if(part==5){
            float u=(y-10)/8.8f,k=Round(u);
            return k>=0&&k<=3&&Abs(u-k)<.18f;
        }
        return part is >=1 and <=4&&(Abs(y-14)<1.28f||Abs(y-21.5f)<1.1f);
    }
    int Nearest(int x,int y){
        int limit=Math.Min(72,(int)(9/units)+1);
        int step=Math.Max(1,(int)(.55f/units));
        for(int n=step;n<limit;n+=step){
            int d=(int)(.707f*n);
            int i=x+y*w;
            if(x>=n&&z[i-n]>-500)return i-n;
            if(x+n<w&&z[i+n]>-500)return i+n;
            if(y>=n&&z[i-w*n]>-500)return i-w*n;
            if(y+n<h&&z[i+w*n]>-500)return i+w*n;
            if(x>=d&&y>=d&&z[i-w*d-d]>-500)return i-w*d-d;
            if(x+d<w&&y>=d&&z[i-w*d+d]>-500)return i-w*d+d;
            if(x>=d&&y+d<h&&z[i+w*d-d]>-500)return i+w*d-d;
            if(x+d<w&&y+d<h&&z[i+w*d+d]>-500)return i+w*d+d;
        }
        return -1;
    }
    uint Pixel(int x,int y,out int raw){
        raw=-1;
        float distance=Distance(x,y);
        var p=pattern!;
        if(distance>2.83f+units*.5f)return Back(x,y);
        if(distance>0){
            int alpha=(int)(255*Sat(.5f+(2.83f-distance)/units)+.5f);
            if(alpha==255)return 0xff000000u|(uint)p.Ink[4];
            uint bg=Back(x,y);
            return (uint)((alpha+((int)(bg>>24)*(255-alpha)+127)/255)<<24|Mix((int)bg&0xffffff,p.Ink[4],alpha/255f));
        }
        int i=y*w+x;
        if(z[i]<-500){
            i=Nearest(x,y);
            if(i<0)return 0xff000000u|(uint)p.Ink[0];
            x=i%w;y=i/w;
        }
        var rig=poses[pose]!;
        var position=At(x,y,z[i]);
        var v=rig.Coordinates(ids[i],position,out int part);
        int ink=brushes is {SolidOnly:true}?brushes.Base(part):-1;
        if(ink<0){
            var local=part>=7&&p.Base==Coat.Tora?Patches.EarPoint(position,rig.centers,part,v,rig.HX,rig.HY,rig.HZ):v;
            ink=p.Ink[p.BuiltIn?0:Patches.Zone(p.Base,part,local)];
            ink=Details(p,position,v,part,ink);
            if(brushes is {SolidOnly:false})ink=brushes.Lookup(part,v,ink);
        }
        raw=part==6?Eyes(v,ink,p):ink;
        return 0xff000000u|(uint)raw;
    }
}
