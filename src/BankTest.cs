using System.Security.Cryptography;

// Explicit offline diagnostics. Normal startup opens only the banks it needs.
internal static class BankTest
{
    const int BasePoses=FineBank.Start, GazePoses=3136*12;
    const int MainPoses=BasePoses+GazePoses+1280*2, Area=Renderer.Size*Renderer.Size;

    internal static int Run(){
        // The compact rigs expose the original virtual byte streams, including the RIG1 header.
        // These hashes identify the source art used by Preview 6.
        Rig("Markings.rig",MainPoses,"E634A16F21611F2AA5DB50638C8F1E572B1038B979047EC957795BB363C1D863");
        Rig("Fine.rig",FineBank.Total,"3EB768A8011A7F2C616AAB57C5F8362199E62E6694BDB13A58DDBE5CBED37FF0");
        using(var mask=File.OpenRead(Path.Combine(AppContext.BaseDirectory,"BlackMask.dat"))){
            if(Convert.ToHexString(SHA256.HashData(mask))!="26FA0839304121FBCB47C423AD472B1958D69B88E78F926C15EFA55B8B4EAFA6")
                throw new InvalidDataException("Black mask data mismatch.");
        }
        Motion(false);
        Motion(true);
        using var model=new ModelView();
        var design=Pattern.Default(Coat.Calico);
        for(int pose=0;pose<3;pose++){
            var image=model.Render(240,220,33.75,22,pose,design);
            bool picked=false;
            for(int y=4;y<image.Height&&!picked;y+=8)
                for(int x=4;x<image.Width;x+=8)
                    if(model.Pick(x,y,4,0x1770c4,out _)){picked=true;break;}
            if(!picked)throw new InvalidDataException($"No paintable surface in Studio pose {pose}.");
        }
        Console.WriteLine("All 107 animation banks, both rigs, the Black mask correction file and three Studio poses passed.");
        return 0;
    }

    static void Rig(string name,int count,string expected){
        using var f=RigReader.OpenHandle(Path.Combine(AppContext.BaseDirectory,name),
            FileMode.Open,FileAccess.Read,FileShare.Read,FileOptions.SequentialScan);
        long end=RigReader.GetLength(f);
        if(end!=16L+1408L*count)throw new InvalidDataException($"Wrong pose count in {name}.");
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer=new byte[32768];
        for(int at=0;at<end;){
            int n=RigReader.Read(f,buffer.AsSpan(0,(int)Math.Min(buffer.Length,end-at)),at);
            if(n<=0)throw new EndOfStreamException(name);
            hash.AppendData(buffer,0,n);
            at+=n;
        }
        if(Convert.ToHexString(hash.GetHashAndReset())!=expected)
            throw new InvalidDataException($"Decoded {name} differs from Preview 6.");
        Console.WriteLine($"{name} matched all {count} source poses.");
    }

    static void Motion(bool orange){
        using var atlas=new Atlas(orange);
        using var reach=orange?new ReachFile(orange,atlas.Source):null;
        var pixels=new uint[Area];
        var scratch=new uint[Area];
        int patches=0;
        for(int key=0;key<Atlas.Total;key++){
            atlas.Expand(key,pixels,out _,out _,key-1);
            if(key>=3136)continue;
            for(int variant=1;variant<=12;variant++){
                if(!atlas.Face.Available(key,variant))continue;
                pixels.CopyTo(scratch,0);
                var box=atlas.Bounds;
                atlas.Face.Apply(key,variant,scratch,ref box);
                patches++;
            }
            if(key<1856)continue;
            for(int level=1;level<=2;level++){
                pixels.CopyTo(scratch,0);
                var box=atlas.Bounds;
                if(reach==null)DrawWorker.Get(16,(key-1856)*2+level-1,atlas.Source,scratch,out _,out _,out box);else reach.Apply(key,level,scratch,ref box);
            }
        }
        foreach(var (name,count) in new[]{("Carry",64*28),("Doze",32*24)}){
            using var poses=new PoseFile((orange?"Orange":"")+name,count,4,atlas.Source);
            for(int i=0;i<count;i++)poses.Expand(i,pixels,out _,out _);
        }
        for(int key=FineBank.Start;key<FineBank.End;key++){
            atlas.Fine.Draw(key,key-1,pixels,out int x,out int y,out var box);
            if((key-FineBank.Start)%12!=11)continue;
            // A direct seek to the last patch must match the incremental playback canvas.
            atlas.Fine.Draw(key,-1,scratch,out int sx,out int sy,out var seekBox);
            if(x!=sx||y!=sy||box!=seekBox||!pixels.AsSpan().SequenceEqual(scratch))
                throw new InvalidDataException($"Fine playback and seek differ at {key}.");
        }
        Console.WriteLine($"{atlas.Source.Id} decoded {BasePoses+FineBank.Total} poses, {patches} gaze and 2560 reach variants.");
    }
}
