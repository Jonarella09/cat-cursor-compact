using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal static partial class DirectUpdate
{
    const string OverlayTitle="Cat Cursor overlay",ExeName="CatCursorCompact.exe";
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern nint FindWindowW(string? name,string title);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(nint w,out uint id);
    [DllImport("user32.dll")]static extern nint SendMessageTimeoutW(nint w,uint msg,nint op,nint value,uint flags,uint timeout,out nint result);
    [DllImport("user32.dll")]static extern bool PostThreadMessageW(uint thread,uint msg,nint w,nint l);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateHardLinkW(string target,string source,nint attributes);
    static int Active(){
        GetWindowThreadProcessId(FindWindowW(null,OverlayTitle),out uint pid);return (int)pid;
    }
    static int Read(int process,int command=0,int arg=0){
        var hwnd=FindWindowW(null,OverlayTitle);
        if(GetWindowThreadProcessId(hwnd,out uint id)==0||id!=process||
           SendMessageTimeoutW(hwnd,0x8000+89,command,arg,2,3500,out var state)==0)
            throw new IOException("The active Cat Cursor stopped responding.");
        return (int)state;
    }
    static bool Exit(Process app){
        if(app.HasExited)return true;
        uint thread=GetWindowThreadProcessId(FindWindowW(null,OverlayTitle),out uint owner);
        return thread!=0&&owner==app.Id&&PostThreadMessageW(thread,0x0012,0,0)&&app.WaitForExit(9000);
    }
    static string AppPath(Process active){
        string exe=active.MainModule!.FileName;
        var app=Directory.GetParent(exe)!;
        Require(Path.GetFileName(exe)==ExeName&&app.Name=="App"&&app.Parent!=null&&File.Exists(Path.Combine(app.Parent.FullName,"Cat Cursor with dot.exe"))&&
            !app.Attributes.HasFlag(FileAttributes.ReparsePoint)&&!app.Parent.Attributes.HasFlag(FileAttributes.ReparsePoint),"Use the installed Cat Cursor folder.");
        return app.FullName;
    }
    static bool OtherWindows(Process primary,bool closeSettings){
        bool show=false;
        string expected=primary.MainModule!.FileName;
        var settings=new List<Process>();
        try{
            foreach(var p in Process.GetProcessesByName("CatCursorCompact")){
                if(p.Id==primary.Id||p.Id==Environment.ProcessId){p.Dispose();continue;}
                try{
                    if(!string.Equals(p.MainModule?.FileName,expected,StringComparison.OrdinalIgnoreCase))continue;
                    if(!p.MainWindowTitle.StartsWith("Cat Cursor Compact ",StringComparison.Ordinal))
                        throw new IOException("Save and close Coat Studio, or wait for the current background task to finish, then try again.");
                    settings.Add(p);show=true;
                }catch(InvalidOperationException)when(p.HasExited){}
                finally{if(!settings.Contains(p))p.Dispose();}
            }
            if(closeSettings)foreach(var p in settings)
                if(!p.HasExited&&(!p.CloseMainWindow()||!p.WaitForExit(6000)))throw new IOException("Close the Cat Cursor settings window and retry.");
        }finally{foreach(var p in settings)p.Dispose();}
        return show;
    }

    static string MakeStage(string current,string source,List<Entry> entries,Action<int,string> report,CancellationToken token){
        var home=Directory.GetParent(current)!.FullName;
        var temp=Path.Combine(home,".cat-ready-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try{
            int i=0,previous=-1;
            foreach(var item in entries){
                token.ThrowIfCancellationRequested();
                string src=SafePath(source,item.Name),old=SafePath(current,item.Name),dest=SafePath(temp,item.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                // Link only immutable, digest-identical pose data. Executables and settings are independent.
                if(!(item.Reusable&&item.Match(old)&&CreateHardLinkW(dest,old,0)))File.Copy(src,dest);
                Require(item.Match(dest),"A staged file failed verification. The original folder is still safe.");
                int step=82+11*(++i)/entries.Count;
                if(step!=previous)report(previous=step,$"Checking the new app   {i} / {entries.Count}");
            }
            WriteInventory(temp,entries);
            return temp;
        }catch{Discard(temp);throw;}
    }
    static void Discard(string path){
        // Only a unique staging or working directory created by this process, never a user's installation or rollback.
        string name=Path.GetFileName(path);
        if(!(name.StartsWith(".cat-ready-",StringComparison.Ordinal)||name.StartsWith("CatSetup-",StringComparison.Ordinal))
          ||!Guid.TryParseExact(name[(name.LastIndexOf('-')+1)..],"N",out _))return;
        try{if(Directory.Exists(path)&&!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))Directory.Delete(path,true);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    static Process Start(string root,bool dot){
        string app=Path.Combine(root,"App");
        var info=Tool(Path.Combine(app,ExeName),app);
        if(dot)info.ArgumentList.Add("--dot");
        return Process.Start(info)??throw new IOException("Could not start Cat Cursor.");
    }
    static void CheckStartup(Process app,int flags,int sizes,int dot){
        for(int i=0;i<120&&!app.HasExited&&Active()!=app.Id;i++)Thread.Sleep(125);
        Require(!app.HasExited&&Active()==app.Id,"The updated overlay did not start.");
        if(app.WaitForExit(2000))throw new IOException("The updated app exited during startup.");
        int state=Read(app.Id);
        // The current monitor, focus and display clock may change during installation.
        Require(((flags^state)&0x5ffff7fb)==0&&Read(app.Id,22)==sizes&&Read(app.Id,27)==dot,
                "The new cursor reported different settings.");
    }
    static string Swap(Process old,string root,string stage,Version version,Action<int,string> report){
        int flags=Read(old.Id),sizes=Read(old.Id,22),dot=Read(old.Id,27);
        Require((flags&1)==0,"Resume Cat Cursor before updating.");
        bool useDot=(flags&2)!=0;
        bool show=OtherWindows(old,true);
        var backup=root+".previous-"+Guid.NewGuid().ToString("N");
        Require(!Directory.Exists(backup)&&!File.Exists(backup),"A rollback folder already exists.");
        string older=Path.Combine(root,"App"),newer=Path.Combine(stage,"App");
        var from=RunningVersion(old);
        OwnerTools.RequireNoRestore(older);
        CoatTransfer.Migrate(older,newer,from,version);
        if(OtherWindows(old,false)||((Read(old.Id)^flags)&0x5ffff7fb)!=0||Read(old.Id,22)!=sizes||Read(old.Id,27)!=dot)
            throw new IOException("Your current settings changed. Retry when the app is ready.");
        report(96,"Restarting Cat Cursor");
        Require(Exit(old),"The running cat is still busy. Try again in a moment.");
        bool backed=false,installed=false;
        Process? next=null;
        try{
            OwnerTools.RequireNoRestore(older);
            CoatTransfer.Confirm(older,newer,from.Major);
            Directory.Move(root,backup);backed=true;
            Directory.Move(stage,root);installed=true;
            next=Start(root,useDot);
            CheckStartup(next,flags,sizes,dot);
            if(show)try{Read(next.Id,20,4);}catch(IOException){}
            if(File.Exists(Path.Combine(root,"App","My cat.json"))){
                try{
                    using var compile=Process.Start(Tool(Path.Combine(root,"App",ExeName),Path.Combine(root,"App"),"--finish-coat",
                        FindWindowW(null,OverlayTitle).ToString(),next.Id.ToString()));
                }catch(Exception e)when(e is IOException or Win32Exception){}
            }
        }catch(Exception failure){
            if(next!=null&&!next.HasExited&&!Exit(next))throw new IOException("The new app is still open. Previous copy at "+backup,failure);
            if(installed)Directory.Move(root,stage);
            if(backed)Directory.Move(backup,root);
            using var original=Start(root,useDot);
            throw new IOException("The previous version was restored. "+failure.Message,failure);
        }finally{next?.Dispose();}
        try{
            var history=Path.Combine(root,"App","Update history.txt");
            var lines=File.Exists(history)?File.ReadAllLines(history):[];
            File.WriteAllLines(history,lines.TakeLast(29).Append($"{DateTime.Today:yyyy-MM-dd}    {from} → {version}    Checked startup and settings"));
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        report(100,"Checked your settings and coat.");
        return backup;
    }
    static Version RunningVersion(Process old){
        var info=old.MainModule!.FileVersionInfo;
        return new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart);
    }
    internal static async Task Execute(int pid,Version version,string package,string folder,Action<int,string> report,CancellationToken token){
        using var old=Process.GetProcessById(pid);
        Require(pid==Active()&&!old.HasExited,"The running copy changed. Please try again.");
        var oldApp=AppPath(old);string root=Directory.GetParent(oldApp)!.FullName;
        var from=RunningVersion(old);
        Require(from==StableRelease.Current&&version>from&&Allowed(version,package),"The running version or selected release changed.");
        Require((Read(pid)&1)==0,"Resume Cat Cursor before updating.");
        OwnerTools.RequireNoRestore(oldApp);
        OtherWindows(old,false);
        string temp=SetupDirectory(folder,Guid.NewGuid())??throw new InvalidDataException("Choose a shorter setup folder outside Cat Cursor.");
        Require(!temp.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase),"Choose a setup folder outside Cat Cursor.");
        string? stage=null;
        string retireFrom=root;
        Directory.CreateDirectory(temp);
        try{
            string file=Path.Combine(temp,Bundle);
            report(1,"Checking the official release");
            await Fetch(version,package,file,report,token);
            report(36,"Opening the verified kit");
            Unpack(file,temp,token);
            var kit=Path.Combine(temp,Kit);var setup=Path.Combine(kit,"Setup");
            var items=ReadManifest(setup);
            var work=Path.Combine(setup,"work");Directory.CreateDirectory(work);
            Require(!File.Exists(Path.Combine(work,"kit-version")),"Setup contained unexpected files.");
            File.WriteAllText(Path.Combine(work,"kit-version"),$"{version}-1");
            int reused=0;
            foreach(var item in items.Where(x=>x.Reusable)){
                token.ThrowIfCancellationRequested();
                var source=SafePath(root,item.Name);
                if(!item.Match(source))continue;
                var dst=SafePath(Path.Combine(work,"stage"),item.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(source,dst);reused++;
                if(reused%10==0)report(37+Math.Min(7,reused/15),$"Reusing verified animations   {reused}");
            }
            report(45,$"Reused {reused} unchanged files");
            await Bake(setup,report,token);
            var prepared=Path.Combine(kit,Product);
            var build=FileVersionInfo.GetVersionInfo(Path.Combine(prepared,"App",ExeName));
            Require(build.ProductVersion==version.ToString(3),"The prepared app has a different version.");
            stage=MakeStage(root,prepared,items,report,token);
            token.ThrowIfCancellationRequested();
            if(Active()!=pid||old.HasExited)throw new IOException("The running copy changed.");
            report(94,"Transferring your settings");
            token.ThrowIfCancellationRequested();
            retireFrom=Swap(old,root,stage,version,report);
        }finally{
            if(stage!=null)Discard(stage);
            Discard(temp);
            if(retireFrom==root)RetireLater(root);
            else FinishLater(root,retireFrom);
        }
    }
}
