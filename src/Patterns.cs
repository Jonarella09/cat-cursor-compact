using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

// The first three swatches are pigments. The last two are the iris and sticker.
internal sealed record Pattern([property:JsonRequired] Coat Base,[property:JsonRequired] int[] Ink,[property:JsonRequired] Spot[] Marks)
{
    internal static readonly Coat[] LegacyTemplates=[Coat.Tuxedo,Coat.Calico,Coat.SealPoint,Coat.Cow,Coat.Marmalade,Coat.Tortie];
    internal static readonly Coat[] Templates=[..LegacyTemplates,Coat.Tora];
    internal bool BuiltIn=>!Coats.Patterned(Base);
    internal const int Limit=4096;
    internal static Pattern OpeningCoat(Coat coat)=>coat==Coat.Custom?Load():Default(coat);
    static Pattern FromPalette(Coat id){
        var c=Coats.For(id);
        return new(id,[c.Fur,c.Stripe,c.Seam,c.Eye,c.Edge],[]);
    }
    // Native eyes may use exactly the same ink as the base coat. Retain
    // the geometric eye mask whenever a native head is filled.
    internal bool MapOnly=>Marks.Length!=0&&Marks.All(m=>m.Fill&&(!BuiltIn||m.Part!=6));
    internal static string Location=>Path.Combine(AppContext.BaseDirectory,"My cat.json");
    internal static Pattern Default(Coat id)=>id switch {
        Coat.Tuxedo=>new(id,[0x20212c,0xfff8e9,0x797882,0xffd765,0xfff9f1],[]),
        Coat.Calico=>new(id,[0xfff5e5,0x34303a,0xe88137,0x7ceac4,0x58444a],[]),
        Coat.SealPoint=>new(id,[0xf1d6b1,0x473136,0x966854,0x74deff,0xfff7e2],[]),
        Coat.Cow=>new(id,[0xfffdf5,0x292931,0x514953,0xffcf6c,0x575164],[]),
        Coat.Tora=>new(id,[0xe7a369,0xfffcf5,0xd67e77,0xffba50,0x694438],[]),
        Coat.Marmalade=>new(id,[0xf19443,0xfff9eb,0xb95018,0xcaef86,0x824833],[]),
        Coat.Tortie=>new(id,[0x342833,0xe48841,0xad5140,0xc2f398,0xffefda],[]),
        _ when !Coats.Patterned(id)&&Enum.IsDefined(id)=>FromPalette(id),
        _=>Default(Coat.Calico)
    };
    internal bool Valid=>Base!=Coat.Custom&&Enum.IsDefined(Base)&&Ink is {Length:5}&&Marks is {Length:<=Limit}
        &&Ink.All(c=>(uint)c<=0xffffff)&&Marks.All(m=>m.Valid);
    internal static Pattern Load(string? path=null){
        path??=Location;
        try{
            if(File.Exists(path)&&new FileInfo(path).Length<1024*1024){
                var p=JsonSerializer.Deserialize<Pattern>(File.ReadAllBytes(path));
                if(p?.Valid==true)return p;
            }
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){}
        return Default(Coat.Calico);
    }
    internal void Save(string? path=null){
        path??=Location;
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(this));File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
// Zero is meaningful for every field except Radius. Do not repair missing paint data
// by silently turning it into black paint at the origin. Old designs omit only Fill.
internal readonly record struct Spot(
    [property:JsonRequired] int Part,[property:JsonRequired] float X,[property:JsonRequired] float Y,
    [property:JsonRequired] float Z,[property:JsonRequired] float Radius,[property:JsonRequired] int Color,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]bool Fill=false)
{
    internal static Spot Whole(int part,int rgb)=>new(part,0,0,0,1,rgb,true);
    internal bool Valid=>(!Fill||(X==0&&Y==0&&Z==0&&Radius==1&&Color>=0))&&(uint)Part<=8&&Math.Abs(X)<128&&Math.Abs(Y)<128&&Math.Abs(Z)<128&&Radius>=1&&Radius<=20&&Color>=-1&&Color<=0xffffff;
}

// Brush centers are in body or head coordinates, with a separate length axis
// for each articulated limb. A small uniform grid limits work to nearby marks.
internal sealed class BrushMap
{
    readonly Layer?[] parts=new Layer?[9];
    readonly int[] bases=Enumerable.Repeat(-1,9).ToArray();
    internal bool SolidOnly {get;}
    internal int Base(int part)=>bases[part];
    const int Missing=-2;
    internal BrushMap(Spot[] marks){
        SolidOnly=true;
        foreach(var group in marks.GroupBy(m=>m.Part)){
            var list=group.ToArray();
            int last=Array.FindLastIndex(list,m=>m.Fill);
            if(last>=0)bases[group.Key]=list[last].Color;
            if(last+1<list.Length){
                parts[group.Key]=new Layer(list[(last+1)..]);SolidOnly=false;
            }
        }
    }
    internal bool Touches(int part)=>(uint)part<(uint)parts.Length&&(parts[part]!=null||bases[part]>=0);
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal int Lookup(int part,Vector3 v,int natural){
        if((uint)part>=(uint)parts.Length)return natural;
        var layer=parts[part];
        int c=layer==null?Missing:layer.Lookup(v,Missing);
        if(c==Missing){
            c=bases[part];
            if(c<0&&part==6&&layer!=null&&v.Y>13&&MathF.Abs(v.Z)<8&&MathF.Abs(MathF.Abs(v.X)-12)<6)
                c=AtRoot(layer,v);
        }
        return c<0?natural:c;
    }
    // The desktop rig exposes a small crescent of crown normally hidden
    // inside each ear. Extend matching paint only across that contact.
    // A deliberate eraser hit always wins over this fallback.
    int AtRoot(Layer crown,Vector3 v){
        int side=v.X>0?7:8;
        if(!Touches(side))return -1;
        int ear=parts[side]?.Lookup(new Vector3(0,23,0),Missing)??Missing;
        if(ear==Missing)ear=bases[side];
        if(ear<0)return -1;
        float dx=v.X<0?3.5f:-3.5f;
        ReadOnlySpan<Vector3> across=[new(dx,1,0),new(0,0,4),new(0,0,-4),new(dx,1,3),new(dx,1,-3),
            new(1.32f*dx,1,-1),new(dx,1,4.5f),new(dx,1,-4.5f),new(1.32f*dx,1,-3),new(1.32f*dx,1,3)];
        foreach(Vector3 offset in across)
            if(crown.Lookup(v+offset,Missing)==ear)return ear;
        return -1;
    }

    readonly record struct Sphere(Vector3 Center,float RadiusSquared,int Color);
    sealed class Layer
    {
        readonly Sphere[] paint;
        readonly int[] offsets=[];
        readonly ushort[] indices=[];
        readonly int x0,y0,z0,width,height,depth;
        readonly float scale;
        readonly bool linear;
        int Grid(float v)=>(int)MathF.Floor(v*scale);

        internal Layer(Spot[] marks){
            paint=new Sphere[marks.Length];
            Vector3 lo=new(float.PositiveInfinity),hi=new(float.NegativeInfinity);
            linear=true;
            scale=.25f;
            for(int i=0;i<marks.Length;i++){
                var m=marks[i];
                Vector3 center=new(m.X,m.Y,m.Z),r=new(m.Radius);
                paint[i]=new(center,m.Radius*m.Radius,m.Color);
                lo=Vector3.Min(lo,center-r);
                hi=Vector3.Max(hi,center+r);
                if(m.X!=0||m.Z!=0)linear=false;
                if(m.Radius>10)scale=.125f;
            }
            // A few exact tests cost less than indexing a grid.
            if(marks.Length<=3)return;
            // Keep the table compact even for widely scattered imported marks.
            var span=hi-lo;
            if(span.X>96||span.Y>96||span.Z>96)scale=.125f;
            // Socks and tail bands only need Y bins. Keep the full sphere
            // test even here, including when sampling away from the axis.
            if(linear)scale=1;
            x0=linear?0:Grid(lo.X);y0=Grid(lo.Y);z0=linear?0:Grid(lo.Z);
            width=linear?1:Grid(hi.X)-x0+1;
            height=Grid(hi.Y)-y0+1;
            depth=linear?1:Grid(hi.Z)-z0+1;
            offsets=new int[width*height*depth+1];

            // Count, then fill backwards from each bin's end. The write
            // cursors become start offsets, with the newest mark first.
            Index(marks,true);
            int total=0;
            for(int i=0;i<offsets.Length;i++)offsets[i]=total+=offsets[i];
            indices=new ushort[total]; // Pattern.Limit is 4096.
            Index(marks,false);
        }
        void Index(Spot[] marks,bool count){
            for(int i=0;i<marks.Length;i++){
                var m=marks[i];
                float r=m.Radius;
                int left=linear?0:Grid(m.X-r)-x0,right=linear?0:Grid(m.X+r)-x0;
                int front=linear?0:Grid(m.Z-r)-z0,back=linear?0:Grid(m.Z+r)-z0;
                int bottom=Grid(m.Y-r)-y0,top=Grid(m.Y+r)-y0;
                for(int z=front;z<=back;z++)
                for(int y=bottom;y<=top;y++){
                    int row=(z*height+y)*width;
                    for(int cell=row+left;cell<=row+right;cell++){
                        if(count)offsets[cell]++;
                        else indices[--offsets[cell]]=(ushort)i;
                    }
                }
            }
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal int Lookup(Vector3 v,int natural){
            var all=paint;
            if(all.Length<=3){
                for(int i=all.Length-1;i>=0;i--){
                    ref readonly var m=ref all[i];
                    if(Vector3.DistanceSquared(v,m.Center)<m.RadiusSquared)return m.Color;
                }
                return natural;
            }
            int cell=Grid(v.Y)-y0;
            if((uint)cell>=(uint)height)return natural;
            if(!linear){
                int x=Grid(v.X)-x0,z=Grid(v.Z)-z0;
                if((uint)x>=(uint)width||(uint)z>=(uint)depth)return natural;
                cell=(z*height+cell)*width+x;
            }
            int end=offsets[cell+1];
            for(int i=offsets[cell];i<end;i++){
                ref readonly var m=ref all[indices[i]];
                if(Vector3.DistanceSquared(v,m.Center)<m.RadiusSquared)return m.Color;
            }
            return natural;
        }
    }
}


internal static class Patches
{
    // The saved brush coordinate for an ear is one-dimensional. For the
    // inner ear only, also use the front and sides of its animated axis.
    // This keeps the pink on the inside as the head turns or the ear folds.
    internal static Vector3 EarPoint(Vector3 world,Vector3[] centers,int part,Vector3 brush,Vector3 hx,Vector3 hy,Vector3 hz){
        float t=Math.Clamp(brush.Y/5f,0,5);
        int i=Math.Min(4,(int)t),first=part==7?47:54;
        Vector3 a=world-Vector3.Lerp(centers[first+i],centers[first+i+1],t-i);
        Vector3 local=hx*a.X+hy*a.Y+hz*a.Z;
        return new(local.X,brush.Y,local.Z);
    }
    static bool Oval(float x,float y,float w,float h)=>x*x*(h*h)+y*y*(w*w)<w*w*h*h;
    // Positive x is the cat's left. Use both flanks independently and place
    // the patches on the animal's surface, even when the sprite turns over.
    internal static int Zone(Coat style,int part,Vector3 v)
    {
        float x=v.X,y=v.Y,z=v.Z;
        bool head=part==6,ear=part>=7,tail=part==5,leg=part>=1&&part<=4;
        if(style==Coat.Tora){
            // Tora has a pale ginger cap split by a crooked blaze. Keep the
            // bridge below the blaze warm and the lower cheeks cream.
            if(head){
                if(z>8){
                    float ax=MathF.Abs(x);
                    if(y< -5.9f-.047f*ax*ax&&y> -10.1f+.24f*ax*ax)return 2;
                    if(y<3&&Oval(x+.85f,y+4,5.6f,7.4f))return 0;
                    if(Oval(x-3.1f,y-5,3.3f,4.5f))return 1;
                }
                float ridge=x+.13f*y-.85f+.005f*(y-11)*(y-11);
                if(z> -8&&y>=-2&&MathF.Abs(ridge)<2.25f+MathF.Max(0,10-y)*.18f+MathF.Min(0,z)*.29f)return 1;
                float cheek=-1.7f+.004f*x*x+.05f*x;
                if(z>0)cheek+=MathF.Max(0,2.6f-.044f*(MathF.Abs(x)-12)*(MathF.Abs(x)-12));
                return y<cheek?1:0;
            }
            if(ear)return z>1.3f&&y>6&&y<21-.07f*x*x&&MathF.Abs(x)<.33f*(y-3)?2:0;
            if(tail)return 0;
            if(leg)return 1;
            // A broad white collar extends down the forelegs and chest.
            // Round the apron into the ginger saddle at the two flanks.
            float shoulder=8+.31f*y-.013f*x*x+.105f*x;
            float flank=-6.8f+.014f*(z+10)*(z+10)+.08f*x;
            return z>shoulder||y<flank?1:0;
        }
        if(style==Coat.Tuxedo||style==Coat.Marmalade){
            if(head){
                float mid=x+.13f*y;
                if(z>3&&(y< -6.0f+.012f*mid*mid||Oval(mid,y+7,12,7)||(MathF.Abs(mid)<4.4f-.36f*y&&y<8)))return 1;
                return 0;
            }
            if(ear)return 0;
            if(tail)return style==Coat.Marmalade&&y>46?1:0;
            if(leg)return y>(part<3?17:19)?1:0;
            // The seated rig folds the top of the shoulders forward in Z.
            // Keep the bib below the nape in local coordinates in every pose.
            if(z>13&&y<6-.30f*MathF.Abs(x)&&MathF.Abs(x)<10+(z-13)*.47f||y< -8&&z> -17)return 1;
            return 0;
        }
        if(style==Coat.SealPoint){
            if(head){
                if(y>9&&MathF.Abs(x)>7+(18-y)*.25f&&z<8)return 1;
                float q=x*x/460+(y+1)*(y+1)/234;
                return z<0||q>1.26f?0:q>1?2:1;
            }
            if(ear||tail)return 1;
            if(leg)return y>13?1:y>9?2:0;
            return 0;
        }
        bool cow=style==Coat.Cow,tortie=style==Coat.Tortie;
        if(ear)return part==7?(cow?1:2):1;
        if(head){
            if(y>12&&MathF.Abs(x)>6&&z<9)return x>0&&!cow?2:1;
            if(cow)return Oval(x+12,y-4,12,13)&&z> -9||Oval(x-18,y-13,14,8)||z< -15&&x>4?1:0;
            if(tortie){
                if(z>6&&x> -2+.24f*y&&x<10+.55f*y&&y> -11)return 1;
                if(Oval(x+18,y+8,9,7)||Oval(x-12,y-13,8,6))return 2;
                if(Oval(x+8,y-16,8,7)||z< -10&&x>13||Oval(x-14,y+12,5,5))return 1;
                return 0;
            }
            if(y< -7||z>7&&MathF.Abs(x+.85f+.14f*y)<MathF.Max(1,4.2f-.44f*y)&&y<12)return 0;
            if(x<0&&Oval(x+15,y-10,18,17))return 1;
            if(x>=0&&Oval(x-13,y-9,18,16))return 2;
            if(z<0&&y>1)return x<4?1:2;
            return 0;
        }
        if(tail){
            if(cow)return y>46?0:1;
            if(tortie)return y>46||y>19&&y<25?1:0;
            return y>37||y<14?1:2;
        }
        if(leg){
            if(tortie)return part==1&&y>18||part==4&&y<8?1:part==3&&y>9&&y<16?2:0;
            if(cow)return part==4&&y<10?1:0;
            return part==3&&y<9?2:0;
        }
        if(tortie){
            if(Oval(z-4,y-5-x*.3f,7,8)&&x>0||Oval(x+7,z+13,9,9)&&y>3||Oval(z+21,y+2,6,7))return 1;
            if(Oval(z+9,y-6,7,9)&&x>0||Oval(z-15,y+1,7,8)&&x<0||Oval(x-2,z-8,8,6)&&y>7)return 2;
            if(Oval(z+5,y-2,7,9)&&x<0||Oval(z-19,y-13,9,6))return 1;
            return 0;
        }
        if(cow)return Oval(z-10,y-8,10,12)&&x> -5||Oval(z+14,y-1,11,10)&&x>3||
            Oval(x+7,z+9,10,12)&&y>2||Oval(z-11,y+1,6,7)&&x< -5||Oval(z+22,y,9,7)?1:0;
        if(Oval(z-11,y-9+x*.17f,11,13)&&x> -4||Oval(z+16,y-5,12,11)&&x<1)return 1;
        if(Oval(z+12,y-5-x*.1f,13,14)&&x> -6||Oval(z-9,y-6,11,10)&&x<0)return 2;
        if(y>9&&z< -6)return 2;
        if(x>3&&Oval(z-1,y+4,5,5))return 1;
        return 0;
    }
}
