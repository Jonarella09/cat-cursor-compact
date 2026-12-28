using System.Numerics;
using System.Runtime.InteropServices;
internal sealed partial class FurSurface{
    internal int Index(int key,int variant)=>variant>=16?Count+3136*12+(key-1856)*2+(variant>>4)-1:
            variant!=0?Count+key*12+variant-1:key;
    internal readonly int[] ids=new int[49152];
    internal readonly int[] keys=new int[512];
    internal int codes,gaps,ambiguous,ambigHead;
    readonly int[] raw=new int[Size];
    readonly ushort[] packed=new ushort[Size];
    internal void Export(int key,int variant,int dx,int dy, Rectangle bounds,Stream output){
        Project(key,variant,dx,dy);
        Array.Clear(raw);
        for(int y=bounds.Top;y<bounds.Bottom;y++)for(int x=bounds.Left;x<bounds.Right;x++){
            int i=y*N+x;
            uint pixel=Source[i];
            if(pixel==0||(pixel>>24)!=0||pixel==0x01ff00)continue;
            int part=Coordinate(i,x,y,out Vector3 point);
            int c=0;
            foreach(var style in Pattern.LegacyTemplates)c=3*c+Patches.Zone(style,part,point);
            c|=Patches.Zone(Coat.Tora,part,part>=7?EarPoint(part,x,y):point)<<14;
            if(depth[i]< -500){gaps++;if(pixel>=0x40000&&(pixel>>16)!=7){ambiguous++;if(owner[i]==46)ambigHead++;}}
            if((depth[i]>=-500&&owner[i]==46)!=(part==6))c+=8192;
            c+=part*729;
            if(ids[c]==0){ids[c]=++codes;keys[codes]=c;}
            raw[i]=ids[c];
        }
        int pos=0;
        for(int i=0;i<Size;){
            int a=i,id=raw[i++];
            while(i<Size&&raw[i]==id)i++;
            int n=i-a;
            if(id==0){if(i<Size)packed[pos++]=(ushort)(32768|n);}
            else{
                while(n>64){packed[pos++]=(ushort)((id<<6)|63);n-=64;}
                packed[pos++]=(ushort)((id<<6)|(n-1));
            }
        }
        Span<byte> scratch=stackalloc byte[8192]; if(!System.IO.Compression.BrotliEncoder.TryCompress(MemoryMarshal.AsBytes(packed.AsSpan(0,pos)),scratch,out int used,1,12))throw new Exception();output.Write(scratch[..used]);
    }
}
internal static class FastGenerator {
    static readonly int[] BaseCodes=[3757,3762,3843,5950,5303,3844,4456,4455,4536,4492,4574,4537,4465,4547,4546,12674,4482,4491,4572,12764,12647,4464,4519,4510,4590,4591,4600,4545,12737,4483,4563,4564,4573,4518,4601,4599,4411,4401,4410,4701,4656,4737,4810,4782,4657,4374,4764,4648,4836,4376,4755,4703,4757,4809,4620,4622,4739,4493,4676,4674,4730,4647,4649,4658,4675,12814,12812,2926,164,90,4621,2349,173,246,327,2,81,248,2925,0,2979,2243,2970,1458,729,2943,2216,2214,1512,783,1485,756,1731,1002,1003,12648,12728,4766,1,171,410,11,3189,4509,4729,91,82,10,172,162,12813,2460,12766,4402,4728,4457,163,408,9,12739,12866,12738,12684,12657,409,4738,92,12729,12566,12575,4383,4384,12576,12711,12765,4375,12710,12567,12656,12568,337,336,12791,12792,12867,12675,247,12702,12893,328,12649,12793,255,12840,12839,83,418,338,12755,12868,12974,13028,12782,13001,12756,13002,12849,12848,12603,12683,256,12841,12931,12685,12949,12958,12895,12947,12956,12594,12593,12602,12850,12922,329,12783,419,12929,12701],FineCodes=[3757,3762,3843,5950,5303,3844,4456,4455,4536,4492,4574,4537,4465,4547,4546,12674,4482,4491,4572,12764,12647,4464,4519,4510,4590,4591,4600,4545,12737,4483,4563,4564,4573,4518,4601,4599,4411,4401,4410,4701,4656,4737,4810,4782,4657,4374,4764,4648,4836,4376,4755,4703,4757,4809,4620,4622,4739,4493,4676,4674,4730,4647,4649,4658,4675,12814,12812,2926,164,90,4621,2349,173,246,327,2,81,248,2925,0,2979,2243,2970,1458,729,2943,2216,2214,1512,783,1485,756,1731,1002,1003,4766,4402,11,12728,3189,2460,4729,4728,4509,162,91,82,1,171,163,12648,4738,9,12974,12813,12766,4457,12867,12739,12568,247,10,172,12566,13028,12782,12840,13001,12755,92,409,83,12839,12866,12649,337,338,410,408,12738,256,418,12675,12791,12793,12792,328,12765,13002,12756,12684,12657,255,336,329,12729,12849,4383,12711,12575,12841,12868,12710,12683,12702,4384,12576,12656,4375,12567,12893,12783];
    static readonly int Workers=Math.Clamp(Environment.ProcessorCount/2,1,8);
    static int Coarse(string path)=>Build(path,false);
    static int Detail(string path)=>Build(path,true);
    static int Build(string path,bool fine){
        int count=fine?FineBank.Total:85824;
        int[] offsets=new int[count+1],ids=new int[512];
        var original=fine?FineCodes:BaseCodes;
        // Extend the two deterministic dictionaries for back-of-neck coverage.
        int[] originalZones=original.Concat(original.Where(v=>v%8192<729 && v%8192/243==1).Select(v=>v-246)).Distinct().ToArray();
        // Tora uses only white on legs, ginger on tail, rose on ears and
        // nose. Omit impossible combinations to keep the nine-bit id.
        var fixedCodes=originalZones.SelectMany(v=>{
            int part=(v&8191)/729;
            int[] zones=part switch{0=>[0,1],6=>[0,1,2],7 or 8=>[0,2],5=>[0],_=>[1]};
            return zones.Select(zone=>v|(zone<<14));
        }).ToArray();
        if(fixedCodes.Length>=512)throw new InvalidDataException("Zone palette too large");
        fixedCodes.CopyTo(ids,1);
        const int block=96;
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072);
        file.Position=16+4*(offsets.Length+ids.Length);
        int jobs=(count+block-1)/block,next=-1,write=0,max=0;
        var pending=new byte[jobs][];
        // The fixed RC9 codebook decouples dictionary assignment from worker
        // order. Each worker owns a complete renderer and independent file offsets.
        Parallel.For(0,Workers,w=>{
            using var bank=new Atlas(Coat.Calico);
            using var reach=fine?null:new ReachFile(true,Coat.Calico);
            using var drag=fine?null:new PoseFile("OrangeCarry",1792,4,Coat.Calico);
            using var doze=fine?null:new PoseFile("OrangeDoze",768,3,Coat.Calico);
            var f=bank.Fur!;
            f.codes=fixedCodes.Length;
            for(int i=0;i<fixedCodes.Length;i++)f.ids[fixedCodes[i]]=i+1;
            using var segment=new MemoryStream(block*1800);
            while(true){
                int id=Interlocked.Increment(ref next);
                if(id>=jobs)break;
                segment.SetLength(0);
                int end=Math.Min(count,(id+1)*block);
                for(int i=id*block;i<end;i++){
                    int k=i,v=0,x,y;
                    Rectangle bounds;
                    long start=segment.Position;
                    if(fine){
                        k=FineBank.Start+i;
                        bank.Fine.Draw(k,k-1,f.Source,out x,out y,out bounds);
                    }else{
                        if(i>=45632+3136*12){
                            int a=i-45632-3136*12;k=1856+a/2;v=16*(a%2+1);
                        }else if(i>=45632){
                            k=(i-45632)/12;v=(i-45632)%12+1;
                            if(!bank.Face.Available(k,v))continue;
                        }
                        if(k<Atlas.Total){
                            bank.Decode(k,f.Source,out x,out y);bounds=bank.Bounds;
                            if(v>=16)reach!.Apply(k,v>>4,f.Source,ref bounds);
                            else if(v!=0)bank.Face.Apply(k,v,f.Source,ref bounds);
                        }else{
                            int a=k-Atlas.Total;
                            var source=a<1792?drag!:doze!;
                            source.Expand(a<1792?a:a-1792,f.Source,out x,out y);bounds=source.Bounds;
                        }
                    }
                    f.Export(k,v,x,y,bounds,segment);
                    offsets[i]=(int)(segment.Position-start);
                }
                if(f.codes!=fixedCodes.Length)throw new InvalidDataException("Unknown coat zone");
                int bytes=(int)segment.Length;
                // Publish in ascending order. Bound pending payloads to one
                // full file even if the first chunk takes substantially longer.
                lock(file){
                    if(id!=write)pending[id]=segment.ToArray();
                    else{
                        file.Write(segment.GetBuffer(),0,bytes);write++;
                        while(write<jobs&&pending[write] is byte[] p){
                            file.Write(p);pending[write++]=null!;
                        }
                        if(write%100==0)Console.WriteLine($"Generated {Math.Min(count,write*block)} / {count} views");
                    }
                }
            }
        });
        int pos=16+4*(offsets.Length+ids.Length);
        for(int i=0;i<count;i++){
            int size=offsets[i];max=Math.Max(max,size);offsets[i]=pos;pos+=size;
        }
        offsets[^1]=pos;
        if(write!=jobs||pos!=file.Position)throw new InvalidDataException("Incomplete coat map");
        file.Position=0;
        file.Write("FUR3"u8);
        file.Write(BitConverter.GetBytes(count));file.Write(BitConverter.GetBytes(fixedCodes.Length));file.Write(BitConverter.GetBytes(max));
        file.Write(MemoryMarshal.AsBytes(ids.AsSpan()));file.Write(MemoryMarshal.AsBytes(offsets.AsSpan()));
        return 0;
    }
    static string Destination=AppContext.BaseDirectory;
static string Hash(string path){
    using var stream=File.OpenRead(path);
    return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
}
static void Generate(bool fine){
    var watch=System.Diagnostics.Stopwatch.StartNew();
    string name=fine?"FineMap.bin":"CoatMap.bin";
    string expected=fine?"63BE0D5B45132EC4A3686510D2751B4A7656653340819D79C4DC0BBAE4E21FE2":"FDEB72022F122A66FD91849E28BEBE64B2BBE49B7E2C5A2B48C10DE7733BFA1F";
    var path=Path.Combine(AppContext.BaseDirectory,name);
    if(File.Exists(path)){
        if(Hash(path)==expected){Console.WriteLine($"{name} already verified");return;}
        throw new IOException($"A different {name} already exists. Use a clean staging folder.");
    }
    var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
    try{
        if(fine)Detail(temp);else Coarse(temp);
        var hash=Hash(temp);
        Console.WriteLine($"{name} {watch.Elapsed.TotalSeconds:F3}s {hash}");
        if(hash!=expected)throw new InvalidDataException("Verification failed for "+name);
        File.Move(temp,path);
    }finally{if(File.Exists(temp))File.Delete(temp);}
}
static int Main(){
    var sw=System.Diagnostics.Stopwatch.StartNew();
    Console.WriteLine($"AVX2 {System.Runtime.Intrinsics.X86.Avx2.IsSupported} CPU threads {Environment.ProcessorCount}");
    try{
        Console.WriteLine($"Map workers {Workers}");Generate(false);Generate(true);
        using var process=System.Diagnostics.Process.GetCurrentProcess();
        Console.WriteLine($"READY {sw.Elapsed.TotalSeconds:F3}s CPU {process.TotalProcessorTime.TotalSeconds:F3}s peak {process.PeakWorkingSet64/1048576d:F2}MiB");
        return 0;
    }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
}
}

