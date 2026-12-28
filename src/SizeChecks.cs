using System.Net;
using System.Net.Http;
using System.Text.Json;

internal static class SizeChecks{
    sealed class Layer:NativeWindow,IDisposable{
        internal Layer()=>CreateHandle(new CreateParams{Style=unchecked((int)0x80000000),ExStyle=0x080800A0,Width=1,Height=1});
        public void Dispose()=>DestroyHandle();
    }
    internal static int Run(){
        var legacy=JsonSerializer.Deserialize<Preferences>("""{"Hz":144,"Surprises":true}""")!;
        if(legacy.NormalSize!=100||legacy.MenuSize!=58)throw new Exception("Legacy preference defaults");
        var p=JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(legacy with{NormalSize=15,MenuSize=115}))!;
        if(p.NormalSize!=15||p.MenuSize!=115)throw new Exception("Saved settings");
        int frames=0;
        using var h=new Layer();
        foreach(double dpi in new[]{1d,1.25,1.5,2,3,4}){
            using var r=new Renderer();
            using var s=new Surface(dpi,true);
            r.SetCoat(Coat.Calico);
            void Tick(bool menu,int i){
                int x=550+i%51,y=550+i%25;
                r.Render(s.Pixels,1d/144,x,y,s.Scale,false,false,menu,0);
                s.Present(h.Handle,new Point(x,y),r);
                if(!s.LayerPixels.ContainsAnyExcept(0u))throw new Exception("Blank cat");
                frames++;
            }
            foreach(int pc in Enumerable.Range(15,101)){
                r.Sizes=new(pc,58);Tick(false,pc);
                if(Math.Abs(r.Zoom-pc*.01)>1e-8)throw new Exception("Scale");
            }
            foreach(var pair in new[]{new CursorSizes(115,15),new CursorSizes(15,115),new CursorSizes(35,35),CursorSizes.Default}){
                r.Sizes=pair;
                foreach(bool menu in new[]{true,false}){
                    double before=Math.Abs(pair.Normal-pair.Menu)*.01;
                    double expected=(menu?pair.Menu:pair.Normal)*.01;
                    for(int i=0;i<56;i++){
                        Tick(menu,i);
                        double delta=Math.Abs(r.Zoom-expected);
                        if(delta>before+.00001)throw new Exception("Overshoot");
                        before=delta;
                    }
                    if(before>1e-6)throw new Exception("Failed to reach target");
                }
            }
            Console.WriteLine($"DPI {dpi*100}% OK");
        }
        Console.WriteLine($"{frames} hidden presentations, all percentages, reversed, equal and default sizes passed.");
        return 0;
    }
}

internal static class ReleaseChecks{
    static void VerifyAlert(StableRelease candidate){
        string dir=Directory.CreateTempSubdirectory("CatUpdateFixture-").FullName;
        try{
            using var tray=new NotifyIcon();
            using var item=new ToolStripMenuItem();
            int notices=0,opened=0;
            Uri? target=null;
            var store=new ReleaseState(dir);
            ReleaseWatch Make()=>new(tray,item,()=>true,message=>throw new Exception(message),store,
                uri=>{target=uri;opened++;},tag=>notices++);
            var release=ReleaseProbe.Decode(ReleaseProbe.Encode(candidate))!;
            const string expected="https://github.com/Jonarella09/cat-cursor-compact/releases/download/v7.0.0/Cat.Cursor.Compact.Offline.Setup.x64.zip";
            if(ReleaseProbe.Decode("none")!=null)throw new Exception("Expected empty channel");
            foreach(var bad in new[]{"v2.0.0|Cat.zip","v3.0.0|Cat.zip","v4.0.0|Cat.zip","v5.0.0|Cat.zip","v5.4.0|Cat.zip","v6.0.1|Cat.zip","v7.4|Cat.zip","v7.0.0|../../Cat.zip","v7.0.0|Cat.exe","v7.0.0|https://invalid.test/a.zip","v7.0.0|Cat.zip?x=1"}){
                try{ReleaseProbe.Decode(bad);throw new Exception("Unsafe result accepted");}catch(InvalidDataException){}
            }
            using(var watch=Make()){
                watch.Start();watch.Accept(null);watch.Accept(candidate);
                if(notices!=0)throw new Exception("Alternate repository unexpectedly announced");
                watch.Accept(release);watch.Accept(release);
                if(notices!=1||opened!=0||!item.Available)throw new Exception("Unexpected automatic action");
                watch.Clicked(null,EventArgs.Empty);
                if(opened!=1||target?.AbsoluteUri!=expected)throw new Exception("Notification click failed");
                item.PerformClick();
                if(opened!=2||target?.AbsoluteUri!=expected)throw new Exception("Tray click failed");
            }
            store=new ReleaseState(dir);
            using(var restarted=Make()){
                restarted.Start();restarted.Accept(release);
                if(notices!=1||!item.Available)throw new Exception("Duplicate after restart");
                store.Enable(false);restarted.ReloadPreference();
                var later=release with{Version=new Version(8,0,0),Tag="v8.0.0"};
                restarted.Accept(later);
                if(notices!=1||item.Available)throw new Exception("Disabled alert");
                store.Enable(true);restarted.ReloadPreference();restarted.Accept(later);
                restarted.ClearClick();restarted.Clicked(null,EventArgs.Empty);
                if(notices!=2||opened!=2)throw new Exception("Warning click routed to download");
                restarted.Accept(null);
                if(item.Available)throw new Exception("Withdrawn release");
            }
            Console.WriteLine("Simulated two majors. Passed opt-out, restart deduplication, non-update warnings, withdrawal and both explicit download actions.");
            Console.WriteLine("Verified target "+expected);
        }finally{
            File.Delete(Path.Combine(dir,"Automatic updates.off"));
            File.Delete(Path.Combine(dir,"Last major alert.txt"));Directory.Delete(dir);
        }
    }
    sealed class Fixture:HttpMessageHandler{
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token){
            if(message.RequestUri!.AbsoluteUri!="https://api.github.com/repos/owner/cat/releases?per_page=100&page=1")throw new Exception("Invalid endpoint");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""
            [
             {"tag_name":"v5.0.0","prerelease":false,"draft":false,"assets":[{"name":"CatCursorCompact-Offline-Setup-x64.zip","size":95576178,"state":"uploaded"}]},
             {"tag_name":"v7.0.0","prerelease":false,"draft":false,"assets":[
                {"name":"CatCursorCompact-win-x64.zip","size":32,"state":"uploaded"},
                {"name":"Cat.Cursor.Compact.Offline.Setup.x64.zip","size":23,"state":"uploaded","browser_download_url":"https://invalid.test/no"},
                {"name":"../invalid.zip","state":"uploaded","size":2}]},
             {"tag_name":"v9.0.0-rc.1","prerelease":false,"draft":false,"assets":[]},
             {"tag_name":"v7.0.0","prerelease":true,"draft":false,"assets":[]},
             {"tag_name":"v8.0.0","prerelease":false,"draft":true,"assets":[]},
             {"tag_name":"v5.1.0","prerelease":false,"draft":false,"assets":[]},
             {"tag_name":"v7.0.1","prerelease":false,"draft":false,"assets":[]}
            ]
            """)});
        }
    }
    internal static int Run(){
        if(StableRelease.Repository("https://github.com/owner/cat/")!="owner/cat")throw new Exception("URL");
        foreach(string s in new[]{"owner/..","repo","/user/name","https://github.com.evil.test/u/n","u/r?x=7","u/%2F","http://github.com/u/n","u/repo/path"})
            if(StableRelease.Repository(s)!=null)throw new Exception(s);
        var next=StableRelease.Check("owner/cat",default,new Fixture(),majorOnly:true).GetAwaiter().GetResult();
        if(next?.Download?.AbsoluteUri!="https://github.com/owner/cat/releases/download/v7.0.0/Cat.Cursor.Compact.Offline.Setup.x64.zip")throw new Exception("Unexpected candidate");
        using var json=JsonDocument.Parse("""[{"tag_name":"3.0.0","draft":false,"prerelease":false,"assets":[]}]""");
        if(StableRelease.Find(json.RootElement,"owner/cat",new Version(3,0,1))!=null||StableRelease.Find(json.RootElement,"owner/cat",new Version(2,0,0)) is not {Download:null,Version.Major:3})throw new Exception("Already up to date / missing assets");
        if(StableRelease.Find(json.RootElement,"owner/cat",new Version(2,0,0),majorOnly:true)!=null)throw new Exception("Unready major alert");
        var manual=StableRelease.Check("owner/cat",default,new Fixture()).GetAwaiter().GetResult();
        if(manual?.Tag!="v7.0.1"||manual.Zip!=null)throw new Exception("Missing notes for a stable release");
        using var fixes=JsonDocument.Parse("""
        [{"tag_name":"v5.0.10","draft":false,"prerelease":false,"body":"## What changed\n- **Better** focus\n- [Link](https://invalid.test)\n- Smooth motion\n## Setup\n- Run setup","assets":[
          {"name":"CatCursor-5.0.10-Setup-x64.zip","state":"uploaded","size":90696000},
          {"name":"CatCursorCompact-5.0.10-source.zip","state":"uploaded","size":15}]},
         {"tag_name":"v5.0.9","draft":false,"prerelease":false,"assets":[]},
         {"tag_name":"v5.1.0-beta","draft":false,"prerelease":false,"assets":[]}]
        """);
        var version=new Version(5,0,1);
        var patch=StableRelease.Find(fixes.RootElement,StableRelease.Official,version)!;
        if(!DirectUpdate.Supports(patch)||patch.Changes is not ["Better focus","Smooth motion"]||patch.Kind(version)!="Bug fix"||
            patch.Version!=new Version(5,0,10)||StableRelease.Find(fixes.RootElement,StableRelease.Official,version,majorOnly:true)!=null||
            StableRelease.Find(fixes.RootElement,StableRelease.Official,patch.Version)?.Version!=patch.Version)throw new Exception("Patch selection");
        if((patch with{Version=new(5,1,0)}).Kind(version)!="Feature update"||next.Kind(version)!="Major upgrade")throw new Exception("Classification");
        foreach(var invalid in new[]{"5.01.1","0.1.1","6.0","6.0.0.1","6.1.1-preview","6.0.0 ","6.99999.0"})
            if(StableRelease.ParseVersion(invalid,out _))throw new Exception("Invalid version accepted");
        using var important=JsonDocument.Parse("""[{"tag_name":"v6.0.2","draft":false,"prerelease":false,"body":"<!-- cat-cursor:important -->","assets":[{"name":"CatCursor-6.0.2-Setup-x64.zip","size":250,"state":"uploaded"}]}]""");
        if(StableRelease.Find(important.RootElement,StableRelease.Official,StableRelease.Current,majorOnly:true)!=null)throw new Exception("Unexpected alert");
        var fix=StableRelease.Find(important.RootElement,StableRelease.Official,StableRelease.Current,majorOnly:true,important:true);
        if(ReleaseProbe.Decode(ReleaseProbe.Encode(fix)) is not {Important:true}||StableRelease.Find(important.RootElement,"elsewhere/repo",StableRelease.Current,majorOnly:true,important:true)!=null)throw new Exception("Publisher markers");
        VerifyAlert(next);
        Console.WriteLine("Mock GitHub check passed, including major, minor, patch, draft, preview, source validation, ZIP selection and release notes fallback.");
        return 0;
    }
}
