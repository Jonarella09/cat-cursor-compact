using System.Diagnostics;
using System.Drawing.Imaging;

internal static class TemplateTest
{
    static void Check(bool ok,string message){
        if(!ok)throw new InvalidOperationException(message);
    }
    // Compare the full 3D render with the live silhouette at the same yaw
    // and pitch, without moving the result to improve the score.
    static unsafe void OutlineMatch(){
        using var model=new ModelView();
        uint[] pixels=new uint[180*180];
        const int width=428,height=336;
        foreach(var coat in new[]{Coat.Snowdrop,Coat.Calico,Coat.Black}){
            using var atlas=new Atlas(coat);
            Pattern p=Pattern.Default(coat);
            for(int pose=0;pose<3;pose++){
                int count=0,worst=-1;double min=2,total=0;
                for(int angle=0;angle<64;angle+=pose==2?2:1){
                    atlas.Expand(IdentityTest.Key(pose,angle),pixels,out _,out _);
                    var bounds=atlas.Bounds;
                    var frame=model.Render(width,height,angle*5.625,22,pose,p);
                    float scale=Math.Min(width*.87f/bounds.Width,height*.86f/bounds.Height);
                    var bits=frame.LockBits(new(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                    int both=0,either=0;
                    try{
                        for(int y=0;y<height;y++){
                            int cy=(int)Math.Floor(bounds.Top+bounds.Height*.5f+(y+.5f-height*.5f)/scale);
                            uint* row=(uint*)((byte*)bits.Scan0+y*bits.Stride);
                            for(int x=0;x<width;x++){
                                int cx=(int)Math.Floor(bounds.Left+bounds.Width*.5f+(x+.5f-width*.5f)/scale);
                                bool reference=(uint)cx<180&&(uint)cy<180&&(pixels[cx+180*cy]>>24)>=128;
                                bool render=row[x]>>24>=128;
                                if(render||reference)either++;
                                if(render&&reference)both++;
                            }
                        }
                    }finally{frame.UnlockBits(bits);}
                    double score=both/(double)either;
                    if(score<min){min=score;worst=angle;}
                    total+=score;count++;
                }
                Console.WriteLine($"{coat} {new[]{"Stand","Step","Nap"}[pose]} silhouette IoU over {count} views at 22 degrees, mean {total/count:P2}, min {min:P2} at {worst*5.625} degrees.");
                Check(min>.94,"Misaligned pose");
            }
        }
    }
    public static int Run(string folder){
        var src=new uint[180*180];var dst=new uint[src.Length];int equal=0,hits=0;
        foreach(var coat in Coats.All){
            var pattern=Pattern.OpeningCoat(coat);
            Check(pattern.Base==coat,"Mismatched template "+coat);
            var path=Path.Combine(folder,"test "+coat+".json");
            pattern.Save(path);
            var copy=Pattern.Load(path);
            Check(copy.Base==coat&&copy.Ink.SequenceEqual(pattern.Ink),"Round trip "+coat);
            using var live=new Atlas(coat);
            using var draft=new Atlas(Coat.Custom,copy);
            for(int pose=0;pose<3;pose++){
                for(int i=0;i<64;i+=pose==2?2:1){
                    int n=IdentityTest.Key(pose,i);
                    live.Expand(n,src,out int ox,out int oy);
                    draft.Expand(n,dst,out int dx,out int dy);
                    Check(live.Bounds==draft.Bounds&&dx==ox&&dy==oy&&src.SequenceEqual(dst),"Changed exact pose "+coat+" / "+n);
                    equal++;
                }
            }
            draft.Expand(0,dst,out _,out _);
            var fur=draft.Fur!;
            Spot center=default;
            for(int y=20;y<160&&center.Radius==0;y+=3)
                for(int x=20;x<160;x+=3){
                    if(fur.Pick(x,y,6,0xfe28e9,out var temp)&&temp.Part==6&&temp.Z>14&&Math.Abs(temp.X)<5){
                        center=temp;break;
                    }
                }
            Check(center.Radius>0,"No head pixel "+coat);
            var paint=copy with{Marks=[center]};fur.Set(paint);
            draft.Expand(0,dst,out _,out _);
            Check(dst.Any(c=>c==0xfffe28e9),"Paint invisible "+coat);
            if(paint.BuiltIn){
                var runs=new uint[8192];
                draft.Expand(0,dst,out int dx,out int dy);
                int count=fur.BrushRuns(0,dx,dy,new Dictionary<int,int>{{0xfe28e9,0}},runs);
                Check(count>0,"Missing compiled paint "+coat);
                live.Expand(0,src,out _,out _);
                var predicted=src.ToArray();
                foreach(uint code in runs.AsSpan(0,count)){
                    int index=(int)(code&32767),len=1+(int)(code>>15&31);
                    for(int i=index;i<index+len;i++)predicted[i]=0xfffe28e9;
                }
                if(!predicted.SequenceEqual(dst)){
                    int i=Enumerable.Range(0,src.Length).First(j=>predicted[j]!=dst[j]);
                    throw new InvalidOperationException($"Paint compiler changed brush at the crown {coat}, {i} expected {dst[i]:X} got {predicted[i]:X} from {src[i]:X}");
                }
            }
            fur.Set(copy with{Marks=[center,center with{Color=-1}]});
            draft.Expand(0,dst,out _,out _);
            live.Expand(0,src,out _,out _);
            Check(src.SequenceEqual(dst),"Erase changed pixels "+coat);
            hits++;
        }
        Console.WriteLine($"Compared {equal} native and Studio cursor images pixel for pixel across {hits} coats. JSON, paint and erasing checked.");
        OutlineMatch();
        using var model=new ModelView();
        foreach(var coat in new[]{Coat.Snowdrop,Coat.Calico,Coat.Black}){
            var p=Pattern.Default(coat);
            int ok=0;
            for(int i=0;i<72;i++){
                double pitch=22+i%5*28-56;
                model.Render(384,296,i*5,pitch,i%3,p);
                for(int y=20;y<276;y+=12)for(int x=25;x<360;x+=12){
                    if(model.Sample(x,y)<0)continue;
                    Check(model.Pick(x,y,2,0x54abc6,out Spot mark)&&mark.Valid,"Missing pick at "+x+","+y+" heading "+i*5);
                    ok++;
                }
            }
            double[] times=new double[80];
            for(int i=-8;i<times.Length;i++){
                long t=Stopwatch.GetTimestamp();
                model.Render(686,510,36+i*3.77,22,0,p);
                if(i>=0)times[i]=Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            }
            Array.Sort(times);
            Console.WriteLine($"{coat}, {ok} surface points. CPU render only at 686x510, median {times[40]:F2} ms, p95 {times[75]:F2} ms");
        }
        return 0;
    }
}
