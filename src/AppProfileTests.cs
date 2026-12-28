using System.Text.Json;

internal static class AppProfileTests
{
    static void Check(bool pass,string step)
    {
        if(!pass)throw new InvalidOperationException("App profile check failed at "+step);
    }
    static void CheckFullscreen(AppEntry desktop,AppEntry packaged)
    {
        var local=new Rules();
        var only=new AppProfile(HideFullscreen:true);
        local.SetProfile(desktop,only);
        local=Rules.Validate(JsonSerializer.Deserialize<Rules>(JsonSerializer.Serialize(local)));
        var index=new AppProfileIndex(local);
        Check(local.Any&&index.Any&&!local.HideFullscreen&&local.ProfileFor(desktop.Id)==only,
            "retain a profile with only full-screen hiding enabled");
        // Reuse one foreground match through F11 and back, without refetching the app identity.
        var match=index.Match(packaged.Id,"EXE:PAINT.EXE","");
        Check(match.WatchFullscreen&&match.Resolve(false)==(false,only)&&match.Resolve(true)==(true,only)
            &&match.Resolve(false)==(false,only),"enter and leave full screen in the same window");
        Check(index.Resolve("app:other","exe:other",desktop.Id,true).Hidden,"match a full-screen host");
        var other=index.Match("exe:other.exe","","");
        Check(!other.WatchFullscreen&&!other.Resolve(true).Hidden,"skip full-screen checks for other apps");
        var legacy=JsonSerializer.Deserialize<AppProfile>("""{"NormalSize":40}""");
        local.SetProfile(packaged,legacy);
        var exact=new AppProfileIndex(local).Match(packaged.Id,desktop.Id,"");
        Check(exact.Profile==new AppProfile(NormalSize:40)&&!exact.WatchFullscreen&&!exact.Resolve(true).Hidden,
            "prefer a legacy package profile to its executable profile");
        local.HideFullscreen=true;
        Check(local.Blocks(packaged.Id,desktop.Id,true)&&!local.Blocks(packaged.Id,desktop.Id,false),
            "honor the global full-screen rule for every profile");
        local.HideFullscreen=false;
        local.SetProfile(packaged,default);
        local.Set(desktop,true);
        var hidden=new AppProfileIndex(local).Match(packaged.Id,desktop.Id,"");
        Check(!hidden.WatchFullscreen&&hidden.Resolve(false).Hidden&&hidden.Resolve(true).Hidden,
            "keep excluded apps hidden in both modes");
        local.Set(desktop,false);
        local.SetProfile(desktop,default);
        Check(!local.Any&&!new AppProfileIndex(local).Any,"stop watching after resetting the last profile");
        using var editor=new AppProfileEditor(desktop,only,false,false);
        var toggle=editor.Controls.OfType<OptionRow>().Single(c=>c.AccessibleName=="Hide in full screen");
        Check(toggle.Checked&&editor.Values==only&&!editor.HideApp,"load full-screen hiding independently");
        toggle.Checked=false;
        Check(editor.Values==default,"clear the last profile option");
        editor.LoadValues(only);
        editor.LoadValues(default);
        Check(!toggle.Checked&&editor.Values==default,"reset full-screen hiding");
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int CountMatches(AppProfileIndex index,string app,string exe,AppProfile expected,int count)
    {
        int matches=0;
        for(int i=0;i<count;i++)
            if(index.Resolve(app,exe,"",false).Profile==expected)matches++;
        return matches;
    }
    internal static int Run(string? snapshots=null)
    {
        // Synthetic identities only. No foreground hooks, scan, real rule file or cursor changes.
        var desktop=new AppEntry("exe:paint.exe","Canvas","paint.exe",@"C:\Private\paint.exe","Publisher","alias",true,true,true);
        var packaged=desktop with{Id="app:example_1234567890123!draw"};
        CheckFullscreen(desktop,packaged);
        using(var testWindow=new Form()){
            var handle=testWindow.Handle;
            var owner=(uint)Environment.ProcessId;
            Check(!ForegroundWatch.LostOwner(handle,owner,0),"background profile still alive");
            Check(ForegroundWatch.LostOwner(handle,owner+1,0),"reused window handle");
            testWindow.Dispose();
            Check(ForegroundWatch.LostOwner(handle,owner,0),"closed application while editing");
        }
        var common=new AppProfile(15,115,60,true,false,true,HideFullscreen:true);
        var exact=new AppProfile(115,15,144,false,true,false);
        var saved=Rules.Validate(JsonSerializer.Deserialize<Rules>(
            """{"HideFullscreen":true,"Hidden":[{"Id":"exe:game.exe","Name":"Play","Exe":"game.exe"}]}"""));
        Check(saved.Profiles.Count==0&&saved.Has("EXE:GAME.EXE"),"legacy exclusion");
        saved.SetProfile(desktop,common);saved.SetProfile(packaged,exact);
        string path=Path.Combine(Path.GetTempPath(),"CatCursor-"+Guid.NewGuid().ToString("N")+".json");
        try{
            saved.Save(path);
            string json=File.ReadAllText(path);
            Check(!json.Contains("Private")&&!json.Contains("Publisher")&&!json.Contains("alias"),"private fields");
            saved=Rules.Load(path);
        }finally{if(File.Exists(path))File.Delete(path);}
        var index=new AppProfileIndex(saved);
        Check(index.Resolve(packaged.Id,desktop.Id,"",false)==(false,exact),"package priority");
        Check(index.Resolve("app:other","EXE:PAINT.EXE","",false)==(false,common),"executable fallback");
        Check(index.Resolve("app:other","exe:other",desktop.Id,false)==(false,common),"host fallback");
        Check(index.Resolve("exe:game.exe","","",false).Hidden,"legacy exclusion after round trip");
        Check(index.Resolve(packaged.Id,desktop.Id,"",true).Hidden,"fullscreen priority");
        Check(index.Resolve("exe:other.exe","","",false)==(false,default(AppProfile)),"global fallback");
        saved.Set(desktop,true);
        Check(new AppProfileIndex(saved).Resolve(packaged.Id,desktop.Id,"",false).Hidden,"shared exclusion");
        Check(!index.Resolve(packaged.Id,desktop.Id,"",false).Hidden,"snapshot isolation");
        saved.SetProfile(desktop,default);
        Check(saved.Profiles.Count==1&&saved.Has(desktop.Id),"reset keeps hidden rule");
        Check(!new AppProfile(NormalSize:14).Valid&&!new AppProfile(MenuSize:116).Valid&&
            !new AppProfile(FrameCap:0).Valid,"invalid overrides");
        Check(ForegroundWatch.MenuClass("#32768")&&ForegroundWatch.MenuClass("Shell_TrayWnd")&&
            !ForegroundWatch.MenuClass("Notepad"),"menu handling");
        using(var editor=new AppProfileEditor(desktop,common,false,false)){
            Check(editor.Values==common&&!editor.HideApp,"editor initialization");
            editor.LoadValues(exact);Check(editor.Values==exact,"editor opposite choices");
            editor.LoadValues(default);Check(editor.Values==default,"editor reset");
        }
        // Warm the entire loop to finish the runtime's first on-stack code replacement.
        // Measure the same compiled helper with normal tiering and the real app comparer.
        Check(CountMatches(index,packaged.Id,desktop.Id,exact,30000)==30000,"profile warmup");
        long before=GC.GetAllocatedBytesForCurrentThread();
        int matches=CountMatches(index,packaged.Id,desktop.Id,exact,10000);
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Check(matches==10000&&allocated==0,$"allocation-free matching ({matches} matches, {allocated} bytes)");
        if(snapshots!=null){
            var movie=new AppEntry("exe:movie.exe","Movie player","movie.exe","","","",true,true,true);
            using var sample=new AppProfileEditor(movie,new AppProfile(HideFullscreen:true),false,false);
            sample.StartPosition=FormStartPosition.Manual;
            sample.Location=new Point(SystemInformation.VirtualScreen.Left-2400,SystemInformation.VirtualScreen.Top);
            sample.Opacity=0;
            sample.Show();
            using var bitmap=new Bitmap(sample.Width,sample.Height);
            sample.DrawToBitmap(bitmap,new(Point.Empty,sample.Size));
            bitmap.Save(Path.Combine(snapshots,"Movie-profile.png"),System.Drawing.Imaging.ImageFormat.Png);
            var switches=sample.Controls.OfType<OptionRow>().ToArray();
            Check(switches.Length==2&&!switches[0].Bounds.IntersectsWith(switches[1].Bounds)&&
                switches.All(row=>sample.ClientRectangle.Contains(row.Bounds)),"full-screen control layout");
        }
        Console.WriteLine("Passed app profile editing, persistence, migration, full-screen transitions, exclusions, menu handling and 10,000 allocation-free matches.");
        return 0;
    }
}
