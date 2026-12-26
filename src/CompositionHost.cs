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
    nint presenter;
    bool layout=true;
    Point corner;
    internal int Uploads {get;private set;}
    internal Point Position {get;private set;}
    internal CompositionHost(bool software=false,bool direct=false,bool verify=false){
        this.direct=direct;
        try{
            CreateHandle(new CreateParams{Caption="Cat Cursor visual",Style=unchecked((int)0x80000000),
                ExStyle=0x082800A8,Width=1,Height=1});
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
        // Avoid a window exactly matching the desktop. Put its border outside
        // rather than clipping the outermost pixels on a negative-origin monitor.
        int x=GetSystemMetrics(76)-1,y=GetSystemMetrics(77)-1;
        if(!SetWindowPos(Handle,-1,x,y,GetSystemMetrics(78)+2,GetSystemMetrics(79)+2,0x210))
            throw new Win32Exception();
        corner=default;
        if(!ClientToScreen(Handle,ref corner))throw new Win32Exception();
        layout=false;
    }
    internal void Present(nint pixels,Size size,int stride,Point position,byte alpha,Rectangle update,float fractionX=0,float fractionY=0){
        if(layout)Arrange();
        int x=position.X-corner.X,y=position.Y-corner.Y;
        int w=size.Width,h=size.Height;
        float fx=x+fractionX,fy=y+fractionY;
        int hr=update.IsEmpty||pixels==0
            ?(direct?Direct.CatPresentF(presenter,pixels,w,h,stride,fx,fy,alpha):CatPresent(presenter,pixels,w,h,stride,x,y,alpha))
            :(direct?Direct.CatPresentRectF(presenter,pixels,w,h,stride,fx,fy,alpha,update.Left,update.Top,update.Width,update.Height)
                :CatPresentRect(presenter,pixels,w,h,stride,x,y,alpha,update.Left,update.Top,update.Width,update.Height));
        if(hr<0)throw new ExternalException($"Composition submission failed (0x{hr:X8})",hr);
        if(pixels!=0)Uploads++;
        Position=position;
    }
    internal void Check(nint pixels,Size size,int stride){
        int hr=direct?Direct.CatVerify(presenter,pixels,size.Width,size.Height,stride):CatVerify(presenter,pixels,size.Width,size.Height,stride);
        if(hr!=0)throw new ExternalException($"Surface verification failed (0x{hr:X8})",hr);
    }
    internal void Show(){
        if(!SetWindowPos(Handle,-1,0,0,0,0,0x253))throw new Win32Exception();
    }
    internal void Hide()=>ShowWindow(Handle,0);
    public void Dispose(){
        if(Handle!=0)Hide();
        if(presenter!=0){if(direct)Direct.CatDestroy(presenter);else CatDestroy(presenter);presenter=0;}
        if(Handle!=0)DestroyHandle();
    }
}

