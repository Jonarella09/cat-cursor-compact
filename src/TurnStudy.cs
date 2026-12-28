#if CAT_LAB
using System.Drawing.Imaging;
internal sealed partial class Renderer {
    int studyFrame=-1;
    internal static unsafe int TurnStudy(string path){
        Directory.CreateDirectory(path);
        using var host=new CompositionHost(true,true);
        using var csv=new StreamWriter(Path.Combine(path,"turns.csv"));
        csv.WriteLine("skin,yaw,turn,weight,alphaDelta,colorDelta");
        foreach(int frame in new[]{-1,0,6,13,22,31,39,46})
        foreach(var coat in frame==-1?new[]{Coat.Snowdrop,Coat.Calico,Coat.Tuxedo,Coat.Tora,Coat.Black}:new[]{Coat.Snowdrop}){
            string code=coat.ToString()+(frame<0?"":frame.ToString());
            using var rawOut=new BinaryWriter(File.Create(Path.Combine(path,code+".raw")));
            using var r=new Renderer{MotionHz=144,Sizes=new(100,58)};
            r.SetCoat(coat);r.studyFrame=frame;
            using var sheet=new Bitmap(9*142,4*144);
            using var g=Graphics.FromImage(sheet);g.Clear(Color.FromArgb(76,88,105));
            var a=new uint[180*180];var prev=new uint[a.Length];int oldDx=0,oldDy=0;
            using var s=new Surface(1,false,100);
            Point p=new(400,400);
            for(int h=-1;h<64;h++){
                r.Reset();r.resumeHeading=h&63;
                r.Render(s.Pixels,1d/144,p.X,p.Y,1,false,false,false,0);
                foreach(int residual in new[]{-40,-30,-20,-10,0,10,20,30,40,50}){
                    r.TurnYaw=h&63;r.TurnUnits=residual;
                    s.Present(0,p,r,host);
                    var pos=s.LogicalOrigin(host.Position);int w=s.LayerSize.Width;
                    var pix=s.LayerPixels;Array.Clear(a);
                    int bx=p.X+r.OffsetX-90,by=p.Y+r.OffsetY-90;
                    for(int j=0;j<pix.Length;j++){
                        int x=pos.X+j%w-bx,y=pos.Y+j/w-by;
                        if((uint)x>=180||(uint)y>=180)continue;
                        a[x+y*180]=pix[j];
                    }
                    double weight=0,err=0,ce=0;
                    for(int j=0;j<a.Length;j++){
                        int x=j%180+r.dx-oldDx,y=j/180+r.dy-oldDy;
                        uint c=a[j],d=(uint)x<180&&(uint)y<180?prev[y*180+x]:0;weight+=(c>>24)/255d;
                        err+=Math.Abs((int)(c>>24)-(int)(d>>24))/255d;
                        for(int k=0;k<24;k+=8)ce+=Math.Abs((int)((c>>k)&255)-(int)((d>>k)&255))/765d;
                    }
                    if(h>=0&&(residual==0||frame<0&&residual is -40 or 50)){
                        rawOut.Write(r.dx);rawOut.Write(r.dy);
                        rawOut.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
                    }
                    if(h>=0)csv.WriteLine($"{code},{h},{residual},{weight:F2},{err:F2},{ce:F2}");
                    int col=((h+4)&15),row=((h+4)&63)/16;
                    if(h>=0&&residual==0&&col<9){
                        fixed(uint* raw=a){
                            using var view=new Bitmap(180,180,180*4,PixelFormat.Format32bppPArgb,(nint)raw);
                            g.DrawImageUnscaled(view,col*142-19,row*144-2);
                        }
                    }
                    (a,prev)=(prev,a);oldDx=r.dx;oldDy=r.dy;
                }
            }
            sheet.Save(Path.Combine(path,code+".png"),ImageFormat.Png);
        }
        return 0;
    }
}
#endif
