using System.Runtime.InteropServices;

internal static unsafe class DirtyLayer
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect {internal int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]
    struct Update
    {
        internal uint Bytes;
        internal nint Target;
        internal Point* Position;
        internal Size* Dimensions;
        internal nint Source;
        internal Point* Start;
        internal uint ColorKey;
        internal uint* Blend;
        internal uint Flags;
        internal Rect* Changed;
    }
    [DllImport("user32.dll", ExactSpelling=true, SetLastError=true)]
    static extern bool UpdateLayeredWindowIndirect(nint window,Update* info);

    // RECT is relative to the source DC. The source origin is always (0,0).
    // ULW_ALPHA | ULW_EX_NORESIZE makes an unexpected resize fail closed.
    internal static bool Submit(nint window,nint dc,Size size,uint alpha,Rectangle area)
    {
        Point src=default;
        Rect r=new(){Left=area.Left,Top=area.Top,Right=area.Right,Bottom=area.Bottom};
        Update request=new(){
            Bytes=(uint)sizeof(Update),Dimensions=&size,Source=dc,Start=&src,
            Blend=&alpha,Flags=0x0A,Changed=&r
        };
        return UpdateLayeredWindowIndirect(window,&request);
    }
}
