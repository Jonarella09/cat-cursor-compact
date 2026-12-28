using System.Diagnostics;

// A short visual accent shares the existing surface. Never change a Windows
// cursor on click, open another window, inject input, or start another timer.
internal sealed class ClickPulse {
    const int N=Renderer.Size;
    readonly uint[] saved=new uint[112*112];
    Rectangle box,original;
    long start;
    readonly int rgb;
    readonly DotLook look;
    internal ClickPulse(int color,DotLook style){rgb=color;look=style;}
    internal void Reset()=>start=0;
    internal bool Begin(Surface target,Renderer cat,int flags,long now){
        if((flags&5)!=0)start=now;
        if(start==0)return false;
        double age=(now-start)/(Stopwatch.Frequency*.245);
        if(age>=1||age<0||cat.Opacity!=255){start=0;return false;}
        double scale=cat.Zoom*target.Scale;
        if(scale<.20)return false;
        double x=N/2d-(cat.OffsetX+cat.FractionX)/scale,y=N/2d-(cat.OffsetY+cat.FractionY)/scale;
        double radius=(look.Diameter*.5+3+7*age*(2-age))/cat.Zoom;
        double stroke=1.15/cat.Zoom;
        int span=(int)Math.Ceiling(radius+stroke+1);
        if(span>54||x<span||x>N-span-1||y<span||y>N-span-1)return false;
        box=new((int)x-span,(int)y-span,span*2+2,span*2+2);
        original=cat.Bank.Bounds;
        var union=Rectangle.Union(original,box);
        if(union.Width>168||union.Height>146)return false;
        Paint(target.Pixels,box,x,y,radius,stroke,(1-age)*.88);
        cat.Bank.Bounds=union;target.NewAccent();return true;
    }
    unsafe void Paint(nint pixels,Rectangle area,double x,double y,double radius,double stroke,double fade){
        for(int j=0;j<area.Height;j++){
            int row=j*area.Width;
            uint* dst=(uint*)pixels+(area.Top+j)*N+area.Left;
            new ReadOnlySpan<uint>(dst,area.Width).CopyTo(saved.AsSpan(row,area.Width));
            double dy=area.Top+j-y;
            for(int i=0;i<area.Width;i++){
                double dx=area.Left+i-x;
                double value=stroke*.5+.5-Math.Abs(Math.Sqrt(dx*dx+dy*dy)-radius);
                if(value<=0)continue;
                int a=(int)Math.Round(255*fade*Math.Min(1,value));
                uint d=dst[i];int rem=255-a;
                int b=((rgb&255)*a+(int)(d&255)*rem+127)/255;
                int g=((rgb>>8&255)*a+(int)(d>>8&255)*rem+127)/255;
                int r=((rgb>>16&255)*a+(int)(d>>16&255)*rem+127)/255;
                int alpha=a+((int)(d>>24)*rem+127)/255;
                dst[i]=(uint)(alpha<<24|r<<16|g<<8|b);
            }
        }
    }
    internal unsafe void End(Surface target,Renderer cat){
        Restore(target.Pixels);
        cat.Bank.Bounds=original;target.NewAccent();
    }
    unsafe void Restore(nint pixels){
        for(int j=0;j<box.Height;j++)
            saved.AsSpan(j*box.Width,box.Width).CopyTo(new Span<uint>((uint*)pixels+(box.Top+j)*N+box.Left,box.Width));
    }
    internal static unsafe void Test(){
        var pixels=new uint[N*N];
        Array.Fill(pixels,0xFF444444u);
        var pulse=new ClickPulse(0xff5132,DotLook.Create(0,0,7,DotLook.Ink,true));
        pulse.box=new(34,34,110,110);
        fixed(uint* ptr=pixels){
            pulse.Paint((nint)ptr,pulse.box,89,89,25,2,.85);
            if(pixels[N*89+114]==0xFF444444u||pixels[N*89+89]!=0xFF444444u)throw new Exception("Pulse coverage");
            pulse.Restore((nint)ptr);
        }
        if(pixels.Any(c=>c!=0xFF444444u))throw new Exception("Click pulse left a trail");
    }
}
