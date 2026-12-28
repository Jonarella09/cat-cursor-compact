using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using V=System.Numerics.Vector3;
using static System.MathF;

// Studio only. Markings.rig holds 3D solids in the original fixed camera basis.
// Reconstruct each quadratic form and reproject it onto the requested camera.
// The cursor camera supplies framing and ink coverage. Mesh depth and brush
// positions are always computed from the projected 3D geometry.
internal sealed partial class ModelView:IDisposable
{
    // A point p is inside this solid if the sum of squared local components <= 1.
    readonly record struct Solid(V C,V X,V Y,V Z,int Id){
        internal V Map(V p)=>new(V.Dot(X,p),V.Dot(Y,p),V.Dot(Z,p));
    }
    sealed class Rig {
        internal readonly Solid[] nodes=new Solid[61];
        internal readonly List<Solid> pieces=new(140);
        internal readonly V[] centers=new V[61];
        internal readonly V Core,Head,BX,BY,BZ,HX,HY,HZ;
        internal Rig(int key){
            const int stride=1408,poses=FineBank.Start+3136*12+1280*2;
            using var f=RigReader.OpenHandle(Path.Combine(AppContext.BaseDirectory,"Markings.rig"),
                FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
            Span<byte> bytes=stackalloc byte[stride];
            // RG68 exposes the original header and returns whole aligned poses within a block.
            if(RigReader.Read(f,bytes[..16],0)!=16||!bytes[..4].SequenceEqual("RIG1"u8)||
               BitConverter.ToInt32(bytes[4..])!=stride||BitConverter.ToInt32(bytes[8..])!=FineBank.Start||
               BitConverter.ToInt32(bytes[12..])!=poses||RigReader.GetLength(f)!=16L+poses*stride)
                throw new InvalidDataException("Coat Studio needs a compatible Markings.rig.");
            if((uint)key>=FineBank.Start||RigReader.Read(f,bytes,16+stride*key)!=stride)
                throw new InvalidDataException("Incomplete Coat Studio pose.");
            float[] d=new float[692];
            var raw=MemoryMarshal.Cast<byte,Half>(bytes);
            for(int i=0;i<d.Length;i++)d[i]=(float)raw[i];
            V Point(int n)=>new(d[n],d[n+1],d[n+2]);
            V Axis(int n)=>new(d[n],d[n+3],d[n+6]);
            Core=Point(689);Head=Point(46*11);
            BX=Axis(680);BY=Axis(681);BZ=Axis(682);
            HX=Axis(671);HY=Axis(672);HZ=Axis(673);
            for(int i=0;i<61;i++){
                int j=i*11;
                V c=centers[i]=Point(j);
                 // duplicate head caps
                float l=Sqrt(d[j+5]),r=d[j+6]/(2*l);
                float h=d[j+10];
                var q=new Solid(c,new(l,r,0),new(0,Sqrt(Max(.00001f,d[j+7]-r*r)),0),
                    new(-d[j+8]/h,-d[j+9]/h,1/h),i);
                nodes[i]=q;
                if(i==53||i==60)continue;
                // The original landmarks are discrete. Connect the tail tip and
                // ears with interpolated cross-sections, keeping rig coordinates.
                int steps=i switch{
                    >=34 and <=45=>6, >=48 and <=52 or >=55 and <=59=>15,
                    >0 and <=8=>2, >=9 and <=32 when (i-9)%6!=0=>4, _=>1
                };
                if(steps>1){
                    var a=pieces[^1];
                    for(int k=1;k<steps;k++){
                        float t=(float)k/steps;
                        V Blend(V u,V v){
                            float ru=u.Length(),rv=v.Length();
                            return V.Normalize(V.Lerp(u/ru,v/rv,t))/(1/ru+(1/rv-1/ru)*t);
                        }
                        pieces.Add(new Solid(V.Lerp(a.C,c,t),Blend(a.X,q.X),Blend(a.Y,q.Y),Blend(a.Z,q.Z),t<.5f?i-1:i));
                    }
                }
                pieces.Add(q);
                // Keep the crown visible beneath the roots of both ears.
                // The silhouette is smoothed in Outline, never with extra
                // pickable ear volumes that do not exist in the cursor rig.
            }
        }
        static readonly int[] starts=[0,9,15,21,27,33,46,47,54];
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal V Coordinates(int id,V p,out int part){
            if(id==46){
                part=6;var d=p-Head;return HX*d.X+HY*d.Y+HZ*d.Z;
            }
            if(id<9){
                part=0;var d=p-Core;return BX*d.X+BY*d.Y+BZ*d.Z;
            }
            part=id<=32?1+(id-9)/6:id<=45?5:id<=52?7:8;
            int start=starts[part],stop=start+(part==5?12:5);
            var tangent=centers[Math.Min(stop,id+1)]-centers[Math.Max(start,id-1)];
            float t=Math.Clamp(V.Dot(p-centers[id],tangent)/Max(.1f,tangent.LengthSquared())*
                (id==start||id==stop?1:2),-.5f,.5f);
            return new(0,(id-start+t)*(part==5?4:5),0);
        }
    }

    // Per-stamp orthographic depth z = z0 + Mx*x + My*y + H*sqrt(1-Q).
    struct Conic {
        internal float X,Y,Z,A,B,C,Mx,My,H,Rx,Ry;
        internal int Left,Right,Top,Bottom,Id;
        internal Conic(Solid s,V right,V down,V eye){
            Id=s.Id;
            X=V.Dot(right,s.C);Y=V.Dot(down,s.C);Z=V.Dot(eye,s.C);
            var u=s.Map(right);var v=s.Map(down);var w=s.Map(eye);
            float ww=w.LengthSquared();
            H=1/Sqrt(ww);Mx=-V.Dot(u,w)/ww;My=-V.Dot(v,w)/ww;
            u+=Mx*w;v+=My*w;
            A=u.LengthSquared();B=2*V.Dot(u,v);C=v.LengthSquared();
            float det=A*C-B*B*.25f;
            Rx=Sqrt(C/det);Ry=Sqrt(A/det);
        }
        internal void Place(float cx,float cy,float scale,int w,int h){
            X=(X-cx)*scale+w*.5f-.5f;Y=(Y-cy)*scale+h*.5f-.5f;
            float inv=1/scale;
            A*=inv*inv;B*=inv*inv;C*=inv*inv;Mx*=inv;My*=inv;
            Left=Math.Max(0,(int)Floor(X-Rx*scale));Right=Math.Min(w-1,(int)Ceiling(X+Rx*scale));
            Top=Math.Max(0,(int)Floor(Y-Ry*scale));Bottom=Math.Min(h-1,(int)Ceiling(Y+Ry*scale));
        }
    }
    readonly Rig?[] poses=new Rig?[3];
    readonly Conic[] stamps=new Conic[460];
    Bitmap? image;
    int width,height,pose=-1;
    double yaw,pitch;
    Pattern? pattern;
    BrushMap? brushes;
    float[] z=[];
    byte[] ids=[];
    int[] colors=[];
    V right,down,eye;
    int samples,w,h;
    float cx,cy,units;
    internal float Scale {get;private set;}
    internal Bitmap Render(int width,int height,double yawDegrees,double pitchDegrees,int pose,Pattern p){
        ObjectDisposedException.ThrowIf(disposed,this);
        width=Math.Max(1,width);height=Math.Max(1,height);
        pose=Math.Clamp(pose,0,2);
        bool resize=width!=this.width||height!=this.height;
        bool moved=resize||yawDegrees!=yaw||pitchDegrees!=pitch||this.pose!=pose;
        if(!moved&&ReferenceEquals(p,pattern))return image!;
        if(resize){
            image?.Dispose();
            image=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
            this.width=width;this.height=height;
            // Four coverage samples at normal window sizes. Bound the extra
            // depth storage when zoomed into a high DPI canvas.
            samples=width*height<=500000?2:1;
            w=width*samples;h=height*samples;
            if(z.Length<w*h||z.Length>3*w*h){z=new float[w*h];ids=new byte[w*h];}
            if(colors.Length<width*height||colors.Length>3*width*height)colors=new int[width*height];
        }
        var rig=poses[pose]??=new Rig(pose==0?0:pose==1?73:Atlas.Idle+274);
        if(!ReferenceEquals(p.Marks,pattern?.Marks))brushes=p.Marks.Length==0?null:new BrushMap(p.Marks);
        this.pose=pose;yaw=yawDegrees;pitch=pitchDegrees;pattern=p;
        if(moved){PrepareDetails();Project(rig,yawDegrees,pitchDegrees);Outline(rig);}
        Paint(rig,p);
        return image!;
    }
    V At(float x,float y,float depth)=>right*(cx+(x+.5f-w*.5f)*units)+down*(cy+(y+.5f-h*.5f)*units)+eye*depth;
    int Index(int x,int y)=>samples==1?x+y*w:2*x+2*y*w+w+1;
    internal int Sample(int x,int y)=>(uint)x<(uint)width&&(uint)y<(uint)height?colors[x+y*width]:-1;
    internal bool Pick(int x,int y,float radius,int color,out Spot s){
        s=default;
        if(Sample(x,y)<0)return false;
        int i=Index(x,y);
        if(z[i]<-500){i=Nearest(i%w,i/w);if(i<0)return false;}
        var p=poses[pose]!.Coordinates(ids[i],At(i%w,i/w,z[i]),out int part);
        s=new Spot(part,p.X,p.Y,p.Z,radius,color);
        return s.Valid;
    }
    static readonly V Up=V.Normalize(new(0,-.9272f,.3746f));
    static readonly V Front=V.Normalize(new(0,.3746f,.9272f));
    void Project(Rig rig,double yaw,double pitch){
        var (u,v)=SinCos((float)yaw*(PI/180));
        var (a,b)=SinCos((float)pitch*(PI/180));
        right=v*V.UnitX+u*Front;
        var f=v*Front-u*V.UnitX;
        down=a*f-b*Up;eye=b*f+a*Up;
        float x0=500,y0=500,x1=-500,y1=-500;
        int count=rig.pieces.Count;
        for(int i=0;i<count;i++){
            ref var s=ref stamps[i];s=new Conic(rig.pieces[i],right,down,eye);
            x0=Min(x0,s.X-s.Rx);x1=Max(x1,s.X+s.Rx);
            y0=Min(y0,s.Y-s.Ry);y1=Max(y1,s.Y+s.Ry);
        }
        cx=.5f*(x0+x1);cy=.5f*(y0+y1);
        // Keep the apparent size steady when the tail turns end-on.
        float preferred=Min(w,h)*.84f/(rig==poses[2]?79f:94f);
        float scale=Min(preferred,Min(.88f*w/(x1-x0),.84f*h/(y1-y0)));
        cy+=h/scale*(rig==poses[2]?-.052f:.018f);
        if(rig==poses[2])cx+=Min(w,h)/scale*.064f;
        if(detailWeight>0){
            var frame=first!.Frame(w,h);
            if(detailBlend>0)frame=V.Lerp(frame,second!.Frame(w,h),detailBlend);
            var camera=V.Lerp(new(cx,cy,scale),frame,detailWeight);
            cx=camera.X;cy=camera.Y;scale=camera.Z;
        }
        units=1/scale;Scale=scale/samples;
        for(int i=0;i<count;i++)stamps[i].Place(cx,cy,scale,w,h);
        Parallel.For(0,(h+31)/32,block=>{
            int y0=block*32,y1=Math.Min(h,y0+32);
            Array.Fill(z,-1000f,y0*w,(y1-y0)*w);
            for(int i=0;i<count;i++){
                ref readonly var s=ref stamps[i];
                int end=Math.Min(y1-1,s.Bottom);
                for(int y=Math.Max(y0,s.Top);y<=end;y++){
                    float b=y-s.Y,dc=1-s.C*b*b,db=s.B*b,zc=s.Z+s.My*b;
                    int row=y*w;
                    int x=s.Left;
                    if(System.Runtime.Intrinsics.X86.Avx2.IsSupported){
                        // Evaluate each lane from the original integer x to preserve scalar rounding.

                        var fill=0x0101010101010101ul*(byte)s.Id;
                        for(;x<=s.Right-7;x+=8){
                            var a=Vector256.Create((float)x)+Vector256<float>.Indices-Vector256.Create(s.X);
                            var disc=Vector256.Create(dc)-a*(Vector256.Create(s.A)*a+Vector256.Create(db));
                            var front=Vector256.GreaterThanOrEqual(disc,Vector256<float>.Zero);
                            if(front==Vector256<float>.Zero)continue;
                            var depth=Vector256.Create(zc)+Vector256.Create(s.Mx)*a+Vector256.Create(s.H)*Vector256.Sqrt(disc&front);
                            ref float target=ref z[row+x];
                            var old=Vector256.LoadUnsafe(ref target);
                            var wins=front&Vector256.GreaterThan(depth,old);
                            if(wins==Vector256<float>.Zero)continue;
                            Vector256.StoreUnsafe(Vector256.ConditionalSelect(wins,depth,old),ref target);
                            var pair=Sse2.PackSignedSaturate(wins.AsInt32().GetLower(),wins.AsInt32().GetUpper());
                            ulong mask=Sse2.PackSignedSaturate(pair,pair).AsUInt64().ToScalar();
                            ref var tag=ref ids[row+x];
                            var before=Unsafe.ReadUnaligned<ulong>(ref tag);
                            Unsafe.WriteUnaligned(ref tag,(before&~mask)|(fill&mask));
                        }
                    }
                    for(;x<=s.Right;x++){
                        float a=x-s.X,disc=dc-a*(s.A*a+db);
                        if(disc<0)continue;
                        float depth=zc+s.Mx*a+s.H*Sqrt(disc);
                        int idx=row+x;
                        if(depth<=z[idx])continue;
                        z[idx]=depth;ids[idx]=(byte)s.Id;
                    }
                }
            }
        });
    }
    bool disposed;
    public void Dispose(){
        if(disposed)return;
        disposed=true;moving?.Dispose();resting?.Dispose();image?.Dispose();image=null;
        z=[];ids=[];colors=[];brushes=null;pattern=null;
    }
int pupil;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Sat(float v)=>Min(1,Max(0,v));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int RGB(float r,float g,float b)=>
       (int)Math.Clamp(r+.5f,0,255)<<16|(int)Math.Clamp(g+.5f,0,255)<<8|(int)Math.Clamp(b+.5f,0,255);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Mix(int x,int y,float a){
        int t=(int)(a*256),s=256-t;
        return (((x&0xff00ff)*s+(y&0xff00ff)*t)>>8&0xff00ff)|
               (((x&0xff00)*s+(y&0xff00)*t)>>8&0xff00);
    }
    readonly record struct Shadow(float X,float Y,float InvX,float InvY){
        internal float Depth(float x,float y){
            float u=(x-X)*InvX,v=(y-Y)*InvY;
            float t=Max(0,1-u*u-v*v);return t*t*t;
        }
    }
    readonly Shadow[] shadows=new Shadow[5];
    float shadowTop,shadowBottom,shadowVisibility;
    void PlaceShadows(Rig rig){
        float k=Abs(V.Dot(Up,eye));
        Shadow Under(V pos,float rx,float ry){
            pos-=V.Dot(pos,Up)*Up;
            return new((V.Dot(pos,right)-cx)/units+w*.5f,(V.Dot(pos,down)-cy)/units+h*.5f,
                       units/rx,units/(ry*Max(.24f,k)));
        }
        shadows[0]=Under(rig.Core,39,43);
        for(int i=1;i<=4;i++)shadows[i]=Under(rig.centers[8+i*6],15,16);
        shadowTop=h;shadowBottom=0;
        foreach(var shadow in shadows){
            shadowTop=Min(shadowTop,shadow.Y-1/shadow.InvY);
            shadowBottom=Max(shadowBottom,shadow.Y+1/shadow.InvY);
        }
        shadowVisibility=Sat(((float)pitch+5)*.12f);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint Back(int x,int y){
        if(detailWeight<=0)return SoftShadow(x,y);
        float dx=cx+(x+.5f-w*.5f)*units,dy=cy+(y+.5f-h*.5f)*units;
        float a=first!.Shadow(dx,dy);
        if(detailBlend>0)a+=(second!.Shadow(dx,dy)-a)*detailBlend;
        if(detailWeight<1)a+=((SoftShadow(x,y)>>24)-a)*(1-detailWeight);
        return ((uint)(a+.5f))<<24;
    }
    uint SoftShadow(int x,int y){
        if(y<shadowTop||y>shadowBottom||shadowVisibility==0)return 0;
        int alpha=(int)(shadows[0].Depth(x,y)*28);
        for(int i=1;i<5;i++)alpha+=(int)(shadows[i].Depth(x,y)*19);
        alpha=(int)(Math.Min(115,alpha)*shadowVisibility);
        return (uint)(alpha<<24|alpha/9<<16|alpha/7<<8|alpha/6);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Square(float v)=>v*v;
    unsafe void Paint(Rig rig,Pattern p){
        PlaceShadows(rig);
        pupil=p.BuiltIn?(Coats.Tabby(p.Base)?Coats.For(p.Base).Pupil:p.Ink[0]):0x18131c;
        var bits=image!.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,image.PixelFormat);
        try{
            Parallel.For(0,(height+11)/12,block=>{
                int end=Math.Min(height,block*12+12);
                for(int y=block*12;y<end;y++){
                    var dst=(uint*)((byte*)bits.Scan0+y*bits.Stride);
                    int idx=y*width;
                    if(samples==1){
                        for(int x=0;x<width;x++)dst[x]=Pixel(x,y,out colors[idx+x]);
                    }else for(int x=0;x<width;x++){
                        int u=2*x,v=2*y;
                        uint a=Pixel(u,v,out _),b=Pixel(u+1,v,out _),c=Pixel(u,v+1,out _),d=Pixel(u+1,v+1,out colors[idx+x]);
                        const uint rb=0x00ff00ff;
                        uint br=((a&rb)+(b&rb)+(c&rb)+(d&rb)+0x20002)>>2;
                        uint ag=(((a>>8)&rb)+((b>>8)&rb)+((c>>8)&rb)+((d>>8)&rb)+0x20002)>>2;
                        dst[x]=(br&rb)|((ag&rb)<<8);
                    }
                }
            });
        }finally{image.UnlockBits(bits);}
        if(pose==2)DrawSleep(p);
    }
    void DrawSleep(Pattern p){
        // These are a screen-space accent, never part of the paintable rig.
        using var g=Graphics.FromImage(image!);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        // The three letters rise from the head in camera units. Following
        // the head keeps the same spacing even at the back of the turn.
        float u=Scale/1.16f;
        V head=poses[2]!.Head;
        float x=width*.5f+(V.Dot(head,right)-cx)*Scale;
        float y=height*.5f+(V.Dot(head,down)-cy)*Scale;
        for(int i=0;i<3;i++){
            g.ResetTransform();
            g.TranslateTransform(x+(24.1f+i*4.8f)*u,y-(28.6f+10.0f*i+1.05f*i*i)*u);
            g.RotateTransform(-6*i);
            float s=u*(6.15f+2.65f*i);
            PointF[] line=[new(-s*.45f,-s*.5f),new(s*.45f,-s*.5f),new(-s*.45f,s*.5f),new(s*.45f,s*.5f)];
            for(int j=0;j<2;j++){
                int rgb=j==0?p.Ink[4]:0x191822;
                using var pen=new Pen(Color.FromArgb(unchecked((int)0xff000000)|rgb),Max(1,u*(j==0?5.1f:2.35f)));
                pen.LineJoin=System.Drawing.Drawing2D.LineJoin.Round;
                pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
                g.DrawLines(pen,line);
            }
        }
    }
}

