using System.IO.MemoryMappedFiles;
using Microsoft.Win32.SafeHandles;
// Map immutable local animation files. The OS can page out untouched bytes.
// Keep only a bounded copy while the view is held. Remote and unmappable
// files use the original ReadFile path. Dispose the view before the file.
internal sealed class BankMap:IDisposable {
    readonly MemoryMappedViewAccessor view;
    BankMap(MemoryMappedViewAccessor view){this.view=view;}
    internal static BankMap? Open(SafeFileHandle file,string path){
        try{
            if(!Environment.Is64BitProcess||path.StartsWith(@"\\",StringComparison.Ordinal)
              ||new DriveInfo(Path.GetPathRoot(path)!).DriveType!=DriveType.Fixed)return null;
            using var map=MemoryMappedFile.CreateFromFile(file,null,0,MemoryMappedFileAccess.Read,HandleInheritability.None,true);
            return new(map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read));
        }catch(Exception e)when(e is IOException or OutOfMemoryException or UnauthorizedAccessException or NotSupportedException){return null;}
    }
    internal unsafe void Copy(int pos,Span<byte> buffer){
        if(pos<0||pos>view.Capacity-buffer.Length)throw new InvalidDataException("Packed record outside file");
        var handle=view.SafeMemoryMappedViewHandle;byte* bp=null;
        try{
            handle.AcquirePointer(ref bp);
            new ReadOnlySpan<byte>(bp+view.PointerOffset+pos,buffer.Length).CopyTo(buffer);
        }finally{if(bp!=null)handle.ReleasePointer();}
    }
    internal unsafe void Decode(int at,int count,Span<byte> output,Packed.Info bank){
        if(count<1||at<0||at>view.Capacity-count)throw new InvalidDataException("Compressed block outside file");
        var handle=view.SafeMemoryMappedViewHandle;byte* bp=null;
        try{
            handle.AcquirePointer(ref bp);
            Packed.Decode(new ReadOnlySpan<byte>(bp+view.PointerOffset+at,count),output,bank);
        }finally{if(bp!=null)handle.ReleasePointer();}
    }
    public void Dispose()=>view.Dispose();
}
