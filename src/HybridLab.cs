using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Globalization;
internal static class HybridLab {
    [STAThread] internal static int Run(string[] args){
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        try{
            if(args.Length==4&&args[0]=="--bench-test"){
                
                return RateLab.Run(args[1],args[2],int.Parse(args[3]));
            }
            if(args.Length==2&&args[0]=="--parity")return MotionParity.Replay([args[1]]);
            if(args.Length<2||args[0]!="--offline")throw new Exception("Test harness only. Specify --offline and a coat.");
            
            var coat=Enum.Parse<Coat>(args[1]);
            var custom=Pattern.Default(Coat.Calico) with {Marks=[Spot.Whole(1,0x985253),new Spot(6,1,3,0,13,0x772612),new Spot(0,0,1,0,9,0x15485f)]};
            bool verify=Environment.GetEnvironmentVariable("CAT_CHECK_UPLOADS")=="1";using var host=new CompositionHost(true,true,verify);
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var r=new Renderer();
            r.SetCoat(coat,coat==Coat.Custom?custom:null);
            r.Sizes=new(91,58);r.MotionHz=144;r.UseReach=true;r.FadeAfterNap=true;
            using var s=new Surface(1);
            var state=new int[11];
            int count=4752;
            if(args.Length>2) count=int.Parse(args[2]);
            var us=new double[count];
            int[] poses=new int[count];
            int[] waits=new int[count];
            var timer=Stopwatch.StartNew();
            for(int i=0;i<count;i++){
                long start=Stopwatch.GetTimestamp();
                var p=Route(r,s,i);
                us[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                poses[i]=r.VisualKey;
                waits[i]=DrawWorker.Generated;
                state[0]=r.OffsetX;state[1]=r.OffsetY;state[2]=BitConverter.SingleToInt32Bits(r.FractionX);state[3]=BitConverter.SingleToInt32Bits(r.FractionY);
                state[4]=r.Opacity;state[5]=r.State;state[6]=r.VisualKey;state[7]=r.Variant;state[8]=r.FrameKey;state[9]=r.NextWakeMs;state[10]=r.FrameChanges;
                hash.AppendData(MemoryMarshal.AsBytes(state.AsSpan()));
                s.Present(0,p,r,host);if(verify)s.VerifyUpload(host);
                hash.AppendData(MemoryMarshal.AsBytes(s.LayerPixels));
            }
            Console.WriteLine($"{coat} {Convert.ToHexString(hash.GetHashAndReset())}");
            Console.WriteLine($"elapsed={timer.Elapsed.TotalSeconds:F2} worker={DrawWorker.Cpu:F3} memory={DrawWorker.Memory} generated={DrawWorker.Generated} waits={DrawWorker.Generated} hit={DrawWorker.Hits} geometry={DrawWorker.GeometryRequests}");
            for(int i=0;i<count;i++)Console.WriteLine($"{i},{poses[i]},{us[i]:F2},{waits[i]}");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    internal static Point Route(Renderer r,Surface s,int i){
        const int hz=144,slow=6*hz,wake=slow+24*hz;
        int step=Math.Min(i,slow-1);
        int x=560+(step<slow/2?step/8:54-(step-slow/2)/8),y=380+(int)Math.Round(6*Math.Sin(.02*step));
        if(i>=wake){x+=(int)(80*Math.Sin(.034*(i-wake)));y-=(int)(47*Math.Sin(.014*(i-wake)));}
        r.IdleSeconds=i>=slow&&i<wake?(i-slow+1)/(double)hz:0;
        r.Render(s.Pixels,1d/hz,x,y,s.Scale,false,false,false,i==wake+72?3:0);
        return new Point(x,y);
    }
}
