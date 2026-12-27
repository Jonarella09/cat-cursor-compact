using System.Runtime.InteropServices;

internal static unsafe class Native
{
    [StructLayout(LayoutKind.Sequential)] internal struct CursorInfo
    {
        internal uint Size, Flags;
        internal nint Handle;
        internal Point Position;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct GuiInfo
    {
        internal uint Size, Flags;
        internal nint Active,Focus,Capture,Menu,Move,Caret;
        internal int Left,Top,Right,Bottom;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Device
    {
        internal ushort Page, Usage;
        internal uint Flags;
        internal nint Target;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct InputHeader
    {
        internal uint Type, Size;
        internal nint Device, Param;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct MousePacket
    {
        internal InputHeader Header;
        internal ushort Flags, Padding, Buttons, Data;
        internal uint RawButtons;
        internal int X,Y;
        internal uint Extra;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct BitmapInfo
    {
        internal uint Size;
        internal int Width,Height;
        internal ushort Planes,BitCount;
        internal uint Compression,SizeImage;
        internal int XPixelsPerMeter,YPixelsPerMeter;
        internal uint Used,Important;
    }

    [DllImport("user32.dll", SetLastError=true)] internal static extern bool RegisterRawInputDevices(ref Device device, uint count, uint size);
    [DllImport("user32.dll")] internal static extern uint GetRawInputData(nint handle,uint command,MousePacket* packet,ref uint size,uint headerSize);
    [DllImport("user32.dll")] internal static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] internal static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
    [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int button);
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(Point p,uint flags);
    [DllImport("shcore.dll")] internal static extern int GetDpiForMonitor(nint monitor,int type,out uint x,out uint y);
    [DllImport("user32.dll", SetLastError=true)] internal static extern bool PostMessageW(nint hwnd,int message,nint wp,nint lp);
    [DllImport("user32.dll", SetLastError=true)] internal static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint hwnd,int command);
    // A typing app can hide the pointer several times a second. Do not ask
    // Windows to activate a replacement window or change the stacking order.
    internal static bool HideOverlay(nint hwnd)
    {
        const int hide=0x80, noActivate=0x10, noZOrder=4, noOwnerZOrder=0x200, keepBounds=3;
        return SetWindowPos(hwnd,0,0,0,0,0,hide|noActivate|noZOrder|noOwnerZOrder|keepBounds);
    }
    [DllImport("user32.dll", SetLastError=true)] internal static extern bool UpdateLayeredWindow(nint hwnd,nint targetDC,ref Point dst,ref Size size,nint dc,ref Point src,uint key,ref uint blend,uint flags);
    [DllImport("gdi32.dll", SetLastError=true)] internal static extern nint CreateCompatibleDC(nint source);
    [DllImport("gdi32.dll", SetLastError=true)] internal static extern nint CreateDIBSection(nint dc,ref BitmapInfo header,uint usage,out nint data,nint section,uint offset);
    [DllImport("gdi32.dll")] internal static extern nint SelectObject(nint dc,nint image);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] internal static extern bool DeleteDC(nint dc);
    [DllImport("wtsapi32.dll")] internal static extern bool WTSRegisterSessionNotification(nint hwnd,uint flags);
    [DllImport("wtsapi32.dll")] internal static extern bool WTSUnRegisterSessionNotification(nint hwnd);

    internal static uint GuiFlags()
    {
        GuiInfo info = new(){ Size=(uint)sizeof(GuiInfo) };
        return GetGUIThreadInfo(0,ref info) ? info.Flags : 0;
    }

    internal static int Buttons(nint rawHandle,out int wheel,out bool horizontal)
    {
        MousePacket p;
        uint bytes=(uint)sizeof(MousePacket);
        wheel=0;horizontal=false;
        if(GetRawInputData(rawHandle,0x10000003,&p,ref bytes,(uint)sizeof(InputHeader))!=sizeof(MousePacket)
            || p.Header.Type!=0)return 0;
        horizontal=(p.Buttons&0x800)!=0;
        if((p.Buttons&0xC00)!=0)wheel=unchecked((short)p.Data);
        return p.Buttons&63;
    }

    internal static bool Mouse(nint sink)
    {
        // Generic Desktop / Mouse only. Leave legacy input enabled.
        Device device = new(){ Page=1, Usage=2, Flags=sink==0?1u:0x100u, Target=sink };
        return RegisterRawInputDevices(ref device,1,(uint)sizeof(Device));
    }
}
