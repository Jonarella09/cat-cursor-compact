using System.ComponentModel;
using System.Runtime.InteropServices;
using static Native;

// Small drawing surface in a fixed-coordinate desktop target. Keep the original
// input HWND independent so switching the presenter never re-registers input.
internal sealed class CompositionHost : NativeWindow, IDisposable {
    const string Lib="CatComposition.dll";
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern int CatCreate26(nint hwnd,out nint presenter,int software);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern int CatPresent(nint presenter,nint pixels,int w,int h,int stride,int x,int y,int alpha);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern int CatPresentRect(nint presenter,nint pixels,int w,int h,int stride,int x,int y,int alpha,int left,int top,int width,int height);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern int CatVerify(nint presenter,nint pixels,int w,int h,int stride);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern void CatDestroy(nint presenter);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern void CatShutdown();
    static class Direct {
    const string Lib="CatDirect.dll";
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern int CatCreate26(nint hwnd,out nint presenter,int software);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern int CatPresentF(nint presenter,nint pixels,int w,int h,int stride,float x,float y,int alpha);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern int CatPresentRectF(nint presenter,nint pixels,int w,int h,int stride,float x,float y,int alpha,int left,int top,int width,int height);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern int CatVerify(nint presenter,nint pixels,int w,int h,int stride);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern void CatDestroy(nint presenter);
    [DllImport(Lib, ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    internal static extern void CatShutdown();
    }
    readonly bool direct;
    internal bool IsDirect=>direct;
    static bool used;
    internal static void Shutdown(){
        if(used){used=false;CatShutdown();}
    }
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd,ref Point p);
    const string ShellOptOut="NonRudeHWND";
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern bool SetPropW(nint hwnd,string name,nint value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern nint RemovePropW(nint hwnd,string name);
    nint presenter;
    bool layout=true;
    Point corner;
    int desktopTop,desktopBottom,bandHeight;
    float previousX,previousY;
    byte previousAlpha;
    Size previousSize;
    internal int Uploads {get;private set;}
    internal Point Position {get;private set;}
    internal CompositionHost(bool software=false,bool direct=false,bool verify=false){
        this.direct=direct;
        try{
            CreateHandle(new CreateParams{Caption="Cat Cursor visual",Style=unchecked((int)0x80000000),
                ExStyle=0x082800A8,Width=1,Height=1});
            // Tell the Shell before sizing or showing this HWND. Otherwise a
            // transparent, desktop-sized target can trigger full-screen rules.
            // Throwing here lets callers fall back to the small layered window.
            if(!SetPropW(Handle,ShellOptOut,1))throw new Win32Exception();
            Arrange();
            int flags=(software?1:0)|(verify&&direct?2:0);
            int hr=direct?Direct.CatCreate26(Handle,out presenter,flags):CatCreate26(Handle,out presenter,flags);
            used|=!direct;
            if(hr<0||presenter==0)throw new ExternalException($"Cannot start Windows Composition (0x{hr:X8})",hr);
        }catch{Dispose();throw;}
    }
    protected override void WndProc(ref Message m){
        switch(m.Msg){
        case 0x84: m.Result=-1;return; // HTTRANSPARENT in addition to layered click-through
        case 0x21: m.Result=3;return; // MA_NOACTIVATE
        case 0x7b: return;
        case 0x7e:case 0x2e0:layout=true;break;
        }
        base.WndProc(ref m);
    }
    void Arrange(){
        // Some Shell transitions still classify a tagged, monitor-sized HWND
        // as full screen. Keep the client shorter than every physical display.
        desktopTop=GetSystemMetrics(77)-1;
        desktopBottom=desktopTop+GetSystemMetrics(79)+2;
        bandHeight=Screen.AllScreens.Min(display=>display.Bounds.Height)-16;
        if(bandHeight<1)throw new InvalidOperationException("No usable display.");
        Place(GetSystemMetrics(76)-1,desktopTop,GetSystemMetrics(78)+2);
        previousSize=Size.Empty;
        layout=false;
    }
    void Place(int x,int y,int width){
        // Never change activation, owner order or Z order during a move.
        if(!SetWindowPos(Handle,0,x,y,width,bandHeight,width==0?0x215u:0x214u))
            throw new Win32Exception();
        corner=default;
        if(!ClientToScreen(Handle,ref corner))throw new Win32Exception();
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    internal bool Present(nint pixels,Size size,int stride,Point position,byte alpha,Rectangle update,float fractionX=0,float fractionY=0){
        if(layout)Arrange();
        // Leave the host stationary until the sprite would cross a band edge.
        // Rebase in screen pixels, with a pixel of guard space for subpixel motion.
        if((position.Y-1<corner.Y&&corner.Y>desktopTop)||
           (position.Y+size.Height+1>corner.Y+bandHeight&&corner.Y+bandHeight<desktopBottom)){
            if(size.Height+2>bandHeight)throw new InvalidOperationException("Sprite exceeds the display band.");
            int center=position.Y+size.Height/2;
            Place(corner.X,Math.Clamp(center-bandHeight/2,desktopTop,desktopBottom-bandHeight),0);
        }
        int x=position.X-corner.X,y=position.Y-corner.Y;
        int w=size.Width,h=size.Height;
        // Match each backend's coordinate precision. Equal subpixel positions
        // across an integer boundary can still move the integer-only presenter.
        float fx=direct?x+fractionX:x,fy=direct?y+fractionY:y;
        if(pixels==0&&previousAlpha==alpha&&previousSize==size&&fx==previousX&&fy==previousY){
            Position=position;return false;
        }
        int hr=update.IsEmpty||pixels==0
            ?(direct?Direct.CatPresentF(presenter,pixels,w,h,stride,fx,fy,alpha):CatPresent(presenter,pixels,w,h,stride,x,y,alpha))
            :(direct?Direct.CatPresentRectF(presenter,pixels,w,h,stride,fx,fy,alpha,update.Left,update.Top,update.Width,update.Height)
                :CatPresentRect(presenter,pixels,w,h,stride,x,y,alpha,update.Left,update.Top,update.Width,update.Height));
        if(hr<0)throw new ExternalException($"Composition submission failed (0x{hr:X8})",hr);
        previousAlpha=alpha;previousSize=size;previousX=fx;previousY=fy;
        if(pixels!=0)Uploads++;
        Position=position;
        return true;
    }
    internal void Check(nint pixels,Size size,int stride){
        int hr=direct?Direct.CatVerify(presenter,pixels,size.Width,size.Height,stride):CatVerify(presenter,pixels,size.Width,size.Height,stride);
        if(hr!=0)throw new ExternalException($"Surface verification failed (0x{hr:X8})",hr);
    }
    internal void Show(){
        if(!SetWindowPos(Handle,-1,0,0,0,0,0x253))throw new Win32Exception();
    }
    internal void Hide()=>HideOverlay(Handle);
    public void Dispose(){
        if(Handle!=0)Hide();
        if(presenter!=0){if(direct)Direct.CatDestroy(presenter);else CatDestroy(presenter);presenter=0;}
        if(Handle!=0){RemovePropW(Handle,ShellOptOut);DestroyHandle();}
    }
}

