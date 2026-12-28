using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static System.Math;

// Run on the overlay's existing frame clock. There is no timer when the
// cursor has faded. Long intervals without a draw count as time away.
internal sealed class SurpriseClock
{
    readonly Random random;
    long next,last,end;
    int kind,manual;
    bool enabled=true;
    internal bool Enabled{
        get=>enabled;
        set{if(enabled!=value){enabled=value;Cancel();next=last=0;}}
    }
    internal int Kind=>kind;
    internal double Elapsed {get;private set;}
    internal SurpriseClock(Random? source=null){random=source??Random.Shared;}
    internal void Cancel(){end=kind=manual=0;Elapsed=0;}
    internal void TryNow(int choice)=>manual=choice;
    internal void Greet(int choice){
        if(enabled&&manual==0&&kind==0)manual=choice;
    }
    static readonly long Second=Stopwatch.Frequency;
    long Wait(){
        // A two-minute gap, then a fresh exponential draw. No hourly quota.
        return (long)(Second*(120-1160*Log(1-random.NextDouble())));
    }
    internal int Tick(long now,bool free,bool idle,Temperament? traits=null){
        if(!enabled&&manual==0&&kind==0)return 0;
        if(last!=0&&now-last>Second*3){
            // Don't accumulate reactions through sleep, lock, or excluded apps.
            if(next!=0)next+=now-last;
            kind=0;
        }
        last=now;
        if(next==0)next=now+Wait();
        if(!free){kind=0;manual=0;return 0;}
        if(kind!=0){
            if(now>=end){kind=0;return 0;}
            Elapsed=1.65-(end-now)/(double)Second;
            return kind;
        }
        if(manual==0&&now<next)return 0;
        int chosen=manual;
        manual=0;
        if(chosen==0){
            int pick=random.Next(100);
            if(traits is {} mood){
                int purr=idle?(int)(8+44*mood.Affection):0;
                double hearts=.12+.74*mood.Affection;
                chosen=pick<purr?3:pick<purr+(100-purr)*hearts?1:2;
            }else chosen=idle&&pick<35?3:pick<67?1:2;
        }
        next=now+Wait();
        if(chosen==3)return 3;
        kind=chosen;Elapsed=0;end=now+(long)(1.65*Second);
        return kind;
    }
}

// Only the small area under the accent is saved. Restore it immediately
// after presentation so the incremental pose decoder always sees clean art.
internal sealed class SurpriseArt
{
    const int N=Renderer.Size,W=52,H=42;
    readonly uint[] saved=new uint[W*H];
    readonly record struct Tile(int Width,int Height,uint[] Ink);
    readonly Tile heart=Make(true),mew=Make(false);
    Rectangle box,original;
    int side;
    double px,py;
    static unsafe Tile Make(bool heart){
        int w=heart?48:108,h=heart?46:64;
        using var b=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(b)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var path=new GraphicsPath();
            using var stroke=new Pen(Color.FromArgb(77,44,64),4){LineJoin=LineJoin.Round};
            if(heart){
                path.AddBezier(24,41,20,37,4,28,4,16);
                path.AddBezier(4,16,4,3,19,2,24,11);
                path.AddBezier(24,11,29,2,44,3,44,16);
                path.AddBezier(44,16,44,28,28,37,24,41);
                path.CloseFigure();
                using var ink=new LinearGradientBrush(new Rectangle(0,0,w,h),Color.FromArgb(255,143,150),Color.FromArgb(246,58,108),90f);
                g.FillPath(ink,path);g.DrawPath(stroke,path);
                g.FillEllipse(Brushes.White,10,10,7,5);
            }else{
                path.AddBezier(23,5,0,6,0,44,21,47);
                path.AddLine(26,48,22,59);path.AddLine(22,59,42,49);
                path.AddBezier(42,49,53,49,72,49,83,48);
                path.AddBezier(83,48,111,47,111,5,84,5);
                path.AddBezier(84,5,60,4,45,4,23,5);path.CloseFigure();
                using var paper=new SolidBrush(Color.FromArgb(255,248,224));
                g.FillPath(paper,path);g.DrawPath(stroke,path);
                using var pen=new Pen(Color.FromArgb(66,40,59),5){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
                using var word=new GraphicsPath();
                word.AddLine(17,34,17,20);word.AddBezier(17,26,21,15,29,16,28,33);
                word.AddBezier(28,26,32,14,40,16,39,34);
                word.StartFigure();word.AddBezier(48,28,68,26,57,12,49,21);word.AddBezier(49,21,40,33,53,39,61,32);
                word.StartFigure();word.AddBezier(67,19,66,39,73,41,78,24);word.AddBezier(78,24,79,39,88,40,90,18);
                g.DrawPath(pen,word);
            }
        }
        var bits=b.LockBits(new(0,0,w,h),ImageLockMode.ReadOnly,b.PixelFormat);
        try{return new(w,h,new ReadOnlySpan<uint>((void*)bits.Scan0,w*h).ToArray());}
        finally{b.UnlockBits(bits);}
    }
    static uint Fade(uint color,uint f){
        const uint mask=0xff00ff;
        return ((((color&mask)*f)>>8)&mask)|((((color>>8)&mask)*f)&~mask);
    }
    static unsafe void Stamp(nint buffer,Tile icon,double x,double y,double width,double alpha){
        if(alpha<=0||width<1)return;
        double height=width*icon.Height/icon.Width;
        double left=x-width*.5,top=y-height*.5;
        int x0=Max(0,(int)Floor(left)),x1=Min(N,(int)Ceiling(left+width));
        int y0=Max(0,(int)Floor(top)),y1=Min(N,(int)Ceiling(top+height));
        uint factor=(uint)Clamp(Round(256*alpha),0,256);
        double scale=icon.Width/width;
        for(int j=y0;j<y1;j++){
            double v=Clamp((j+.5-top)*scale-.5,0,icon.Height-1.001);
            int row=(int)v*icon.Width;uint fy=(uint)((v-(int)v)*256);
            for(int i=x0;i<x1;i++){
                double u=Clamp((i+.5-left)*scale-.5,0,icon.Width-1.001);
                int k=row+(int)u;uint fx=(uint)((u-(int)u)*256);
                uint a=Fade(icon.Ink[k],256-fx)+Fade(icon.Ink[k+1],fx);
                k+=icon.Width;
                uint b=Fade(icon.Ink[k],256-fx)+Fade(icon.Ink[k+1],fx);
                uint c=Fade(Fade(a,256-fy)+Fade(b,fy),factor);
                if(c==0)continue;
                uint* d=(uint*)buffer+j*N+i;
                *d=c+Fade(*d,256-(c>>24));
            }
        }
    }
    unsafe void Rows(nint address,bool restore){
        for(int j=0;j<H;j++){
            var data=new Span<uint>((uint*)address+N*(box.Y+j)+box.X,W);
            var copy=saved.AsSpan(j*W,W);
            if(restore)copy.CopyTo(data);else data.CopyTo(copy);
        }
    }
    internal void Begin(Surface target,Renderer cat,int kind,double t){
        original=cat.Bank.Bounds;
        double x=original.X+original.Width*(.5+.25*cat.FacingX),y=original.Y;
        if(t==0||side==0){
            side=cat.FacingX>0?1:-1;px=x;py=y;
        }else{px+=.15*(x-px);py+=.15*(y-py);}
        int left=Clamp((int)Round(px+side*4)-W/2,0,N-W);
        int top=Clamp((int)Round(py)-28,0,N-H);
        // Keep the union within the compact presenter, even for tall tails.
        left=Clamp(left,Max(0,original.Right-130),Min(N-W,original.Left+130-W));
        top=Clamp(top,Max(0,original.Bottom-130),Min(N-H,original.Top+130-H));
        box=new(left,top,W,H);
        Rows(target.Pixels,false);
        cat.Bank.Bounds=Rectangle.Union(original,box);
        target.NewAccent();
        if(kind==1){
            for(int i=0;i<3;i++){
                double u=(t-i*.205)/1.2;
                if(u<0||u>=1)continue;
                double size=(i==0?19:13)*Min(1,5*u)*(1+.12*Sin(u*PI*4));
                Stamp(target.Pixels,heart,left+26+side*(i==1?12:i==2?-11:0)+3*Sin(5*u+i),top+30-19*u,size,Min(1,(1-u)*4));
            }
        }else{
            double u=t/1.65,appear=Min(1,u*7);
            double size=48*(.55+.45*appear)*(1+.03*Sin(4*PI*u));
            Stamp(target.Pixels,mew,left+26,top+25-10*u,size,Min(appear,(1-u)*5));
        }
    }
    internal void End(Surface target,Renderer cat){
        Rows(target.Pixels,true);cat.Bank.Bounds=original;target.NewAccent();
    }
}
