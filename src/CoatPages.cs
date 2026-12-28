using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

// Windows x64. The single renderer that owns the surface serializes every access.
// Reserve one stable address range so the ring never has to move or copy live words.
// A page commitment failure only prevents caching. Drawing already finished.
internal sealed class CoatPages : SafeHandleZeroOrMinusOneIsInvalid
{
    const uint ReadWrite=4, Reserve=0x2000, Commit=0x1000, Drop=0x4000, Release=0x8000;
    const int Quantum=64*1024; // words, 256 KiB per commit
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern nint VirtualAlloc(nint start,nuint bytes,uint flags,uint protection);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool VirtualFree(nint start,nuint bytes,uint flags);
    internal readonly int Capacity;
    internal int Length {get;private set;}
    internal CoatPages(int capacity):base(true){
        if(capacity<=0||capacity%Quantum!=0||capacity>3145728)throw new ArgumentOutOfRangeException();
        Capacity=capacity;
        SetHandle(VirtualAlloc(0,(nuint)(capacity*4),Reserve,ReadWrite));
    }
    internal bool Ensure(int end){
        if((uint)end>(uint)Capacity||IsClosed||IsInvalid)return false;
        if(end<=Length)return true;
        int next=(end+Quantum-1)&-Quantum;
        if(VirtualAlloc(handle+Length*4,(nuint)((next-Length)*4),Commit,ReadWrite)==0)return false;
        Length=next;
        return true;
    }
    internal unsafe Span<uint> View(){
        ObjectDisposedException.ThrowIf(IsClosed,this);
        return new Span<uint>((void*)handle,Length);
    }
    internal void Discard(){
        if(!IsClosed&&Length!=0&&VirtualFree(handle,(nuint)(Length*4),Drop)) Length=0;
    }
    protected override bool ReleaseHandle()=>VirtualFree(handle,0,Release);
}
