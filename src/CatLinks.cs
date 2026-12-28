using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

// Shell links belong to this Windows account, never the shared coat or backup.
internal static class CatLinks {
    internal const string Command="--open-cat";
    const string Description="Open Cat Cursor and customize your cat";
    static string OptOut=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolderOption.DoNotVerify),"Cat Cursor Compact","Start menu.off");
    internal static string PathFor(bool menu){
        var folder=Environment.GetFolderPath(menu?Environment.SpecialFolder.Programs:Environment.SpecialFolder.DesktopDirectory,
            menu?Environment.SpecialFolderOption.Create:Environment.SpecialFolderOption.None);
        if(string.IsNullOrEmpty(folder)||!Directory.Exists(folder))throw new IOException("Windows could not locate that folder.");
        return Path.Combine(folder,"Cat Cursor.lnk");
    }
    // IShellLinkW in Windows SDK vtable order. Never resolve links or open their targets.
    [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLink {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int capacity,nint findData,uint flags);
        void GetIDList(out nint value);
        void SetIDList(nint value);
        void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int capacity);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int capacity);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int capacity);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetHotkey(out ushort key);
        void SetHotkey(ushort key);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int capacity,out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path,int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
        void Resolve(nint owner,uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern void SHChangeNotify(int action,uint flags,[MarshalAs(UnmanagedType.LPWStr)]string path,nint second);
    static void Shell(Action<IShellLink,IPersistFile> work){
        var cls=Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"),true)!;
        object obj=Activator.CreateInstance(cls)!;
        try{work((IShellLink)obj,(IPersistFile)obj);}finally{Marshal.FinalReleaseComObject(obj);}
    }
    static bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static void Save(string path,string exe,string arguments=Command){
        Shell((link,file)=>{
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetArguments(arguments);
            link.SetDescription(Description);
            link.SetIconLocation(exe,0);
            file.Save(path,true);
        });
    }
    enum Status { Missing,Current,Previous }
    static Status Inspect(string path,string exe,bool allowPrevious){
        if(!File.Exists(path))return Status.Missing;
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Windows redirected the shortcut.");
        var target=new StringBuilder(32768);var args=new StringBuilder(1024);var description=new StringBuilder(512);
        Shell((link,file)=>{
            file.Load(path,0);
            link.GetPath(target,target.Capacity,0,4); // SLGP_RAWPATH
            link.GetArguments(args,args.Capacity);
            link.GetDescription(description,description.Capacity);
        });
        string old=target.ToString();
        if(args.ToString()==Command){
            if(Same(old,exe))return Status.Current;
            if(allowPrevious&&description.ToString()==Description&&Path.IsPathFullyQualified(old)&&
                Same(Path.GetFileName(old),"CatCursorCompact.exe")&&Same(Path.GetFileName(Path.GetDirectoryName(old)!),"App")){
                if(File.Exists(old)){
                    var info=FileVersionInfo.GetVersionInfo(old);
                    if(info.ProductName!="Cat Cursor Compact"||new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart)>StableRelease.Current)
                        throw new IOException("Another copy owns this shortcut.");
                }
                return Status.Previous;
            }
        }
        throw new IOException("A different shortcut already uses this name. Rename it to use this option.");
    }
    internal static bool Exists(string path)=>Inspect(path,WindowsStartup.Executable,false)==Status.Current;
    static bool Ensure(string path,string exe,bool allowPrevious){
        Status before=Inspect(path,exe,allowPrevious);
        if(before==Status.Current)return false;
        var temp=Path.Combine(Path.GetDirectoryName(path)!,".cat-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            Save(temp,exe);
            if(Inspect(temp,exe,false)!=Status.Current)throw new IOException("Windows could not verify the shortcut.");
            if(Inspect(path,exe,allowPrevious)!=before)throw new IOException("The shortcut changed. Try again.");
            File.Move(temp,path,before==Status.Previous);
            SHChangeNotify(before==Status.Missing?2:0x2000,5,path,0);
            return true;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static void Set(string path,bool enabled){
        if(enabled){Ensure(path,WindowsStartup.Executable,false);return;}
        if(Exists(path)){File.Delete(path);SHChangeNotify(4,5,path,0);}
    }

    // Serialize the setup, first-launch and settings writers. The old 6.0.1
    // toggle only removed a .lnk, so a missing legacy entry defaults to on.
    static void Sync(Action action){
        using var gate=new Mutex(false,@"Local\CatCursorStartShortcut_68F90817");
        try{if(!gate.WaitOne(3000))throw new IOException("Another shortcut change is in progress.");}
        catch(AbandonedMutexException){}
        try{action();}finally{gate.ReleaseMutex();}
    }
    static void Configure(string path,string off,bool? enable){
        if(!Path.IsPathFullyQualified(off))throw new IOException("Windows could not find the local data folder.");
        if(enable==false){
            // Persist the opt-out before removing the link. Never remove a foreign link.
            var own=Exists(path);
            Directory.CreateDirectory(Path.GetDirectoryName(off)!);
            bool existed=File.Exists(off);
            if(!existed)using(File.Open(off,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
            try{if(own)Set(path,false);}
            catch{if(!existed)File.Delete(off);throw;}
            return;
        }
        if(enable==null&&File.Exists(off))return;
        bool changed=Ensure(path,WindowsStartup.Executable,true);
        if(enable==true&&File.Exists(off)){
            try{File.Delete(off);}catch{if(changed)Set(path,false);throw;}
        }
    }
    internal static void SetMenu(bool enable)=>Sync(()=>Configure(PathFor(true),OptOut,enable));
    internal static int Register(){
        try{Sync(()=>Configure(PathFor(true),OptOut,null));return 0;}
        catch(Exception e)when(e is not OutOfMemoryException){
            Console.Error.WriteLine("Start menu registration unavailable. "+e.GetType().Name);
            return 1;
        }
    }
    // Check once off the render thread. No watcher, periodic polling or startup entry.
    internal static void OnLaunch(){
        try{
            var worker=new Thread(()=>Register()){IsBackground=true,Name="Cat Cursor Start shortcut"};
            worker.SetApartmentState(ApartmentState.STA);worker.Start();
        }catch(Exception e)when(e is not OutOfMemoryException){/* Shortcut support must not prevent launch. */}
    }
    internal static int Test(string dir){
        var path=Path.Combine(dir,"trial.lnk");
        if(File.Exists(path))throw new IOException("Use a fresh test folder.");
        Set(path,true);Set(path,true);
        if(!Exists(path))throw new Exception("Shortcut missing");
        Set(path,false);Set(path,false);
        if(File.Exists(path))throw new Exception("Shortcut retained");
        File.WriteAllText(path,"foreign");
        try{
            try{Set(path,false);}catch(IOException){}catch(COMException){}catch(System.Reflection.TargetInvocationException){}
            if(File.ReadAllText(path)!="foreign")throw new Exception("Unrelated file modified");
        }finally{if(File.Exists(path))File.Delete(path);}
        var start=Path.Combine(dir,"Cat Cursor.lnk");
        var off=Path.Combine(dir,"Start menu.off");
        var exe=WindowsStartup.Executable;
        Configure(start,off,null);
        if(!Exists(start))throw new Exception("Fresh setup failed");
        var wrote=File.GetLastWriteTimeUtc(start);
        Configure(start,off,null);
        if(File.GetLastWriteTimeUtc(start)!=wrote)throw new Exception("Rewrote an existing shortcut");
        Configure(start,off,false);Configure(start,off,null);
        if(File.Exists(start)||!File.Exists(off))throw new Exception("Opt-out lost");
        Configure(start,off,true);
        if(!Exists(start)||File.Exists(off))throw new Exception("Re-enable failed");
        File.Delete(start);
        Configure(start,off,null);
        if(!Exists(start))throw new Exception("Missing link did not recover");
        File.Delete(start);
        var previous=Path.Combine(dir,"Older version","App","CatCursorCompact.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(previous)!);
        File.Copy(exe,previous);
        Save(start,previous);
        Configure(start,off,null);
        if(!Exists(start))throw new Exception("Upgrade did not retarget old link");
        File.Delete(start);
        File.Delete(previous);Save(start,previous);
        Configure(start,off,null);
        if(!Exists(start))throw new Exception("Moved install did not repair the old target");
        File.Delete(start);
        Save(start,exe,"--unrelated");
        var original=File.ReadAllBytes(start);
        try{Configure(start,off,null);throw new Exception("Claimed a foreign link");}catch(IOException){}
        if(!original.SequenceEqual(File.ReadAllBytes(start)))throw new Exception("Foreign shortcut changed");
        File.Delete(start);
        Console.WriteLine("Start menu passed setup, update, relocation, opt-out, re-enable, missing links and collisions.");
        Console.WriteLine("Shortcut target, arguments, idempotence and collision checks passed.");
        return 0;
    }
}
internal sealed partial class CatCenter {
    readonly OptionRow deskLink=new("Desktop shortcut","Open settings from your desktop.");
    readonly OptionRow menuLink=new("Start menu shortcut","Find Cat Cursor in Windows Search.");
    bool syncingLinks;
    void SetupLinks(){
        foreach(var row in new[]{deskLink,menuLink}){
            windows.Controls.Add(row);
            row.CheckedChanged+=(_,_)=>{
                if(preview||syncingLinks)return;
                try{if(row==menuLink)CatLinks.SetMenu(row.Checked);else CatLinks.Set(CatLinks.PathFor(false),row.Checked);}
                catch(Exception e){MessageBox.Show(this,e.Message,"Couldn’t change the shortcut",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                RefreshLinks();
            };
        }
    }
    void RefreshLinks(){
        if(preview)return;
        syncingLinks=true;
        try{
            foreach(var row in new[]{deskLink,menuLink}){
                try{
                    string path=CatLinks.PathFor(row==menuLink);
                    row.Checked=CatLinks.Exists(path);row.Enabled=true;
                    tips.SetToolTip(row,row==menuLink?"Press the Windows key and type Cat Cursor. Turn this off to remove the shortcut for this account.":path);
                }catch(Exception e){row.Checked=false;row.Enabled=false;row.AccessibleDescription=e.Message;tips.SetToolTip(row,e.Message);}
                row.Invalidate();
            }
        }finally{syncingLinks=false;}
    }
}
