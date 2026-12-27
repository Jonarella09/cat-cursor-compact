using System.Diagnostics;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        bool smoke=args is ["--smoke"];
        bool probe=args is ["--probe"];
        bool trial=args is ["--trial"];
        try {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            if(args is ["--retire-updater",var worker]&&int.TryParse(worker,out int retireId))return DirectUpdate.Retire(retireId);
            if(args is ["--install-release",var ownerProcess,var version,var package,var workspace]){
                if(!int.TryParse(ownerProcess,out int processId)||!StableRelease.ParseVersion(version,out var to)||
                   to<=StableRelease.Current||!DirectUpdate.Allowed(to,package))return 2;
                return DirectUpdate.Run(processId,to,package,workspace);
            }
            if(args is ["--finish-update",var cleanerId,var nonce]&&int.TryParse(cleanerId,out int updaterId))return DirectUpdate.Finish(updaterId,nonce);
            if(args is ["--inventory-test"])return DirectUpdate.InventoryTest();
            if(args is ["--installer-test"])return DirectUpdate.Test();
            if(args is ["--migration-test",var upgradeFolder])return CoatTransfer.Check(upgradeFolder);
            if(args is ["--tora-test",var toraFolder])return ToraCheck.Run(toraFolder);
            if(args is ["--seated-test",var seats])return SeatCheck.Run(seats);
            if(args is ["--coverage-test",var coverageFolder])return CoverageTest.Run(coverageFolder);
            if(args is ["--templates-test",var testFolder])return TemplateTest.Run(testFolder);
            if(args is ["--identity-test",var referenceFolder])return IdentityTest.Run(referenceFolder);
            if(args is ["--surprise-test",var sDir])return SurpriseTest.Run(sDir);
            if(args is ["--colors-test",var cols]){Application.EnableVisualStyles();CatColors.Check(cols);return 0;}
            if(args is ["--play-test"])return StudioPlayground.Check();
            if(args is ["--center-test",var folderName]){Application.EnableVisualStyles();return CatCenter.Check(folderName);}
            if(args is ["--tray-test",var trayFolder])return Run(true,false,false,trayFolder);
            if(args is ["--settings",var address,var page]&&nint.TryParse(address,out var win)&&int.TryParse(page,out int nav))return OpenPicker(win,nav);
            if(args is ["--demo-studio",var ownerText]&&nint.TryParse(ownerText,out var demoParent)){
                Application.EnableVisualStyles();
                using var single=new Mutex(true,@"Local\CatCursorStudio_68F90817",out var first);
                if(!first)return 5;
                using var demo=new CoatStudio(demoParent);
                demo.Shown+=(_,_)=>demo.BeginInvoke(demo.PreviewOn);
                Application.Run(demo);return 0;
            }
            if(args is ["--finish-coat",var planTarget,var process]&&nint.TryParse(planTarget,out var parent)&&uint.TryParse(process,out var id))return PaintPlan.Finish(parent,id);
            if(args is ["--studio",var hwnd]&&nint.TryParse(hwnd,out var owner))return CoatStudio.Open(owner);
            if(args is ["--rig-test"])return RigTest.Run();
            if(args is ["--studio-test",var output])return StudioTest.Run(output);
            if(args is ["--coat-test",var folder])return CoatTests.Run(folder);
            if(args is ["--composition-test"])return CompositionTest.Run();
            if(args is ["--warp-test"])return CompositionTest.Run(true);
            if(args is ["--direct-test"])return CompositionTest.Run(true,true);
            if(args is ["--dot-test"])return OptionalDot.Check();
            if(args is ["--sizes-test"])return SizeChecks.Run();
            if(args is ["--release-probe"])return ReleaseProbe.Run();
            if(args is ["--release-live-test"]){
                var manual=StableRelease.Check(StableRelease.Official,default).GetAwaiter().GetResult();
                Console.WriteLine($"Manual stable release {manual?.Tag??"none"}, changelog lines {manual?.Changes?.Length??0}, ZIP {manual?.Zip??"none"}");
                var available=ReleaseProbe.Fetch(default).GetAwaiter().GetResult();
                Console.WriteLine($"Public check completed for {StableRelease.Official}. Result {ReleaseProbe.Encode(available)}");return 0;
            }
            if(args is ["--release-test"])return ReleaseChecks.Run();
            if(args is ["--motion-test"])return MotionCheck.Run();
            if(args is ["--bench-test",var renderer,var outfile,var frequency])return RateLab.Run(renderer,outfile,int.Parse(frequency));
            if(args is ["--bench-test",var mode,var path])return RateLab.Run(mode,path);
            if(args is ["--pacing-test"])return TimingTest.Run();
            if(args is ["--idle-test"])return IdleTest.Run();
            if(args is ["--dirty-test"])return DirtyTest.Run();
            if(args is ["--reading-test"])return ReadingTest.Run();
            if(args is ["--turn-test"])return TurnTest.Run();
            if(args is ["--gesture-test"])return GestureTests.Run();
            if(args is ["--popup-test"])return PopupTest.Run();
            if(probe)return Diagnostics.Probe();
            if(smoke){
                using var hidden=new Overlay();
                Diagnostics.Check(hidden.Cat);
                Smoke(hidden);
                Diagnostics.Compare(hidden);
                return 0;
            }
            if(args is ["--ui-test"] or ["--ui-test",_]){
                Application.EnableVisualStyles();
                BuildInfo.Verify();
                AppPicker.SelfTest(args.Length==2?args[1]:null);
                return 0;
            }
            if(args is ["--apps",var value]&&nint.TryParse(value,out var target))return OpenPicker(target);
            if(args is ["--dot","--verify-start"])return Run(false,true,true);
            if(args is ["--dot"])return Run(false,true);
            if(args.Length>0&&!trial)return 2;
            return Run(trial);
        } catch(Exception ex){
            if(smoke||probe||trial||args.Any(a=>a.EndsWith("-test")||a=="--verify-start")) Console.Error.WriteLine(ex);
            else MessageBox.Show(ex.Message,"Cat Cursor could not continue",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }finally{CompositionHost.Shutdown();}
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll",ExactSpelling=true,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern nint FindWindowW(string? cls,string title);

    static int OpenPicker(nint parent,int page=2)
    {
        using var instance=new Mutex(true,@"Local\CatCursorAppRules_68F90817",out bool first);
        if(!first)return 0;
        Application.EnableVisualStyles();
        using var dialog=new CatCenter(parent,page);
        using var parentCheck=new System.Windows.Forms.Timer{Interval=1500};
        if(parent!=0){
            ForegroundWatch.GetWindowThreadProcessId(parent,out var pid);
            parentCheck.Tick+=(_,_)=>{
                if(ForegroundWatch.GetWindowThreadProcessId(parent,out var current)==0||current!=pid)dialog.Close();
            };
            parentCheck.Start();
        }
        Application.Run(dialog);
        return 0;
    }
    static int Run(bool trial,bool startDot=false,bool verify=false,string? testFolder=null)
    {
        using var instance=new Mutex(true,testFolder==null?@"Local\CatCursorPreview_68F90817":null,out bool first);
        if(!first){
            if(verify)return 3;
            if(!trial)MessageBox.Show("A cat is already running. Check the version in its tray menu. Choose Exit there before opening another copy.",BuildInfo.Product);
            return 0;
        }
        Application.EnableVisualStyles();
        Pattern? imported=!trial&&!verify?CoatTransfer.OnLaunch(ref startDot):null;
        using var window=new Overlay();
        using var menu=new ContextMenuStrip();
        var home=menu.Items.Add("Cat Cursor…");
        home.AccessibleName="Open Cat Cursor settings";
        var apps=menu.Items.Add("App rules…");
        var pause=menu.Items.Add("Pause");
        using var dot=new OptionalDot();
        var dotItem=new ToolStripMenuItem("Show cursor dot") {
            ToolTipText="System-wide while the cat is active. Reloads your saved pointer scheme when hidden."
        };
        menu.Items.Add(dotItem);
        using var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        using var tray=new NotifyIcon { Icon=icon??SystemIcons.Application,Text=BuildInfo.Product,ContextMenuStrip=menu };
        bool paused=false,blocked=false,started=false,requested=startDot,invalidRules=false;
        ReleaseWatch? alert=null;
        void Warn(string message){
            alert?.ClearClick();
            if(tray.Visible)tray.ShowBalloonTip(5400,"Cat Cursor",message,ToolTipIcon.Warning);
            else Console.Error.WriteLine(message);
        }
        void UpdateMode(){
            if(!started)return;
            bool asleep=paused||blocked||window.IsLocked;
            window.Pause(paused||blocked);
            if(!dot.TryChange(requested&&!asleep)){
                Warn("Windows could not change Normal Select. Reapply your saved scheme under Mouse Properties → Pointers if needed.");
                requested=dot.Active;
            }
            window.ReloadCursors();
            dotItem.Checked=requested;
            dotItem.Enabled=!paused;
            pause.Text=paused?"Resume":"Pause";
            tray.Text=BuildInfo.Tray(paused,blocked);
        }
        using var watch=new ForegroundWatch(window.Handle,hidden=>{blocked=hidden;UpdateMode();});
        void LoadRules(){
            try{
                var rules=trial?new Rules():Rules.Load();
                watch.SetRules(rules);
                invalidRules=false;
            }
            catch(Exception){
                invalidRules=true;paused=true;watch.Suspend(true);UpdateMode();
                Warn("Paused. Fix or rename App rules.json beside CatCursorCompact.exe and then choose Resume.");
            }
        }
        window.ReloadRules+=LoadRules;
        window.ForegroundChanged+=()=>watch.Check(true);
        window.SessionChanged+=()=>{watch.Suspend(paused||window.IsLocked);UpdateMode();};
        void Toggle(){
            if(invalidRules){LoadRules();if(invalidRules)return;}
            paused=!paused;
            watch.Suspend(paused||window.IsLocked);
            UpdateMode();
        }
        Process? picker=null,studio=null;
        void OpenCenter(int page){
            try{
                if(picker!=null&&!picker.HasExited){
                    picker.Refresh();
                    if(picker.MainWindowHandle!=0){
                        if(IsIconic(picker.MainWindowHandle))Native.ShowWindow(picker.MainWindowHandle,9);
                        Native.PostMessageW(picker.MainWindowHandle,CatCenter.Jump,page,0);
                        SetForegroundWindow(picker.MainWindowHandle);
                    }
                    return;
                }
                picker?.Dispose();
                var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
                if(Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(typeof(Program).Assembly.Location);
                start.ArgumentList.Add("--settings");start.ArgumentList.Add(window.Handle.ToString());
                start.ArgumentList.Add(page.ToString());
                picker=Process.Start(start);
            }catch(Exception ex){Warn("Could not open Cat Cursor. "+ex.Message);}
        }
        home.Click+=(_,_)=>OpenCenter(0);
        apps.Click+=(_,_)=>OpenCenter(2);
        dotItem.Click+=(_,_)=>{
            requested=!requested;UpdateMode();
            if(!trial){
                try{WindowsStartup.User.UpdateDot(WindowsStartup.Executable,requested);}
                catch(Exception e)when(WindowsStartup.Recoverable(e)){Warn("The dot changed, but Windows startup could not be updated.");}
            }
        };
        pause.Click+=(_,_)=>Toggle();
        tray.DoubleClick+=(_,_)=>Toggle();
        var prefs=trial?new Preferences():Preferences.Load();
        dot.Recolor(prefs.DotColor);
        window.Cat.Sizes=new(prefs.NormalSize,prefs.MenuSize);
        using var previewExpiry=new System.Windows.Forms.Timer{Interval=2400};
        previewExpiry.Tick+=(_,_)=>{
            if(Control.MouseButtons.HasFlag(MouseButtons.Left))return;
            previewExpiry.Stop();window.Cat.SampleMenuSize=false;window.RefreshAppearance();
        };
        window.MaxRate=prefs.Hz;
        try{window.Cat.SetCoat(prefs.ActiveCoat);}
        catch(IOException){Warn("Coat assets unavailable. Using Black.");}
        window.Cat.FadeAfterNap=prefs.Fade;
        window.ScrollRoll=prefs.Scroll;
        window.ShakeTricks=prefs.Shake;
        window.Surprises.Enabled=prefs.Surprises;
        window.Cat.AutoRest=prefs.Automatic;
        window.Cat.ReadingMode=prefs.Reading&&!prefs.Automatic;
        window.Sync(prefs.SyncDisplay);window.Sampling=prefs.Sampling;
        window.Cat.UseReach=prefs.ExtendedStride;
        window.BusyAnimation=prefs.Busy;
        window.Cat.Bank.Face.Enabled=prefs.Reactive;
        void SavePreferences(){
            if(trial)return;
            try{new Preferences(window.Cat.Orange,window.ScrollRoll,window.Cat.FadeAfterNap,window.MaxRate,window.ShakeTricks,
                window.Cat.ReadingMode,window.BusyAnimation,window.Cat.Bank.Face.Enabled,window.Composing,window.Cat.AutoRest,window.SyncMonitor,window.Cat.UseReach,window.Sampling,window.Cat.Skin.ToString(),window.Surprises.Enabled,window.Cat.Sizes.Normal,window.Cat.Sizes.Menu,dot.Rgb).Save();}
            catch(Exception){Warn("The change is active for this session. Appearance.json could not be saved.");}
        }
        menu.Items.Add(new ToolStripSeparator());
        bool SelectCoat(Coat coat){
            try{window.Cat.SetCoat(coat);}
            catch(Exception e){Warn("Could not switch coats. "+e.Message);return false;}
            window.RefreshAppearance();SavePreferences();return true;
        }
        var skinMenu=Coats.Menu(window.Cat.Skin,SelectCoat);
        menu.Items.Add(skinMenu);
        window.ReloadCoat+=()=>{
            if(File.Exists(Pattern.Location)&&SelectCoat(Coat.Custom))Coats.Mark(skinMenu,Coat.Custom);
        };
        var edit=menu.Items.Add("Coat Studio…",null,(_,_)=>{
            try{
                if(studio!=null&&!studio.HasExited){
                    studio.Refresh();var h=FindWindowW(null,BuildInfo.StudioTitle);
                    if(h==0)h=FindWindowW(null,"* "+BuildInfo.StudioTitle);
                    if(h==0||ForegroundWatch.GetWindowThreadProcessId(h,out uint id)==0||id!=studio.Id)h=studio.MainWindowHandle;
                    if(h!=0){if(IsIconic(h))Native.ShowWindow(h,9);SetForegroundWindow(h);}return;
                }
                studio?.Dispose();
                var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
                if(Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(typeof(Program).Assembly.Location);
                start.ArgumentList.Add("--studio");start.ArgumentList.Add(window.Handle.ToString());
                studio=Process.Start(start);
            }catch(Exception e){Warn("Could not open Coat Studio. "+e.Message);}
        });
        using var delay=new System.Windows.Forms.Timer{Interval=560};
        int accent=0;
        Trick selected=Trick.None;
        delay.Tick+=(_,_)=>{delay.Stop();if(accent>0)window.PreviewAccent(accent);else if(selected==Trick.None)window.PreviewBusy();else window.Play(selected);};
        var tricks=new ToolStripMenuItem("Tricks");
        foreach(var (title,animation) in new[]{("Purr and turn",Trick.Purr),("Spin and fall",Trick.Spin),("Preview loading",Trick.None)}){
            tricks.DropDownItems.Add(title,null,(_,_)=>{
                accent=0;selected=animation;
                // Let the click animation and Windows' menu close finish first.
                delay.Stop();delay.Start();
            });
        }
        foreach(var (label,id) in new[]{("Floating hearts",1),("Silent mew",2)})
            tricks.DropDownItems.Add(label,null,(_,_)=>{accent=id;delay.Stop();delay.Start();});
        tricks.DropDownItems.Add(new ToolStripSeparator());
        var lucky=new ToolStripMenuItem("Occasional reactions"){CheckOnClick=true,Checked=prefs.Surprises,
            ToolTipText="A few hearts, silent mews and turns throughout the day."};
        lucky.Click+=(_,_)=>{window.Surprises.Enabled=lucky.Checked;SavePreferences();};
        tricks.DropDownItems.Add(lucky);
        var shakes=new ToolStripMenuItem("Trigger with mouse gestures"){
            Checked=prefs.Shake,CheckOnClick=true,
            ToolTipText="Three gentle strokes for hearts. Four quick shakes for a tumble."
        };
        shakes.Click+=(_,_)=>{window.ShakeTricks=shakes.Checked;SavePreferences();};
        tricks.DropDownItems.Add(shakes);
        menu.Items.Add(tricks);
        var reactive=new ToolStripMenuItem("Reactive eyes, ears and tail"){Checked=prefs.Reactive,CheckOnClick=true};
        reactive.Click+=(_,_)=>{window.Cat.Bank.Face.Enabled=reactive.Checked;window.RefreshAppearance();SavePreferences();};
        menu.Items.Add(reactive);
        var reach=new ToolStripMenuItem("Longer running stride"){Checked=prefs.ExtendedStride,CheckOnClick=true};
        reach.Click+=(_,_)=>{window.Cat.UseReach=reach.Checked;window.RefreshAppearance();SavePreferences();};
        menu.Items.Add(reach);
        var busy=new ToolStripMenuItem("Animate Windows busy pointer"){Checked=prefs.Busy,CheckOnClick=true};
        busy.Click+=(_,_)=>{window.BusyAnimation=busy.Checked;window.RefreshAppearance();SavePreferences();};
        menu.Items.Add(busy);
        var roll=new ToolStripMenuItem("Roll while scrolling"){Checked=prefs.Scroll,CheckOnClick=true};
        roll.Click+=(_,_)=>{window.ScrollRoll=roll.Checked;SavePreferences();};
        menu.Items.Add(roll);
        var rest=new ToolStripMenuItem();
        menu.Items.Add(rest);
        var nap=new ToolStripMenuItem("Fade after napping"){Checked=prefs.Fade,CheckOnClick=true};
        string[] rests=["Automatic","Stay seated","Nap sooner"];
        string[] details=["Sit, then nap. Scrolling adds eight seconds of reading time.","Keep reading indefinitely.","Lie down after the tail swish."];
        void ShowRest(){
            int chosen=window.Cat.AutoRest?0:window.Cat.ReadingMode?1:2;
            rest.Text="At rest  ·  "+rests[chosen];
            nap.Enabled=chosen!=1;
            for(int i=0;i<3;i++)((ToolStripMenuItem)rest.DropDownItems[i]).Checked=chosen==i;
        }
        foreach(int index in new[]{0,1,2}){
            var choice=new ToolStripMenuItem(rests[index]){ToolTipText=details[index]};
            choice.Click+=(_,_)=>{
                window.Cat.AutoRest=index==0;window.Cat.ReadingMode=index==1;
                window.Cat.AfterScroll=false;ShowRest();window.RefreshAppearance();SavePreferences();
            };
            rest.DropDownItems.Add(choice);
        }
        ShowRest();
        nap.Click+=(_,_)=>{window.Cat.FadeAfterNap=nap.Checked;window.RefreshAppearance();SavePreferences();};
        menu.Items.Add(nap);
        var rates=new ToolStripMenuItem($"Animation rate  ·  {window.MaxRate} Hz");
        foreach(int hz in new[]{60,72,120,144}){
            var item=new ToolStripMenuItem(hz switch {60=>"60 Hz   ·   Efficient",72=>"72 Hz   ·   Balanced",144=>"144 Hz   ·   High refresh",_=>"120 Hz   ·   Smooth"}){
                Checked=hz==window.MaxRate
            };
            item.Click+=(_,_)=>{
                window.MaxRate=hz;
                rates.Text=$"Animation rate  ·  {hz} Hz";
                  for(int i=0;i<4;i++)((ToolStripMenuItem)rates.DropDownItems[i]).Checked=rates.DropDownItems[i]==item;
                SavePreferences();
            };
            rates.DropDownItems.Add(item);
        }
        rates.DropDownItems.Add(new ToolStripSeparator());
        var sync=new ToolStripMenuItem("Sync to current monitor"){CheckOnClick=true,Checked=prefs.SyncDisplay};
        sync.Click+=(_,_)=>{window.Sync(sync.Checked);SavePreferences();};
        rates.DropDownItems.Add(sync);
        string[] profiles=["Classic  ·  2.6 timing","Midpoint","Late  ·  Experimental"];
        var timing=new ToolStripMenuItem("Input timing  ·  "+profiles[window.Sampling]){Enabled=window.SyncMonitor,ToolTipText="Active on synchronized displays at 120 Hz and above."};
        for(int j=0;j<profiles.Length;j++){
            int index=j;
            var option=new ToolStripMenuItem(profiles[j]){Checked=window.Sampling==j};
            option.Click+=(_,_)=>{
                window.Sampling=index;timing.Text="Input timing  ·  "+profiles[index];
                foreach(ToolStripMenuItem entry in timing.DropDownItems)entry.Checked=entry==option;
                SavePreferences();
            };
            timing.DropDownItems.Add(option);
        }
        sync.CheckedChanged+=(_,_)=>timing.Enabled=sync.Checked;
        rates.DropDownItems.Add(timing);
        var status=new ToolStripMenuItem("Checking display"){Enabled=false};
        rates.DropDownItems.Add(status);
        rates.DropDownOpening+=(_,_)=>status.Text=window.EffectiveRate>0
            ?$"{window.EffectiveRate:F2} Hz  ·  "+(window.PhaseLocked?"Display clock":window.SyncMonitor?"Rate cap":"Fixed rate")
            :"Waiting for movement";
        menu.Items.Add(rates);
        var compose=new ToolStripMenuItem("Windows Composition"){
            ToolTipText="Move a GPU-backed sprite across the desktop. Uncheck for the 2.4 renderer."
        };
        window.Failed+=reason=>{
            compose.Checked=false;
            Warn("Using the layered renderer. "+reason);
            if(started)SavePreferences();
        };
        window.SetComposition(prefs.Composition);
        compose.Checked=window.Composing;
        compose.Click+=(_,_)=>{
            window.SetComposition(!window.Composing);
            compose.Checked=window.Composing;SavePreferences();
        };
        // Use the same handlers from Settings and from the taskbar. No
        // polling or editor resources are needed when the window is closed.
        var motion=new ToolStripMenuItem("Movement");
        var appearance=new ToolStripMenuItem("Theme");
        string[] modes=["System","Light","Dark"];
        foreach(string mode in modes){
            var option=appearance.DropDownItems.Add(mode=="System"?"Use Windows setting":mode);
            option.Click+=(_,_)=>{try{CatTheme.Choose(mode);}catch(Exception e){Warn(e.Message);}};
        }
        var sizing=new ToolStripMenuItem("Cat size…",null,(_,_)=>OpenCenter(3));
        var releaseZip=new ToolStripMenuItem("Download update"){Visible=false};
        var releases=new ToolStripMenuItem("Updates…",null,(_,_)=>OpenCenter(4));
        var motionHome=new ToolStripMenuItem("Movement settings…",null,(_,_)=>OpenCenter(1));
        var about=new ToolStripLabel(BuildInfo.Edition){AccessibleName=BuildInfo.Product,Enabled=false};
        menu.Items.Clear();
        motion.DropDownItems.AddRange(new ToolStripItem[]{motionHome,new ToolStripSeparator(),reactive,reach,busy,roll,rest,nap,compose});
        menu.Items.AddRange(new ToolStripItem[]{home,pause,new ToolStripSeparator(),skinMenu,edit,tricks,
            new ToolStripSeparator(),dotItem,sizing,rates,motion,apps,appearance,new ToolStripSeparator(),releaseZip,releases,about});
        menu.Items.Add("Exit Cat Cursor",null,(_,_)=>Application.ExitThread());
        using var menuFont=new Font("Segoe UI",10);
        using var titleFont=new Font("Segoe UI",11,FontStyle.Bold);
        menu.Font=menuFont;home.Font=titleFont;home.Image=icon?.ToBitmap();
        var glyphs=new List<Image>();
        if(home.Image!=null)glyphs.Add(home.Image);
        void Style(){
            CatTheme.Refresh();
            for(int i=0;i<3;i++)((ToolStripMenuItem)appearance.DropDownItems[i]).Checked=modes[i]==CatTheme.Mode;
            CatTheme.Menu(menu);
            TrayStyle.Apply(menu,home,pause,skinMenu,edit,tricks,rates,motion,apps,appearance,sizing,releases,glyphs);
        }
        menu.Opening+=(_,_)=>Style();
        
        window.SettingsCommand=(op,arg)=>{
            switch(op){
                case 1:Toggle();break;
                case 2:dotItem.PerformClick();break;
                case 3:edit.PerformClick();break;
                case 4:if(Enum.IsDefined((Coat)arg)&&((Coat)arg!=Coat.Custom||File.Exists(Pattern.Location))&&SelectCoat((Coat)arg))Coats.Mark(skinMenu,(Coat)arg);break;
                case 5:if((uint)arg<4)rates.DropDownItems[arg].PerformClick();break;
                case 6:sync.PerformClick();break;
                case 7:if((uint)arg<3)timing.DropDownItems[arg].PerformClick();break;
                case 8:reactive.PerformClick();break;
                case 9:reach.PerformClick();break;
                case 10:busy.PerformClick();break;
                case 11:roll.PerformClick();break;
                case 12:if((uint)arg<3)rest.DropDownItems[arg].PerformClick();break;
                case 13:nap.PerformClick();break;
                case 14:compose.PerformClick();break;
                case 15:shakes.PerformClick();break;
                case 21:lucky.PerformClick();break;
                case ReleaseWatch.Reload:alert?.ReloadPreference();break;
                case OptionalDot.Read:return dot.Rgb+1;
                case OptionalDot.Set:
                    if(!dot.Recolor(arg))return 0;
                    window.ReloadCursors();SavePreferences();return dot.Rgb+1;
                case CursorSizes.Read:return window.Cat.Sizes.Packed;
                case CursorSizes.Preview:
                case CursorSizes.MenuPreview:
                case CursorSizes.Set:
                    if(CursorSizes.TryDecode(arg,out var sz)){
                        previewExpiry.Stop();
                        window.Cat.SampleMenuSize=op==CursorSizes.MenuPreview;
                        if(window.Cat.SampleMenuSize)previewExpiry.Start();
                        window.ResizeCat(sz);
                        if(op==CursorSizes.Set)SavePreferences();
                    }
                    return window.Cat.Sizes.Packed;
                case 16:if((uint)arg<5)tricks.DropDownItems[arg].PerformClick();break;
                case 17:CatTheme.Refresh();break;
                case 18:return (int)Math.Round(window.EffectiveRate*100);
                case 20:if(arg is >=0 and <=4)OpenCenter(arg);break;
                case 19:if(studio is {HasExited:false}){edit.PerformClick();break;}OpenDemo();break;
            }
            int flags=1<<29|((int)window.Cat.Skin<<16)|(window.MaxRate<<21);
            void Flag(int bit,bool value){if(value)flags|=1<<bit;}
            Flag(0,paused);Flag(1,requested);Flag(2,blocked);Flag(3,window.SyncMonitor);
            Flag(4,reactive.Checked);Flag(5,reach.Checked);Flag(6,busy.Checked);Flag(7,roll.Checked);
            Flag(8,nap.Checked);Flag(9,window.Composing);Flag(10,shakes.Checked);Flag(11,window.PhaseLocked);Flag(30,lucky.Checked);
            return flags|(window.Sampling<<12)|((window.Cat.AutoRest?0:window.Cat.ReadingMode?1:2)<<14);
        };
        void OpenDemo(){
            try{
                studio?.Dispose();
                var si=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
                si.ArgumentList.Add("--demo-studio");si.ArgumentList.Add(window.Handle.ToString());
                studio=Process.Start(si);
            }catch(Exception ex){Warn(ex.Message);}
        }
        if(testFolder!=null){
            Style();TrayStyle.Check(menu,testFolder);
            int Q(int op=0,int arg=0)=>window.SettingsCommand(op,arg);
            foreach(var (action,bit) in new[]{(1,0),(2,1),(6,3),(8,4),(9,5),(10,6),(11,7),(13,8),(15,10),(21,30)}){
                int before=Q(),after=Q(action),reset=Q(action);
                if(((before^after)&1<<bit)==0||((before^reset)&1<<bit)!=0)throw new Exception("Toggle failed "+action);
            }
            if(Q(OptionalDot.Read)!=OptionalDot.Default+1||Q(OptionalDot.Set,0)!=1||Q(OptionalDot.Set,0xffffff)!=0x1000000||Q(OptionalDot.Set,-1)!=0||Q(OptionalDot.Set,OptionalDot.Default)!=OptionalDot.Default+1)throw new Exception("Dot colors");
            if(Q(CursorSizes.Read)!=CursorSizes.Default.Packed || Q(CursorSizes.Set,0)!=CursorSizes.Default.Packed||
                Q(CursorSizes.MenuPreview,new CursorSizes(90,25).Packed)!=new CursorSizes(90,25).Packed||!window.Cat.SampleMenuSize||
                Q(CursorSizes.Preview,new CursorSizes(77,40).Packed)!=new CursorSizes(77,40).Packed||window.Cat.SampleMenuSize||
                Q(CursorSizes.Set,new CursorSizes(15,115).Packed)!=new CursorSizes(15,115).Packed ||
                Q(CursorSizes.Set,CursorSizes.Default.Packed)!=CursorSizes.Default.Packed)throw new Exception("Scale settings failed");
            if(((Q(5,0)>>21)&255)!=60||((Q(5,3)>>21)&255)!=144)throw new Exception("Rates failed");
            if(((Q(12,1)>>14)&3)!=1||((Q(12,0)>>14)&3)!=0)throw new Exception("Rest settings failed");
            if(((Q(4,(int)Coat.Tora)>>16)&31)!=(int)Coat.Tora||((Q(4,16)>>16)&31)!=16||((Q(4,3)>>16)&31)!=3)throw new Exception("Coats failed");
            Console.WriteLine("Passed toggles, rates, rest and coat selection using the settings commands.");
            foreach(var g in glyphs)g.Dispose();return 0;
        }
        tray.Visible=true;
        LoadRules();
        started=true;
        window.Start(!(blocked||paused));
        UpdateMode();
        using var watcher=trial?null:new ReleaseWatch(tray,releaseZip,()=>!window.IsLocked&&!paused&&!blocked,Warn);
        if(imported is {Marks.Length:>0,MapOnly:false})PaintPlan.Start(window.Handle,(uint)Environment.ProcessId);
        alert=watcher;
        watcher?.Start();
        using var startup=verify?StartupCheck.Begin(window,dot):null;
        using var check=trial?new System.Windows.Forms.Timer{Interval=2450}:null;
        if(check!=null){
            int stage=0;
            check.Tick+=(_,_)=>{
                Console.WriteLine($"Stage {stage} | mouse registered {window.Registered}, visible {window.Shown}, animation clock {window.Drawing}, draws {window.Draws}, movement updates {window.PositionChanges}, process private {Process.GetCurrentProcess().PrivateMemorySize64/1048576.0:F1} MiB");
                if(stage==2)Application.ExitThread();else Toggle();
                stage++;
            };
            check.Start();
        }
        try{Application.Run();}
        finally{started=false;tray.Visible=false;picker?.Dispose();studio?.Dispose();foreach(var g in glyphs)g.Dispose();}
        return 0;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool IsIconic(nint hwnd);
    static void Smoke(Overlay window)
    {
        const int count=480;
        Console.WriteLine("Hidden window, no live input. Times in microseconds; no visible compositor latency.");
        foreach(double scale in new[]{1.0,1.5,2.0}){
            using var layer=new Surface(scale);
            long[] render=new long[count],submit=new long[count];
            long start=0; double cpu=0;
            using var process=Process.GetCurrentProcess();
            for(int i=-240;i<count;++i) {
                if(i==0){
                    cpu=process.TotalProcessorTime.TotalMilliseconds;
                    start=GC.GetAllocatedBytesForCurrentThread();
                }
                var p=new Point((int)(750+165*Math.Sin(i*.027)),(int)(480+77*Math.Cos(i*.04)));
                int k=(i+240)%120;
                int edges=k switch{30=>1,51=>2,73=>4,75=>8,_=>0};
                long a=Stopwatch.GetTimestamp();
                window.Cat.Render(layer.Pixels,1.0/120,p.X,p.Y,layer.Scale,k>=30&&k<51,k>=73&&k<75,k>=76&&k<93,edges);
                long b=Stopwatch.GetTimestamp();
                layer.Present(window.Handle,p,window.Cat);
                long c=Stopwatch.GetTimestamp();
                if(i>=0){render[i]=b-a;submit[i]=c-b;}
            }
            long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
            cpu=process.TotalProcessorTime.TotalMilliseconds-cpu;
            Array.Sort(render); Array.Sort(submit);
            static double Us(long ticks)=>ticks*1e6/Stopwatch.Frequency;
            Console.WriteLine($"{layer.Width}px {count} frames  render p50/p95 {Us(render[count/2]):F2}/{Us(render[count*95/100]):F2} us  scale+submit p50/p95 {Us(submit[count/2]):F2}/{Us(submit[count*95/100]):F2} us  thread allocated {allocated} B  process CPU {cpu:F1} ms");
        }
    }
}







