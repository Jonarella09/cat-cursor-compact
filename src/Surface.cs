using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Native;

internal sealed unsafe class Surface : IDisposable
{
    const int N=Renderer.Size;
    nint dc,bitmap,previous,dib,source;
    readonly record struct Sample(int A,int B,uint W);
    readonly Sample[] map;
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
    Rectangle shownBounds, support;
    internal bool Compact=true;
    readonly Size small;
    Rectangle viewport;
    bool wide;
    internal Size PresentedSize=>viewport.Size;
    internal bool UsingWide=>wide;
    // Forget an oversize pose only on a real hide. Force a complete upload on return.
    internal void ResetHiddenViewport(){wide=false;viewport=Rectangle.Empty;InvalidatePresenter();}
    // A stable viewport. Hold on to its origin while the pose still fits, then
    // move it by just the minimum. Upgrade once for an oversized animation
    // and retain full size until hidden or rebuilt for a different DPI.
    Rectangle ChooseViewport(bool changed) {
        if(!Compact||wide)return new(Point.Empty,crop);
        if(!changed&&!viewport.IsEmpty)return viewport;
        if(support.Width>small.Width||support.Height>small.Height){
            wide=true;
            return new(Point.Empty,crop);
        }
        int x=viewport.Size==small?viewport.X:(crop.Width-small.Width)/2;
        int y=viewport.Size==small?viewport.Y:(crop.Height-small.Height)/2;
        return new Rectangle(
            Math.Clamp(x,Math.Max(0,support.Right-small.Width),Math.Min(support.Left,crop.Width-small.Width)),
            Math.Clamp(y,Math.Max(0,support.Bottom-small.Height),Math.Min(support.Top,crop.Height-small.Height)),
            small.Width,small.Height);
    }

    nint SourceAt(Rectangle region)=>dib+4*(region.Y*crop.Width+region.X);
    internal bool PartialUpdates;
    internal bool ReuseBorders=true;
    internal bool Regions=true;
    internal Rectangle LastPatch {get;private set;}
    internal Size LayerSize=>crop;
    internal ReadOnlySpan<uint> LayerPixels=>new((void*)dib,crop.Width*crop.Height);

    readonly int canvas;
    internal bool Large=>canvas>Width;
    public Surface(double scale,bool large=false)
    {
        Width = 2*(int)Math.Round(N*Math.Clamp(scale,0.75,4)*.5);
        // Paired stationary tests found mixed results at 1x. Reserve the
        // extra API for larger surfaces and let --dirty-test force either path.
        PartialUpdates=Width>=N*3/2;
        // Keep gesture thresholds and monitor DPI independent of the artwork.
        canvas=large?2*(int)Math.Round(Width*.5*(CursorSizes.Max*.01)):Width;
        map = new Sample[canvas];
        // One fixed-size window per DPI. Allow for the filter footprint and rounding
        // beyond the largest nontransparent rectangle in the current banks.
        int Extent(int n) => Math.Min(canvas, ((n+1)*canvas+N-1)/N+2);
        crop=new Size(Extent(171),Extent(149));small=new Size(Extent(133),Extent(133));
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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void Horizontal(int row,int start,Span<uint> result)
    {
        uint* src=(uint*)source+row*N;
        for(int x=0;x<result.Length;x++){
            var p=map[x+start];
            uint a=src[p.A],b=src[p.B];
            result[x]=a==b?a:Mix(a,b,p.W);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Vertical(ReadOnlySpan<uint> a,ReadOnlySpan<uint> b,uint w,Span<uint> output)
    {
        if(w==0){a.CopyTo(output);return;}
        if(w==256){b.CopyTo(output);return;}
        int x=0;
        if(Vector.IsHardwareAccelerated){
            var rb=new Vector<uint>(0x00ff00ff);
            var round=new Vector<uint>(0x00800080);
            var weight=new Vector<uint>(w);
            for(;x<=output.Length-Vector<uint>.Count;x+=Vector<uint>.Count){
                var p=new Vector<uint>(a[x..]);
                var q=new Vector<uint>(b[x..]);
                var r=p&rb;var g=(p>>8)&rb;
                r=(r<<8)+((q&rb)-r)*weight+round;
                g=(g<<8)+(((q>>8)&rb)-g)*weight+round;
                (((r>>8)&rb)|(g&~rb)).CopyTo(output[x..]);
            }
        }
        for(;x<output.Length;x++)output[x]=Mix(a[x],b[x],w);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    Point ScalePixels(int length,Rectangle box,bool reuse)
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
        if(length==N&&canvas==N){
            int firstRow=reuse?support.Top:0,last=reuse?support.Bottom:crop.Height;
            int x=reuse?support.Left:0,bytes=4*(reuse?support.Width:crop.Width);
            for(int y=firstRow;y<last;y++)
                Buffer.MemoryCopy((uint*)source+(y+y0)*N+x0+x,(uint*)dib+y*crop.Width+x,bytes,bytes);
            return new(x0,y0);
        }
        if(length*2<N){
            Reduce(length,left,top,right,bottom,reuse);
            return new(x0,y0);
        }
        if(length!=mapped){
            for(int i=0;i<length;i++){
                double pos=Math.Clamp((i+.5)*N/length-.5,0,N-1);
                map[i]=new((int)pos,Math.Min(N-1,(int)pos+1),(uint)Math.Round((pos-(int)pos)*256));
            }
            mapped=length;
        }
        // Reuse the horizontal pass across adjacent rows. Only the transparent
        // border is skipped, including in the compact menu pose.
        var dest=new Span<uint>((void*)dib,crop.Width*crop.Height);
        if(!reuse)dest.Clear();
        int width=right-left;
        Span<uint> first=stackalloc uint[width],second=stackalloc uint[width];
        int prior=-1;
        for(int y=top;y<bottom;++y) {
            var row=map[y];
            if(row.A!=prior){
                if(row.A==prior+1&&prior>=0){
                    Span<uint> temp=first;first=second;second=temp;
                }else Horizontal(row.A,left,first);
                Horizontal(row.B,left,second);
                prior=row.A;
            }
            int at=(y+inset-y0)*crop.Width+left+inset-x0;
            Vertical(first,second,row.W,dest.Slice(at,width));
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

    internal Point Placement=>lastPosition;
    internal Point LogicalOrigin(Point hostPosition)=>new(hostPosition.X-viewport.X,hostPosition.Y-viewport.Y);
    internal void NewAccent()=>shownKey=-2;
    internal void InvalidatePresenter()=>shownHwnd=0;
    internal void VerifyUpload(CompositionHost host)=>host.Check(SourceAt(viewport),viewport.Size,crop.Width*4);
    public void Present(nint hwnd,Point center,Renderer renderer,CompositionHost? host=null)
    {
        if(host!=null)hwnd=host.Handle;
        int length=Math.Min(canvas,2*(int)Math.Round(Width*.5*renderer.Zoom));
        bool same=shownHwnd==hwnd&&shownSize==length&&shownBank==renderer.Bank;
        Rectangle bounds=renderer.Bank.Bounds;
        bool unchanged=same&&shownKey==renderer.VisualKey&&shownVariant==renderer.Variant&&bounds==shownBounds;
        // Transparent padding remains clear even when the window moves or fades.
        // The OS update has stricter constraints than the CPU copy.
        bool stable=same&&bounds==shownBounds;
        var priorSupport=support;
        bool patch=PartialUpdates&&!unchanged&&stable&&shownAlpha==renderer.Opacity;
        if(!unchanged)origin=ScalePixels(length,bounds,ReuseBorders&&stable);
        Point dst = new(center.X+renderer.OffsetX-canvas/2+origin.X,center.Y+renderer.OffsetY-canvas/2+origin.Y);
        LastPatch=Rectangle.Empty;
        if(host!=null){
            // Both bounds are in the same local crop. Refresh pixels that
            // disappeared as well as newly visible ones on every pose change.
            var update=Regions&&!unchanged&&shownHwnd==hwnd&&!priorSupport.IsEmpty
                ?Rectangle.Union(priorSupport,support):Rectangle.Empty;
            var next=ChooseViewport(!unchanged);
            if(viewport.Size!=next.Size){update=Rectangle.Empty;unchanged=false;}
            else if(viewport!=next){
                unchanged=false;
                if(!update.IsEmpty){
                    var before=priorSupport;before.Offset(-viewport.X,-viewport.Y);
                    var after=support;after.Offset(-next.X,-next.Y);
                    update=Rectangle.Union(before,after);
                }
            }else if(!update.IsEmpty)update.Offset(-next.X,-next.Y);
            viewport=next;
            dst.Offset(next.X,next.Y);
            host.Present(unchanged?0:SourceAt(next),next.Size,crop.Width*4,dst,renderer.Opacity,update,renderer.FractionX,renderer.FractionY);
            shownKey=renderer.VisualKey;shownSize=length;lastPosition=dst;
            shownHwnd=hwnd;shownVariant=renderer.Variant;shownBounds=bounds;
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
        shownHwnd=hwnd;shownVariant=renderer.Variant;shownBounds=bounds;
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


