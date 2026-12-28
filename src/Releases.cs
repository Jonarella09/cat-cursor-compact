using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;
using T=CatTheme;

internal sealed record StableRelease(Version Version,string Tag,string Source,string? Zip,string[]? Changes=null,bool Important=false){
    internal static readonly Version Current=Version.Parse(typeof(BuildInfo).Assembly.GetName().Version!.ToString(3));
    internal string Kind(Version installed)=>Version.Major>installed.Major?"Major upgrade":
        Version.Minor>installed.Minor?"Feature update":"Bug fix";
    internal static bool ParseVersion(string text,out Version parsed){
        parsed=new Version(0,0,0);
        if(text.Length>17||!Version.TryParse(text,out var v)||v.Major<1||v.Build<0||v.Revision>=0||
            v.Major>65534||v.Minor>65534||v.Build>65534||v.ToString(3)!=text)return false;
        parsed=v;return true;
    }
    internal static string Package(Version v)=>$"CatCursor-{v}-Setup-x64.zip";
    // Render a few plain-text lines only. Never navigate to URLs from release prose.
    internal static string[] Highlights(string? body){
        if(string.IsNullOrWhiteSpace(body))return [];
        List<string> lines=[];
        bool section=false;
        foreach(var raw in body[..Math.Min(body.Length,12000)].Split('\n')){
            var line=raw.Trim();
            if(line.StartsWith('#')){
                if(section)break;
                if(line.TrimStart('#',' ').ToLowerInvariant() is "what changed" or "what’s new" or "what's new" or "changelog" or "changes"){
                    lines.Clear(); section=true;
                }
                continue;
            }
            if(lines.Count>=3||line.Length<3||line.Length>500||!(line.StartsWith("- ")||line.StartsWith("* ")))continue;
            var note=line[2..].Replace("**","").Replace("`","").Trim();
            if(note.Length==0||note.Contains("://")||note.Contains('<')||note.Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))continue;
            lines.Add(note.Length>148?note[..(char.IsHighSurrogate(note[146])?146:147)].TrimEnd()+"…":note);
        }
        return lines.ToArray();
    }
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
    internal static StableRelease? Find(JsonElement list,string source,Version current,StableRelease? best=null,bool majorOnly=false,bool important=false){
        foreach(var r in list.EnumerateArray()){
            if(r.GetProperty("draft").GetBoolean()||r.GetProperty("prerelease").GetBoolean())continue;
            string tag=r.GetProperty("tag_name").GetString()??"";
            bool marked=important&&source==Official&&r.TryGetProperty("body",out var note)&&note.ValueKind==JsonValueKind.String&&
                (note.GetString()??"").Contains("<!-- cat-cursor:important -->",StringComparison.Ordinal);
            if(!ParseVersion(tag.StartsWith('v')||tag.StartsWith('V')?tag[1..]:tag,out var version)||
                version<current||majorOnly&&(version==current||version.Major<=current.Major&&!marked)||best!=null&&version<=best.Version)continue;
            string? zip=null;int score=0;
            foreach(var a in r.GetProperty("assets").EnumerateArray()){
                if(a.GetProperty("state").GetString()!="uploaded"||a.GetProperty("size").GetInt64()<=0)continue;
                string file=a.GetProperty("name").GetString()??"";
                int rank=file==Package(version)?5:file==DirectUpdate.Bundle?4:Rank(file);
                if(rank>score){score=rank;zip=file;}
            }
            if(majorOnly&&zip==null)continue;
            var changes=!majorOnly&&r.TryGetProperty("body",out var body)&&body.ValueKind==JsonValueKind.String?Highlights(body.GetString()):[];
            best=new(version,tag,source,zip,changes,marked&&version.Major==current.Major);
        }
        return best;
    }
    internal static async Task<StableRelease?> Check(string source,CancellationToken cancel,HttpMessageHandler? handler=null,bool majorOnly=false,bool important=false){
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
        StableRelease? best=null;
        var current=Current;
        for(int page=1;page<=10;page++){
            using var response=await http.GetAsync($"https://api.github.com/repos/{source}/releases?per_page=100&page={page}",cancel).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
            best=Find(doc.RootElement,source,current,best,majorOnly,important);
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
    readonly OptionRow automatic,important;
    readonly ReleaseState prefs=new(AppContext.BaseDirectory);
    readonly CancellationTokenSource closing=new();
    StableRelease? found;
    bool working;
    string status="Enter a trusted public GitHub repository, then select Check now.";
    int U(double n)=>Desk.U(this,n);
    internal ReleasePage(bool sample,Action reload,Action import){
        AutoScroll=true;
        automatic=new OptionRow("Notify me about new major versions",
            "Check now also finds feature updates and bug fixes.",Toggle){TabIndex=0,Checked=sample||prefs.Enabled};
        void Toggle(){
            if(sample)return;
            try{
                prefs.Enable(!prefs.Enabled);automatic!.Checked=prefs.Enabled;automatic.Invalidate();important!.Enabled=prefs.Enabled;reload();
                if(found==null)Message(prefs.Enabled?"Automatic notifications are on.":"Automatic checks are off. You can still check manually.");
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){Message("Couldn’t save this choice. Check folder access.");}
        }
        important=new OptionRow("Also notify me about important fixes","Only alerts the publisher marks as important.",()=>{
            if(sample)return;
            try{
                prefs.SetImportant(!prefs.Important);
                important!.Checked=prefs.Important;important.Invalidate();reload();
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){Message("Couldn’t save the notification choice.");}
        }){TabIndex=4,Checked=prefs.Important,Enabled=automatic.Checked};
        automatic.TabIndex=3;
        repo.TabIndex=4;
        check=new("Check now",()=>{if(!sample)_=Check();}){Primary=true,TabIndex=0};
        download=new("Update now",()=>{
            if(sample||found==null)return;
            if(DirectUpdate.Supports(found))DirectUpdate.Launch(found);
            else Open(found.Download);
        },"\ue896"){Primary=true,TabIndex=1};
        notes=new("All releases",()=>{
            if(sample)return;
            if(found!=null)Open(found.Notes);
            else if(StableRelease.Repository(repo.Text) is string source)Open(new Uri($"https://github.com/{source}/releases"));
        },"\ue8a7"){TabIndex=2};
        clear=new("Reset",()=>{
            if(sample)return;
            try{File.Delete(PathName);repo.Text=StableRelease.Official;ResetResult();}
            catch(IOException){Message("Couldn’t remove the source file. Check folder access.");}
            catch(UnauthorizedAccessException){Message("This folder is read-only.");}
        }){Quiet=true,TabIndex=5};
        bring=new("Import coat…",()=>{if(!sample)import();},"\ue8b5"){TabIndex=6};
        Controls.AddRange([automatic,important,repo,check,clear,download,notes,bring]);
        repo.Text=StableRelease.Official;
        if(!sample)try{if(File.Exists(PathName)&&new FileInfo(PathName).Length<512)repo.Text=StableRelease.Repository(File.ReadAllText(PathName))??StableRelease.Official;}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        repo.TextChanged+=(_,_)=>ResetResult();
        repo.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;check.PerformClick();}};
        ResetResult();Palette();Resize+=(_,_)=>Arrange();
    }
    void ResetResult(){
        found=null;download.Visible=false;clear.Enabled=repo.Text!=StableRelease.Official;
        check.Enabled=StableRelease.Repository(repo.Text)!=null;
        ShowLinks();
        Message(check.Enabled?repo.Text==StableRelease.Official?"Check for fixes, features and major upgrades on GitHub.":"This repository applies to manual checks only. Select Reset for the official channel.":repo.TextLength==0?
            "Enter a trusted public GitHub repository, then select Check now.":"Use owner/repository or a full https://github.com/ link.");
    }
    void ShowLinks(){
        notes.Text=notes.AccessibleName=found==null?"All releases":"Release notes";
        notes.Visible=StableRelease.Repository(repo.Text)!=null;
        bool available=found?.Zip!=null&&found.Version>StableRelease.Current;
        download.Text=download.AccessibleName=DirectUpdate.Supports(found)?found!.Kind(StableRelease.Current) switch{
            "Major upgrade"=>"Upgrade now","Feature update"=>"Update now",_=>"Install fix"
        }:"Download ZIP";
        check.Primary=!available;
        check.Invalidate();
        download.Visible=available;
        Arrange();
    }
    void Message(string value){
        status=value;AccessibleDescription=string.Join(" ",new[]{value}.Concat(found?.Changes??[]));
        Arrange();Invalidate();
    }
    void Open(Uri? link){
        if(link==null)return;
        try{
            Process.Start(new ProcessStartInfo(link.AbsoluteUri){UseShellExecute=true});
            if(found?.Download==link&&found.Source==StableRelease.Official)
                Message(CoatTransfer.Prepare()?"Download opened. The new version will offer to restore your coat and settings.":"Keep the old folder. You can import My cat.json from it later.");
        }
        catch(Exception e)when(e is System.ComponentModel.Win32Exception or InvalidOperationException){Message("Windows couldn’t open the browser. Check your default browser.");}
    }
    async Task Check(){
        string? source=StableRelease.Repository(repo.Text);
        if(working||source==null)return;
        AutoScrollPosition=Point.Empty;
        working=true;repo.Enabled=check.Enabled=clear.Enabled=download.Visible=notes.Visible=false;
        found=null;Message("Checking GitHub…");
        try{
            var resultFromGitHub=await StableRelease.Check(source,closing.Token);
            if(IsDisposed||closing.IsCancellationRequested)return;
            found=resultFromGitHub;
            string result=Describe(found);
            try{if(source==StableRelease.Official)File.Delete(PathName);else File.WriteAllText(PathName,source);}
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
        }finally{working=false;if(!IsDisposed&&!closing.IsCancellationRequested){repo.Enabled=check.Enabled=true;clear.Enabled=repo.Text!=StableRelease.Official;ShowLinks();}}
    }
    internal void Palette(){BackColor=T.Paper;repo.BackColor=T.Panel;repo.ForeColor=T.Ink;Invalidate(true);}
    static string Describe(StableRelease? r)=>r==null?"No newer stable release found.":
        r.Version==StableRelease.Current?$"You’re up to date  ·  {r.Version}":$"{r.Kind(StableRelease.Current)} available  ·  {r.Version}";
    string Hint=>found==null?"":found.Version==StableRelease.Current?"What changed in this version":
        found.Zip==null?"No Windows ZIP is available yet. See the release notes.":
        DirectUpdate.Supports(found)?"Your coat and settings carry over. Cat Cursor will restart.":"This ZIP opens in your browser. Keep your old folder.";
    int boxBottom;
    const TextFormatFlags Wrap=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.TextBoxControl;
    int Details(Graphics? g,int top){
        int x=U(50),w=Math.Max(U(160),ClientSize.Width-2*x),y=top+U(14);
        using var bold=Desk.Typeface(this,18,true);using var f=Desk.Typeface(this,15);
        void Line(string line,Font font,Color color,bool bullet=false){
            int inset=bullet?U(18):0;
            var size=TextRenderer.MeasureText(line,font,new Size(w-inset,int.MaxValue),Wrap);
            if(g!=null){
                if(bullet){using var brush=new SolidBrush(T.Accent);g.FillEllipse(brush,x+U(2),y+U(8),U(5),U(5));}
                TextRenderer.DrawText(g,line,font,new Rectangle(x+inset,y,w-inset,size.Height+U(2)),color,Wrap);
            }
            y+=size.Height+U(7);
        }
        Line(status,found==null?f:bold,found==null?T.Ink:T.Accent);
        if(found!=null){
            if(found.Version!=StableRelease.Current||found.Changes is {Length:>0})Line(Hint,f,T.Muted);
            foreach(var line in found.Changes??[])Line(line,f,T.Ink,true);
        }
        return y+U(7);
    }
    void Arrange(){
        if(arranging||ClientSize.Width<=0)return;
        arranging=true;
        try{
            int x=U(31);
            boxBottom=Details(null,U(111))+U(12);
            AutoScrollMinSize=new(0,boxBottom+U(395));
            int y=AutoScrollPosition.Y,w=ClientSize.Width;
            check.SetBounds(w-x-U(151),y+U(34),U(151),U(47));
            int row=y+boxBottom;
            download.SetBounds(x,row,U(174),U(45));
            bool hasUpdate=found?.Zip!=null&&found.Version>StableRelease.Current;
            notes.SetBounds(x+(hasUpdate?U(184):0),row,U(178),U(45));
            automatic.SetBounds(x,row+U(62),w-2*x,U(60));
            important.SetBounds(x,row+U(122),w-2*x,U(60));
            row+=U(34);
            repo.SetBounds(x+U(12),row+U(210),w-2*x-U(118),U(32));
            clear.SetBounds(w-x-U(86),row+U(198),U(86),U(45));
            bring.SetBounds(w-x-U(171),row+U(275),U(171),U(47));
        }finally{arranging=false;}
    }
    bool arranging;
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);int x=U(31),w=ClientSize.Width-2*x,y=AutoScrollPosition.Y;var g=e.Graphics;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var title=Desk.Typeface(this,30,true);using var f=Desk.Typeface(this,15);using var b=Desk.Typeface(this,16,true);
        Desk.Text(g,"Updates",title,new(x,y+U(20),w-U(161),U(45)),T.Ink);
        Desk.Text(g,"Installed   ·   "+BuildInfo.Edition,f,new(x,y+U(67),w-U(161),U(25)),T.Muted);
        Desk.Box(g,new(x,y+U(111),w,boxBottom-U(123)),T.Panel,U(12),T.Line);
        Details(g,y+U(111));
        int row=y+boxBottom+U(34);
        Desk.Text(g,"GitHub repository for manual checks",b,new(x,row+U(168),w,U(25)),T.Ink);
        Desk.Box(g,new(x,row+U(199),w-U(96),U(42)),T.Panel,U(7),T.Line);
        using var pen=new Pen(T.Line);g.DrawLine(pen,x,row+U(261),x+w,row+U(261));
        Desk.Text(g,"Moving from an older copy?",b,new(x,row+U(273),w-U(182),U(28)),T.Ink);
        Desk.Text(g,"Choose My cat.json in its App folder.",f,new(x,row+U(304),w-U(182),U(26)),T.Muted);
    }
    internal void PreviewResult(bool patch){
        var v=StableRelease.Current;
        if(patch)v=new(v.Major,v.Minor,v.Build+1);
        found=new(v,"v"+v,StableRelease.Official,StableRelease.Package(v),[
            "Find Cat Cursor in Start and Windows Search after setup.",
            "Repair missing or outdated shortcuts when the app opens.",
            "Turn the Start menu shortcut off in Windows settings to keep it off."]);
        Message(Describe(found));ShowLinks();
        if(notes.Top<Details(null,U(111))+U(8)||download.Visible!=patch||patch&&download.Text!="Install fix")throw new Exception("Unexpected release action.");
    }
    protected override void Dispose(bool disposing){
        if(disposing&&!closing.IsCancellationRequested){closing.Cancel();closing.Dispose();}base.Dispose(disposing);
    }
}
