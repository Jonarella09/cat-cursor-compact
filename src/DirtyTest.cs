using System.Diagnostics;
using System.Runtime.InteropServices;

// Two hidden layered windows, no mouse registration. Compare the exact resulting
// bitmap obtained by applying only the submitted patches against full redraws.
internal static unsafe class DirtyTest
{
    [DllImport("kernel32.dll")] static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(nint t,out ulong n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    sealed class Layer : NativeWindow, IDisposable
    {
        internal Layer()=>CreateHandle(new CreateParams{Style=unchecked((int)0x80000000),ExStyle=0x080800A0,Width=1,Height=1});
        public void Dispose()=>DestroyHandle();
    }
    static ulong Cycles()=>QueryThreadCycleTime(GetCurrentThread(),out var n)?n:throw new InvalidOperationException();
    internal static int Run()
    {
        Console.WriteLine("Hidden full vs stationary dirty rectangles. Identical idle loops. Timing includes draw and window submission, no physical scanout.");
        foreach(double scale in new[]{1d,1.5,2d}){
            using var window=new Layer();
            using var other=new Layer();
            using var full=new Surface(scale){PartialUpdates=false,ReuseBorders=false};
            using var patch=new Surface(scale){PartialUpdates=true};
            using var cat=new Renderer();
            int pitch=full.LayerSize.Width;
            var composed=new uint[full.LayerPixels.Length];
            int changes=0,checks=0;long area=0;
            void Check(double seconds,bool menu=false,int move=0){
                var p=new Point(480+move,420);
                cat.IdleSeconds=seconds;
                cat.Render(full.Pixels,1d/60,p.X,p.Y,scale,false,false,menu,0);
                new ReadOnlySpan<uint>((void*)full.Pixels,Renderer.Size*Renderer.Size)
                    .CopyTo(new Span<uint>((void*)patch.Pixels,Renderer.Size*Renderer.Size));
                full.Present(window.Handle,p,cat);
                patch.Present(other.Handle,p,cat);
                var box=patch.LastPatch;
                if(box.IsEmpty)patch.LayerPixels.CopyTo(composed);
                else{
                    if(box.Left<0||box.Top<0||box.Right>pitch||box.Bottom>full.LayerSize.Height)
                        throw new InvalidDataException("Invalid dirty rectangle.");
                    for(int y=box.Top;y<box.Bottom;y++){
                        int pos=y*pitch+box.Left;
                        patch.LayerPixels.Slice(pos,box.Width).CopyTo(composed.AsSpan(pos,box.Width));
                    }
                    changes++;area+=box.Width*box.Height;
                }
                if(!full.LayerPixels.SequenceEqual(composed)||!full.LayerPixels.SequenceEqual(patch.LayerPixels))
                    throw new InvalidDataException($"Stale pixels at {scale}x, frame {checks}, patch {box}.");
                checks++;
            }
            foreach(bool orange in new[]{false,true}){
                cat.Reset();cat.SetOrange(orange);
                for(int i=0;i<240;i++)Check(.4+i/60d);
                for(int i=0;i<48;i++)Check(4.4+i*2.1/47);
                for(int i=0;i<72;i++)Check(6.5+i/20d);
                for(int i=0;i<41;i++)Check(19.4+i/40d);
                for(int i=0;i<64;i++)Check(i/60d,true);
                for(int i=0;i<40;i++)Check(0,false,i*4);
            }
            if(!patch.PartialUpdates||changes==0)throw new InvalidOperationException("No dirty uploads accepted. Use full uploads on this system.");
            if(IsWindowVisible(window.Handle)||IsWindowVisible(other.Handle))throw new InvalidOperationException("Unexpected visible test window.");
            Console.WriteLine($"{scale}x: {checks} identical DIBs and reconstructed images, {changes} partial updates, {area*100d/changes/composed.Length:F1}% mean area for partial.");
            const int n=240;
            long[][] ticks=[new long[4*n],new long[4*n]];
            double[][] cycles=[new double[4],new double[4]];
            for(int k=-1;k<4;k++)for(int j=0;j<2;j++){
                int m=(k&1)^j;
                var layer=m==0?full:patch;
                nint hwnd=m==0?window.Handle:other.Handle;
                cat.SetOrange(k>=2);cat.Reset();
                var p=new Point(460,412);
                int partial=0;
                ulong before=Cycles();
                for(int i=0;i<n;i++){
                    long start=Stopwatch.GetTimestamp();
                    cat.IdleSeconds=.4+i/60d;
                    cat.Render(layer.Pixels,1d/60,p.X,p.Y,scale,false,false,false,0);
                    layer.Present(hwnd,p,cat);
                    if(!layer.LastPatch.IsEmpty)partial++;
                    if(k>=0)ticks[m][n*k+i]=Stopwatch.GetTimestamp()-start;
                }
                if(k>=0)cycles[m][k]=(Cycles()-before)/1e6;
                if(m==1&&partial<n-3)throw new InvalidOperationException($"Unexpected stationary full updates. {partial}/{n} partial.");
            }
            for(int m=0;m<2;m++){
                Array.Sort(ticks[m]);int count=ticks[m].Length;
                Console.WriteLine($"  {(m==0?"full ":"dirty")} p50/p95 us {ticks[m][count/2]*1e6/Stopwatch.Frequency:F1}/{ticks[m][count*95/100]*1e6/Stopwatch.Frequency:F1}, UI thread Mcycles per pass {string.Join(", ",cycles[m].Select(c=>c.ToString("F2")))}.");
            }
            Console.WriteLine($"  Dirty/full thread cycles {cycles[1].Sum()/cycles[0].Sum():P1}");
        }
        return 0;
    }
}
