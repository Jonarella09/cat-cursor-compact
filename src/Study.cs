#if CAT_LAB
using System.Drawing.Imaging;
internal sealed partial class Renderer{
 internal static unsafe int Study(string path){
  Directory.CreateDirectory(path);
  using var host=new CompositionHost(true,true);
  using var sheet=new Bitmap(8*164,7*148);using var g=Graphics.FromImage(sheet);g.Clear(Color.FromArgb(75,87,105));
  using var log=new StreamWriter(Path.Combine(path,"frames.csv"));
  log.WriteLine("h,i,state,visual,sx,sy,fracX,fracY,turn,ox,oy,weight,x,y,diff");
  for(int k=0;k<8;k++){
    using var r=new Renderer{AutoRest=true,MotionHz=144,Sizes=new(91,57)};
    r.SetCoat(Coat.Snowdrop);r.resumeHeading=k*8;
    using var s=new Surface(1,false,91);
    Point p=new(300,300);
    uint[] last=new uint[180*180];var a=new uint[last.Length];
    int submitted=0;
    int column=0;PersonalityMotion motion=new();
    for(int i=0;i<=1260;i++){
        double t=i/144d;motion.Step(PersonalityOptions.Unpack(5).Traits,t,false,true);
        r.IdleSeconds=motion.TailTime(t);r.LookAround(r.State==0 && t is >.5 and <3.3?motion.Glance(t):0);
        if(path.Contains("paws")){r.TypingNow=t is >=.4 and <5;r.IdleSeconds= Math.Max(0,t-5);r.LookAround(0);}
        if(path.Contains("circle")){r.IdleSeconds=0;r.LookAround(0);p=new(300+(int)Math.Round(190*Math.Sin(t*.78)),300+(int)Math.Round(105*Math.Cos(t*.78)));}
         r.Render(s.Pixels,1.0/144,p.X,p.Y,1,false,false,path.Contains("compact-paws")&&i<720,0);
        s.Present(0,p,r,host);
        if(s.TapsPresented)submitted++;
        if(path.Contains("paws")&&i==1260){
            if(submitted<530||s.TapsPresented||r.TapAmount!=0)throw new Exception("Paw presentation count "+submitted);
            Console.WriteLine($"Heading {k*8} submitted {submitted} frames with paws");
        }
        var pos=s.LogicalOrigin(host.Position);int w=s.LayerSize.Width;
        var pix=s.LayerPixels; double n=0,sx=0,sy=0,err=0;
        Array.Clear(a);
        int bx=(int)Math.Round(r.rootX)-90,by=(int)Math.Round(r.rootY)-112;
        for(int j=0;j<pix.Length;j++){
          uint col=pix[j];if(col==0)continue;
          int x=pos.X+j%w-bx,y=pos.Y+j/w-by;
          if((uint)x>=180||(uint)y>=180)continue;
          a[x+y*180]=col;double m=(col>>24)/255d;n+=m;sx+=m*x;sy+=m*y;
        }
        for(int j=0;j<a.Length;j++)err+=Math.Abs((int)(a[j]>>24)-(int)(last[j]>>24))/255d;
        log.WriteLine($"{k*8},{i},{r.State},{r.VisualKey},{r.dx},{r.dy},{r.FractionX},{r.FractionY},{r.TurnUnits},{pos.X},{pos.Y},{n:F2},{sx/n:F4},{sy/n:F4},{err:F2}");
        if(path.Contains("paws")?i is 50 or 186 or 197 or 209 or 220 or 325 or 810:i is 20 or 190 or 540 or 690 or 812 or 935 or 1170){
          fixed(uint* raw=a){
            using var view=new Bitmap(180,180,180*4,PixelFormat.Format32bppPArgb,(nint)raw);
            g.DrawImageUnscaled(view,k*164-8,column++*148-2);
          }
        }
        (a,last)=(last,a);
    }
  }
  sheet.Save(Path.Combine(path,"poses.png"),ImageFormat.Png);
  return 0;
 }
}
#endif
