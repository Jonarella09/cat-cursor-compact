using System.Diagnostics;
using System.Globalization;

// The renderer only retains a timer and the most recent candidate. HTTP, JSON,
// and TLS live in the short-lived probe, never in the frame loop.
internal static class ReleaseProbe {
    internal const string Empty="none";
    internal static int Run(){
        try{
            using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var result=StableRelease.Check(StableRelease.Official,stop.Token,majorOnly:true,important:new ReleaseState(AppContext.BaseDirectory).Important).GetAwaiter().GetResult();
            Console.WriteLine(Encode(result));return 0;
        }catch(Exception e)when(e is not OutOfMemoryException){
            Console.Error.WriteLine("Release check unavailable. "+e.GetType().Name);return 1;
        }
    }
    internal static string Encode(StableRelease? next)=>next?.Zip==null?Empty:next.Tag+"|"+next.Zip+(next.Important?"|important":"");
    internal static StableRelease? Decode(string line){
        if(line==Empty)return null;
        var fields=line.Split('|');
        bool important=fields.Length==3&&fields[2]=="important";
        if(!important&&fields.Length!=2)throw new InvalidDataException();
        string tag=fields[0],file=fields[1];
        string version=tag.StartsWith('v')||tag.StartsWith('V')?tag[1..]:tag;
        if(!StableRelease.ParseVersion(version,out var number)||number<=StableRelease.Current||(!important&&number.Major<=StableRelease.Current.Major)||
           file.Length>180||!file.StartsWith("Cat",StringComparison.OrdinalIgnoreCase)||
           !file.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)||
           file.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is ' ' or '_' or '.' or '-')))throw new InvalidDataException();
        var result=new StableRelease(number,tag,StableRelease.Official,file,Important:important);
        if(important&&(number.Major!=StableRelease.Current.Major||!DirectUpdate.Supports(result)))throw new InvalidDataException();
        return result;
    }
    internal static async Task<StableRelease?> Fetch(CancellationToken token){
        using var process=new Process{StartInfo=new ProcessStartInfo(Environment.ProcessPath!){
            WorkingDirectory=AppContext.BaseDirectory,CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardOutput=true,RedirectStandardError=true}};
        process.StartInfo.ArgumentList.Add("--release-probe");
        token.ThrowIfCancellationRequested();
        if(!process.Start())throw new IOException();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(50));
        try{
            var text=process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if(process.ExitCode!=0)throw new IOException("Release check failed");
            return Decode((await text.ConfigureAwait(false)).Trim());
        }finally{
            if(!process.HasExited)try{process.Kill();}catch(InvalidOperationException){}
        }
    }
}
internal sealed class ReleaseState(string folder){
    readonly string off=Path.Combine(folder,"Automatic updates.off");
    readonly string last=Path.Combine(folder,"Last major alert.txt");
    readonly string fixes=Path.Combine(folder,"Important alerts.on");
    readonly string fixSeen=Path.Combine(folder,"Last important alert.txt");
    internal bool Important=>File.Exists(fixes);
    internal void SetImportant(bool enabled){
        if(enabled)File.WriteAllText(fixes,"1");else File.Delete(fixes);
    }
    internal bool Unseen(StableRelease release){
        if(!release.Important)return IsNew(release.Version.Major);
        if(!Important)return false;
        try{return !File.Exists(fixSeen)||new FileInfo(fixSeen).Length>60||!Version.TryParse(File.ReadAllText(fixSeen),out var v)||v<release.Version;}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
    }
    internal void MarkSeen(StableRelease release){
        if(!release.Important)Mark(release.Version.Major);
        else try{File.WriteAllText(fixSeen,release.Version.ToString());}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    int session;
    internal bool Enabled=>!File.Exists(off);
    internal void Enable(bool enabled){
        if(enabled)File.Delete(off);
        else File.WriteAllText(off,"Automatic major release checks are off.");
    }
    internal bool IsNew(int number){
        if(number<=session)return false;
        try{
            if(File.Exists(last)&&new FileInfo(last).Length<64&&
               int.TryParse(File.ReadAllText(last),out var seen))session=Math.Max(session,seen);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        return number>session;
    }
    internal void Mark(int number){
        session=Math.Max(session,number);
        try{File.WriteAllText(last,session.ToString(CultureInfo.InvariantCulture));}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
}
internal sealed class ReleaseWatch:IDisposable {
    internal const int Reload=24;
    readonly NotifyIcon tray;
    readonly ToolStripMenuItem item;
    readonly Func<bool> canNotify;
    readonly Action<string> warn;
    readonly ReleaseState prefs;
    readonly System.Windows.Forms.Timer schedule=new();
    readonly Action<Uri>? open;
    readonly Action<string> notify;
    CancellationTokenSource? session;
    StableRelease? available,balloon;
    bool closed;
    internal ReleaseWatch(NotifyIcon tray,ToolStripMenuItem item,Func<bool> canNotify,Action<string> warn,
        ReleaseState? prefs=null,Action<Uri>? open=null,Action<string>? notify=null){
        this.tray=tray;this.item=item;this.canNotify=canNotify;this.warn=warn;
        this.prefs=prefs??new(AppContext.BaseDirectory);
        this.open=open;
        this.notify=notify??(tag=>tray.ShowBalloonTip(12000,$"Cat Cursor {tag} is available",
            "Click to install and restart Cat Cursor. Your coat and settings will carry over.",ToolTipIcon.Info));
        tray.BalloonTipClicked+=Clicked;
        item.Click+=Download;schedule.Tick+=Poll;
    }
    internal void Start()=>ReloadPreference();
    internal void ReloadPreference(){
        if(closed)return;
        if(!prefs.Important&&available?.Important==true){available=balloon=null;item.Visible=false;}
        if(!prefs.Enabled){
            schedule.Stop();session?.Cancel();session?.Dispose();session=null;
            available=balloon=null;item.Visible=false;
        }else if(session==null){
            session=new();Arm(30000);
        }
    }
    void Arm(int milliseconds){schedule.Interval=milliseconds;schedule.Start();}
    internal void ClearClick()=>balloon=null;
    internal void Clicked(object? sender,EventArgs e){
        var choice=balloon;balloon=null;
        if(choice!=null)Open(choice);
    }
    void Download(object? sender,EventArgs e){if(available!=null)Open(available);}
    void Open(StableRelease target){
        if(closed||target.Source!=StableRelease.Official||target.Download is not Uri link)return;
        try{
            if(open!=null)open(link);
            else if(DirectUpdate.Supports(target))DirectUpdate.Launch(target);
            else{
                Process.Start(new ProcessStartInfo(link.AbsoluteUri){UseShellExecute=true});
                if(!CoatTransfer.Prepare())warn("Download opened. Keep your old folder to import My cat manually.");
            }
        }
        catch(Exception e)when(e is System.ComponentModel.Win32Exception or InvalidOperationException){
            warn("Couldn’t open the update. Try again in Updates.");
        }
    }
    internal void Accept(StableRelease? release){
        if(closed||session==null||!prefs.Enabled)return;
        if(release?.Zip==null||release.Source!=StableRelease.Official||release.Version<=StableRelease.Current||release.Version.Major==StableRelease.Current.Major&&(!release.Important||!prefs.Important)){
            available=balloon=null;item.Visible=false;return;
        }
        available=release;
        item.Text=DirectUpdate.Supports(release)?$"Update to {release.Tag}…":$"Download {release.Tag} ZIP";item.Visible=true;
        if(canNotify()&&prefs.Unseen(release)){
            balloon=release;
            notify(release.Tag);prefs.MarkSeen(release);
        }
    }
    async void Poll(object? sender,EventArgs args){
        schedule.Stop();var cycle=session;
        if(closed||cycle==null)return;
        if(!prefs.Enabled){ReloadPreference();return;}
        if(!canNotify()){Arm(60000);return;}
        int next=3600000;
        try{
            var result=await ReleaseProbe.Fetch(cycle.Token);
            if(closed||cycle!=session)return;
            if(canNotify())Accept(result);else next=60000;
        }catch(Exception e)when(e is not OutOfMemoryException){
            // Offline or rate limited. Stay quiet and leave the last successful menu intact.
            next=1800000;
        }finally{if(!closed&&cycle==session)Arm(next);}
    }
    public void Dispose(){
        closed=true;schedule.Dispose();session?.Cancel();session?.Dispose();
        tray.BalloonTipClicked-=Clicked;item.Click-=Download;
    }
}
