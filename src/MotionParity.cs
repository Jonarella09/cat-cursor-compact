using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// Standalone test entry point. Build with StartupObject=MotionParity and the source under test.
// Never registers for input, shows an overlay, opens preferences or changes the OS cursor.
static class MotionParity {
    [STAThread] internal static int Replay(string[] args) {
        try {
            
            if(args.Length!=1)throw new ArgumentException("Provide a new transcript path.");
            using var log=new StreamWriter(new FileStream(args[0],FileMode.CreateNew,FileAccess.Write));
            using var host=new CompositionHost(true,true);
            int cases=0,frames=0;
            foreach(var coat in Coats.All.Append(Coat.Custom)){
                Run(log,host,coat,1.0,91,58,864,0);cases++;frames+=864;
            }
            foreach(var (coat,dpi,normal,menu) in new (Coat,double,int,int)[]{
                (Coat.Black,1,100,58),(Coat.Snowdrop,1,91,58),(Coat.Snowdrop,1.25,115,15),
                (Coat.Tora,1.5,70,35),(Coat.Custom,2,100,24),(Coat.Calico,1.25,50,15),
                (Coat.BrownTabby,1,100,100),(Coat.Custom,1,91,58)}){
                Run(log,host,coat,dpi,normal,menu,504,1);cases++;frames+=504;
            }
            Console.WriteLine($"{cases} motion series and {frames} frame records");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    static void Run(StreamWriter log,CompositionHost host,Coat coat,double dpi,int normal,int menu,int count,int scenario){
        using var r=new Renderer();
        var paint=Pattern.Default(Coat.Calico) with {Marks=[Spot.Whole(1,0x985253),new Spot(6,1,3,0,13,0x772612),new Spot(0,0,1,0,9,0x15485f)]};
        r.SetCoat(coat,coat==Coat.Custom?paint:null);
        r.Sizes=new(normal,menu);r.UseReach=true;r.MotionHz=144;r.FadeAfterNap=true;
        using var s=new Surface(dpi,r.Sizes.Large,Math.Max(normal,menu));
        Span<int> state=stackalloc int[15];
        Span<byte> digest=stackalloc byte[32];
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var anchor=new Point(560,380);
        log.WriteLine($"{coat} {dpi:F2} {normal}/{menu} {count}");
        for(int i=0;i<count;i++){
            Point point;
            if(scenario==0)point=CompositionTest.Frame(r,s,i,anchor,144);
            else{
                // Tiny steps, a reversal, settling, the full idle timeline and a wake.
                int x=i<96?i/4:i<144?24-(i-96)/2:i<460?0:(i-460)*2;
                point=new(anchor.X+x,anchor.Y+(i<144?(int)Math.Round(Math.Sin(i*.07)*3):0));
                r.IdleSeconds=i>=145&&i<460?(i-145)/14d:0;
                r.Render(s.Pixels,i>=145&&i<460?1d/14:1d/144,point.X,point.Y,s.Scale,false,false,false,i==467?3:0);
            }
            s.Present(0,point,r,host);
            var pos=s.LogicalOrigin(host.Position);
            state[0]=pos.X;state[1]=pos.Y;state[2]=BitConverter.SingleToInt32Bits(r.FractionX);
            state[3]=BitConverter.SingleToInt32Bits(r.FractionY);state[4]=r.Opacity;state[5]=r.State;
            state[6]=r.VisualKey;state[7]=r.Variant;state[8]=r.FrameKey;state[9]=r.NextWakeMs;
            state[10]=s.LayerSize.Width;state[11]=s.LayerSize.Height;state[12]=r.FrameChanges;
            long next=BitConverter.DoubleToInt64Bits(r.NextWakeSeconds);
            state[13]=(int)next;state[14]=(int)(next>>32);
            hash.AppendData(MemoryMarshal.AsBytes(state));hash.AppendData(MemoryMarshal.AsBytes(s.LayerPixels));
            hash.GetHashAndReset(digest);log.WriteLine(Convert.ToHexString(digest));
        }
    }
}
