using Microsoft.Win32.SafeHandles;
using System.Diagnostics;

// Watch the first few hundred animation reads on the overlay thread. After two
// slow reads on a local drive, give the Windows file cache one sequential pass.
// The renderer never waits for it and always uses the original frame data.
internal static class MotionReadAhead
{
    [ThreadStatic] static int remaining;
    [ThreadStatic] static int slow;
    [ThreadStatic] static bool attempted;
    [ThreadStatic] static bool orange;
    static volatile bool cancel;
    static long bytes;
    internal static long Bytes=>Interlocked.Read(ref bytes);
    internal static void Arm(Atlas bank){
        if(attempted)return;
        DrawWorker.UseCoat(bank);
        attempted=true;
        orange=Coats.Tabby(bank.Source.Id);
        remaining=640;
    }
    internal static void Stop(){
        remaining=0;
        cancel=true;
    }
    internal static void Switching(Atlas bank){
        if(!attempted)return;
        DrawWorker.UseCoat(bank);
        bool next=Coats.Tabby(bank.Source.Id);
        if(remaining>0)orange=next;
        else if(next!=orange)cancel=true;
    }
    internal static int Read(SafeFileHandle file,Span<byte> span,long offset){
        if(remaining==0)return RandomAccess.Read(file,span,offset);
        --remaining;
        long start=Stopwatch.GetTimestamp();
        int n=RandomAccess.Read(file,span,offset);
        if(Stopwatch.GetTimestamp()-start>=Stopwatch.Frequency/250&&++slow==2){
            remaining=0;
            Start(orange);
        }
        return n;
    }
    static void Start(bool tabby){
        try{
            cancel=false;
            var worker=new Thread(()=>Warm(tabby),256*1024){
                Name="Motion read-ahead",IsBackground=true,Priority=ThreadPriority.BelowNormal
            };
            worker.Start();
        }catch(Exception e)when(e is ThreadStateException or OutOfMemoryException or System.Security.SecurityException or System.ComponentModel.Win32Exception){}
    }
    static void Warm(bool tabby){
        try{
            var folder=AppContext.BaseDirectory;
            string? root=Path.GetPathRoot(folder);
            if(cancel||root==null||root.StartsWith(@"\\",StringComparison.Ordinal)||
               new DriveInfo(root).DriveType!=DriveType.Fixed||
               SystemInformation.PowerStatus.PowerLineStatus!=PowerLineStatus.Online)return;
            // Bounded even if an installation contains unexpectedly large files.
            const long limit=224L<<20;
            byte[] buffer=new byte[128*1024];
            long count=0;
            string prefix=tabby?"Orange":"";
            void Load(string name){
                if(cancel||count>=limit)return;
                string path=Path.Combine(folder,name+".frames");
                if(!File.Exists(path))return;if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return;
                using var file=File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                long end=Math.Min(RandomAccess.GetLength(file),limit-count);
                for(long at=0;at<end&&!cancel;){
                    int n=RandomAccess.Read(file,buffer.AsSpan(0,(int)Math.Min(buffer.Length,end-at)),at);
                    if(n==0)break;
                    at+=n;count+=n;
                }
                Interlocked.Exchange(ref bytes,count);
            }
            Load(tabby?"Orange":"Cat");
            Load(prefix+"Gaze");
            Load(prefix+"Reach");
            Load(prefix+"Carry");
            for(int i=0;i<8;i++)Load(prefix+"Land"+i);
            for(int i=0;i<8;i++)Load(prefix+"Tiptoe"+i);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or
            System.Security.SecurityException or OutOfMemoryException or NotSupportedException or System.ComponentModel.Win32Exception){}
    }
}
