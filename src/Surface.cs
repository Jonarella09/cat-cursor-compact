using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using static Native;

internal sealed unsafe partial class Surface : IDisposable
{
    const int N=Renderer.Size;
    nint dc,bitmap,previous,dib,source;
    readonly int[] indices;
    readonly uint[] weights;
    readonly Size crop;
    public readonly int Width;
    public double Scale => Width/(double)N;
    public nint Pixels => source;
    int shownKey=-1, shownSize=-1, mapped=-1;
    byte shownAlpha;
    Atlas? shownBank;
    Point lastPosition, origin;
    nint shownHwnd;
    int shownVariant;
    Rectangle shownBounds, support, damage;
    internal bool Compact=true;
    Size small, step, limit;
    Rectangle viewport;
    internal Size PresentedSize=>viewport.Size;
    internal bool UsingWide=>!viewport.IsEmpty&&viewport.Size!=small;
    // Forget an oversize pose only on a real hide. Force a complete upload on return.
    internal void ResetHiddenViewport(){viewport=Rectangle.Empty;InvalidatePresenter();}

    static int Grow(int current,int required,int step,int limit,int maximum){
        if(required<=current)return current;
        // A live size preview can exceed the committed profile. Avoid resizing
        // on every slider tick, even then expanding only the overflowing axis.
        if(required>limit)return maximum;
        int steps=(required-current+step-1)/step;
        return Math.Min(limit,current+steps*step);
    }
    int restGroup;
    static int StableLoop(int key){
        if(key>=FineBank.Tail && key<FineBank.End)return key<FineBank.Sit?1:2;
        if(key>=FineBank.Dream&&key<FineBank.Walk&&(key-FineBank.Dream)%948>=428)return 3;
        return 0;
    }
    Rectangle ChooseViewport(bool changed,int key) {
        if(!Compact)return new(Point.Empty,crop);
        
        int group=StableLoop(key);
        bool entered=group!=restGroup||viewport.IsEmpty;
        restGroup=group;
        if(!entered&&(!changed||viewport.Contains(support)))return viewport;
        // Only shrink on a transition into an authored, stationary loop.
        // On overflow, return to the normal budget, never resize each frame.
        var size=entered||group!=0?small:viewport.Size;
        if(entered&&changed&&group!=0&&(support.Width+2)*(support.Height+2)*10<9*small.Width*small.Height){
            size=new Size(Math.Min(size.Width,support.Width+2),Math.Min(size.Height,support.Height+2));
        }
        int w=Grow(size.Width,support.Width,step.Width,limit.Width,crop.Width);
        int h=Grow(size.Height,support.Height,step.Height,limit.Height,crop.Height);
        // Keep each origin stable until that axis grows or the pose moves out.
        int x=viewport.Width==w?viewport.X:(crop.Width-w)/2;
        int y=viewport.Height==h?viewport.Y:(crop.Height-h)/2;
        return new Rectangle(
            Math.Clamp(x,Math.Max(0,support.Right-w),Math.Min(support.Left,crop.Width-w)),
            Math.Clamp(y,Math.Max(0,support.Bottom-h),Math.Min(support.Top,crop.Height-h)),
            w,h);
    }

    nint SourceAt(Rectangle region)=>dib+4*(region.Y*crop.Width+region.X);
    internal bool PartialUpdates;
    internal bool ReuseBorders=true;
    internal bool Regions=true;
    internal Rectangle LastPatch {get;private set;}
    internal Size LayerSize=>crop;
    // At 1x the compositor reads the original rows directly. Only diagnostic
    // callers need the contiguous reference crop for that frame.
    bool snapshotPending;
    void EnsureSnapshot(){
        if(!snapshotPending)return;
        CopyNative(origin,false);
        snapshotPending=false;
    }
    internal ReadOnlySpan<uint> LayerPixels {
        get{EnsureSnapshot();return new((void*)dib,crop.Width*crop.Height);}
    }

    readonly int canvas;
    internal bool Large=>canvas>Width;
    static Size LayerExtent(int length){
        // Largest bank bounds, filter footprint and rounding, within the canvas.
        int Extent(int n)=>Math.Min(length,((n+1)*length+N-1)/N+2);
        return new Size(Extent(171),Extent(149));
    }
    internal void SetViewportBudget(int maximumPercent){
        // Follow the larger saved size without reallocating the backing bitmap.
        // Match the renderer's zoom calculation before rounding to even sides.
        double zoom=Math.Clamp(maximumPercent,15,115)*.01;
        int budget=Math.Min(canvas,2*(int)Math.Round(Width*.5*zoom));
        int Scaled(int n)=>(n*budget+N-1)/N;
        // Walking and idle need at most 128 x 132. Allow one scaled pixel for
        // the filter and one output pixel for rounding the two edges.
        Size next=new(Scaled(128+1)+1,Scaled(132+1)+1);
        if(small==next)return;
        small=next;
        // At 1x the first step fits reading (146 x 142 plus guards), the
        // second width step fits braking. Reserve the limit for larger poses.
        step=new Size(Scaled(18),Scaled(10));
        limit=LayerExtent(budget);
        ResetHiddenViewport();
    }
    public Surface(double scale,bool large=false,int maximumPercent=100)
    {
        Width = 2*(int)Math.Round(N*Math.Clamp(scale,0.75,4)*.5);
        // Paired stationary tests found mixed results at 1x. Reserve the
        // extra API for larger surfaces and let --dirty-test force either path.
        PartialUpdates=Width>=N*3/2;
        // Keep gesture thresholds and monitor DPI independent of the artwork.
        canvas=large?2*(int)Math.Round(Width*.5*(CursorSizes.Max*.01)):Width;
        indices=new int[canvas];
        weights=new uint[canvas];
        crop=LayerExtent(canvas);
        SetViewportBudget(maximumPercent);
        try {
            dc=CreateCompatibleDC(0);
            if(dc==0) throw new Win32Exception();
            BitmapInfo header = new(){Size=(uint)sizeof(BitmapInfo),Width=crop.Width,Height=-crop.Height,Planes=1,BitCount=32};
            bitmap=CreateDIBSection(dc,ref header,0,out dib,0,0);
            if(bitmap==0||dib==0) throw new Win32Exception();
            previous=SelectObject(dc,bitmap);
            if(previous==0||previous==-1) throw new Win32Exception();
            source=(nint)NativeMemory.AllocZeroed((nuint)(N*N*4));
        } catch { Dispose(); throw; }
    }

    // Two pairs of premultiplied channels, with the original per-pass rounding.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Mix(uint a,uint b,uint w)
    {
        const uint rb=0x00ff00ff,round=0x00800080;
        uint r=(a&rb)*(256-w)+(b&rb)*w+round;
        uint g=((a>>8)&rb)*(256-w)+((b>>8)&rb)*w+round;
        return ((r>>8)&rb)|(g&~rb);
    }

    // Each 16-bit lane holds one channel. The rounded interpolation is at
    // most 255*256+128, so even negative deltas work modulo 65536.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector256<uint> Mix(Vector256<uint> a,Vector256<uint> b,Vector256<uint> w){
        var weight=(w|(w<<16)).AsUInt16();
        var r=a.AsUInt16()&Vector256.Create((ushort)255);
        var g=a.AsUInt16()>>8;
        var round=Vector256.Create((ushort)128);
        r=(r<<8)+((b.AsUInt16()&Vector256.Create((ushort)255))-r)*weight+round;
        g=(g<<8)+((b.AsUInt16()>>8)-g)*weight+round;
        return ((r>>8)|(g&Vector256.Create((ushort)0xff00))).AsUInt32();
    }

    // At 1/2 to <1x, each group of four outputs spans at most seven source
    // pixels plus the second tap. Plan two eight-pixel loads per block once
    // per pose. Both loads stay inside the source row, even at the right edge.
    struct ShrinkBlock {
        public int Offset,Left,Right;
        public Vector256<uint> Taps,Weights;
    }
    void PlanShrink(Span<ShrinkBlock> blocks,int left,int right){
        for(int i=0;i<blocks.Length;i++){
            // Recompute up to seven identical pixels to keep the tail in bounds.
            int x=Math.Min(left+i*8,right-8);
            int p=Math.Min(indices[x],N-8),q=Math.Min(indices[x+4],N-8);
            var bases=Vector256.Create(Vector128.Create(p),Vector128.Create(q));
            blocks[i]=new ShrinkBlock{
                Offset=x-left,Left=p,Right=q,
                Taps=(Vector256.LoadUnsafe(ref indices[x])-bases).AsUInt32(),
                Weights=Vector256.LoadUnsafe(ref weights[x])
            };
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void Horizontal(int row,int start,Span<uint> result,ReadOnlySpan<ShrinkBlock> blocks)
    {
        uint* src=(uint*)source+row*N;
        if(Avx2.IsSupported&&!blocks.IsEmpty){
            foreach(ref readonly var block in blocks){
                var lo=Vector256.Load(src+block.Left);
                var hi=Vector256.Load(src+block.Right);
                // Shrinking never samples the last pixel as the first tap.
                var u=block.Taps;
                var v=u+Vector256<uint>.One;
                var a=Avx2.Blend(Avx2.PermuteVar8x32(lo,u),Avx2.PermuteVar8x32(hi,u),0xf0);
                var b=Avx2.Blend(Avx2.PermuteVar8x32(lo,v),Avx2.PermuteVar8x32(hi,v),0xf0);
                Mix(a,b,block.Weights).CopyTo(result[block.Offset..]);
            }
            return;
        }
        int x=0;
        if(Avx2.IsSupported&&mapped>N){
            var last=Vector256.Create(N-1);
            for(;x<=result.Length-8;x+=8){
                var i=Vector256.LoadUnsafe(ref indices[x+start]);
                var j=Vector256.Min(i+Vector256<int>.One,last);
                // When enlarging, the eight indices on either side of the
                // filter fit in one eight-pixel window. Slide both loads
                // left at the right edge to stay inside this source row.
                int p=Math.Min(indices[x+start],N-8),q=Math.Min(p+1,N-8);
                var a=Avx2.PermuteVar8x32(Vector256.Load(src+p),(i-Vector256.Create(p)).AsUInt32());
                var b=Avx2.PermuteVar8x32(Vector256.Load(src+q),(j-Vector256.Create(q)).AsUInt32());
                var w=Vector256.LoadUnsafe(ref weights[x+start]);
                Mix(a,b,w).CopyTo(result[x..]);
            }
        }
        for(;x<result.Length;x++){
            int i=indices[x+start];
            uint a=src[i],b=src[Math.Min(i+1,N-1)];
            result[x]=a==b?a:Mix(a,b,weights[x+start]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Vertical(ReadOnlySpan<uint> a,ReadOnlySpan<uint> b,uint w,Span<uint> output)
    {
        if(w==0){a.CopyTo(output);return;}
        if(w==256){b.CopyTo(output);return;}
        int x=0;
        if(Vector.IsHardwareAccelerated){
            var low=new Vector<ushort>(255);
            var round=new Vector<ushort>(128);
            var weight=new Vector<ushort>((ushort)w);
            for(;x<=output.Length-Vector<uint>.Count;x+=Vector<uint>.Count){
                var p=Vector.AsVectorUInt16(new Vector<uint>(a[x..]));
                var q=Vector.AsVectorUInt16(new Vector<uint>(b[x..]));
                var r=p&low;var g=p>>8;
                r=(r<<8)+((q&low)-r)*weight+round;
                g=(g<<8)+((q>>8)-g)*weight+round;
                Vector.AsVectorUInt32((r>>8)|(g&~low)).CopyTo(output[x..]);
            }
        }
        for(;x<output.Length;x++)output[x]=Mix(a[x],b[x],w);
    }

    void CopyNative(Point from,bool reuse){
        int firstRow=reuse?support.Top:0,last=reuse?support.Bottom:crop.Height;
        int x=reuse?support.Left:0,bytes=4*(reuse?support.Width:crop.Width);
        for(int y=firstRow;y<last;y++)
            Buffer.MemoryCopy((uint*)source+(y+from.Y)*N+from.X+x,(uint*)dib+y*crop.Width+x,bytes,bytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    Point ScalePixels(int length,Rectangle box,bool reuse,bool nativeUpload)
    {
        // Conservative bilinear support. The destination offset compensates for
        // the crop so the root and hotspot are unchanged down to the last pixel.
        int Start(int i) => Math.Max(0, (2*i-1)*length/(2*N));
        int End(int i) => Math.Min(length, ((2*i+1)*length+2*N-1)/(2*N));
        int left=Start(box.Left),top=Start(box.Top),right=End(box.Right),bottom=End(box.Bottom);
        int inset=(canvas-length)/2;
        int x0=Math.Clamp(inset+(left+right-crop.Width)/2,0,canvas-crop.Width);
        int y0=Math.Clamp(inset+(top+bottom-crop.Height)/2,0,canvas-crop.Height);
        support=new Rectangle(left+inset-x0,top+inset-y0,right-left,bottom-top);
        if(support.Left<0||support.Top<0||support.Right>crop.Width||support.Bottom>crop.Height)
            throw new InvalidDataException("Invalid scaled pose bounds.");
        // Identical support means every pixel outside the box is already zero.
        // Overwrite every pixel inside it, including all newly transparent pixels.
        // Keep the conservative bounds for stable placement. A native
        // pose has no filter halo, so only the exact ink can be dirty.
        damage=length==N?new(box.X+inset-x0,box.Y+inset-y0,box.Width,box.Height):support;
        if(length*2>=N && length!=N){
            // A bilinear sample can touch ink only inside this pixel-center
            // interval. Retain the old viewport and clear previous damage.
            int InkStart(int i)=>Math.Max(0,((2*i-1)*length+N)/(2*N));
            int InkEnd(int i)=>Math.Min(length,((2*i+1)*length+N-1)/(2*N));
            damage=Rectangle.FromLTRB(InkStart(box.Left)+inset-x0,InkStart(box.Top)+inset-y0,
                                        InkEnd(box.Right)+inset-x0,InkEnd(box.Bottom)+inset-y0);
        }
        snapshotPending=nativeUpload;
        if(turn!=0){
            damage=support;
            TurnPixels(length,left,top,right,bottom);
            return new(x0,y0);
        }
        if(length==N&&canvas==N){
            if(!nativeUpload)CopyNative(new(x0,y0),reuse);
            return new(x0,y0);
        }
        if(length==N){
            // At 100% inside an oversized canvas, the crop can extend
            // beyond the source. Copy the pose into its padded position.
            var padded=new Span<uint>((void*)dib,crop.Width*crop.Height);
            if(!reuse)padded.Clear();
            for(int y=0;y<box.Height;y++)
                new ReadOnlySpan<uint>((uint*)source+(box.Y+y)*N+box.X,box.Width)
                    .CopyTo(padded.Slice((damage.Y+y)*crop.Width+damage.X,box.Width));
            return new(x0,y0);
        }
        if(length*2<N){
            Reduce(length,left,top,right,bottom,reuse);
            return new(x0,y0);
        }
        if(length!=mapped){
            for(int i=0;i<length;i++){
                double pos=Math.Clamp((i+.5)*N/length-.5,0,N-1);
                indices[i]=(int)pos;
                weights[i]=(uint)Math.Round((pos-(int)pos)*256);
            }
            mapped=length;
        }
        // Reuse the horizontal pass across adjacent rows. Only the transparent
        // border is skipped, including in the compact menu pose.
        var dest=new Span<uint>((void*)dib,crop.Width*crop.Height);
        if(!reuse)dest.Clear();
        int width=right-left;
        if(nativeOK&&length<N&&width>=8&&ScaleNative(left,top,comparePixels&&reuse))return new(x0,y0);
        Span<uint> first=stackalloc uint[width],second=stackalloc uint[width];
        Span<ShrinkBlock> blocks=Avx2.IsSupported&&length<N&&width>=8
            ?stackalloc ShrinkBlock[(width+7)/8]:[];
        if(!blocks.IsEmpty)PlanShrink(blocks,left,right);
        int prior=-1;
        for(int y=top;y<bottom;++y) {
            int row=indices[y];
            if(row!=prior){
                if(row==prior+1&&prior>=0){
                    Span<uint> temp=first;first=second;second=temp;
                }else Horizontal(row,left,first,blocks);
                Horizontal(Math.Min(row+1,N-1),left,second,blocks);
                prior=row;
            }
            int at=(y+inset-y0)*crop.Width+left+inset-x0;
            Vertical(first,second,weights[y],dest.Slice(at,width));
        }
        return new(x0,y0);
    }

    // Below half scale, bilinear sampling can skip stripes entirely. Average
    // premultiplied pixels by footprint. The four 16-bit lanes each hold
    // at most 180*255 between passes. No per-frame managed allocations.
    static ulong Spread(uint c)=>(c&255UL)|((c&0xff00UL)<<8)|((c&0xff0000UL)<<16)|((c&0xff000000UL)<<24);
    static uint Pack(ulong v)=>(uint)(((v&65535)+90)/180 | (((v>>16&65535)+90)/180<<8)
        | (((v>>32&65535)+90)/180<<16) | (((v>>48)+90)/180<<24));
    void Reduce(int length,int l,int t,int r,int b,bool reuse){
        var dst=new Span<uint>((void*)dib,crop.Width*crop.Height);
        if(!reuse)dst.Clear();
        Span<ulong> sum=stackalloc ulong[r-l];
        for(int y=t;y<b;y++){
            sum.Clear();
            for(int fy=y*N,stopY=fy+N;fy<stopY;){
                int sy=fy/length,endY=Math.Min(stopY,(sy+1)*length);
                uint* row=(uint*)source+sy*N;
                for(int x=l;x<r;x++){
                    ulong total=0;
                    for(int fx=x*N,stopX=fx+N;fx<stopX;){
                        int sx=fx/length,endX=Math.Min(stopX,(sx+1)*length);
                        total+=Spread(row[sx])*(uint)(endX-fx);
                        fx=endX;
                    }
                    sum[x-l]+=Spread(Pack(total))*(uint)(endY-fy);
                }
                fy=endY;
            }
            int offset=(support.Y+y-t)*crop.Width+support.X;
            for(int i=0;i<sum.Length;i++)dst[offset+i]=Pack(sum[i]);
        }
    }

    // Bounds in the output DIB. Only use the difference path if the
    // previous allocation, support, scale, and destination are still valid.
    [DllImport("Scale9.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    static extern int cat_resample9(nint source,nint dest,int stride,int rows,int width,int height,
        int* x,uint* wx,int* y,uint* wy,int compare,int* rect);
    static bool nativeOK=Avx2.IsSupported && Environment.GetEnvironmentVariable("CATCURSOR_MANAGED_SCALE")!="1";
    static readonly bool comparePixels=Environment.GetEnvironmentVariable("CATCURSOR_TEST_DIFF")=="1";
    internal int NativeFrames,DiffFrames,SkippedUploads;
    internal long DamagePixels,PriorPixels;
    Rectangle? delta;
    bool ScaleNative(int left,int top,bool mayCompare)
    {
        int* box=stackalloc int[4];
        try {
            fixed(int* i=indices)fixed(uint* w=weights){
                if(cat_resample9(source,SourceAt(support),crop.Width,crop.Height-support.Y,support.Width,support.Height,
                      i+left,w+left,i+top,w+top,mayCompare?1:0,box)!=1)return false;
            }
        }catch(Exception ex)when(ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException){
            nativeOK=false;return false;
        }
        NativeFrames++;
        if(mayCompare){
            DiffFrames++;
            delta=new Rectangle(support.X+box[0],support.Y+box[1],box[2],box[3]);
        }
        return true;
    }

    internal Point Placement=>lastPosition;
    internal Point LogicalOrigin(Point hostPosition)=>new(hostPosition.X-viewport.X,hostPosition.Y-viewport.Y);
    internal void NewAccent()=>shownKey=-2;
    internal void InvalidatePresenter()=>shownHwnd=0;
    internal void VerifyUpload(CompositionHost host){
        EnsureSnapshot();
        host.Check(SourceAt(viewport),viewport.Size,crop.Width*4);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    void PresentCore(nint hwnd,Point center,Renderer renderer,CompositionHost? host)
    {
        if(host!=null)hwnd=host.Handle;
        int length=Math.Min(canvas,2*(int)Math.Round(Width*.5*renderer.Zoom));
        bool same=shownHwnd==hwnd&&shownSize==length&&shownBank==renderer.Bank;
        Rectangle bounds=renderer.Bank.Bounds;
        bool unchanged=same&&shownKey==renderer.VisualKey&&shownVariant==renderer.Variant&&bounds==shownBounds;
        // Transparent padding remains clear even when the window moves or fades.
        // The OS update has stricter constraints than the CPU copy.
        bool stable=same&&bounds==shownBounds;
        int current=length*2<N?0:renderer.TurnUnits;
        if(current!=turn||current!=0&&(renderer.TurnYaw!=turnYaw||renderer.AnchorX!=turnX||renderer.AnchorY!=turnY))
            stable=unchanged=false;
        turn=current;turnYaw=renderer.TurnYaw;turnX=renderer.AnchorX;turnY=renderer.AnchorY;
        if(turn!=0){
            // The presentation crop must cover the rotated ink, including
            // the old edge of a tail that now exposes transparent pixels.
            stable=false;
            int padX=(Math.Abs(turn)*64+1023)/1024+1,padY=(Math.Abs(turn)*46+1023)/1024+1;
            Rectangle enlarged=Rectangle.FromLTRB(Math.Max(0,bounds.Left-padX),Math.Max(0,bounds.Top-padY),
                Math.Min(N,bounds.Right+padX),Math.Min(N,bounds.Bottom+padY));
            if(enlarged.Width<=171&&enlarged.Height<=149)bounds=enlarged;
            else turn=0;
        }
        var previousDamage=damage;
        bool patch=PartialUpdates&&!unchanged&&stable&&shownAlpha==renderer.Opacity;
        bool nativeUpload=turn==0&&host!=null&&length==N&&canvas==N;
        delta=null;
        if(!unchanged)origin=ScalePixels(length,bounds,ReuseBorders&&stable,nativeUpload);
        Point dst = new(center.X+renderer.OffsetX-canvas/2+origin.X,center.Y+renderer.OffsetY-canvas/2+origin.Y);
        LastPatch=Rectangle.Empty;
        if(host!=null){
            // Both bounds are in the same local crop. Refresh pixels that
            // disappeared as well as newly visible ones on every pose change.
            var update=Regions&&!unchanged&&shownHwnd==hwnd&&!previousDamage.IsEmpty
                ?Rectangle.Union(previousDamage,damage):Rectangle.Empty;
            var next=ChooseViewport(!unchanged,renderer.VisualKey);
            if(viewport.Size!=next.Size){update=Rectangle.Empty;unchanged=false;}
            else if(viewport!=next){
                unchanged=false;
                if(!update.IsEmpty){
                    var before=previousDamage;before.Offset(-viewport.X,-viewport.Y);
                    var after=damage;after.Offset(-next.X,-next.Y);
                    update=Rectangle.Union(before,after);
                }
            }else if(!update.IsEmpty){
                PriorPixels+=update.Width*update.Height;
                if(delta is Rectangle diff){
                    if(diff.Width==0){unchanged=true;SkippedUploads++;}
                    update=diff;
                }
                DamagePixels+=update.Width*update.Height;
                update.Offset(-next.X,-next.Y);
            }
            viewport=next;
            dst.Offset(next.X,next.Y);
            // Both composition backends accept a row stride. At native scale
            // the crop origin and viewport are offsets in the original 180x180
            // image. The dirty rectangle stays relative to the viewport.
            nint pixels=nativeUpload?source+4*((origin.Y+next.Y)*N+origin.X+next.X):SourceAt(next);
            int stride=4*(nativeUpload?N:crop.Width);
            host.Present(unchanged?0:pixels,next.Size,stride,dst,renderer.Opacity,update,renderer.FractionX,renderer.FractionY);
            shownKey=renderer.VisualKey;shownSize=length;lastPosition=dst;
            shownHwnd=hwnd;shownVariant=renderer.Variant;shownBounds=renderer.Bank.Bounds;
            shownAlpha=renderer.Opacity;shownBank=renderer.Bank;
            return;
        }
        if(unchanged&&shownAlpha==renderer.Opacity){
            if(lastPosition!=dst&&!SetWindowPos(hwnd,0,dst.X,dst.Y,0,0,0x215))throw new Win32Exception();
            lastPosition=dst;
            return;
        }
        Size size = crop;
        Point src=default;
        uint blend=0x01000000u|((uint)renderer.Opacity<<16);
        if(patch&&dst==lastPosition){
            if(DirtyLayer.Submit(hwnd,dc,size,blend,support))LastPatch=support;
            else PartialUpdates=false; // Retry this same frame in full and keep the fallback.
        }
        if(LastPatch.IsEmpty&&!UpdateLayeredWindow(hwnd,0,ref dst,ref size,dc,ref src,0,ref blend,2))
            throw new Win32Exception();
        shownKey=renderer.VisualKey;shownSize=length;lastPosition=dst;
        shownHwnd=hwnd;shownVariant=renderer.Variant;shownBounds=renderer.Bank.Bounds;
        shownAlpha=renderer.Opacity;shownBank=renderer.Bank;
    }

    public void Dispose()
    {
        if(dc!=0&&previous!=0&&previous!=-1) SelectObject(dc,previous);
        if(bitmap!=0) DeleteObject(bitmap);
        if(dc!=0) DeleteDC(dc);
        if(source!=0) NativeMemory.Free((void*)source);
        previous=bitmap=dc=source=dib=0;
    }
}
