using System.Runtime.CompilerServices;
using static System.MathF;
using Vec=System.Numerics.Vector<float>;
using V=System.Numerics.Vector3;

// Project the articulated volumes a second way for the ink line. The depth
// buffer still determines which surface is picked and where the brush lands.
// A small distance field joins the limbs and ears into one soft silhouette.
internal sealed partial class ModelView
{
    const int Grid=160,Dots=Grid*Grid,Directions=32;
    readonly float[] field=new float[Dots],tmp=new float[Dots],body=new float[Dots],
        feet=new float[Dots],skull=new float[Dots],ears=new float[Dots],tail=new float[Dots];
    readonly float[] supports=new float[Directions*61];
    readonly Conic[] landmarks=new Conic[61];
    readonly static float[] normalX=Enumerable.Range(0,Directions).Select(i=>Cos(Tau*i/Directions)).ToArray();
    readonly static float[] normalY=Enumerable.Range(0,Directions).Select(i=>Sin(Tau*i/Directions)).ToArray();
    float gx,gy;

    void Outline(Rig rig){
        gx=cx-Grid*.5f;gy=cy-Grid*.5f;
        Array.Fill(body,13f);Array.Fill(feet,13f);Array.Fill(ears,13f);
        Array.Fill(skull,13f);Array.Fill(tail,13f);
        for(int i=0;i<61;i++){
            var q=new Conic(rig.nodes[i],right,down,eye);
            q.X-=gx;q.Y-=gy;landmarks[i]=q;
            float inv=1/(q.A*q.C-q.B*q.B*.25f);
            for(int j=0;j<Directions;j++){
                float x=normalX[j],y=normalY[j];
                supports[i*Directions+j]=q.X*x+q.Y*y+Sqrt((q.C*x*x-q.B*x*y+q.A*y*y)*inv);
            }
        }
        void Join(float[] into,int first,int last){
            for(int i=first;i<=Max(first,last-1);i++)Hull(into,i,Math.Min(i+1,last));
        }
        Join(body,0,8);
        for(int n=9;n<=27;n+=6)Join(feet,n,n+5);
        Join(tail,33,45);Join(skull,46,46);
        Join(ears,47,53);Join(ears,54,60);
        if(ReferenceEquals(rig,poses[2])){
            for(int i=14;i<=32;i+=6)for(int j=i+6;j<=32;j+=6)Hull(body,i,j);
        }
        Smooth(feet,2);
        for(int k=0;k<Dots;k++){
            float head=Merge(skull[k],ears[k],2);
            field[k]=Min(Merge(body[k],skull[k],4),Min(head,Merge(body[k],feet[k],ReferenceEquals(rig,poses[2])?.6f:5)));
        }
        Array.Copy(field,feet,Dots);
        Smooth(field,5);
        var a=landmarks[47];var b=landmarks[54];
        for(int y=0;y<Grid;y++)for(int x=0;x<Grid;x++){
            int i=y*Grid+x;
            float t=Min(Square(x-a.X)+Square(y-a.Y),Square(x-b.X)+Square(y-b.Y));
            if(t<144)field[i]=feet[i]+Sat((t-16)/128)*(field[i]-feet[i]);
            field[i]=Merge(field[i],tail[i],5);
        }
        Smooth(field,1);
    }
    static float Merge(float x,float y,float k){
        float d=Max(0,k-Abs(x-y));
        return Min(x,y)-.25f*d*d/k;
    }
    void Smooth(float[] d,int n){
        for(int j=0;j<n;j++){
            float[] read=(j&1)==0?d:tmp,write=(j&1)==0?tmp:d;
            for(int i=Grid+1;i<Dots-Grid-1;i++)
                write[i]=.25f*(read[i-Grid]+read[i+Grid]+read[i+1]+read[i-1]);
        }
        if((n&1)!=0)tmp.AsSpan(Grid+1,Dots-2*Grid-2).CopyTo(d.AsSpan(Grid+1));
    }
    void Hull(float[] layer,int first,int second){
        var a=landmarks[first];var b=landmarks[second];
        int l=Math.Max(0,(int)Min(a.X-a.Rx,b.X-b.Rx)-9),r=Math.Min(Grid-1,(int)Max(a.X+a.Rx,b.X+b.Rx)+10);
        int t=Math.Max(0,(int)Min(a.Y-a.Ry,b.Y-b.Ry)-9),u=Math.Min(Grid-1,(int)Max(a.Y+a.Ry,b.Y+b.Ry)+10);
        Span<float> limits=stackalloc float[Directions];
        for(int d=0;d<Directions;d++)limits[d]=Max(supports[first*Directions+d],supports[second*Directions+d]);
        int width=Vec.Count;
        var vx=Vec.Indices;
        for(int y=t;y<=u;y++)for(int x=l-l%width;x<=r;x+=width){
            var xs=vx+new Vec(x);Vec best=new(-50f);
            for(int d=0;d<Directions;d++){
                var dist=xs*new Vec(normalX[d])+new Vec(y*normalY[d]-limits[d]);
                best=System.Numerics.Vector.Max(best,dist);
            }
            int idx=y*Grid+x;
            System.Numerics.Vector.Min(best,new Vec(layer,idx)).CopyTo(layer,idx);
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    float Distance(int x,int y){
        float xx=Grid*.5f+(x+.5f-w*.5f)*units,yy=Grid*.5f+(y+.5f-h*.5f)*units;
        int ix=(int)xx,iy=(int)yy;
        if(xx<2||yy<2||ix>=Grid-2||iy>=Grid-2)return 15;
        float fx=xx-ix,fy=yy-iy;
        int i=iy*Grid+ix;
        float a=field[i]+(field[i+1]-field[i])*fx;
        i+=Grid;
        return a+(field[i]+(field[i+1]-field[i])*fx-a)*fy;
    }
}

