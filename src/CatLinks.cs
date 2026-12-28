using System.Runtime.InteropServices;

// Only the preferences window needs Shell automation. Never put a shortcut
// in a synced settings file, and never take over an unrelated .lnk.
internal static class CatLinks {
    internal const string Command="--open-cat";
    internal static string PathFor(bool menu){
        var folder=Environment.GetFolderPath(menu?Environment.SpecialFolder.Programs:Environment.SpecialFolder.DesktopDirectory);
        if(string.IsNullOrEmpty(folder)||!Directory.Exists(folder))throw new IOException("Windows could not locate that folder.");
        return Path.Combine(folder,"Cat Cursor.lnk");
    }
    static object? Property(object link,string key)=>link.GetType().InvokeMember(key,System.Reflection.BindingFlags.GetProperty,null,link,null);
    static void Put(object link,string key,string value)=>link.GetType().InvokeMember(key,System.Reflection.BindingFlags.SetProperty,null,link,[value]);
    static void Use(string path,Action<object> edit){
        var type=Type.GetTypeFromProgID("WScript.Shell")??throw new IOException("Windows shortcuts are unavailable.");
        object shell=Activator.CreateInstance(type)!;
        try{
            object link=type.InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,[path])!;
            try{edit(link);} finally {Marshal.FinalReleaseComObject(link);}
        }finally{Marshal.FinalReleaseComObject(shell);}
    }
    internal static bool Exists(string path){
        if(!File.Exists(path))return false;
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Windows redirected the shortcut.");
        bool own=false;
        Use(path,link=>own=string.Equals(Property(link,"TargetPath") as string,WindowsStartup.Executable,StringComparison.OrdinalIgnoreCase)
                          &&Property(link,"Arguments") as string==Command);
        if(!own)throw new IOException("A different shortcut already uses this name. Rename it to use this option.");
        return true;
    }
    internal static void Set(string path,bool enabled){
        if(Exists(path)==enabled)return;
        if(!enabled){File.Delete(path);return;}
        var temp=Path.Combine(Path.GetDirectoryName(path)!,".cat-"+Guid.NewGuid().ToString("N")+".lnk");
        try{
            Use(temp,link=>{
                Put(link,"TargetPath",WindowsStartup.Executable);
                Put(link,"Arguments",Command);
                Put(link,"WorkingDirectory",AppContext.BaseDirectory);
                Put(link,"Description","Open Cat Cursor and customize your cat");
                Put(link,"IconLocation",WindowsStartup.Executable+",0");
                link.GetType().InvokeMember("Save",System.Reflection.BindingFlags.InvokeMethod,null,link,null);
            });
            if(!Exists(temp))throw new IOException("Windows could not verify the shortcut.");
            File.Move(temp,path,false);
        }finally{if(File.Exists(temp))File.Delete(temp);}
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
        Console.WriteLine("Shortcut target, arguments, idempotence and collision checks passed.");
        return 0;
    }
}
internal sealed partial class CatCenter {
    readonly OptionRow deskLink=new("Desktop shortcut","Open settings from your desktop.");
    readonly OptionRow menuLink=new("Start menu shortcut","Find Cat Cursor under All apps.");
    bool syncingLinks;
    void SetupLinks(){
        foreach(var row in new[]{deskLink,menuLink}){
            windows.Controls.Add(row);
            row.CheckedChanged+=(_,_)=>{
                if(preview||syncingLinks)return;
                try{CatLinks.Set(CatLinks.PathFor(row==menuLink),row.Checked);}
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
                    tips.SetToolTip(row,path);
                }catch(Exception e){row.Checked=false;row.Enabled=false;row.AccessibleDescription=e.Message;tips.SetToolTip(row,e.Message);}
                row.Invalidate();
            }
        }finally{syncingLinks=false;}
    }
}
