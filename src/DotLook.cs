using System.Buffers.Binary;
using System.Drawing.Imaging;

// All coordinates use the existing CUR directory. The hotspot sits on the
// centre pixel even for hollow shapes. A zero value retains the original art.
internal readonly record struct DotLook(long Packed){
    internal const int Message=0x8000+157;
    internal const int Ink=0x171927;
    // Use bit 36 as the high shape bit so every pre-existing setting stays intact.
    internal const int ShapeCount=12;
    internal int Shape=>(int)((Packed&7)|((Packed>>33)&8));
    internal int Outline=>(int)(Packed>>3&7);
    internal int Diameter=>(int)(Packed>>6&31)^7;
    internal int OutlineColor=>(int)(Packed>>11&0xffffff)^Ink;
    internal bool Pulse=>(Packed&(1L<<35))!=0;
    internal bool Valid=>(ulong)Packed<(1UL<<37)&&Shape<ShapeCount&&Outline<5&&Diameter is >=4 and <=20;
    internal bool Classic=>Shape==0&&Outline==0&&Diameter==7;
    internal static DotLook Create(int shape,int outline,int diameter,int outlineColor=Ink,bool pulse=false){
        if((uint)shape>=ShapeCount||(uint)outline>4||diameter is <4 or >20||(uint)outlineColor>0xffffff)
            throw new ArgumentOutOfRangeException();
        return new((long)(uint)(shape&7)|((long)(shape>>3)<<36)|((long)outline<<3)|((long)(diameter^7)<<6)|((long)(outlineColor^Ink)<<11)|(pulse?1L<<35:0));
    }
    static readonly int[] Widths=[32,40,48,56,64,72,80,96,128];
    internal static int Width(int index)=>Widths[index];

    // Signed distance in 96-DPI pixels. The outlines follow the contour
    // without shifting the pointer. Preserve the open centre on rings.
    static double Length(double x,double y)=>Math.Sqrt(x*x+y*y);
    // Fold around a ray, then measure the distance to a single edge.
    static double Star(double x,double y,double r,int count,double inset){
        double half=Math.PI/count, angle=Math.Abs(Math.IEEERemainder(Math.Atan2(x,-y),2*half));
        double len=Length(x,y),u=len*Math.Sin(angle),v=len*Math.Cos(angle)-r;
        double dx=r*inset*Math.Sin(half),dy=r*(inset*Math.Cos(half)-1);
        double f=Math.Clamp((u*dx+v*dy)/(dx*dx+dy*dy),0,1);
        return Math.CopySign(Length(u-dx*f,v-dy*f),dx*v-dy*u);
    }
    static double Motif(int shape,double x,double y){
        switch(shape){
          case 6: // Four toes and a lobed pad
            double toes=Math.Min(Length((x-.268)*1.17,(y+.66)*.90)-.238,
                                 Length((x-.77)*1.11,(y+.252)*.89)-.20);
            double pad=Math.Min(Length(x,(y-.29)*.91)-.474,Length(x-.321,y-.51)-.358);
            return Math.Min(pad,toes);
          case 7:
            return Math.Min(Length(x-.403,y+.275)-.533,Math.Max(-y-.275,(x+y-.88)*.70710678));
          case 8:return Star(x,y,1,5,.501);
          case 9:return Star(x,y,1,4,.356);
          case 10:
            double ear=Math.Max(Math.Max((.125-x-y*.75)*.8, x-.83),y+.06);
            ear=Math.Max(ear,-y-.82);
            return Math.Min(Length(x,(y-.095)*1.195)-.923,ear);
          default:
            double dy=Math.Abs(y);
            return Math.Min(Length(x,dy)-.47,Math.Min(Length(x-.586,dy),Length(x,dy-.586))-.375);
        }
    }
    double Distance(double x,double y){
        double r=Diameter*.5;
        if(Shape>=6)return r*Motif(Shape,Math.Abs(x)/r,y/r);
        x=Math.Abs(x);y=Math.Abs(y);
        double d=Math.Sqrt(x*x+y*y),a=Math.Min(x,y),b=Math.Max(x,y);
        return Shape switch{
            1=>Math.Abs(d-r*.76)-r*.24,
            2=>Math.Max(a-Math.Max(.75,r*.24),b-r),
            3=>(a+b-r)*.70710678118,
            4=>b-r,
            5=>Math.Min(d-Math.Max(.55,r*.12),Math.Max(a-Math.Max(.49,r*.1),Math.Max(b-r,r*.54-b))),
            _=>d-r
        };
    }
    internal int Pixel(int rgb,int x,int y,int width){
        double unit=32d/width;
        if(Math.Max(Math.Abs(x),Math.Abs(y))*unit>Diameter*.5+3)return 0;
        if(Shape==1&&x==0&&y==0)return 0;
        const int samples=4,area=samples*samples;
        int red=0,green=0,blue=0,opacity=0;
        for(int j=0;j<samples;j++)for(int i=0;i<samples;i++){
            double sx=(x+(i+.5)/samples-.5)*unit,sy=(y+(j+.5)/samples-.5)*unit;
            double dist=Distance(sx,sy);
            int color=rgb;
            if(dist>0){
                if(Outline==1)continue;
                // Leave enough clear space inside small hollow rings.
                bool inside=Shape==1&&sx*sx+sy*sy<Diameter*Diameter*.1444;
                double border=inside?Math.Min(Diameter*.10,1.25):Outline==0?2.25:1.25;
                if(dist>border)continue;
                color=Outline switch{0=>dist<border*.48?0xffffff:Ink,2=>0xffffff,3=>Ink,_=>OutlineColor};
            }
            red+=color>>16&255;green+=color>>8&255;blue+=color&255;opacity++;
        }
        if(opacity==0)return 0;
        return ((255*opacity+area/2)/area<<24)|((red+opacity/2)/opacity<<16)|((green+opacity/2)/opacity<<8)|(blue+opacity/2)/opacity;
    }
    internal Bitmap Image(int rgb,int width=32){
        if(!Valid||width<4||width>512)throw new ArgumentOutOfRangeException();
        var bmp=new Bitmap(width,width,PixelFormat.Format32bppArgb);
        for(int y=0;y<width;y++)for(int x=0;x<width;x++){
            int c=Pixel(rgb,x-width/2,y-width/2,width);
            if(c!=0)bmp.SetPixel(x,y,Color.FromArgb(c));
        }
        return bmp;
    }
    internal void Paint(byte[] data,int rgb){
        if(!Valid||data.Length!=204702||BitConverter.ToInt32(data)!=0x20000||BitConverter.ToUInt16(data,4)!=Widths.Length)throw new InvalidDataException();
        int next=150;
        for(int k=0;k<Widths.Length;k++){
            int e=6+16*k,w=Widths[k],start=BitConverter.ToInt32(data,e+12);
            int hx=BitConverter.ToUInt16(data,e+4),hy=BitConverter.ToUInt16(data,e+6);
            int maskRow=(w+31)/32*4,mask=next+40+4*w*w,end=mask+w*maskRow;
            if(data[e]!=w||data[e+1]!=w||start!=next||hx!=w/2||hy!=w/2||end>data.Length||
                BitConverter.ToInt32(data,e+8)!=end-start||BitConverter.ToInt32(data,start)!=40||
                BitConverter.ToInt32(data,start+4)!=w||BitConverter.ToInt32(data,start+8)!=2*w||
                BitConverter.ToInt16(data,start+14)!=32||BitConverter.ToInt32(data,start+16)!=0)throw new InvalidDataException();
            Array.Clear(data,start+40,end-start-40);
            for(int y=0;y<w;y++)for(int x=0;x<w;x++){
                int c=Pixel(rgb,x-hx,y-hy,w),row=w-1-y;
                if(c==0)data[mask+row*maskRow+(x>>3)]|=(byte)(128>>(x&7));
                else BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(start+40+(row*w+x)*4,4),c);
            }
            next=end;
        }
        if(next!=data.Length)throw new InvalidDataException();
    }
}
