using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;

internal sealed record AppEntry(string Id, string Name, string Exe, string Path,
    string Publisher, string Aliases, bool Visible, bool Running, bool Installed);

internal static class AppCatalog
{
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    // Only the explicit Pick window action calls this. Resolve one foreground
    // window, without inspecting its title, document, input or launch arguments.
    internal static AppEntry? PickWindow()
    {
        nint window=GetForegroundWindow();
        if(window==0||GetWindowThreadProcessId(window,out var pid)==0||
           ForegroundWatch.Transient(window,pid))return null;
        string id=GetId(pid,out string exe);
        if(exe=="exe:applicationframehost.exe"){
            uint child=PackagedChild(window,pid);
            if(child==0)return null;
            id=GetId(child,out exe);
        }
        if(id.Length<=4||exe==ForegroundWatch.SettingsExe)return null;
        string file=exe.Length>4?exe[4..]:"";
        return new(id,file.Length==0?id[4..]:Path.GetFileNameWithoutExtension(file),
            file,"","","",true,true,false);
    }
    // A few packaged apps still put the app's surface inside ApplicationFrameHost.
    // Keep the host as a separately matchable identity. Inspect only visible children.
    internal static uint PackagedChild(nint window,uint host)
    {
        uint found=0;
        if(window==0)return found;
        EnumChildWindows(window,(child,unused)=>{
            if(IsWindowVisible(child)&&GetWindowThreadProcessId(child,out uint pid)!=0&&pid!=0&&pid!=host){
                ReadProcess(pid,out _,out var app);
                if(app.Length>0){found=pid;return false;}
            }
            return true;
        },0);
        return found;
    }
    // Only call on a process change. No Shell, disk, title or command-line queries here.
    internal static string GetId(uint pid) => GetId(pid, out _);
    internal static string GetId(uint pid, out string exeId)
    {
        exeId = "";
        if (pid == 0 || pid > int.MaxValue) return "";
        ReadProcess(pid, out string path, out string app);
        if (path.Length != 0) exeId = ExeId(Path.GetFileName(path));
        else if (app.Length == 0)
        {
            // ProcessName can succeed even if the full image path was denied.
            try
            {
                using var process = Process.GetProcessById((int)pid);
                string name = process.ProcessName;
                if (name.Length > 0) exeId = ExeId(name + ".exe");
            }
            catch (Exception ex) when (Unavailable(ex)) { }
        }
        return app.Length != 0 ? AppId(app) : exeId;
    }

    static string ExeId(string exe) => "exe:" + exe.ToLowerInvariant();
    static string AppId(string app) => "app:" + app.ToLowerInvariant();
    static bool Unavailable(Exception e) => e is IOException or UnauthorizedAccessException
        or SecurityException or ArgumentException or NotSupportedException or InvalidOperationException
        or ExternalException or InvalidCastException;

    // The package family and app identifier stay stable across Store version updates.
    // Ignore arbitrary taskbar group IDs assigned by unpackaged desktop applications.
    static bool Package(string? value)
    {
        if (value is not { Length: > 15 and <= 256 }) return false;
        int sep = value.IndexOf('!');
        return sep > 14 && sep + 1 < value.Length && value[sep - 14] == '_'
            && value.AsSpan().IndexOfAny('\\', '/', ':') < 0;
    }

    static unsafe void ReadProcess(uint pid, out string path, out string app)
    {
        path = app = "";
        nint process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == 0) return;
        try
        {
            char* buffer = stackalloc char[1024];
            uint size = 1024;
            if (QueryFullProcessImageNameW(process, 0, buffer, ref size))
                path = new string(buffer, 0, (int)size);
            else if (Marshal.GetLastPInvokeError() == 122) // ERROR_INSUFFICIENT_BUFFER
            {
                size = 32768;
                fixed (char* longer = new char[size])
                    if (QueryFullProcessImageNameW(process, 0, longer, ref size))
                        path = new string(longer, 0, (int)size);
            }
            size = 1024;
            if (GetApplicationUserModelId(process, ref size, buffer) == 0 && size > 1)
            {
                string id = new(buffer, 0, (int)size - 1);
                if (Package(id)) app = id;
            }
        }
        finally { CloseHandle(process); }
    }

    // Scan on an application-picker worker, once per refresh. The result stays in memory.
    internal static List<AppEntry> Scan(CancellationToken token = default) => Scan(token, null);

    // The optional callback runs synchronously on the same worker. Its independent
    // snapshot can populate a picker immediately, before disk metadata and Shell work.
    internal static List<AppEntry> Scan(CancellationToken token, Action<List<AppEntry>>? runningReady)
    {
        token.ThrowIfCancellationRequested();
        var rows = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        var visible = new HashSet<uint>();
        var frames = new List<(nint Window,uint Pid)>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && (GetWindowLongW(window, -20) & 0x80) == 0
                && (DwmGetWindowAttribute(window, 14, out int cloaked, 4) != 0 || cloaked == 0)
                && GetWindowThreadProcessId(window, out uint pid) != 0)
            {
                visible.Add(pid);
                frames.Add((window,pid));
            }
            return !token.IsCancellationRequested;
        }, 0);

        void Add(string app, string exe, string path, string name, bool running, bool window)
        {
            if (app.Length == 0 && exe.Length == 0) return;
            string id = app.Length == 0 ? ExeId(exe) : AppId(app);
            if (!rows.TryGetValue(id, out var row)) rows.Add(id, row = new Row(id));
            if (row.Path.Length == 0 || (window && !row.Visible && path.Length != 0))
            {
                row.Path = path;
                if (exe.Length != 0) row.Exe = exe;
            }
            row.Alias(name);
            row.Alias(exe);
            if (name.Length > 0 && (row.ShellName.Length == 0 || row.ShellName.Length > name.Length))
                row.ShellName = name;
            row.Visible |= window;
            row.Running |= running;
            row.Installed |= !running;
        }

        var snapshot=new List<(uint Pid,string File)>();
        ReadSnapshot((pid,file)=>snapshot.Add((pid,file)));
        foreach(var (pid,file) in snapshot)
            if(file.Equals("ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase))
                foreach(var f in frames)if(f.Pid==pid)visible.Add(PackagedChild(f.Window,pid));
        foreach(var (pid,file) in snapshot)
        {
            token.ThrowIfCancellationRequested();
            if (pid == Environment.ProcessId || pid == 0) continue;
            ReadProcess(pid, out string path, out string app);
            string exe = path.Length == 0 ? file : Path.GetFileName(path);
            if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || app.Length > 0)
                Add(app, exe, path, "", true, visible.Contains(pid));
        }

        List<AppEntry> Snapshot(bool enrich)
        {
            var result = new List<AppEntry>(rows.Count);
            foreach (var row in rows.Values)
            {
                token.ThrowIfCancellationRequested();
                result.Add(row.Finish(enrich));
            }
            result.Sort((a,b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
            return result;
        }
        if (runningReady != null)
        {
            token.ThrowIfCancellationRequested();
            try { runningReady(Snapshot(false)); }
            catch (ObjectDisposedException) { return []; }
            catch (InvalidOperationException) when (token.IsCancellationRequested) { return []; }
        }

        void Installed(string name, string path, string app)
        {
            string local = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (!local.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !LocalPath(local))
                local = "";
            if (app.Length == 0 && (local.Length == 0 || !File.Exists(local))) return;
            Add(app, Path.GetFileName(local), local, Clean(name), false, false);
        }
        token.ThrowIfCancellationRequested();
        try { ShellApps(Installed, token); }
        catch (Exception ex) when (Unavailable(ex)) { }
        RegisteredApps(Installed, token);
        return Snapshot(true);
    }

    internal static AppEntry ForPath(string path)
    {
        string exe = Path.GetFileName(path);
        if (exe.Length <= 4 || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select an application (.exe).");
        return new Row(ExeId(exe)) { Path = path, Exe = exe, Installed = true }.Finish();
    }

    static bool LocalPath(string p) => p.Length >= 3 && char.IsAsciiLetter(p[0])
        && p[1] == ':' && p[2] == '\\' && GetDriveTypeW(p[..3]) == 3; // DRIVE_FIXED

    static string Clean(string? s) => string.IsNullOrWhiteSpace(s) ? "" :
        s.Trim().Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');

    sealed class Row(string id)
    {
        public string Path = "", Exe = "", ShellName = "";
        public bool Visible, Running, Installed;
        readonly HashSet<string> aliases = new(StringComparer.OrdinalIgnoreCase);
        public void Alias(string text) { if (text.Length > 0) aliases.Add(text); }

        public AppEntry Finish(bool enrich = true)
        {
            string company = "", description = "", product = "";
            if (enrich && LocalPath(Path))
            {
                try
                {
                    // Skip offline files and links. Read VERSIONINFO once per grouped entry.
                    if ((File.GetAttributes(Path) & (FileAttributes.Offline | FileAttributes.ReparsePoint)) == 0)
                    {
                        var info = FileVersionInfo.GetVersionInfo(Path);
                        company = Clean(info.CompanyName);
                        description = Clean(info.FileDescription);
                        product = Clean(info.ProductName);
                    }
                }
                catch (Exception ex) when (Unavailable(ex)) { }
            }
            Alias(product);
            Alias(description);
            string name = ShellName;
            if (name.Length == 0) name = description.Length != 0 ? description : product;
            if (name.Length == 0) name = Exe.Length > 0 ? System.IO.Path.GetFileNameWithoutExtension(Exe) : id[4..];
            return new(id, name, Exe, Path, company, string.Join(' ', aliases), Visible, Running, Installed);
        }
    }

    static unsafe void ReadSnapshot(Action<uint,string> add)
    {
        nint snapshot = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
        if (snapshot == -1) return;
        try
        {
            ProcessEntry e = new() { Size = (uint)sizeof(ProcessEntry) };
            if (Process32FirstW(snapshot, ref e))
                do { add(e.Pid, new string(e.File)); } while (Process32NextW(snapshot, ref e));
        }
        finally { CloseHandle(snapshot); }
    }

    static void RegisteredApps(Action<string,string,string> add, CancellationToken token)
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var apps = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                if (apps == null) continue;
                foreach (string subKey in apps.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var key = apps.OpenSubKey(subKey);
                        if (key?.GetValue("") is string p) add("", p, "");
                    }
                    catch (Exception ex) when (Unavailable(ex)) { }
                }
            }
            catch (Exception ex) when (Unavailable(ex)) { }
        }
    }

    // Ask the built-in AppsFolder for Start shortcuts and Store identities. No shortcut
    // execution, argument parsing, recursive disk scan, or launch of a helper program.
    static void ShellApps(Action<string,string,string> add, CancellationToken token)
    {
        Guid folder = new("1E87508D-89C2-42F0-8A7E-645A0F50CA58");
        Guid handler = new("94F60519-2850-4924-AA5A-D15E84868039");
        PropertyKey idKey = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
        PropertyKey targetKey = new(new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);
        if (SHGetKnownFolderItem(folder, 0, 0, typeof(IShellItem).GUID, out var apps) != 0) return;
        try
        {
            if (apps.BindToHandler(0, handler, typeof(IEnumShellItems).GUID, out var items) != 0) return;
            try
            {
                while (items.Next(1, out var item, out _) == 0)
                {
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        if (item is not IShellItem2 info) continue;
                        item.GetDisplayName(0, out var name);
                        info.GetString(idKey, out var app);
                        if (Package(app)) add(name ?? "", "", app!);
                        else if (info.GetString(targetKey, out var path) == 0 && path != null)
                            add(name ?? "", path, "");
                    }
                    catch (Exception ex) when (Unavailable(ex)) { }
                    finally { Marshal.ReleaseComObject(item); }
                }
            }
            finally { Marshal.ReleaseComObject(items); }
        }
        finally { Marshal.ReleaseComObject(apps); }
    }

    [StructLayout(LayoutKind.Sequential)] readonly record struct PropertyKey(Guid Format, uint Number);
    [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem item, out uint fetched);
    }
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid iid, out IEnumShellItems items);
        void GetParent();
        [PreserveSig] int GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    }
    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem2
    {
        // Preserve unused method slots through IShellItem2::GetString (ShObjIdl_core.h).
        void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys();
        void GetPropertyDescriptionList(); void Update(); void GetProperty(); void GetCLSID();
        void GetFileTime(); void GetInt32();
        [PreserveSig] int GetString(in PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);
    }

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct ProcessEntry
    {
        public uint Size, Usage, Pid;
        public nuint HeapId;
        public uint ModuleId, Threads, ParentPid, Priority, Flags;
        public fixed char File[260];
    }
    delegate bool WindowCallback(nint window, nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint hwnd,WindowCallback callback, nint data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint window, int attr, out int value, int size);
    [DllImport("kernel32.dll")] static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll")] static extern bool Process32FirstW(nint snapshot, ref ProcessEntry e);
    [DllImport("kernel32.dll")] static extern bool Process32NextW(nint snapshot, ref ProcessEntry e);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)] static extern uint GetDriveTypeW(string root);
    [DllImport("kernel32.dll", SetLastError=true)] static extern unsafe bool QueryFullProcessImageNameW(nint handle, uint flags, char* path, ref uint count);
    [DllImport("kernel32.dll")] static extern unsafe int GetApplicationUserModelId(nint handle, ref uint count, char* id);
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderItem(in Guid id, uint flags, nint token, in Guid iid, out IShellItem item);
}