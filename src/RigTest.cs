using System.Numerics;

internal static class RigTest
{
    internal static int Run(){
        using var original=new Atlas(true);
        using var painted=new Atlas(Coat.Calico);
        var f=painted.Fur!;
        uint[] normal=new uint[180*180],target=new uint[180*180];
        int total=0,gaze=0,longRun=0;
        var mask=new Vector<uint>(0xff000000u);
        void Compare(int key){
            for(int i=0;i<normal.Length;i+=Vector<uint>.Count){
                if(((new Vector<uint>(normal,i)^new Vector<uint>(target,i))&mask)!=Vector<uint>.Zero)
                    throw new Exception($"Alpha difference at {key}, vector {i}.");
            }
            total++;
        }
        using var reach=new ReachFile(true,Coat.Calico);
        using var baseReach=new ReachFile(true,Coat.OrangeTabby);
        for(int key=0;key<Atlas.Total;key++){
            original.Expand(key,normal,out int x,out int y);
            painted.Expand(key,target,out int u,out int v);
            if(u!=x||v!=y||painted.Bounds!=original.Bounds)throw new Exception($"Placement mismatch {key}");
            Compare(key);
            if(key>=3136)continue;
            for(int j=1;j<=(key>=1856?14:12);j++){
                if(j<=12&&!painted.Face.Available(key,j))continue;
                original.Decode(key,normal,out _,out _);
                painted.Decode(key,f.Source,out _,out _);
                var box=painted.Bounds;var b=original.Bounds;
                if(j<=12){
                    painted.Face.Apply(key,j,f.Source,ref box);
                    original.Face.Apply(key,j,normal,ref b);gaze++;
                }else{
                    reach.Apply(key,j-12,f.Source,ref box);baseReach.Apply(key,j-12,normal,ref b);longRun++;
                }
                f.Paint(key,j<=12?j:(j-12)<<4,x,y,box,target);Compare(key);
            }
        }
        foreach(bool nap in new[]{false,true}){
            int count=nap?768:1792;
            string name=nap?"OrangeDoze":"OrangeCarry";
            using var baseline=new PoseFile(name,count,4,Coat.OrangeTabby);
            using var sample=new PoseFile(name,count,4,Coat.Calico);
            for(int i=0;i<count;i++){
                baseline.Expand(i,normal,out _,out _);
                sample.Expand(i,f.Source,out int dx,out int dy);
                int key=Atlas.Total+(nap?1792:0)+i;
                f.Paint(key,0,dx,dy,sample.Bounds,target);Compare(key);
            }
        }
        Console.WriteLine($"{total} original and marked alpha masks matched, including {gaze} gaze, {longRun} longer stride, 1792 carrying and 768 doze variants.");
        return 0;
    }
}
