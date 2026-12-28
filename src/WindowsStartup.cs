using Microsoft.Win32;

// Sign-in is a per-user Windows setting, never part of a downloaded coat or
// portable preferences. A Direct update swaps folders under the same path.
internal sealed class WindowsStartup(Func<string?> read,Action<string?> write)
{
    const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name="Cat Cursor Compact";
    const string FileName="CatCursorCompact.exe";
    internal static WindowsStartup User {get;}=new(Read,Write);
    internal static string Executable=>Environment.ProcessPath!;
    internal sealed record Entry(string Path,bool Dot){
        internal string Command=>"\""+Path+"\""+(Dot?" --dot":"");
        internal bool Is(string exe)=>string.Equals(Path,exe,StringComparison.OrdinalIgnoreCase);
    }
    static string? Read(){
        using var key=Registry.CurrentUser.OpenSubKey(Key);
        var value=key?.GetValue(Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value==null?null:value as string??throw new InvalidDataException("Unexpected Windows startup entry.");
    }
    static void Write(string? command){
        using var key=Registry.CurrentUser.CreateSubKey(Key,true);
        if(command==null)key.DeleteValue(Name,false);
        else key.SetValue(Name,command,RegistryValueKind.String);
    }
    internal static bool Recoverable(Exception e)=>e is IOException or InvalidDataException or
        UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException;
    static bool Supported(string path)=>Path.IsPathFullyQualified(path)&&path.Length>3&&
        char.IsAsciiLetter(path[0])&&path[1]==':'&&path[2]=='\\'&&
        !path.AsSpan(3).ContainsAny(':','/')&&!path.Any(c=>c<' '||"\"<>|?*".Contains(c))&&
        Path.GetFileName(path).Equals(FileName,StringComparison.OrdinalIgnoreCase)&&
        path==Path.GetFullPath(path)&&path[3..].Split('\\').All(p=>!p.EndsWith(' ')&&!p.EndsWith('.'));
    internal Entry? Get(){
        string? value=read();
        if(value==null)return null;
        int end=value.Length>1?value.IndexOf('"',1):-1;
        if(value.StartsWith('"')&&end>1){
            var entry=new Entry(value[1..end],value.EndsWith(" --dot",StringComparison.Ordinal));
            if(value==entry.Command&&Supported(entry.Path))return entry;
        }
        throw new InvalidDataException("Another program uses the Cat Cursor Compact startup entry. It was left alone.");
    }
    internal static void Check(Entry next){
        if(!Supported(next.Path)||next.Command.Length>260)
            throw new IOException("Start with Windows needs Cat Cursor in a shorter local folder.");
    }
    internal void Set(Entry? expected,Entry? next){
        if(next!=null)Check(next);
        if(Get()!=expected)throw new IOException("Startup changed. Reopen the setting and try again.");
        if(next==expected)return;
        write(next?.Command);
        if(Get()!=next)throw new IOException("Windows did not save the startup change.");
    }
    internal void UpdateDot(string exe,bool dot){
        var entry=Get();
        if(entry!=null&&entry.Is(exe)&&entry.Dot!=dot)Set(entry,entry with{Dot=dot});
    }
}
