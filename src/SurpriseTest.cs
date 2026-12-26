using System.Diagnostics;
using System.Drawing.Imaging;
internal static class SurpriseTest
{
    static void Require(bool good,string why){if(!good)throw new InvalidOperationException(why);}
    internal static unsafe int Run(string folder){
        long f=Stopwatch.Frequency;
        int sum=0,least=int.MaxValue,most=0;int[] count=new int[4];
        var clock=new SurpriseClock(new Random(1024));
        int previous=-100000,last=0;
        for(int h=0;h<1000;h++){
            int n=0;
            for(int j=0;j<3600;j++){
                int second=h*3600+j;
                int kind=clock.Tick(f*(long)(second+1),j%9!=2,j%3==0);
                if(last==0&&kind!=0){
                    Require(second-previous>=120,"Cooldown");previous=second;
                    n++;count[kind]++;
                }
                last=kind;
            }
            sum+=n;least=Math.Min(least,n);most=Math.Max(most,n);
        }
        Console.WriteLine($"1000 simulated active hours, mean {sum/1000d:F2}, range {least} to {most}, hearts {count[1]}, mews {count[2]}, purrs {count[3]}");
        Require(least==0&&sum>1800&&sum<4300&&count.Skip(1).All(x=>x>0),"Frequency");
        clock.Enabled=false;
        for(int i=0;i<10000;i++)Require(clock.Tick(i*f,true,true)==0,"Disabled reaction");
        clock.TryNow(1);Require(clock.Tick(f*10000,true,true)==1,"Manual");
        Require(clock.Tick(f*10000+f/3,false,true)==0,"Interruption");
        clock.Enabled=true;
        Require(clock.Tick(f*10001,true,true)==0&&clock.Tick(f*100000,true,true)==0,"Time away");
        var art=new SurpriseArt();
        using var proof=new Bitmap(4*180,2*180);
        using var g=Graphics.FromImage(proof);g.Clear(Color.FromArgb(44,41,54));
        int checkedFrames=0;uint[] prior=new uint[180*180];
        foreach(double scale in new[]{.75,1,1.25,1.5,2.0}){
            using var s=new Surface(scale);
            using var r=new Renderer{UseReach=true,MotionHz=144};
            r.SetCoat(scale==1?Coat.Calico:Coat.Snowdrop);
            var data=new Span<uint>((void*)s.Pixels,180*180);
            for(int i=0;i<1200;i++){
                double v=i*.023;
                int x=i<240?420:(int)(420+142*Math.Cos(v)),y=i<240?440:(int)(440+142*Math.Sin(v));
                r.Render(s.Pixels,1d/144,x,y,s.Scale,false,false,false,0,0);
                var bounds=r.Bank.Bounds;
                data.CopyTo(prior);
                int kind=(i/240)%2+1;
                double time=i%240/146d;
                art.Begin(s,r,kind,time);
                if(scale==1&&i%240==94&&kind==i/240%2+1&&i<480){
                    using var snap=new Bitmap(180,180,180*4,PixelFormat.Format32bppPArgb,s.Pixels);
                    g.DrawImageUnscaled(snap,180*(i/240),0);
                }
                if(scale==1&&i%240==140&&i<480){
                    using var snap=new Bitmap(180,180,180*4,PixelFormat.Format32bppPArgb,s.Pixels);
                    g.DrawImageUnscaled(snap,360+180*(i/240),0);
                }
                if(scale==1.25&&i%240==130&&i<960){
                    using var snap=new Bitmap(180,180,180*4,PixelFormat.Format32bppPArgb,s.Pixels);
                    g.DrawImageUnscaled(snap,180*(i/240),180);
                }
                if(i%240==94)Require(!data.SequenceEqual(prior),"Invisible reaction");
                Require(r.Bank.Bounds.Height<=149&&r.Bank.Bounds.Width<=171,"Oversize");
                art.End(s,r);
                Require(data.SequenceEqual(prior)&&bounds==r.Bank.Bounds,"Art changed the base drawing");
                checkedFrames++;
            }
        }
        proof.Save(Path.Combine(folder,"Reactions.png"),ImageFormat.Png);
        Console.WriteLine($"Disabled, manual, cancellation and time-away checks passed. {checkedFrames} frames restored exactly across 5 scales.");
        return 0;
    }
}
