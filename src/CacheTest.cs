using System.Diagnostics;
internal static class CacheTest {
    internal static int Run(){
        using var me=Process.GetCurrentProcess();
        long Bytes(){me.Refresh();return me.PrivateMemorySize64;}
        foreach(bool custom in new[]{false,true}){
            using var pool=new FramePool(custom);
            uint[] src=new uint[32400],dst=new uint[32400];
            int cap=(custom?8:6)*1024*1024;
            var box=new Rectangle(12,9,120,123);
            if(pool.CommittedBytes!=0)throw new Exception("Eager cache.");
            for(int pass=0;pass<3;pass++){
                long before=Bytes();
                for(int i=0;i<1650;i++){
                    int v=i%33;
                    src.AsSpan(1000,1728).Fill((uint)i+42);
                    for(int j=0;j<2300;j++)src[3500+j]=(uint)((j+i)*7709);
                    pool.Store(i,v,src,i,-i,box);
                    if(!pool.TryRestore(i,v,dst,out var x,out var y,out var b)||x!=i||y!=-i||box!=b||
                       !dst.AsSpan().SequenceEqual(src))throw new InvalidDataException("Cache hit differs.");
                    if(pool.TryRestore(i,v+1,dst,out _,out _,out _))throw new Exception("False hit.");
                }
                if(pool.CommittedBytes!=cap)throw new Exception("Unexpected capacity.");
                var full=Bytes();
                pool.OnHidden();pool.OnHidden();
                long hidden=Bytes();
                if(pool.CommittedBytes!=0||pool.TryRestore(1649,1649%33,dst,out _,out _,out _))throw new Exception("Did not discard.");
                Console.WriteLine($"custom={custom} pass={pass} before={before} full={full} hidden={hidden} delta={full-hidden}");
            }
        }
        foreach(var id in new[]{Coat.Tora,Coat.Custom}){
            using var r=new Renderer();
            r.SetCoat(id,id==Coat.Custom?Pattern.Default(Coat.Calico) with {Marks=[Spot.Whole(1,0x985253)]}:null);
            r.MotionHz=144;r.FadeAfterNap=true;
            using var s=new Surface(1);
            for(int i=0;i<3400;i++){
                r.IdleSeconds=i/144d;
                r.Render(s.Pixels,1d/144,300,200,s.Scale,false,false,false,0);
            }
            if(r.Opacity!=0||r.Bank.Fur?.Pool?.CommittedBytes!=0)throw new Exception("Live fade did not trim.");
            for(int i=1;i<48;i++)r.Render(s.Pixels,1d/144,300+i*2,200,s.Scale,false,false,false,0);
            if(r.Opacity==0||!(r.Bank.Fur?.Pool?.CommittedBytes>0))throw new Exception("Wake did not recommit.");
            Console.WriteLine($"{id} released its pixel pages after fade and resumed.");
        }
        return 0;
    }
}
