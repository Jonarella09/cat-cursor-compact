using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static System.Math;

internal sealed partial class FurSurface : IDisposable
{
    const int N=Renderer.Size,Size=N*N,Stride=1408,Count=Atlas.Total+64*28+32*24;
    const int Poses=Count+3136*12+1280*2;
    readonly SafeFileHandle file;
    SafeFileHandle? fineRig;
    CoatMap? detailMap;
    PaintPlan? plan;
    readonly byte[] record=new byte[Stride];
    readonly float[] depth=new float[Size];
    readonly byte[] owner=new byte[Size];
    readonly int[] colors=new int[Size];
    readonly float[] data=new float[692];
    internal readonly uint[] Source=new uint[Size];
    readonly CoatMap? map;
    internal FramePool? Pool;
    bool projected,simpleFill;
    int lastKey,lastVariant,lastX,lastY;
    Pattern pattern=null!;
    BrushMap? brushes;
    internal void Set(Pattern p){
        pattern=p;simpleFill=p.MapOnly;brushes=p.Marks.Length==0?null:new BrushMap(p.Marks);
        map?.Set(p,brushes);detailMap?.Set(p,brushes);Pool?.Reset();
        plan?.Dispose();plan=null;
    }
    internal FurSurface(Coat id,Pattern? draft=null,bool transient=false)
    {

        file=File.OpenHandle(Path.Combine(AppContext.BaseDirectory,"Markings.rig"),FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
        try{
            Span<byte> header=stackalloc byte[16];Read(0,header);
            if(!header[..4].SequenceEqual("RIG1"u8)||BitConverter.ToInt32(header[4..])!=Stride||
                BitConverter.ToInt32(header[8..])!=Count||BitConverter.ToInt32(header[12..])!=Poses||
                RandomAccess.GetLength(file)!=16L+Poses*Stride)throw new InvalidDataException("Incorrect markings file.");
            map=CoatMap.Open();
            Set(draft??(id==Coat.Custom?Pattern.Load():Pattern.Default(id)));
            if(id==Coat.Custom&&!transient)OpenPlan();
        }catch{file.Dispose();map?.Dispose();throw;}
    }
    void Read(int offset,Span<byte> target,SafeFileHandle? rig=null){
        while(!target.IsEmpty){
            int n=RandomAccess.Read(rig??file,target,offset);
            if(n<=0)throw new EndOfStreamException();
            target=target[n..];offset+=n;
        }
    }
    public void Dispose(){file.Dispose();map?.Dispose();fineRig?.Dispose();detailMap?.Dispose();plan?.Dispose();}
    // Reuse the tabby pose's original edge, stripe and eye coverage. Opaque
    // materials use reserved transparent RGB codes only in the private scratch
    // canvas. The final pixels retain their original alpha and shadow coverage.
    internal static void Materials(Span<uint> lut)
    {
        ReadOnlySpan<Vector3> target=[new(246,246,243),new(197,95,20),new(180,82,15),new(255,243,214),
            new(29,13,4),new(74,31,6),new(107,20,32)];
        Vector3 fur=new(238,142,53);
        foreach(ref uint pixel in lut){
            if((pixel>>24)!=255)continue;
            Vector3 rgb=new((pixel>>16)&255,(pixel>>8)&255,pixel&255);
            if(rgb.X-rgb.Z<5){
                if(rgb.Z>=235&&rgb.X<251)pixel=0x01ff00;
                continue;
            }
            float best=580;
            int id=0,coverage=0;
            for(int i=0;i<target.Length;i++){
                var v=target[i]-fur;
                float t=Clamp(Vector3.Dot(rgb-fur,v)/v.LengthSquared(),0,1);
                float error=(rgb-fur-v*t).LengthSquared();
                if(error<best){best=error;id=i+1;coverage=(int)(t*255+.5f);}
            }
            // Along the tail and cheek the sticker often touches a stripe.
            // Their blend must never be interpreted as an iris highlight.
            for(int j=1;j<=2;j++){
                var dir=target[0]-target[j];
                float t=Clamp(Vector3.Dot(rgb-target[j],dir)/dir.LengthSquared(),0,1);
                float error=(rgb-target[j]-dir*t).LengthSquared();
                if(error<best){best=error;id=1;coverage=(int)(255*t+.5f);}
            }
            // Anti-aliasing along the pupil/iris boundary has no orange underneath.
            var line=target[3]-target[4];
            float q=Clamp(Vector3.Dot(rgb-target[4],line)/line.LengthSquared(),0,1);
            if((rgb-target[4]-line*q).LengthSquared()<best){
                id=8;coverage=(int)(255*q+.5f);
            }
            if(id==3){
                if(rgb.X>=197){id=2;coverage=Clamp((int)((238-rgb.X)*6.22f),0,255);}
                else coverage=Clamp((int)((197-rgb.X)*15),0,255);
            }
            if(id!=0)pixel=(uint)((id<<16)|(coverage<<8));
        }
    }

    // The cursor rig has discrete ear slices. Project a continuous inner
    // panel along their centerline instead of sampling the depth in gaps.
    // Only needed by the offline map builder and the missing-map fallback.
    Vector3 EarPoint(int part,int x,int y){
        int first=part==7?47:54;
        Vector3 tip=centers[first],basePoint=centers[first+5];
        var front=new Vector2(hx.Z,hy.Z);
        var origin=new Vector2(tip.X,tip.Y)+front*1.2f;
        var axis=new Vector2(basePoint.X,basePoint.Y)+front*3.7f-origin;
        float span=axis.LengthSquared();
        if(hz.Z<=0||span<9)return default;
        var local=new Vector2(localX[x],localY[y])-origin;
        float progress=Math.Clamp(Vector2.Dot(local,axis)/span,0,1);
        float across=(local.X*axis.Y-local.Y*axis.X)/MathF.Sqrt(span);
        float width=Math.Clamp(hz.Z*1.15f,0.03f,1);
        return new(across/width,progress*25,2);
    }
    int originX,originY;
    const float S=1.16f;
    Vector3 Center(int index){
        int n=index*11;return new(data[n],data[n+1],data[n+2]);
    }
    Vector3 hx,hy,hz,bx,by,bz,core;
    Vector3 Axis(int i)=>new(data[i],data[i+3],data[i+6]);
    // The projection is orthographic. For each ellipsoid, solve only scanlines
    // in its bounding box, keeping the frontmost surface point at each pixel.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    void Project(int key,int variant,int dx,int dy){
        int index=variant>=16?Count+3136*12+(key-1856)*2+(variant>>4)-1:
            variant!=0?Count+key*12+variant-1:key;
        if(key>=Count){
            if(key>=FineBank.End||variant!=0)throw new InvalidDataException("Unknown detail pose");
            fineRig??=File.OpenHandle(Path.Combine(AppContext.BaseDirectory,"Fine.rig"),FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.RandomAccess);
            Read(16+Stride*(key-Count),record,fineRig);
        }else{
            if((uint)index>=Poses)throw new InvalidDataException("Unknown coat pose");
            Read(16+Stride*index,record);
        }
        var values=MemoryMarshal.Cast<byte,Half>(record);
        for(int i=0;i<data.Length;i++)data[i]=(float)values[i];
        originX=90-dx;originY=90-dy;PrepareLocal();
        // Paint still consults owner in gaps. Reset only the depth buffer.
        Array.Fill(depth,-999f);
        var d=data;
        const int lanes=8;
        Span<(Vector<float> A,Vector<float> AL,Vector<float> MXA,Vector<int> Inside)> columns=
            stackalloc (Vector<float>,Vector<float>,Vector<float>,Vector<int>)[N/lanes];
        for(int part=0;part<61;part++){
            if(part is 53 or 60)continue;
            int k=part*11;
            float cx=d[k]*S+originX-.5f,cy=d[k+1]*S+originY-.5f,cz=d[k+2];
            float rx=d[k+3]*S,ry=d[k+4]*S;
            int left=Clamp((int)(cx-rx-1),0,N-1),right=Clamp((int)(cx+rx+1),0,N-1);
            int top=Clamp((int)(cy-ry-1),0,N-1),bottom=Clamp((int)(cy+ry+1),0,N-1);
            float l=d[k+5]/(S*S),r=d[k+6]/(S*S),e=d[k+7]/(S*S);
            float mx=d[k+8]/S,my=d[k+9]/S,height=d[k+10];
            int width=right-left+1;
            if(width<=0)continue;
            int blocks=(width+lanes-1)/lanes;
            if(System.Runtime.Intrinsics.X86.Avx2.IsSupported&&Vector<float>.Count==lanes&&blocks<=columns.Length){
                // Shift the padded interval left at the right edge. Every load
                // and store stays on this scanline, including the last block.
                int first=Min(left,N-blocks*lanes);
                var active=columns[..blocks];
                for(int j=0;j<blocks;j++){
                    var x=new Vector<float>(first+j*lanes)+Vector<float>.Indices;
                    var a=x-new Vector<float>(cx);
                    var inside=Vector.GreaterThanOrEqual(x,new Vector<float>(left))&
                               Vector.LessThanOrEqual(x,new Vector<float>(right));
                    active[j]=(a,a*new Vector<float>(l),new Vector<float>(mx)*a,inside);
                }
                ulong ids=0x0101010101010101UL*(byte)part;
                var high=new Vector<float>(height);
                for(int y=top;y<=bottom;y++){
                    float b=y-cy;
                    var h=new Vector<float>(1-b*b*e);
                    var m=new Vector<float>(r*b);
                    var z=new Vector<float>(cz+my*b);
                    int ix=y*N+first;
                    foreach(ref readonly var col in active){
                        var t=h-col.A*(col.AL+m);
                        var front=Vector.GreaterThanOrEqual(t,Vector<float>.Zero);
                        var lift=high*Vector.SquareRoot(t&Vector.AsVectorSingle(front));
                        var f=z+col.MXA+Vector.ConditionalSelect(front,lift,new Vector<float>(-30f));
                        ref float dst=ref depth[ix];
                        var old=Vector.LoadUnsafe(ref dst);
                        var wins=col.Inside&~Vector.LessThan(t,new Vector<float>(-.18f))&Vector.GreaterThan(f,old);
                        if(wins!=Vector<int>.Zero){
                            Vector.StoreUnsafe(Vector.ConditionalSelect(wins,f,old),ref dst);
                            StoreOwners(ref owner[ix],wins,ids);
                        }
                        ix+=lanes;
                    }
                }
                continue;
            }
            for(int y=top;y<=bottom;y++){
                float b=y-cy,h=1-b*b*e,m=r*b,z=cz+my*b;
                int row=y*N;
                for(int x=left;x<=right;x++){
                    float a=x-cx,t=h-a*(a*l+m);
                    if(t<-.18f)continue;
                    float f=z+mx*a+(t>=0?height*MathF.Sqrt(t):-30f);
                    int ix=row+x;
                    if(f>depth[ix]){depth[ix]=f;owner[ix]=(byte)part;}
                }
            }
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static void StoreOwners(ref byte dst,Vector<int> wins,ulong ids){
        // Pack eight 0/-1 comparison results into one byte mask per pixel.
        var bits=System.Runtime.Intrinsics.Vector256.AsVector256(wins);
        var shorts=System.Runtime.Intrinsics.X86.Sse2.PackSignedSaturate(
            System.Runtime.Intrinsics.Vector256.GetLower(bits),System.Runtime.Intrinsics.Vector256.GetUpper(bits));
        var bytes=System.Runtime.Intrinsics.X86.Sse2.PackSignedSaturate(shorts,shorts);
        ulong mask=System.Runtime.Intrinsics.Vector128.ToScalar(System.Runtime.Intrinsics.Vector128.AsUInt64(bytes));
        ulong old=System.Runtime.CompilerServices.Unsafe.ReadUnaligned<ulong>(ref dst);
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(ref dst,(old&~mask)|(ids&mask));
    }


    readonly float[] localX=new float[N],localY=new float[N];
    readonly Vector3[] centers=new Vector3[61],directions=new Vector3[61];
    readonly float[] lengths=new float[61];
    static readonly byte[] parts=Enumerable.Range(0,61).Select(n=>(byte)(n<9?0:n<=32?1+(n-9)/6:n<=45?5:n==46?6:n<=52?7:8)).ToArray();
    static readonly int[] starts=[0,9,15,21,27,33,46,47,54];
    void PrepareLocal(){
        hx=Axis(671);hy=Axis(672);hz=Axis(673);bx=Axis(680);by=Axis(681);bz=Axis(682);
        core=new(data[689],data[690],data[691]);
        for(int i=0;i<N;i++){localX[i]=(i+.5f-originX)/S;localY[i]=(i+.5f-originY)/S;}
        for(int i=0;i<61;i++)centers[i]=Center(i);
        for(int n=9;n<60;n++){
            int part=parts[n],first=starts[part],last=first+(part==5?12:5);
            var v=centers[Min(last,n+1)]-centers[Max(first,n-1)];
            directions[n]=v;lengths[n]=Max(.1f,v.LengthSquared());
        }
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    int Coordinate(int i,int x,int y,out Vector3 point){
        int n=owner[i];
        if(depth[i]< -500){
            // Fill the narrow bridges between adjacent projected ellipsoids.
            int original=i;
            for(int k=1;k<6&&depth[i]< -500;k++){
                if(x>=k&&depth[original-k]>=-500)i=original-k;
                else if(x<N-k&&depth[original+k]>=-500)i=original+k;
                else if(y>=k&&depth[original-N*k]>=-500)i=original-N*k;
                else if(y<N-k&&depth[original+N*k]>=-500)i=original+N*k;
            }
            if(depth[i]< -500){point=default;return 0;}
            n=owner[i];
        }
        var v=new Vector3(localX[x],localY[y],depth[i]);
        var c=centers[n];
        if(v.Z<c.Z-18)v.Z=c.Z;
        if(n==46){var a=v-c;point=hx*a.X+hy*a.Y+hz*a.Z;return 6;}
        if(n<9){
            var a=v-core;point=bx*a.X+by*a.Y+bz*a.Z;
            return 0;
        }
        // Use distance along each articulated chain so socks and tail bands
        // bend around the joint instead of sliding with the world position.
        int part=parts[n],start=starts[part];
        int stop=start+(part==5?12:5);
        Vector3 along=directions[n];
        float t=Clamp(Vector3.Dot(v-c,along)/lengths[n]*(n==start||n==stop?1:2),-.5f,.5f);
        point=new(0,(n-start+t)*(part==5?4:5),0);
        return part;
    }
    internal bool Pick(int x,int y,float radius,int color,out Spot spot){
        spot=default;
        if((uint)x>=N||(uint)y>=N||colors[x+y*N]<0)return false;
        if(!projected){Project(lastKey,lastVariant,lastX,lastY);projected=true;}
        int part=Coordinate(y*N+x,x,y,out var v);
        spot=new(part,v.X,v.Y,v.Z,radius,color);
        return spot.Valid;
    }

    bool ExpandRegions(int key,int index){
        if(key<Count)return map!=null&&map.Expand(index,colors);
        if(detailMap==null){detailMap=CoatMap.Open(true);detailMap?.Set(pattern,brushes);}
        return detailMap!=null&&detailMap.Expand(key-Count,colors);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static int Mix(int a,int b,int q){
        int r=256-q;
        return (int)((((uint)(a&0xff00ff)*(uint)r+(uint)(b&0xff00ff)*(uint)q)>>8)&0xff00ff)
            |(((a&0xff00)*r+(b&0xff00)*q)>>8&0xff00);
    }
    static int Neighbor(int c,int fallback)=>c<0?fallback:c&0xffffff;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    internal void Paint(int key,int variant,int dx,int dy,Rectangle bounds,Span<uint> dst)
    {
        int index=variant>=16?Count+3136*12+(key-1856)*2+(variant>>4)-1:variant!=0?Count+key*12+variant-1:key;
        bool mapped=ExpandRegions(key,index);
        bool compiled=mapped&&(simpleFill||plan!=null&&plan.Apply(key>=Count?Poses+key-Count:index,colors));
        lastKey=key;lastVariant=variant;lastX=dx;lastY=dy;
        projected=!mapped||brushes!=null&&!compiled;
        if(projected)Project(key,variant,dx,dy);
        var src=Source;
        var ink=pattern.Ink;
        var style=pattern.Base;
        var cache=colors;
        if(!mapped)Array.Fill(cache,-1);
        src.AsSpan().CopyTo(dst);
        int edge=ink[4];
        int t=bounds.Top,end=bounds.Bottom,l=bounds.Left,r=bounds.Right;
        if(pattern.BuiltIn){
            PaintOriginal(bounds,dst,mapped,compiled);
            return;
        }
        if(mapped&&brushes!=null&&!compiled){
            for(int y=t;y<end;y++)for(int x=l;x<r;x++){
                int i=y*N+x,c=cache[i];
                if(c<(1<<25))continue;
                int part=Coordinate(i,x,y,out Vector3 point);
                cache[i]=(c&0x1000000)|brushes.Lookup(part,point,c&0xffffff);
            }
        }else if(!mapped)for(int y=t;y<end;y++)for(int x=l;x<r;x++){
            int i=y*N+x;
            uint pixel=src[i];
            if(pixel==0||(pixel>>24)!=0||pixel==0x01ff00)continue;
            int part=Coordinate(i,x,y,out Vector3 point);
            int zone=Patches.Zone(style,part,part>=7&&style==Coat.Tora?EarPoint(part,x,y):point);
            int color=ink[zone];
            if(brushes!=null)color=brushes.Lookup(part,point,color);
            cache[i]=color|((depth[i]>=-500&&owner[i]==46)?1<<24:0);
        }
        bool ginger=style is Coat.Tora or Coat.Marmalade;
        bool plainStripes=!ginger&&style!=Coat.Tortie;
        bool safeBorder=t>0&&l>0&&r<N&&end<N;
        for(int y=t;y<end;y++)for(int x=l;x<r;x++){
            int i=y*N+x;uint p=src[i];
            if(p==0)continue;
            int c=cache[i];
            if(c<0){
                if(p==0x01ff00){dst[i]=0xff000000u|(uint)edge;continue;}
                uint a=p>>24;
                if(a>0&&a<255&&(p&255)>2&&Abs((int)(p&255)-(int)(p>>16&255))<=4){
                    int q=Min((int)a,(int)(p>>16&255)*256/246);
                    dst[i]=(a<<24)|(uint)Mix(0,edge,q);
                }
                continue;
            }
            int current=c;
            bool head=(c&0x1000000)!=0;
            c&=0xffffff;
            if(safeBorder||x>0&&x<N-1&&y>0&&y<N-1){
                int u=cache[i-N],b=cache[i+N],a=cache[i-1],w=cache[i+1];
                if(((u^current)|(b^current)|(a^current)|(w^current))!=0){
                    u=Neighbor(u,c);b=Neighbor(b,c);a=Neighbor(a,c);w=Neighbor(w,c);
                    c=Mix(c,Mix(Mix(u,b,128),Mix(a,w,128),128),106);
                }
            }
            if(p==0x10000||(p>>16)==2&&plainStripes){
                dst[i]=0xff000000u|(uint)c;continue;
            }
            int coverage=(int)((p>>8)&255);if(coverage==255)coverage++;
            int material=(int)(p>>16);
            if(material>=4&&!head&&material!=7){
                if(material==8){material=1;}else if(coverage<90){coverage/=3;material=3;}
            }
            int result=material switch{
                1=>Mix(c,edge,coverage),
                2=>ginger&&(cache[i]&0xffffff)==ink[0]?
                    (style==Coat.Tora?Mix(c,0x873e1c,coverage/4):Mix(c,ink[2],coverage)):
                    style==Coat.Tortie?Mix(c,0x251520,coverage/5):c,
                3=>Mix(c,(cache[i]&0xffffff)==ink[0]&&style==Coat.Tuxedo?ink[2]:0x291f29,coverage/2),
                4=>Mix(c,ink[3],coverage),5 or 6=>Mix(c,0x18131c,coverage),
                7=>Mix(c,0x96243b,coverage),8=>Mix(0x18131c,ink[3],coverage),
                _=>c
            };
            dst[i]=0xff000000u|(uint)result;
        }
    }
}
