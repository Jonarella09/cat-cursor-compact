using System.Diagnostics;

internal static class PrepareCoat {
    internal static void Load(Atlas bank){
        DrawWorker.UseCoat(bank);
        Span<uint> pixels=stackalloc uint[180*180];
        bank.Expand(0,pixels,out _,out _);
        if(!Coats.Tabby(bank.Source.Id)){
            bank.Expand(64,pixels,out _,out _);
            bank.Expand(1856,pixels,out _,out _);
            for(int i=0;i<5;i++){
                bank.Expand(3136+i,pixels,out _,out _);
                bank.Expand(4800+i,pixels,out _,out _);
            }
            // Prime every drawing family needed on the generated path while
            // the tray still indicates preparation. Never populate NextPose.
            foreach(int group in new int[]{9,10,11,12,3,4,0,1,2,17,16})
                for(int i=0;i<3;i++)DrawWorker.RenderOne(group,i,bank.Source,pixels,out _,out _,out _);
        }else{
            WarmFiles();
            bank.PrepareFade();
            // Touch the shared decoder and dictionary for movement and both
            // paws before the first press. Keep the action palettes lazy.
            bank.Expand(64,pixels,out _,out _);
            bank.Expand(3136,pixels,out _,out _);
            bank.Expand(4800,pixels,out _,out _);
            // Prime the actual initial orientation. Four adjacent headings share a file.
            const int h=Renderer.InitialIdleHeading;
            bank.Fine.Draw(FineBank.Tail+h*576,-1,pixels,out _,out _,out _);
            bank.Fine.Draw(FineBank.Sit+h*576,-1,pixels,out _,out _,out _);
            bank.Fine.Draw(FineBank.Dream+h*948,-1,pixels,out _,out _,out _);
        }
    }
    // Read the main movement and action banks into reclaimable Windows file cache only. Bounded,
    // local, single pass at launch. The ordinary path needs no engine.
    static void WarmFiles(){
        try{
            var path=AppContext.BaseDirectory;
            if(path.StartsWith(@"\\",StringComparison.Ordinal)||new DriveInfo(Path.GetPathRoot(path)!).DriveType!=DriveType.Fixed)return;
            var start=Stopwatch.GetTimestamp();
            byte[] buf=new byte[65536];
            long left=64L<<20;
            const int part=Renderer.InitialIdleHeading/4;
            foreach(var name in new[]{"Orange","OrangeAction","OrangePurr","OrangePurr2","OrangeSpin","OrangeRead",
                $"OrangeBreathe{part}",$"OrangeSit{part}",$"OrangeDream{part}"}){
                if(left<=0||Stopwatch.GetElapsedTime(start).TotalMilliseconds>2000)return;
                var file=Path.Combine(path,name+".frames");
                if(!File.Exists(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)continue;
                using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,1,FileOptions.None);
                // Only the prefix up to the initial heading's end. Round up the
                // share by 256 KiB for metadata and uneven compression. A miss
                // falls through to the ordinary decoder, never a missing pose.
                bool fine=name.StartsWith("OrangeBreathe",StringComparison.Ordinal)
                    ||name.StartsWith("OrangeSit",StringComparison.Ordinal)||name.StartsWith("OrangeDream",StringComparison.Ordinal);
                long limit=fine?Math.Min(left,stream.Length*((Renderer.InitialIdleHeading%4)+1)/4+262144):left;
                while(limit>0){
                    int n=stream.Read(buf,0,(int)Math.Min(buf.Length,limit));
                    if(n==0)break;
                    left-=n;limit-=n;
                    if(Stopwatch.GetElapsedTime(start).TotalMilliseconds>2000)return;
                }
            }
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException){Debug.WriteLine(e);}
    }
}
