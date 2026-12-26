using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;
using T=CatTheme;

internal sealed record MajorRelease(int Number,string Tag,string Source,string? Zip){
    internal const string Official="Jonarella09/cat-cursor-compact";
    internal const long RepoId=1512028871;
    internal const long OwnerId=64875983;
    internal Uri Notes=>new($"https://github.com/{Source}/releases/tag/{Tag}");
    internal Uri? Download=>Zip==null?null:new($"https://github.com/{Source}/releases/download/{Tag}/{Uri.EscapeDataString(Zip)}");
    internal static string? Repository(string value){
        string s=value.Trim().TrimEnd('/');
        const string prefix="https://github.com/";
        if(s.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))s=s[prefix.Length..];
        if(s.EndsWith(".git",StringComparison.OrdinalIgnoreCase))s=s[..^4];
        return Regex.IsMatch(s,@"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,99}\z")?s:null;
    }
    static int Rank(string file){
        if(file.Length>180||!Regex.IsMatch(file,@"\A[A-Za-z0-9_. -]+\.zip\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return 0;
        string name=Regex.Replace(file.ToLowerInvariant(),@"[ ._-]+","");
        if(!name.StartsWith("catcursorcompact")||!name.EndsWith("x64zip"))return 0;
        return name.Contains("offlinesetup")?3:name.EndsWith("winx64zip")?2:1;
    }
    internal static MajorRelease? Find(JsonElement list,string source,int current,MajorRelease? best=null,bool needZip=false){
        foreach(var r in list.EnumerateArray()){
            if(r.GetProperty("draft").GetBoolean()||r.GetProperty("prerelease").GetBoolean())continue;
            string tag=r.GetProperty("tag_name").GetString()??"";
            var m=Regex.Match(tag,@"\A[vV]?([1-9]\d{0,8})\.0\.0\z");
            if(!m.Success||!int.TryParse(m.Groups[1].Value,out int major)||major<=(best?.Number??current))continue;
            string? zip=null;int score=0;
            foreach(var a in r.GetProperty("assets").EnumerateArray()){
                if(a.GetProperty("state").GetString()!="uploaded"||a.GetProperty("size").GetInt64()<=0)continue;
                string file=a.GetProperty("name").GetString()??"";
                int rank=Rank(file);if(rank>score){score=rank;zip=file;}
            }
            if(!needZip||zip!=null)best=new(major,tag,source,zip);
        }
        return best;
    }
    internal static async Task<MajorRelease?> Check(string source,CancellationToken cancel,HttpMessageHandler? handler=null,bool needZip=false){
        if(Repository(source)!=source)throw new ArgumentException("Check the GitHub repository.");
        using var http=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.GZip}){
            Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=8*1024*1024};
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"CatCursorCompact/{typeof(BuildInfo).Assembly.GetName().Version!.ToString(3)}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        if(string.Equals(source,Official,StringComparison.OrdinalIgnoreCase)){
            using var identity=await http.GetAsync($"https://api.github.com/repos/{Official}",cancel).ConfigureAwait(false);
            identity.EnsureSuccessStatusCode();
            using var meta=JsonDocument.Parse(await identity.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
            var repo=meta.RootElement;
            if(repo.GetProperty("id").GetInt64()!=RepoId||repo.GetProperty("owner").GetProperty("id").GetInt64()!=OwnerId)
                throw new InvalidDataException("The release repository changed.");
        }
        MajorRelease? best=null;
        int current=typeof(BuildInfo).Assembly.GetName().Version!.Major;
        for(int page=1;page<=10;page++){
            using var response=await http.GetAsync($"https://api.github.com/repos/{source}/releases?per_page=100&page={page}",cancel).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
            best=Find(doc.RootElement,source,current,best,needZip);
            if(doc.RootElement.GetArrayLength()<100 || !response.Headers.TryGetValues("Link",out var links)||!links.Any(s=>s.Contains("rel=\"next\"")))return best;
        }
        throw new InvalidDataException("Too many releases to check at once.");
    }
}

// Manual checks can use an alternate repository. Only the pinned official channel can raise automatic alerts.
internal sealed class ReleasePage:CanvasPanel {
    static string PathName=>Path.Combine(AppContext.BaseDirectory,"Update source.txt");
    readonly TextBox repo=new(){BorderStyle=BorderStyle.None,PlaceholderText="owner/repository",AccessibleName="GitHub repository",MaxLength=180,TabIndex=0};
    readonly DeskButton check,download,notes,clear,bring;
    readonly OptionRow automatic;
    readonly ReleaseState prefs=new(AppContext.BaseDirectory);
    readonly CancellationTokenSource closing=new();
    MajorRelease? found;
    bool working;
    string status="Enter a trusted public GitHub repository, then select Check now.";
    int U(double n)=>Desk.U(this,n);
    internal ReleasePage(bool sample,Action reload,Action import){
        AutoScroll=true;
        automatic=new OptionRow("Notify me about new major versions",
            "Check the official GitHub channel after startup and about once an hour.",Toggle){TabIndex=0,Checked=sample||prefs.Enabled};
        void Toggle(){
            if(sample)return;
            try{
                prefs.Enable(!prefs.Enabled);automatic!.Checked=prefs.Enabled;automatic.Invalidate();reload();
                Message(prefs.Enabled?"Automatic notifications are on.":"Automatic checks are off. You can still check manually.");
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){Message("Couldn’t save this choice. Check folder access.");}
        }
        repo.TabIndex=1;
        check=new("Check now",()=>{if(!sample)_=Check();}){Primary=true,TabIndex=2};
        download=new("Update now",()=>{
            if(sample||found==null)return;
            if(DirectUpdate.Supports(found))DirectUpdate.Launch(found.Number);
            else Open(found.Download);
        },"\ue896"){Primary=true,TabIndex=4};
        notes=new("All releases",()=>{
            if(sample)return;
            if(found!=null)Open(found.Notes);
            else if(MajorRelease.Repository(repo.Text) is string source)Open(new Uri($"https://github.com/{source}/releases"));
        },"\ue8a7"){TabIndex=5};
        clear=new("Reset",()=>{
            if(sample)return;
            try{File.Delete(PathName);repo.Text=MajorRelease.Official;ResetResult();}
            catch(IOException){Message("Couldn’t remove the source file. Check folder access.");}
            catch(UnauthorizedAccessException){Message("This folder is read-only.");}
        }){Quiet=true,TabIndex=3};
        bring=new("Import coat…",()=>{if(!sample)import();},"\ue8b5"){TabIndex=6};
        Controls.AddRange([automatic,repo,check,clear,download,notes,bring]);
        repo.Text=MajorRelease.Official;
        if(!sample)try{if(File.Exists(PathName)&&new FileInfo(PathName).Length<512)repo.Text=MajorRelease.Repository(File.ReadAllText(PathName))??MajorRelease.Official;}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        repo.TextChanged+=(_,_)=>ResetResult();
        repo.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;check.PerformClick();}};
        ResetResult();Palette();Resize+=(_,_)=>Arrange();
    }
    void ResetResult(){
        found=null;download.Visible=false;clear.Enabled=repo.Text!=MajorRelease.Official;
        check.Enabled=MajorRelease.Repository(repo.Text)!=null;
        ShowLinks();
        Message(check.Enabled?repo.Text==MajorRelease.Official?"Check for a new major version or browse all releases, including previews.":"This repository applies to manual checks only. Select Reset for the official channel.":repo.TextLength==0?
            "Enter a trusted public GitHub repository, then select Check now.":"Use owner/repository or a full https://github.com/ link.");
    }
    void ShowLinks(){
        notes.Text=notes.AccessibleName=found==null?"All releases":"Release notes";
        notes.Visible=MajorRelease.Repository(repo.Text)!=null;
        download.Text=download.AccessibleName=DirectUpdate.Supports(found)?"Update now":"Download ZIP";
        download.Visible=found?.Zip!=null;
        Arrange();
    }
    void Message(string value){status=value;AccessibleDescription=value;Invalidate();}
    void Open(Uri? link){
        if(link==null)return;
        try{
            Process.Start(new ProcessStartInfo(link.AbsoluteUri){UseShellExecute=true});
            if(found?.Download==link&&found.Source==MajorRelease.Official)
                Message(CoatTransfer.Prepare()?"Download opened. The new version will offer to restore your coat and settings.":"Keep the old folder. You can import My cat.json from it later.");
        }
        catch(Exception e)when(e is System.ComponentModel.Win32Exception or InvalidOperationException){Message("Windows couldn’t open the browser. Check your default browser.");}
    }
    async Task Check(){
        string? source=MajorRelease.Repository(repo.Text);
        if(working||source==null)return;
        working=true;repo.Enabled=check.Enabled=clear.Enabled=download.Visible=notes.Visible=false;
        found=null;Message("Checking GitHub…");
        try{
            found=await MajorRelease.Check(source,closing.Token);
            if(IsDisposed||closing.IsCancellationRequested)return;
            string result=found==null?"No newer major version found. Choose All releases to see previews.":found.Zip==null?
                found.Tag+" is available. See release notes for download options.":found.Tag+" is available for Windows x64.";
            try{if(source==MajorRelease.Official)File.Delete(PathName);else File.WriteAllText(PathName,source);}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){result+=" Couldn’t save this source.";}
            Message(result);
        }catch(Exception e){
            if(!IsDisposed&&!closing.IsCancellationRequested)Message(e switch{
                OperationCanceledException=>"GitHub took too long to respond. Try again.",
                HttpRequestException{StatusCode:HttpStatusCode.NotFound}=>"Repository not found. Check the name and make sure it’s public.",
                HttpRequestException{StatusCode:HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests}=>"GitHub limited requests. Try again later.",
                HttpRequestException=>"Couldn’t reach GitHub. Check your connection and try again.",
                _=>"Couldn’t read this release list. Check the repository and try again."
            });
        }finally{working=false;if(!IsDisposed&&!closing.IsCancellationRequested){repo.Enabled=check.Enabled=true;clear.Enabled=repo.Text!=MajorRelease.Official;ShowLinks();}}
    }
    internal void Palette(){BackColor=T.Paper;repo.BackColor=T.Panel;repo.ForeColor=T.Ink;Invalidate(true);}
    void Arrange(){
        AutoScrollMinSize=new(0,U(614));int y=AutoScrollPosition.Y,w=ClientSize.Width;
        bring.SetBounds(w-U(200),y+U(473),U(170),U(47));
        automatic.SetBounds(U(31),y+U(120),w-U(62),U(69));
        repo.SetBounds(U(42),y+U(271),w-U(358),U(32));
        check.SetBounds(w-U(254),y+U(258),U(152),U(45));
        clear.SetBounds(w-U(100),y+U(258),U(75),U(45));
        download.SetBounds(U(31),y+U(372),U(174),U(45));
        notes.SetBounds(found?.Zip==null?U(31):U(217),y+U(372),U(178),U(45));
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);int x=U(31),w=ClientSize.Width-2*x,y=AutoScrollPosition.Y;var g=e.Graphics;
        using var title=Desk.Typeface(this,30,true);using var f=Desk.Typeface(this,15);using var b=Desk.Typeface(this,16,true);
        Desk.Text(g,"Updates",title,new(x,y+U(25),w,U(45)),T.Ink);
        Desk.Text(g,"Installed   ·   "+BuildInfo.Edition,f,new(x,y+U(74),w,U(25)),T.Muted);
        Desk.Text(g,"Check manually",b,new(x,y+U(217),w,U(25)),T.Ink);
        
        Desk.Box(g,new(x,y+U(259),w-U(236),U(42)),T.Panel,U(7),T.Line);
        TextRenderer.DrawText(g,status,f,new Rectangle(x,y+U(319),w,U(50)),T.Ink,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
        using var pen=new Pen(T.Line);g.DrawLine(pen,x,y+U(442),x+w,y+U(442));
        Desk.Text(g,"Moving from an older copy?",b,new(x,y+U(465),w-U(182),U(28)),T.Ink);
        Desk.Text(g,"Choose My cat.json in its App folder.",f,new(x,y+U(497),w-U(182),U(26)),T.Muted);
        TextRenderer.DrawText(g,"Update now verifies the official download, keeps your coat and settings, then restarts Cat Cursor. Other repositories open in your browser.",f,new Rectangle(x,y+U(547),w,U(56)),T.Muted,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
    }
    protected override void Dispose(bool disposing){
        if(disposing&&!closing.IsCancellationRequested){closing.Cancel();closing.Dispose();}base.Dispose(disposing);
    }
}
