using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Diagnostics;
internal static class CoverageTest
{
    internal const int Blue=0x1770c4;
    static void Assert(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
    public static int Run(string folder){
        Console.WriteLine($"AVX2 {System.Runtime.Intrinsics.X86.Avx2.IsSupported}, SIMD lanes {System.Numerics.Vector<float>.Count}");
        using var model=new ModelView();
        Pattern p=Pattern.Default(Coat.Snowdrop);
        var marks=new List<Spot>();
        void Sweep(double yaw,double pitch){
            model.Render(480,390,yaw,pitch,0,p);
            for(int y=1;y<389;y+=7)for(int x=1;x<479;x+=7)
                if(model.Pick(x,y,5,Blue,out var m)&&m.Part>=6)marks.Add(m);
        }
        Sweep(33.75,22);
        var one=p with{Marks=marks.ToArray()};
        foreach(var v in new[]{(0,0),(90,0),(180,0),(270,0),(0,80),(0,-75)})Sweep(v.Item1,v.Item2);
        var all=p with{Marks=marks.ToArray()};
        Console.WriteLine($"Single angle {one.Marks.Length} spots, seven angles {all.Marks.Length} spots.");
        var solid=p with{Marks=[Spot.Whole(6,Blue),Spot.Whole(7,Blue),Spot.Whole(8,Blue)]};
        var patterns=new[]{one,all,all with{Base=Coat.Calico,Ink=Pattern.Default(Coat.Calico).Ink},solid};
        Sheet(folder,"Coverage",patterns);
        var path=Path.Combine(folder,"fill-roundtrip.json");
        solid.Save(path);var copy=Pattern.Load(path);
        Assert(copy.Marks.SequenceEqual(solid.Marks)&&copy.Base==solid.Base,"Fill roundtrip");
        var undo=new BrushMap([..copy.Marks,new Spot(6,11,18,1,3,-1)]);
        Assert(undo.Lookup(6,new(11,18,1),123)==123&&undo.Lookup(6,new(3,20,1),123)==Blue,"Erase over group");
        foreach(var coat in new[]{Coat.Snowdrop,Coat.Calico,Coat.Black})Compare(coat);
        return 0;
    }
    static void Compare(Coat coat){
        int[] ids=Coats.Patterned(coat)?[6,7,8]:[0,7,8];
        var p=Pattern.Default(coat) with{Marks=ids.Select(i=>Spot.Whole(i,Blue)).ToArray()};
        // A single unreachable mark forces the existing projected brush path.
        var q=p with{Marks=[..p.Marks,new Spot(0,110,110,110,1,0xaffef1)]};
        Assert(p.MapOnly&&!q.MapOnly,"Fast path not exercised");
        using var fast=new Atlas(Coat.Custom,p);
        using var reference=new Atlas(Coat.Custom,q);
        var a=new uint[180*180];var b=new uint[a.Length];
        int[] keys=Enumerable.Range(0,800).Select(i=>i<64?i:i*103%Atlas.Total).ToArray();
        int frames=0,different=0,max=0;
        foreach(int key in keys){
            fast.Expand(key,a,out _,out _);
            reference.Expand(key,b,out _,out _);
            if(!a.AsSpan().SequenceEqual(b)){
                int diffs=0;
                for(int i=0;i<a.Length;i++)if(a[i]!=b[i])diffs++;
                frames++;different+=diffs;max=Math.Max(max,diffs);
            }
        }
        double Time(Atlas cat){
            long start=Stopwatch.GetTimestamp();
            foreach(int key in keys)cat.Expand(key,a,out _,out _);
            return Stopwatch.GetElapsedTime(start).TotalMicroseconds/keys.Length;
        }
        var old=new double[5];var direct=new double[5];
        for(int j=0;j<5;j++){
            if((j&1)==0){old[j]=Time(reference);direct[j]=Time(fast);}
            else{direct[j]=Time(fast);old[j]=Time(reference);}
        }
        Array.Sort(old);Array.Sort(direct);
        Console.WriteLine($"{coat} {keys.Length} frames, {frames} changed, {different} different pixels, max {max}. Median of five CPU runs in microseconds per frame: projected {old[2]:F2}, mapped {direct[2]:F2}");
        Assert(different==0,"Solid map differed from projected brush results");
    }
    internal static unsafe void Sheet(string folder,string name,Pattern[] patterns){
        using var bmp=new Bitmap(4*270,patterns.Length*230);
        using var g=Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(224,239,234));
        g.InterpolationMode=InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        using var model=new ModelView();
        uint[] pixels=new uint[180*180];
        int r=0;
        foreach(var design in patterns){
            using var draft=new Atlas(Coat.Custom,design);
            var rig=model.Render(540,460,33.75,22,0,design);
            g.DrawImage(rig,0,r*230,270,230);
            int c=1;
            foreach(int angle in new[]{6,0,40}){
                draft.Expand(angle,pixels,out _,out _);
                if(r<2&&angle==6){
                    int misses=draft.Fur!.CrownMisses(design,pixels);
                    Console.WriteLine($"Crown misses for sweep {r+1}: {misses}");
                    if(r==1)Assert(misses==0,"Unpainted forehead");
                }
                var box=draft.Bounds;
                float s=Math.Min(240f/box.Width,215f/box.Height);
                fixed(uint* data=pixels){
                    using var frame=new Bitmap(180,180,720,PixelFormat.Format32bppPArgb,(nint)data);
                    g.DrawImage(frame,c*270+135-(box.Left+.5f*box.Width)*s,r*230+115-(box.Top+.5f*box.Height)*s,180*s,180*s);
                }
                c++;
            }
            r++;
        }
        bmp.Save(Path.Combine(folder,name+".png"),ImageFormat.Png);
    }
}
