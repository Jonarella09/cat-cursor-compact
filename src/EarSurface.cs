using System.Numerics;
using static System.Math;

internal sealed partial class FurSurface
{
    // The solver fills the convex hull of neighboring ear slices. Complete that
    // same surface for paint and picking. The two duplicate skull records are
    // deliberately excluded. The crown, other ear and tail still compete in Z.
    readonly record struct EarSlice(Vector3 C,float XX,float XY,float YY,float ZX,float ZY,float Lift)
    {
        public Vector3 Support(float x,float y)
        {
            float a=XX*x+XY*y,b=XY*x+YY*y;
            float inv=1/MathF.Sqrt(Max(1e-8f,x*a+y*b));
            return C+new Vector3(a*inv,b*inv,(a*ZX+b*ZY)*inv);
        }
    }
    EarSlice Slice(int n)
    {
        int k=n*11;
        float rx=data[k+3],ry=data[k+4],l=data[k+5],r=data[k+6]*.5f,e=data[k+7];
        float cross=-r/Max(1e-8f,l*e-r*r);
        return new(new(centers[n].X*S+originX-.5f,centers[n].Y*S+originY-.5f,centers[n].Z),
            rx*rx*S*S,cross*S*S,ry*ry*S*S,data[k+8]/S,data[k+9]/S,data[k+10]);
    }
    // Each connecting tangent touches both ellipses. Their support distances
    // are equal at its normal. Bisect in the two half planes around the axis.
    static (Vector3,Vector3) Tangent(EarSlice a,EarSlice b,Vector2 axis,int side)
    {
        Vector2 lo=-axis,hi=axis,normal=new(-side*axis.Y,side*axis.X);
        Vector3 p=default,q=default;
        for(int k=0;k<10;k++){
            p=a.Support(normal.X,normal.Y);q=b.Support(normal.X,normal.Y);
            if((q.X-p.X)*normal.X+(q.Y-p.Y)*normal.Y<0)lo=normal;
            else hi=normal;
            normal=Vector2.Normalize(lo+hi);
        }
        return (p,q);
    }
    void JoinEar(int first)
    {
        var a=Slice(first);
        for(int n=first+1;n<=first+5;n++){
            var b=Slice(n);
            Vector2 axis=new(b.C.X-a.C.X,b.C.Y-a.C.Y);
            if(axis.LengthSquared()>.01f){
                axis=Vector2.Normalize(axis);
                var (p,q)=Tangent(a,b,axis,1);
                var (r,s)=Tangent(a,b,axis,-1);
                // The center ridge keeps the depth continuous as the ear turns.
                var c=a.C+new Vector3(0,0,a.Lift);
                var d=b.C+new Vector3(0,0,b.Lift);
                EarTriangle(c,d,p,n-1,1);
                EarTriangle(d,q,p,n-1,2);
                EarTriangle(c,d,r,n-1,1);
                EarTriangle(d,s,r,n-1,2);
            }
            a=b;
        }
    }
    void EarTriangle(Vector3 a,Vector3 b,Vector3 c,int previous,int endpoints)
    {
        int l=Max(0,(int)MathF.Ceiling(Min(a.X,Min(b.X,c.X)))),r=Min(N-1,(int)Max(a.X,Max(b.X,c.X)));
        int t=Max(0,(int)MathF.Ceiling(Min(a.Y,Min(b.Y,c.Y)))),bottom=Min(N-1,(int)Max(a.Y,Max(b.Y,c.Y)));
        var u=b-a;var v=c-a;
        float det=u.X*v.Y-u.Y*v.X;
        if(Abs(det)<1e-5f)return;
        float inv=1/det;
        for(int y=t;y<=bottom;y++)for(int x=l;x<=r;x++){
            float i=((x-a.X)*v.Y-(y-a.Y)*v.X)*inv;
            float j=((y-a.Y)*u.X-(x-a.X)*u.Y)*inv;
            if(i<-.0001f||j<-.0001f||i+j>1.0001f)continue;
            float z=a.Z+i*u.Z+j*v.Z;
            int at=y*N+x;
            if(depth[at]>=z)continue;
            float progress=endpoints==1?i:1-j;
            depth[at]=z;
            owner[at]=(byte)(progress<.5f?previous:previous+1);
        }
    }
}
